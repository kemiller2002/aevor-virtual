namespace Aevor.Table

open Aevor.Contracts

/// Optional turn order (AV-037), creatures and groups (AV-038). Turn order,
/// the timer and the prompt are package data: under the default
/// conversational order there are no turns and nothing waits for one.
[<RequireQualifiedAccess>]
module EntityDecisions =
    let private blank (text: string) = System.String.IsNullOrWhiteSpace text

    /// The refusal code when a participant acts out of turn.
    let notYourTurn = "AEVOR.TURN.NOT_YOUR_TURN"

    let private gmAndActive (state: TableState) (issuer: SeatId) =
        Guards.requireGameMaster state issuer |> Result.bind (fun _ -> Guards.requireActive state)

    let private nameOf (state: TableState) (id: EntityId) =
        state.Characters |> Map.tryFind id |> Option.map _.Name |> Option.defaultValue "another participant"

    let private started (context: DecisionContext) (policy: TurnPolicy) (encounter: EncounterId) (id: EntityId) =
        let deadline = policy.TimerSeconds |> Option.map (fun s -> context.Now.AddSeconds(float s))
        Guards.decided Table (TurnStarted(encounter, id, deadline, policy.NarrativePrompt))

    /// A game master sets an encounter's initiative order; its first turn starts.
    let setOrder (catalog: DrawDecisions.Catalog) (context: DecisionContext) (state: TableState) (issuer: SeatId) (encounter: EncounterId) (order: EntityId list) =
        gmAndActive state issuer
        |> Result.bind (fun () -> Guards.package catalog state)
        |> Result.bind (fun package ->
            let policy = package.Settings.Turns

            if policy.Order = Conversational then
                Error(Guards.invalid "This package uses conversational order: participants act without turns.")
            elif state.ActiveEncounter <> Some encounter then
                Error(Guards.invalid "Turns follow the encounter in progress.")
            elif order.IsEmpty then
                Error(Guards.invalid "An initiative order names at least one participant.")
            elif (List.distinct order).Length <> order.Length then
                Error(Guards.invalid "Each participant appears once in the initiative order.")
            elif order |> List.exists (state.Characters.ContainsKey >> not) then
                Error(Guards.invalid "Every entry of the initiative order must be a character or creature at this table.")
            else
                Ok [ Guards.decided Table (TurnOrderSet(encounter, order)); started context policy encounter order.Head ])

    /// The current turn ends; the next one starts. Its controller ends it,
    /// answering the package's prompt; a game master may end any turn, and
    /// one ended by a game master after its deadline is recorded as timed out.
    let endTurn (catalog: DrawDecisions.Catalog) (context: DecisionContext) (state: TableState) (issuer: SeatId) (encounter: EncounterId) (narration: string option) =
        Guards.requireSeat state issuer
        |> Result.bind (fun v -> Guards.requireActive state |> Result.map (fun () -> v))
        |> Result.bind (fun v -> Guards.package catalog state |> Result.map (fun p -> v, p))
        |> Result.bind (fun (v, package) ->
            match state.Turns with
            | Some t when t.Encounter = encounter ->
                let controller = Entities.controls state v t.Current
                let gm = Role.isGameMaster v.Roles
                let narration = narration |> Option.filter (blank >> not) |> Option.map (fun n -> n.Trim())
                let late = t.Deadline |> Option.exists (fun d -> context.Now > d)

                if not controller && not gm then
                    Error(Guards.refuse notYourTurn $"It is {nameOf state t.Current}'s turn.")
                elif controller && t.Prompt.IsSome && narration.IsNone && not (gm && late) then
                    Error(Guards.invalid $"Answer the prompt before ending the turn: {t.Prompt.Value}")
                else
                    let timedOut = gm && not controller && late

                    Ok
                        [ Guards.decided Table (TurnEnded(encounter, t.Current, narration, timedOut))
                          started context package.Settings.Turns encounter (Entities.nextTurn t) ]
            | _ -> Error(Guards.invalid "No turn is running in that encounter."))

    /// Whether the issuer may take an in-turn action now: always under
    /// conversational order, for game masters and outside a running turn;
    /// otherwise only the controller of the entity whose turn it is.
    /// Reactions are not in-turn actions and stay open to everyone.
    let inTurn (state: TableState) (issuer: SeatId) (command: RoomCommand) : Result<unit, Refusal> =
        let gated =
            match command with
            | RollDice _
            | Reroll _
            | PlayCard _
            | PlayCardFaceDown _
            | DrawCards _ -> true
            | _ -> false

        match state.Turns, Guards.viewer state issuer with
        | Some t, Some v when gated && state.ActiveEncounter = Some t.Encounter && not (Role.isGameMaster v.Roles) ->
            if Entities.controls state v t.Current then
                Ok()
            else
                Error(Guards.refuse notYourTurn $"It is {nameOf state t.Current}'s turn. You can still react when a window is open.")
        | _ -> Ok()

    /// A game master adds a creature with capabilities from the pinned package.
    let addCreature (catalog: DrawDecisions.Catalog) (context: DecisionContext) (state: TableState) (issuer: SeatId) (name: string) (capabilities: string list) =
        Guards.requireGameMaster state issuer
        |> Result.bind (fun _ -> Guards.notPaused state)
        |> Result.bind (fun () -> Guards.package catalog state)
        |> Result.bind (fun package ->
            let unknown = capabilities |> List.filter (fun c -> not (package.Capabilities |> List.exists (fun d -> d.Id = c)))

            if blank name then
                Error(Guards.invalid "A creature needs a name.")
            elif not unknown.IsEmpty then
                Error(Guards.invalid $"""The package defines no capability {String.concat ", " unknown}.""")
            elif (List.distinct capabilities).Length <> capabilities.Length then
                Error(Guards.invalid "Each capability is given once.")
            else
                let definitions = capabilities |> List.map (fun c -> package.Capabilities |> List.find (fun d -> d.Id = c))
                // The table learns the name; the capabilities are the game master's until revealed
                // (DF-AEVOR-2026-0020).
                let id = EntityId(context.NewId ())
                Ok [ Guards.decided Table (CreatureIntroduced(id, name.Trim()))
                     Guards.decided GameMasters (CreatureCapabilitiesSet(id, definitions)) ])

    /// A game master shows the table one capability of a creature, because the
    /// table has observed it (AV-038). Nothing is un-disclosed (AV-050).
    let revealCapability (state: TableState) (issuer: SeatId) (entity: EntityId) (capability: string) =
        Guards.requireGameMaster state issuer
        |> Result.bind (fun _ -> Guards.notPaused state)
        |> Result.bind (fun () ->
            state.Characters
            |> Map.tryFind entity
            |> Option.bind (fun c -> c.Capabilities |> List.tryFind (fun d -> d.Id = capability))
            |> function
                | Some definition -> Ok [ Guards.decided Table (CapabilityRevealed(entity, definition)) ]
                | None -> Error(Guards.invalid "That creature does not have that capability."))

    /// A game master shows selected seats one capability (owner decision 10).
    /// The event is the table-wide one; only its audience differs.
    let revealCapabilityTo (state: TableState) (issuer: SeatId) (entity: EntityId) (capability: string) (seats: Set<SeatId>) =
        let unknown = seats |> Set.filter (fun s -> state.Seats |> Map.tryFind s |> Option.forall (fun x -> x.State = Removed))

        if seats.IsEmpty then Error(Guards.invalid "Choose at least one seat to show the capability to.")
        elif not unknown.IsEmpty then Error(Guards.invalid "Every chosen seat must be at this table.")
        else
            revealCapability state issuer entity capability
            |> Result.map (List.map (fun d -> { d with Audience = SeatsAndGameMasters seats }))

    /// A game master forms a group sharing the pooled resources and the
    /// group's conditions. An entity belongs to at most one group.
    let formGroup (catalog: DrawDecisions.Catalog) (context: DecisionContext) (state: TableState) (issuer: SeatId) (name: string) (members: EntityId list) (pooled: string list) =
        Guards.requireGameMaster state issuer
        |> Result.bind (fun _ -> Guards.notPaused state)
        |> Result.bind (fun () -> Guards.package catalog state)
        |> Result.bind (fun package ->
            if blank name then
                Error(Guards.invalid "A group needs a name.")
            elif members.IsEmpty || (List.distinct members).Length <> members.Length then
                Error(Guards.invalid "A group names each member once and has at least one.")
            elif members |> List.exists (state.Characters.ContainsKey >> not) then
                Error(Guards.invalid "Every member must be a character or creature at this table.")
            elif members |> List.exists (fun m -> state.Groups.ContainsKey m || (Entities.groupOf state m).IsSome) then
                Error(Guards.invalid "A member already belongs to a group, or is one.")
            elif pooled |> List.exists (fun r -> not (package.Resources |> List.exists (fun d -> d.Id = r))) then
                Error(Guards.invalid "Every pooled resource must be defined in the package.")
            else
                Ok [ Guards.decided Table (GroupFormed(EntityId(context.NewId ()), name.Trim(), members, List.distinct pooled)) ])

    let private turnHolds (state: TableState) (group: EntityId) =
        state.Turns |> Option.exists (fun t -> List.contains group t.Order)

    /// A game master ends a group (AV-038). Members keep their own balances
    /// and conditions; the pool and the group's conditions end with it. A group
    /// in a running initiative order stays until the encounter's turns end.
    let disbandGroup (state: TableState) (issuer: SeatId) (group: EntityId) =
        Guards.requireGameMaster state issuer
        |> Result.bind (fun _ -> Guards.notPaused state)
        |> Result.bind (fun () ->
            if not (state.Groups.ContainsKey group) then Error(Guards.invalid "That group does not exist.")
            elif turnHolds state group then Error(Guards.invalid "That group is in the initiative order; end the encounter's turns first.")
            else Ok [ Guards.decided Table (GroupDisbanded group) ])

    /// A game master takes one member out of a group; a group left empty ends.
    let removeFromGroup (state: TableState) (issuer: SeatId) (group: EntityId) (removed: EntityId) =
        Guards.requireGameMaster state issuer
        |> Result.bind (fun _ -> Guards.notPaused state)
        |> Result.bind (fun () ->
            match state.Groups |> Map.tryFind group with
            | None -> Error(Guards.invalid "That group does not exist.")
            | Some g when not (List.contains removed g.Members) -> Error(Guards.invalid "That entity is not in the group.")
            | Some g when g.Members.Length = 1 -> disbandGroup state issuer group
            | Some _ -> Ok [ Guards.decided Table (GroupMemberRemoved(group, removed)) ])


    /// A player takes their own character out of its group (owner decision 11).
    /// Only where the pinned package permits it; never while the group or the
    /// character holds a turn or has a spend waiting in an unresolved reaction
    /// window; never as the last member (a game master ends the group). The pool
    /// stays with the group, so the shared balance does not move. A game master
    /// removes a member with `RemoveFromGroup`; both record the issuer.
    let leaveGroup (catalog: DrawDecisions.Catalog) (state: TableState) (issuer: SeatId) (group: EntityId) (entity: EntityId) =
        Guards.requireSeat state issuer
        |> Result.bind (fun _ -> Guards.requireActive state)
        |> Result.bind (fun () -> Guards.package catalog state)
        |> Result.bind (fun package ->
            let owned = state.Characters |> Map.tryFind entity |> Option.bind _.Owner = Some issuer

            let waiting =
                state.ReactionWindows.Values
                |> Seq.exists (fun w ->
                    w.Status <> ReactionLifecycle.Resolved
                    && w.Intentions |> List.exists (function | _, SpendResource(e, _, _) -> e = entity || e = group | _ -> false))

            match state.Groups |> Map.tryFind group with
            | _ when not package.Settings.Groups.PlayersMayLeave ->
                Error(Guards.refuse RejectionCode.notAuthorized "This table's rules do not let players leave a group. Ask the game master to take your character out.")
            | None -> Error(Guards.invalid "That group does not exist.")
            | Some g when not (List.contains entity g.Members) -> Error(Guards.invalid "That character is not in the group.")
            | Some _ when not owned -> Error(Guards.refuse RejectionCode.wrongOwner "You can only take a character you play out of a group.")
            | Some _ when turnHolds state group || state.Turns |> Option.exists (fun t -> List.contains entity t.Order) ->
                Error(Guards.invalid "The group or your character is in the running initiative order. Wait until the turns end.")
            | Some _ when waiting ->
                Error(Guards.invalid "You have a spend waiting in an open reaction window. Settle it before leaving the group.")
            | Some g when g.Members.Length = 1 -> Error(Guards.invalid "You are the last member. Ask the game master to end the group.")
            | Some _ -> Ok [ Guards.decided Table (GroupMemberRemoved(group, entity)) ])
