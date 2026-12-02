namespace Aevor.Table

open Aevor.Contracts

/// The campaign handoff (AV-042; DF-AEVOR-2026-0017). A game master confirms
/// what the chosen characters carry into the next room; the next room is
/// initialized from that record once. Only the room that is the continuing
/// campaign takes part: a blind playtest is refused here, and the host refuses
/// forks and practice rooms before a command reaches the table.
[<RequireQualifiedAccess>]
module HandoffDecisions =
    let private unavailable explanation =
        Error(Guards.refuse RejectionCode.handoffUnavailable explanation)

    /// The campaign this room belongs to: the one it was initialized into, or
    /// the room itself when it started the campaign.
    let campaignOf (state: TableState) (room: RoomId) =
        state.Campaign |> Option.defaultWith (fun () -> let (RoomId id) = room in CampaignId id)

    let private started (state: TableState) =
        match state.State with
        | Open -> Error(Refusal.illegal "Handing off" "the session has not started")
        | _ -> Ok()

    let private isCreature (c: Character) = not c.Capabilities.IsEmpty

    /// One character as it would be carried: its items with their visibility
    /// (an unowned character's items stay with the game masters).
    let private carried (state: TableState) (c: Character) : HandoffCharacter =
        { Character = c.Id
          Name = c.Name
          Owner = c.Owner
          OwnerName = c.Owner |> Option.bind (fun s -> state.Seats |> Map.tryFind s) |> Option.map _.DisplayName
          Items =
            [ for r in ItemLedger.held c.Id state.Items ->
                  { Fact =
                      { Item = r.Id
                        Definition = r.Definition
                        Quantity = ItemLedger.heldBy c.Id r
                        Condition = r.Condition }
                    Visibility = if c.Owner.IsNone then GameMastersOnly else r.Visibility } ] }

    /// What confirming would record for these characters, for the preview and
    /// for the commit alike (the same function, so the preview is exact).
    let private assemble
        (catalog: DrawDecisions.Catalog)
        (state: TableState)
        (room: RoomId)
        (id: HandoffId)
        (entities: EntityId list)
        : Result<Handoff * HandoffEffects option, Refusal> =
        started state
        |> Result.bind (fun () ->
            let chosen = entities |> List.distinct |> List.map (fun e -> e, state.Characters |> Map.tryFind e)

            if state.BlindPacket.IsSome then
                unavailable "A blind playtest does not hand its characters on to a campaign."
            elif chosen.IsEmpty then
                Error(Guards.invalid "Choose at least one character.")
            elif chosen |> List.exists (fun (_, c) -> c.IsNone) then
                Error(Guards.invalid "One of those characters does not exist.")
            elif chosen |> List.exists (fun (e, c) -> isCreature c.Value || state.Groups.ContainsKey e) then
                Error(Guards.invalid "Only characters are handed on, not creatures or groups.")
            else
                let handoff =
                    { Id = id
                      Campaign = campaignOf state room
                      Source = room
                      Rules = state.Rules |> Option.defaultValue { Package = PackageId ""; Revision = 0 }
                      Characters = chosen |> List.map (fun (_, c) -> carried state c.Value) }

                Guards.package catalog state
                |> Result.map (fun package -> handoff, HandoffEffectsRules.compute package state id (chosen |> List.map (fun (_, c) -> c.Value))))

    /// The game master confirms the handoff for these characters. The id is
    /// minted here; what is recorded is what each character holds now, and
    /// what the package's policy does to injuries, resources and consequences.
    let commit (catalog: DrawDecisions.Catalog) (context: DecisionContext) (state: TableState) (issuer: SeatId) (room: RoomId) (entities: EntityId list) =
        Guards.requireGameMaster state issuer
        |> Result.bind (fun _ -> assemble catalog state room (HandoffId(context.NewId())) entities)
        |> Result.map (fun (handoff, effects) ->
            Guards.decided GameMasters (HandoffCommitted handoff)
            :: (effects |> Option.map (fun e -> Guards.decided GameMasters (HandoffEffectsRecorded e)) |> Option.toList))

    /// What confirming would record, shown before the game master confirms.
    let preview (catalog: DrawDecisions.Catalog) (state: TableState) (issuer: SeatId) (room: RoomId) (entities: EntityId list) : Result<HandoffPreview, Refusal> =
        Guards.requireGameMaster state issuer
        |> Result.bind (fun _ -> assemble catalog state room (HandoffId "preview") entities)
        |> Result.map (fun (handoff, effects) -> { Handoff = handoff; Effects = effects })

    /// Host only: the room created for a handoff claims it. A handoff is
    /// consumed by one room; a different target afterwards is refused.
    let claim (state: TableState) (issuer: SeatId) (room: RoomId) (id: HandoffId) (target: RoomId) =
        Guards.requireGameMaster state issuer
        |> Result.bind (fun _ ->
            match state.Handoffs |> Map.tryFind id with
            | None -> unavailable "That handoff was not confirmed in this room."
            | Some _ when state.BlindPacket.IsSome -> unavailable "A blind playtest does not hand its characters on to a campaign."
            | Some _ when target = room -> unavailable "A room cannot start from its own handoff."
            | Some h when h.ClaimedBy |> Option.exists (fun t -> t <> target) -> unavailable "That handoff already started another room."
            | Some h when h.ClaimedBy = Some target -> Error(Guards.invalid "That handoff already started this room.")
            | Some _ -> Ok [ Guards.decided GameMasters (HandoffClaimed(id, target)) ])

    /// Host only: the new room starts from the handoff, once. Items whose
    /// definition the room's pinned package lacks are not placed: they are
    /// withheld, with the reason, for a recorded ruling.
    let initialize (catalog: DrawDecisions.Catalog) (state: TableState) (issuer: SeatId) (handoff: Handoff) =
        Guards.requireGameMaster state issuer
        |> Result.bind (fun _ -> Guards.package catalog state)
        |> Result.bind (fun package ->
            let defined (item: HandoffItem) = package.Cards |> List.exists (fun c -> c.Id = item.Fact.Definition)
            let items = handoff.Characters |> List.collect _.Items

            if state.InitializedFrom.IsSome then
                unavailable "This room already started from a handoff."
            elif handoff.Characters.IsEmpty then
                Error(Guards.invalid "The handoff names no character.")
            elif items |> List.exists (fun i -> i.Fact.Quantity < 1) then
                Error(Guards.invalid "The handoff has an item with no units.")
            else
                let placed =
                    handoff.Characters
                    |> List.map (fun c -> { c with Items = c.Items |> List.filter defined })

                let withheld =
                    [ for c in handoff.Characters do
                          for i in c.Items do
                              if not (defined i) then
                                  yield
                                      { Character = c.Character
                                        Item = i
                                        Reason = "The card is not defined in this table's rules." } ]

                // The continuing characters are announced first, as any added
                // character is, so every seat's view knows them by the same id.
                Ok(
                    [ for c in handoff.Characters -> Guards.decided Table (CharacterAdded(c.Character, c.Name, None)) ]
                    @ [ Guards.decided
                            GameMasters
                            (RoomInitializedFromHandoff
                                { Handoff = handoff.Id
                                  Campaign = handoff.Campaign
                                  Source = handoff.Source
                                  Characters = placed
                                  Withheld = withheld }) ]
                ))

    /// A recorded ruling on a withheld item: out of play, or a card of this
    /// room's package in its place. Never silent: the ruling is an event.
    let rule (catalog: DrawDecisions.Catalog) (context: DecisionContext) (state: TableState) (issuer: SeatId) (item: ItemId) (ruling: HeldRuling) =
        Guards.requireGameMaster state issuer
        |> Result.bind (fun _ -> Guards.notPaused state)
        |> Result.bind (fun () -> Guards.package catalog state)
        |> Result.bind (fun package ->
            let waiting =
                state.Items
                |> Map.tryFind item
                |> Option.exists (fun r -> r.Holdings |> Map.exists (fun h _ -> match h with AwaitingRuling _ -> true | _ -> false))

            let reason, card =
                match ruling with
                | RetireHeldItem reason -> reason, None
                | SubstituteHeldItem(card, reason) -> reason, Some card

            if not waiting then
                Error(Guards.invalid "That item is not waiting for a ruling.")
            elif System.String.IsNullOrWhiteSpace reason then
                Error(Guards.invalid "Say why, so the ruling can be read later.")
            elif card |> Option.exists (fun c -> not (package.Cards |> List.exists (fun d -> d.Id = c))) then
                Error(Guards.invalid "That card is not defined in this table's rules.")
            else
                let id = RulingId(context.NewId())
                let name = (let (ItemId i) = item in i)

                let text =
                    match ruling with
                    | RetireHeldItem why -> $"Carried item {name} is out of play: {why}"
                    | SubstituteHeldItem(CardDefinitionId c, why) -> $"Carried item {name} becomes {c}: {why}"

                Ok [ Guards.decided GameMasters (RulingRecorded(id, text)); Guards.decided GameMasters (HeldPossessionRuled(item, ruling, id)) ])
