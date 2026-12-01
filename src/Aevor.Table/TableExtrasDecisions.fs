namespace Aevor.Table

open Aevor.Contracts

/// Conditions and objectives (AV-040), private notebooks (AV-145), the shared
/// recap and private reminders (AV-146) and carry-over (AV-042).
[<RequireQualifiedAccess>]
module TableExtrasDecisions =
    let private blank (text: string) = System.String.IsNullOrWhiteSpace text

    let setCondition (state: TableState) (issuer: SeatId) (entity: EntityId) (condition: string) (active: bool) (expiry: ConditionExpiry) =
        Guards.requireSeat state issuer
        |> Result.bind (fun v -> Guards.requireActive state |> Result.map (fun () -> v))
        |> Result.bind (fun v ->
            match state.Characters |> Map.tryFind entity with
            | None -> Error(Guards.invalid "That character does not exist.")
            | Some c when c.Owner <> Some issuer && not (Role.isGameMaster v.Roles) ->
                Error(Guards.refuse RejectionCode.notAuthorized "That is not your character.")
            | Some _ when blank condition -> Error(Guards.invalid "Name the condition.")
            | Some c when active && c.Conditions |> Map.tryFind condition = Some expiry -> Error(Guards.invalid "That condition is already set.")
            | Some c when not active && not (c.Conditions.ContainsKey condition) -> Error(Guards.invalid "That condition is not set.")
            | Some _ -> Ok [ Guards.decided Table (ConditionChanged(entity, condition, active, expiry)) ])

    /// Conditions that lapse when an exchange or encounter ends.
    let expire (state: TableState) (expiry: ConditionExpiry) : Decided list =
        [ for c in state.Characters.Values do
              for (name, e) in c.Conditions |> Map.toList do
                  if e = expiry then
                      yield Guards.decided Table (ConditionChanged(c.Id, name, false, e)) ]

    let objective (state: TableState) (issuer: SeatId) (encounter: EncounterId) (text: string) (completed: bool) =
        Guards.requireGameMaster state issuer
        |> Result.bind (fun _ -> Guards.requireActive state)
        |> Result.bind (fun () ->
            match state.Encounters |> Map.tryFind encounter with
            | None -> Error(Guards.invalid "That encounter does not exist.")
            | Some e when e.Outcome.IsSome -> Error(Refusal.illegal "Recording an objective" "the encounter has ended")
            | Some _ when blank text -> Error(Guards.invalid "Describe the objective.")
            | Some e when e.Objectives |> Map.tryFind text = Some completed -> Error(Guards.invalid "That objective is already recorded so.")
            | Some _ -> Ok [ Guards.decided Table (ObjectiveRecorded(encounter, text, completed)) ])

    /// A note or theory, private to its author. A link must point at a handout
    /// portion the author has actually been given (AV-145).
    let addNote (context: DecisionContext) (state: TableState) (issuer: SeatId) (text: string) (kind: NotebookKind) (links: HandoutId list) =
        Guards.requireSeat state issuer
        |> Result.bind (fun v -> Guards.notPaused state |> Result.map (fun () -> v))
        |> Result.bind (fun v ->
            let seen (handout: HandoutId) =
                state.HandoutReveals
                |> Map.exists (fun (h, _) audience -> h = handout && Audience.admits v audience)

            if blank text then Error(Guards.invalid "Write something to keep.")
            elif links |> List.exists (fun h -> not (seen h)) then Error(Guards.invalid "You can link only evidence you have been given.")
            else
                Ok [ Guards.decided (Seats(set [ issuer ])) (NotebookEntryAdded(EntryId(context.NewId ()), issuer, text, kind, links)) ])

    /// Sharing an entry shares its text, not the sources it links to.
    let shareNote (state: TableState) (issuer: SeatId) (id: EntryId) (audience: Audience) =
        Guards.requireSeat state issuer
        |> Result.bind (fun _ -> Guards.notPaused state)
        |> Result.bind (fun () ->
            match state.Notebook |> Map.tryFind id with
            | None -> Error(Guards.invalid "That entry does not exist.")
            | Some n when n.Author <> issuer -> Error(Guards.refuse RejectionCode.notAuthorized "Only the author shares a notebook entry.")
            | Some _ when audience = ServerOnly -> Error(Guards.invalid "Choose who receives it.")
            | Some n when Audience.widen n.Shared audience = n.Shared -> Error(Guards.invalid "That entry is already visible to that audience.")
            | Some n -> Ok [ Guards.decided audience (NotebookEntryShared(id, n.Author, n.Text, n.Kind, n.Links, audience)) ])

    let recap (state: TableState) (issuer: SeatId) (text: string) =
        Guards.requireGameMaster state issuer
        |> Result.bind (fun _ -> Guards.notPaused state)
        |> Result.bind (fun () -> if blank text then Error(Guards.invalid "Write the recap.") else Ok [ Guards.decided Table (RecapUpdated text) ])

    let reminder (state: TableState) (issuer: SeatId) (text: string) =
        Guards.requireSeat state issuer
        |> Result.bind (fun _ -> if blank text then Error(Guards.invalid "Write the reminder.") else Ok [ Guards.decided (Seats(set [ issuer ])) (ReminderSet(issuer, text)) ])

    /// What the next session would start with, shown before it is saved
    /// (AV-042). Unresolved outcomes carry as consequences.
    let carryPreview (catalog: DrawDecisions.Catalog) (state: TableState) (entities: EntityId list) : Result<CarryOver, Refusal> =
        Guards.package catalog state
        |> Result.bind (fun package ->
            let chosen = entities |> List.map (fun id -> id, state.Characters |> Map.tryFind id)

            match chosen |> List.tryFind (fun (_, c) -> c.IsNone) with
            | Some _ -> Error(Guards.invalid "One of those characters does not exist.")
            | None ->
                Ok
                    { Characters =
                        [ for (_, c) in chosen do
                              let c = c.Value

                              yield
                                  { Name = c.Name
                                    Resources = package.Resources |> List.map (fun r -> r.Id, TableState.balance package c r.Id)
                                    Conditions = c.Conditions |> Map.filter (fun _ e -> e = Lasting) |> Map.keys |> List.ofSeq
                                    Possessions = c.Possessions |> List.map (fun (CardDefinitionId id) -> id) } ]
                      Consequences =
                        state.Choices.Values
                        |> Seq.filter (fun c -> c.Kind = UnresolvedOutcome && c.Resolution.IsNone)
                        |> Seq.map _.Text
                        |> List.ofSeq })

    let saveCarry (catalog: DrawDecisions.Catalog) (state: TableState) (issuer: SeatId) (entities: EntityId list) =
        Guards.requireGameMaster state issuer
        |> Result.bind (fun _ -> if entities.IsEmpty then Error(Guards.invalid "Choose at least one character.") else Ok())
        |> Result.bind (fun () -> carryPreview catalog state entities)
        |> Result.map (fun carry -> [ Guards.decided GameMasters (CarryOverSaved carry) ])
