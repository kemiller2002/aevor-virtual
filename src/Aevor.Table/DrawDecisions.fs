namespace Aevor.Table

open Aevor.Contracts
open Aevor.Rules

/// Opening deals, exchange refills, player-requested draws and GM awards
/// (AV-107..AV-115). Every number and policy comes from the pinned package's
/// draw rules; this module only applies them to the table's piles.
[<RequireQualifiedAccess>]
module DrawDecisions =
    type Catalog = PackageRevision -> RulesPackage option

    /// Seats that receive hand draws: occupied player seats (AV-109).
    let eligibleSeats (state: TableState) =
        state.Seats
        |> Map.values
        |> Seq.filter (fun s -> s.State <> Removed && s.Roles.Contains Player)
        |> Seq.map _.Id
        |> Seq.sort
        |> List.ofSeq

    /// How a draw's cards are announced: the rule's visibility decides whether
    /// faces are public, GM-only or private to the recipient.
    let private faceAudience (rule: DrawRule) (seat: SeatId) =
        match rule.Visibility with
        | Table -> Table
        | GameMasters -> GameMasters
        | ServerOnly
        | Seats _ -> Seats(set [ seat ])
        | SeatsAndGameMasters _ -> SeatsAndGameMasters(set [ seat ])

    let private discardAudience (package: RulesPackage) =
        if package.Settings.PublicDiscardFaces then Table else GameMasters

    let private deckOf (package: RulesPackage) (rule: DrawRule) =
        package.Decks |> List.tryFind (fun d -> d.Id = rule.Source)

    /// Wraps new piles as events; a physical pile's order is marked unknown
    /// from the start (AV-135).
    let prepared (setups: PileSetup list) : Decided list =
        Guards.decided ServerOnly (DecksPrepared setups)
        :: [ for setup in setups do
                 match setup.Pile.Custody with
                 | Physical _ -> yield Guards.decided GameMasters (PhysicalOrderUnknown setup.Pile.Id)
                 | Digital -> () ]

    /// The events of a recycle: each discard returns to the draw pile, and the
    /// pile's new order is recorded for the server alone. The moves a seat can
    /// see are emitted in ascending copy-id order, never in the shuffled
    /// order, so their sequence says nothing about the order the cards will be
    /// drawn in (AV-026, AV-061, AV-077). The order is `PileOrderSet`'s.
    let recycled (audience: Audience) (copyOf: CardCopyId -> CardCopy) (discard: PileId) (pile: PileId) (returned: CardCopyId list) (order: CardCopyId list) : Decided list =
        if returned.IsEmpty then
            []
        else
            [ for id in List.sort returned do
                  yield Guards.decided audience (CardMoved(copyOf id, InPile discard, InPile pile))
              yield Guards.decided ServerOnly (PileOrderSet(pile, order)) ]

    /// Creates a seat's personal piles on first need.
    let private ensurePiles (context: DecisionContext) (package: RulesPackage) (state: TableState) (operator: SeatId) (deck: DeckDefinition) (seat: SeatId option) =
        let pile = Decks.pileFor deck seat

        if state.Piles.ContainsKey pile then
            []
        else
            prepared (Decks.build context.Random package.Settings operator deck seat)

    /// Piles to create before dealing from `deck` for `seat`, if missing.
    let prepare (context: DecisionContext) (package: RulesPackage) (state: TableState) (operator: SeatId) (deck: DeckDefinition) (seat: SeatId option) =
        ensurePiles context package state operator deck seat

    let private isPhysical (deck: DeckDefinition) = deck.Custody = PhysicalCustody

    /// Awards of the rule to the seat in the current scope (AV-110).
    let private usedIn (state: TableState) (rule: DrawRule) (seat: SeatId) (policy: UsePolicy) =
        let exchange = state.ActiveEncounter |> Option.bind (fun id -> state.Encounters[id].Exchange)

        state.DrawLog
        |> List.filter (fun e -> e.Rule = rule.Id && e.Seat = seat && (e.Granted > 0 || policy.CountZeroDraws))
        |> List.filter (fun e ->
            match policy.Scope with
            | PerSession -> true
            | PerEncounter -> e.Encounter = state.ActiveEncounter
            | PerExchange -> e.Encounter = state.ActiveEncounter && e.Exchange = exchange)
        |> List.length

    /// Whether the seat may still be awarded under the rule's allowance.
    let allowed (state: TableState) (rule: DrawRule) (seat: SeatId) =
        rule.Uses |> Option.forall (fun policy -> usedIn state rule seat policy < policy.Limit)

    /// The events of one deal from one pile to its recipients, planned against
    /// the state as it is now.
    let private deal
        (context: DecisionContext)
        (package: RulesPackage)
        (state: TableState)
        (rule: DrawRule)
        (award: SeatId -> string)
        (pile: PileId)
        (recipients: SeatId list)
        : Decided list =
        let discard = TableState.discardOf pile
        let supply = TableState.order pile state
        let discards = TableState.order discard state

        let plan =
            DrawRules.plan
                context.Random
                rule
                package.Settings.HandLimit
                supply
                discards
                (recipients |> List.map (fun s -> { Seat = s; Hand = (TableState.hand s state).Length } : DrawRules.Recipient))

        let copyOf id = fst state.Cards[id]

        let recycle = recycled (discardAudience package) copyOf discard pile plan.Recycled (supply @ plan.Recycled)

        let moves =
            [ for (seat, id) in plan.Dealt ->
                  Guards.decided (faceAudience rule seat) (CardMoved(copyOf id, InPile pile, InHand seat)) ]

        let records =
            [ for a in plan.Allocations do
                  let seat = a.Seat

                  yield
                      Guards.decided
                          (if package.Settings.PublicHandCounts then Table else SeatsAndGameMasters(set [ seat ]))
                          (DrawRecorded(award seat, seat, rule.Id, a.Requested, a.Cards.Length))

                  match a.Reason with
                  | Some reason ->
                      yield
                          Guards.decided
                              (SeatsAndGameMasters(set [ seat ]))
                              (DrawShort(seat, a.Requested, a.Cards.Length, $"{rule.Id}: {reason}"))
                  | None -> () ]

        recycle @ moves @ records

    /// The seat's first character, whose resources bonuses and costs read.
    let private characterOf (state: TableState) (seat: SeatId) =
        state.Characters.Values |> Seq.tryFind (fun c -> c.Owner = Some seat)

    /// Extra cards from the rule's bonuses that apply to the seat, in
    /// priority order (AV-117). Validation keeps priorities distinct.
    let private bonusFor (package: RulesPackage) (state: TableState) (rule: DrawRule) (seat: SeatId) =
        let hand = (TableState.hand seat state).Length

        rule.Bonuses
        |> List.sortBy _.Priority
        |> List.sumBy (fun b ->
            let holds =
                match b.Condition with
                | HandAtMost n -> hand <= n
                | ResourceAtLeast(resource, n) ->
                    characterOf state seat |> Option.exists (fun c -> Entities.balance package state c.Id resource >= n)

            if holds then b.Extra else 0)

    let private withBonus (extra: int) (rule: DrawRule) =
        match rule.Quantity with
        | Fixed n -> { rule with Quantity = Fixed(n + extra) }
        | RefillTo n -> { rule with Quantity = RefillTo(n + extra) }

    /// One seat's deal with the rule's bonuses, cost and replacement (AV-117).
    /// The cost is charged in full when at least one card is granted and not
    /// at all when none is; a seat that cannot pay is refused with the reason.
    let private dealFor
        (context: DecisionContext)
        (package: RulesPackage)
        (state: TableState)
        (rule: DrawRule)
        (award: SeatId -> string)
        (pile: PileId)
        (seat: SeatId)
        : Decided list =
        let granted (events: Decided list) =
            events |> List.sumBy (fun d -> match d.Event with DrawRecorded(_, _, _, _, g) -> g | _ -> 0)

        let cannotPay =
            match rule.Cost with
            | Some cost ->
                match characterOf state seat with
                | Some c -> Entities.balance package state c.Id cost.Resource < cost.Amount
                | None -> true
            | None -> false

        if cannotPay then
            [ Guards.decided (SeatsAndGameMasters(set [ seat ])) (DrawRecorded(award seat, seat, rule.Id, 0, 0))
              Guards.decided (SeatsAndGameMasters(set [ seat ])) (DrawShort(seat, 0, 0, $"{rule.Id}: you cannot pay the cost.")) ]
        else
            let made = deal context package state (withBonus (bonusFor package state rule seat) rule) award pile [ seat ]

            let charged =
                match rule.Cost, characterOf state seat with
                | Some cost, Some c when granted made > 0 ->
                    let before = Entities.balance package state c.Id cost.Resource
                    [ Guards.decided Table (ResourceAdjusted(Entities.poolFor state c.Id cost.Resource, cost.Resource, before, before - cost.Amount)) ]
                | _ -> []

            let replaced =
                match rule.Replacement |> Option.bind (fun id -> package.DrawRules |> List.tryFind (fun r -> r.Id = id)) with
                | Some replacement when granted made = 0 ->
                    let working = Evolve.speculate seat state made
                    deal context package working replacement (fun s -> $"{award s}/replacement") pile [ seat ]
                | _ -> []

            made @ charged @ replaced

    /// The encounter slot: reveals cards from an encounter pile, replacing
    /// and discarding the card already shown (AV-029).
    let private reveal
        (context: DecisionContext)
        (package: RulesPackage)
        (state: TableState)
        (rule: DrawRule)
        (award: string)
        (issuer: SeatId)
        (pile: PileId)
        : Decided list =
        let plan =
            DrawRules.plan
                context.Random
                { rule with Quantity = Fixed 1 }
                None
                (TableState.order pile state)
                (TableState.order (TableState.discardOf pile) state)
                [ { Seat = issuer; Hand = 0 } ]

        let discard = TableState.discardOf pile
        let copyOf id = fst state.Cards[id]

        let previous =
            state.ActiveEncounter
            |> Option.bind (fun id -> state.Encounters[id].Card)
            |> Option.filter (fun _ -> not plan.Dealt.IsEmpty)
            |> Option.map (fun card -> Guards.decided (discardAudience package) (CardMoved(card, InPlay, InPile discard)))
            |> Option.toList

        let recycle = recycled (discardAudience package) copyOf discard pile plan.Recycled (TableState.order pile state @ plan.Recycled)

        previous
        @ recycle
        @ [ for (_, id) in plan.Dealt -> Guards.decided rule.Visibility (EncounterCardRevealed(copyOf id, pile)) ]
        @ [ Guards.decided Table (DrawRecorded(award, issuer, rule.Id, 1, plan.Dealt.Length)) ]

    /// All rules of an occasion applied to the table, skipping awards already
    /// recorded so a repeated trigger, retry or restored session never deals
    /// twice (AV-115). The result may be empty.
    let award
        (context: DecisionContext)
        (package: RulesPackage)
        (state: TableState)
        (issuer: SeatId)
        (occasion: DrawOccasion)
        (occurrence: string)
        (only: SeatId list option)
        : Decided list =
        let wanted seat = only |> Option.forall (List.contains seat)

        package.DrawRules
        |> List.filter (fun r -> r.Occasion = occasion)
        |> List.fold
            (fun (working: TableState, acc: Decided list) rule ->
                let produced =
                    match deckOf package rule with
                    | None -> []
                    | Some deck when isPhysical deck -> []
                    | Some deck ->
                        match deck.Kind with
                        | EncounterDeck when working.ActiveEncounter.IsSome ->
                            let id = $"{occurrence}/{rule.Id}"

                            if working.Awards.Contains id then
                                []
                            else
                                let prep = ensurePiles context package working issuer deck None
                                let working' = Evolve.speculate issuer working prep
                                prep @ reveal context package working' rule id issuer (Decks.pileFor deck None)
                        | EncounterDeck -> []
                        | DiscardPile -> []
                        | _ when Decks.isPersonal deck ->
                            eligibleSeats working
                            |> List.filter (fun s -> wanted s && allowed working rule s && not (working.Awards.Contains $"{occurrence}/{rule.Id}/{s}"))
                            |> List.fold
                                (fun (w: TableState, out: Decided list) seat ->
                                    let prep = ensurePiles context package w issuer deck (Some seat)
                                    let w' = Evolve.speculate issuer w prep
                                    let made = dealFor context package w' rule (fun s -> $"{occurrence}/{rule.Id}/{s}") (Decks.pileFor deck (Some seat)) seat
                                    Evolve.speculate issuer w' made, out @ prep @ made)
                                (working, [])
                            |> snd
                        | _ ->
                            let seats =
                                eligibleSeats working
                                |> List.filter (fun s -> wanted s && allowed working rule s && not (working.Awards.Contains $"{occurrence}/{rule.Id}/{s}"))

                            if seats.IsEmpty then
                                []
                            else
                                let prep = ensurePiles context package working issuer deck None
                                let w' = Evolve.speculate issuer working prep
                                prep @ deal context package w' rule (fun s -> $"{occurrence}/{rule.Id}/{s}") (Decks.pileFor deck None) seats

                Evolve.speculate issuer working produced, acc @ produced)
            (state, [])
        |> snd

    let private notAwarded =
        Guards.refuse "AEVOR.DRAW.ALREADY_AWARDED" "That occurrence was already dealt; nothing more was awarded."

    /// A game master triggers an occasion (opening deal, ...) (AV-107).
    let trigger (catalog: Catalog) (context: DecisionContext) (state: TableState) (issuer: SeatId) (occasion: DrawOccasion) (occurrence: string) =
        Guards.requireGameMaster state issuer
        |> Result.bind (fun _ -> Guards.requireActive state)
        |> Result.bind (fun () -> Guards.package catalog state)
        |> Result.bind (fun package ->
            if System.String.IsNullOrWhiteSpace occurrence then
                Error(Guards.invalid "Name this occurrence so it cannot be dealt twice.")
            elif not (package.DrawRules |> List.exists (fun r -> r.Occasion = occasion)) then
                Error(Guards.invalid "This package has no draw rule for that occasion.")
            else
                match award context package state issuer occasion occurrence None with
                | [] -> Error notAwarded
                | decided -> Ok decided)

    /// A game master awards cards under one rule to one seat (AV-107, AV-115).
    let awardTo
        (catalog: Catalog)
        (context: DecisionContext)
        (state: TableState)
        (issuer: SeatId)
        (awardId: string)
        (ruleId: string)
        (recipient: SeatId)
        (count: int)
        =
        Guards.requireGameMaster state issuer
        |> Result.bind (fun _ -> Guards.requireActive state)
        |> Result.bind (fun () -> Guards.package catalog state)
        |> Result.bind (fun package ->
            match package.DrawRules |> List.tryFind (fun r -> r.Id = ruleId && r.Occasion = GameMasterAward) with
            | None -> Error(Guards.invalid "That is not a game master award rule of this package.")
            | Some rule ->
                if state.Awards.Contains awardId then
                    Error(Guards.refuse "AEVOR.DRAW.ALREADY_AWARDED" $"Award '{awardId}' was already given.")
                elif count < 1 then
                    Error(Guards.invalid "An award needs at least one card.")
                elif not (eligibleSeats state |> List.contains recipient) then
                    Error(Guards.invalid "That seat cannot receive cards.")
                else
                    match deckOf package rule with
                    | Some deck when isPhysical deck ->
                        Error(Guards.invalid "That deck is dealt by hand at the table; its operator records the draw.")
                    | Some deck when deck.Kind <> EncounterDeck ->
                        let seat = if Decks.isPersonal deck then Some recipient else None
                        let prep = ensurePiles context package state issuer deck seat
                        let working = Evolve.speculate issuer state prep
                        let rule = { rule with Quantity = Fixed count }
                        Ok(prep @ (if Decks.isPersonal deck then dealFor context package working rule (fun _ -> awardId) (Decks.pileFor deck seat) recipient else deal context package working rule (fun _ -> awardId) (Decks.pileFor deck seat) [ recipient ]))
                    | _ -> Error(Guards.invalid "An award must draw from a hand deck."))

    /// A player-requested draw (AV-107). `command` identifies the request so a
    /// retried command cannot award twice (AV-115).
    let request
        (catalog: Catalog)
        (context: DecisionContext)
        (state: TableState)
        (issuer: SeatId)
        (command: CommandId)
        (ruleId: string option)
        (source: PileId)
        (count: int)
        =
        Guards.requireSeat state issuer
        |> Result.bind (fun v ->
            if v.Roles.Contains Player then Ok() else Error(Guards.refuse RejectionCode.notAuthorized "Only a player can draw."))
        |> Result.bind (fun () -> Guards.requireActive state)
        |> Result.bind (fun () -> Guards.package catalog state)
        |> Result.bind (fun package ->
            let (PileId sourceId) = source

            let matches (deck: DeckDefinition) = sourceId = deck.Id || sourceId = $"{deck.Id}:{(let (SeatId s) = issuer in s)}"

            let candidate =
                package.DrawRules
                |> List.filter (fun r -> r.Occasion = PlayerRequested)
                |> List.filter (fun r ->
                    (ruleId.IsNone || ruleId = Some r.Id)
                    && (deckOf package r |> Option.exists matches))

            match candidate, state.Piles |> Map.tryFind source with
            | _, Some { Kind = PersonalDeck owner } when owner <> issuer ->
                Error(Guards.refuse RejectionCode.wrongOwner "That is another player's deck.")
            | [], _ -> Error(Guards.invalid "This package does not let you draw from that pile.")
            | rule :: _, _ ->
                let deck = (deckOf package rule).Value

                match deck.Kind, state.Piles |> Map.tryFind (Decks.pileFor deck (Some issuer)) with
                | PersonalDeck _, _ when sourceId <> deck.Id && sourceId <> (let (PileId p) = Decks.pileFor deck (Some issuer) in p) ->
                    Error(Guards.refuse RejectionCode.wrongOwner "That is another player's deck.")
                | _ when isPhysical deck ->
                    Error(Guards.invalid "That pile is dealt by hand at the table; its operator records the draw.")
                | _ when not (allowed state rule issuer) ->
                    Error(Guards.refuse "AEVOR.DRAW.ALLOWANCE_USED" "You have used this rule's allowance for now.")
                | _ ->
                    match rule.Quantity, count with
                    | Fixed n, c when c <> n -> Error(Guards.invalid $"This rule draws exactly {n}.")
                    | _ ->
                        let seat = if Decks.isPersonal deck then Some issuer else None
                        let prep = ensurePiles context package state issuer deck seat
                        let working = Evolve.speculate issuer state prep
                        let (CommandId c) = command
                        let id = $"{c}/{rule.Id}/{(let (SeatId s) = issuer in s)}"

                        if working.Awards.Contains id then
                            Error notAwarded
                        else
                            Ok(prep @ (if Decks.isPersonal deck then dealFor context package working rule (fun _ -> id) (Decks.pileFor deck seat) issuer else deal context package working rule (fun _ -> id) (Decks.pileFor deck seat) [ issuer ])))
