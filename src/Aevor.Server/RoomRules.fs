namespace Aevor.Server

open System.Threading.Tasks
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Http
open Aevor.Contracts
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
    /// are left out: each reaches the table with its creature (CreatureAdded).
    let forSeat (package: RulesPackage) (gameMaster: bool) (seen: Set<CardDefinitionId>) : RulesPackage =
        if gameMaster then
            package
        else
            let decks = package.Decks |> List.filter playerDeck
            let inDecks = decks |> List.collect (fun d -> d.Entries |> List.map _.Card) |> Set.ofList
            let ids = decks |> List.map _.Id |> Set.ofList

            { package with
                Decks = decks
                Cards = package.Cards |> List.filter (fun c -> inDecks.Contains c.Id || seen.Contains c.Id)
                DrawRules = package.DrawRules |> List.filter (fun r -> ids.Contains r.Source)
                Capabilities = [] }

    /// The card definitions a seat's projected events name.
    let seenBy (events: ProjectedEvent list) =
        events
        |> List.map (fun e ->
            match e.Event with
            | Some(CardMoved(copy, _, _))
            | Some(EncounterCardRevealed(copy, _)) -> [ copy.Definition ]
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

                    let! seen =
                        if gm then
                            Task.FromResult Set.empty
                        else
                            task {
                                match! Endpoints.run (Reads.snapshot host.Pipeline.Checkpoints host.Pipeline.Store access) with
                                | Ok snapshot -> return seenBy snapshot.View
                                | Error _ -> return Set.empty
                            }

                    host.Monitor.Count "read rules"
                    do! Http.respond ctx 200 ({ Package = forSeat package gm seen; Complete = gm }: Wire.RoomRules)
        }

    let map (host: SessionHost) (app: WebApplication) =
        app.MapMethods("/api/rooms/{room}/rules", [ "GET" ], RequestDelegate(read host)) |> ignore
