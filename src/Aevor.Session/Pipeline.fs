namespace Aevor.Session

open Aegis
open Aevor.Contracts
open Aevor.Table

/// The command pipeline (docs/architecture/command-event-model.md):
/// 1. a command id already decided returns its original outcome, to the seat
///    that issued it only;
/// 2. the seat credential is verified (admission commands are authenticated
///    by the host instead: room creation, or a valid invite);
/// 3. under the room's gate, the latest checkpoint and later events are folded
///    into authoritative state;
/// 4. the rules decide (pure); a refusal is recorded as the command's receipt;
/// 5. the store appends atomically at the expected sequence, re-deciding
///    against newer state on conflict;
/// 6. the acknowledgement follows the commit; then a checkpoint (when due) and
///    the notification, whose failures never undo an acknowledgement.
/// Operational failures are Aegis faults (AV-157), never outcomes.
[<RequireQualifiedAccess>]
module Pipeline =
    type Decide = DecisionContext -> TableState -> CommandEnvelope -> Result<Decided list, Refusal>

    type Dependencies =
        { Store: EventStore
          Checkpoints: CheckpointStore
          Credentials: CredentialCheck
          Notify: Notifier
          Context: unit -> DecisionContext
          /// The table domain's decide (Decider.decide in production).
          Decide: Decide
          Gate: RoomGate
          Aegis: AegisConfig
          /// Bounded optimistic-concurrency retries (AV-047).
          MaxConflictRetries: int
          /// A checkpoint is written every this many events, and on pause.
          CheckpointEvery: int64 }

    /// What a command did: its outcome, and the events it committed in this
    /// call (empty for a refusal or a returned original outcome).
    type Handled =
        { Outcome: CommandOutcome
          Committed: EventEnvelope list
          State: TableState option }

    let private answer outcome =
        { Outcome = outcome
          Committed = []
          State = None }

    let private rejection current code explanation =
        { Code = code
          Explanation = explanation
          Current = current }

    /// The viewer a seat is in this state: its roles come from the event log,
    /// never from the client. A removed or unknown seat is not a viewer, so it
    /// can neither act nor read (AV-004, AV-060).
    let viewerOf (state: TableState) (seat: SeatId) : Viewer option =
        state.Seats
        |> Map.tryFind seat
        |> Option.filter (fun s -> s.State <> Removed)
        |> Option.map (fun s -> { Seat = s.Id; Roles = s.Roles })

    let isAdmission (command: RoomCommand) =
        match command with
        | CreateRoom _
        | ClaimSeat _ -> true
        | _ -> false

    /// Commands only the host may issue, on the strength of what it read from
    /// a source room: a handoff claim and a room's initialization from it
    /// (DF-AEVOR-2026-0017). No seat, game master or not, submits them.
    let isHostOnly (command: RoomCommand) =
        match command with
        | ClaimHandoff _
        | InitializeFromHandoff _
        | ApplyHandoffEffects _ -> true
        | _ -> false

    let private afterCommit (deps: Dependencies) (envelope: CommandEnvelope) (before: TableState) (state: TableState) =
        async {
            let pausing =
                match envelope.Command with
                | PauseSession -> true
                | _ -> false

            if pausing || Checkpoints.due deps.CheckpointEvery before.Sequence state.Sequence then
                // A failed checkpoint keeps the previous one (AV-129); the log
                // still reconstructs the state.
                let! _ =
                    Faults.captureAsync deps.Aegis "checkpoint" (deps.Checkpoints.Save envelope.Room state.Sequence state)

                ()

            let! _ = Faults.captureAsync deps.Aegis "notify" (deps.Notify envelope.Room state.Sequence)
            return ()
        }

    /// A command only the host issues, not a seat: the designated reviewer's
    /// decision about a text (DF-AEVOR-2026-0019 item 3).
    let isHostIssued (command: RoomCommand) =
        match command with
        | ReviewText _ -> true
        | _ -> false

    let private decideAndAppend (deps: Dependencies) (envelope: CommandEnvelope) =
        let refuse current code explanation =
            async {
                let! outcome = deps.Store.RecordRejection envelope (rejection current code explanation)
                return answer outcome
            }

        let rec attempt remaining =
            async {
                let! state = Checkpoints.load deps.Checkpoints deps.Store envelope.Room

                let decision =
                    if isAdmission envelope.Command || isHostIssued envelope.Command || (viewerOf state envelope.Issuer).IsSome then
                        deps.Decide (deps.Context()) state envelope
                    else
                        Error
                            { Code = RejectionCode.notAuthorized
                              Explanation = "This seat is not at the table." }

                match decision with
                | Error refusal -> return! refuse state.Sequence refusal.Code refusal.Explanation
                | Ok [] -> return! refuse state.Sequence RejectionCode.invalidInput "Nothing to record."
                | Ok decided ->
                    let! appended =
                        deps.Store.Append
                            envelope.Room
                            state.Sequence
                            envelope
                            (decided |> List.map (fun d -> d.Audience, d.Event))

                    match appended with
                    | Duplicate outcome -> return answer outcome
                    | Conflict _ when remaining > 0 -> return! attempt (remaining - 1)
                    | Conflict current ->
                        return!
                            refuse current RejectionCode.illegalTransition "The table changed; please review and try again."
                    | Committed [] -> return! refuse state.Sequence RejectionCode.invalidInput "Nothing to record."
                    | Committed committed ->
                        let next = List.fold Decider.evolve state committed
                        do! afterCommit deps envelope state next

                        return
                            { Outcome =
                                Accepted
                                    { CommandId = envelope.CommandId
                                      First = (List.head committed).Sequence
                                      Last = (List.last committed).Sequence }
                              Committed = committed
                              State = Some next }
            }

        attempt deps.MaxConflictRetries

    let private run (deps: Dependencies) (authenticate: bool) (envelope: CommandEnvelope) =
        async {
            match! deps.Store.ReceiptOf envelope.CommandId with
            | Some receipt when receipt.Room = envelope.Room && receipt.Issuer = envelope.Issuer ->
                return answer receipt.Outcome
            | Some _ ->
                // The id belongs to another seat's command: its outcome is not
                // this seat's to read, and the id cannot be reused.
                return
                    answer (
                        Rejected(
                            rejection Sequence.zero RejectionCode.invalidInput "That command id was already used; send a new command."
                        )
                    )
            | None ->
                let! authentic =
                    if authenticate then
                        deps.Credentials envelope.Room envelope.Issuer envelope.CredentialGeneration
                    else
                        async { return true }

                if not authentic then
                    return
                        answer (
                            Rejected(
                                rejection Sequence.zero RejectionCode.staleCredential "This device's seat credential is no longer valid."
                            )
                        )
                else
                    return! deps.Gate.Run(envelope.Room, decideAndAppend deps envelope)
        }

    /// A seat's command. Admission commands are refused here: they enter only
    /// through `admit`, after the host authenticated them.
    let execute (deps: Dependencies) (envelope: CommandEnvelope) : Async<Result<Handled, Fault>> =
        if isHostOnly envelope.Command then
            async {
                return
                    Ok(
                        answer (
                            Rejected(
                                rejection Sequence.zero RejectionCode.notAuthorized "A campaign handoff is claimed and a room started from it only by the host."
                            )
                        )
                    )
            }
        elif isAdmission envelope.Command then
            async {
                return
                    Ok(
                        answer (
                            Rejected(
                                rejection Sequence.zero RejectionCode.notAuthorized "Rooms are created and seats are taken through an invitation."
                            )
                        )
                    )
            }
        else
            Faults.captureAsync deps.Aegis "command" (run deps true envelope)

    /// Room creation, or a seat claim the host admitted with a valid invite
    /// (AV-002, AV-003). The host chooses the room and seat ids.
    let admit (deps: Dependencies) (envelope: CommandEnvelope) : Async<Result<Handled, Fault>> =
        if isAdmission envelope.Command || isHostOnly envelope.Command then
            Faults.captureAsync deps.Aegis "admission" (run deps false envelope)
        else
            execute deps envelope

    /// A host-issued command (the reviewer's decision), never a seat's: it is
    /// refused here unless it is one, and the decider checks its issuer.
    let host (deps: Dependencies) (envelope: CommandEnvelope) : Async<Result<Handled, Fault>> =
        if isHostIssued envelope.Command then
            Faults.captureAsync deps.Aegis "host command" (run deps false envelope)
        else
            execute deps envelope

    /// `execute`, returning only the outcome.
    let handle (deps: Dependencies) (envelope: CommandEnvelope) : Async<Result<CommandOutcome, Fault>> =
        async {
            let! handled = execute deps envelope
            return handled |> Result.map _.Outcome
        }
