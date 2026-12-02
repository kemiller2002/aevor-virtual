namespace Aevor.Server

open System.Threading.Tasks
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Http
open Aevor.Contracts
open Aevor.Rules
open Aevor.Table
open Aevor.Session

/// The room's pinned rules package, for a seat of that room (AV-008, WI-0060):
/// GET /api/rooms/{room}/rules. Definitions only, never live state (deck
/// order, hands, balances). A game master reads the whole package; any other
/// seat reads what the package lets it meet as a player (`forSeat`).
module RoomRules =
    /// Decks whose cards reach players: personal and shared decks. A
    /// game master's deck (encounter, named piles) is not a player's to read.
    let private playerDeck (deck: DeckDefinition) =
        match deck.Kind with
        | PersonalDeck _
        | SharedDeck -> true
        | EncounterDeck
        | DiscardPile
        | NamedPile _ -> false

    /// What a seat may read of the package. Game masters: all of it. Others:
    /// the player decks, the cards in them and every card its own projection
    /// has already shown it (an encounter card once revealed), the draw rules
    /// on those decks, and the package's other rules. Creature capabilities
    /// are the game master's until revealed (DF-AEVOR-2026-0020): a seat reads
    /// only those its projection has shown it (`CapabilityRevealed`).
    ///
    /// Advancements: a player reads only those one of her own characters can
    /// take now (`available`: eligibility by occupation or by what she has
    /// earned, DF-AEVOR-2026-0016 v1.1.0) or has taken, with each deck rule stripped of
    /// cards that sit only in a game master's deck. Their cards are served so
    /// her client can name them (AV-148).
    let forSeat (package: RulesPackage) (gameMaster: bool) (seen: Set<CardDefinitionId>) (revealed: Set<string>) (available: Advancement -> bool) (taken: Set<string>) : RulesPackage =
        if gameMaster then
            package
        else
            let decks = package.Decks |> List.filter playerDeck
            let inDecks = decks |> List.collect (fun d -> d.Entries |> List.map _.Card) |> Set.ofList
            let ids = decks |> List.map _.Id |> Set.ofList

            let gmOnly =
                package.Decks |> List.filter (playerDeck >> not) |> List.collect (fun d -> d.Entries |> List.map _.Card) |> Set.ofList
                |> fun held -> Set.difference held inDecks

            let keep (e: DeckEntry) = not (gmOnly.Contains e.Card)

            let strip (rule: DeckChangeRule) =
                { rule with
                    Additions = rule.Additions |> List.filter keep
                    Removals = rule.Removals |> List.filter keep
                    Swaps = rule.Swaps |> List.filter (fun w -> not (gmOnly.Contains w.Out || gmOnly.Contains w.In))
                    RequiresCards = rule.RequiresCards |> List.filter keep }

            let advancements =
                package.Advancements
                |> List.filter (fun a -> taken.Contains a.Id || available a)
                |> List.map (fun a -> { a with Deck = a.Deck |> Option.map strip })

            let named =
                advancements
                |> List.choose _.Deck
                |> List.collect (fun r -> (r.Additions @ r.Removals @ r.RequiresCards |> List.map _.Card) @ (r.Swaps |> List.collect (fun w -> [ w.Out; w.In ])))
                |> Set.ofList

            { package with
                Decks = decks
                Advancements = advancements
                Cards = package.Cards |> List.filter (fun c -> inDecks.Contains c.Id || seen.Contains c.Id || named.Contains c.Id)
                DrawRules = package.DrawRules |> List.filter (fun r -> ids.Contains r.Source)
                Capabilities = package.Capabilities |> List.filter (fun c -> revealed.Contains c.Id) }

    /// The capabilities a seat's projected events revealed.
    let revealedTo (events: ProjectedEvent list) =
        events |> List.choose (fun e -> match e.Event with | Some(CapabilityRevealed(_, c)) -> Some c.Id | _ -> None) |> Set.ofList

    /// The card definitions a seat's projected events name: cards moved to it
    /// or revealed, possessions its character holds, and deck changes.
    let seenBy (events: ProjectedEvent list) =
        events
        |> List.map (fun e ->
            match e.Event with
            | Some(CardMoved(copy, _, _))
            | Some(EncounterCardRevealed(copy, _)) -> [ copy.Definition ]
            | Some(PossessionChanged(_, item, true)) -> [ item ]
            // Item instances the seat's projection holds or watched move (DF-AEVOR-2026-0017):
            // their card text is the seat's to read (item events reach only those who may see them).
            | Some(PossessionGranted(fact, _))
            | Some(PossessionDropped(fact, _, _, _))
            | Some(PossessionRecovered(fact, _, _))
            | Some(PossessionTransferred(fact, _, _, _)) -> [ fact.Definition ]
            | Some(PossessionsDisclosed(_, facts)) -> facts |> List.map _.Definition
            // The owner's and the game masters' deck events name cards that may
            // be in no deck the package lists (AV-148).
            | Some(DeckChangeScheduled(_, _, _, additions, removals, _)) -> (additions @ removals) |> List.map _.Card
            | Some(DeckChangeApplied(_, _, _, _, created, retired, _, _)) ->
                (created |> List.map _.Copy.Definition) @ (retired |> List.map _.Copy.Definition)
            | Some(DeckListSnapshotted(_, _, _, before, after, _)) -> (before @ after) |> List.map _.Card
            | _ -> [])
        |> List.concat
        |> Set.ofList

    let read (host: SessionHost) (ctx: HttpContext) : Task =
        task {
            match! Http.seat host ctx with
            | None -> ()
            | Some access ->
                let! state = Endpoints.run (Endpoints.load host access.Room)

                match Reads.viewerOf state access.Seat, state.Rules |> Option.bind host.Packages with
                | None, _ -> do! Http.forbidden ctx
                | Some _, None -> do! Http.problem ctx 404 RejectionCode.invalidInput "This table's rules package is not available on this host."
                | Some viewer, Some package ->
                    let gm = Role.isGameMaster viewer.Roles
                    let own = state.Characters.Values |> Seq.filter (fun c -> c.Owner = Some access.Seat) |> List.ofSeq
                    let available (a: Advancement) = own |> List.exists (fun c -> BuildRules.eligible (BuildDecisions.factsOf package c) a)
                    let taken = own |> List.collect _.Advancements |> Set.ofList

                    let! seen, revealed =
                        if gm then
                            Task.FromResult(Set.empty, Set.empty)
                        else
                            task {
                                match! Endpoints.run (Reads.snapshot host.Pipeline.Checkpoints host.Pipeline.Store access) with
                                | Ok snapshot -> return seenBy snapshot.View, revealedTo snapshot.View
                                | Error _ -> return Set.empty, Set.empty
                            }

                    host.Monitor.Count "read rules"
                    do! Http.respond ctx 200 ({ Package = forSeat package gm seen revealed available taken; Complete = gm }: Wire.RoomRules)
        }

    let map (host: SessionHost) (app: WebApplication) =
        app.MapMethods("/api/rooms/{room}/rules", [ "GET" ], RequestDelegate(read host)) |> ignore
