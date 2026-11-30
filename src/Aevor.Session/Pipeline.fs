namespace Aevor.Session

open Aevor.Contracts
open Aevor.Table

/// The command pipeline (docs/architecture/command-event-model.md):
/// 1. a command id already decided returns its original outcome;
/// 2. the seat credential is verified;
/// 3. the room's events are folded into authoritative state;
/// 4. the rules decide (pure);
/// 5. the store appends atomically at the expected sequence, retrying the
///    decision against newer state on conflict;
/// 6. the acknowledgement is issued only after the commit, then clients are
///    notified.
[<RequireQualifiedAccess>]
module Pipeline =
    type Dependencies =
        { Store: EventStore
          Credentials: CredentialCheck
          Notify: Notifier
          Context: unit -> DecisionContext
          /// Bounded optimistic-concurrency retries (AV-047).
          MaxConflictRetries: int }

    let private reject current code explanation =
        Rejected
            { Code = code
              Explanation = explanation
              Current = current }

    let handle (deps: Dependencies) (envelope: CommandEnvelope) : Async<CommandOutcome> =
        let rec attempt remaining =
            async {
                let! events = deps.Store.ReadAfter envelope.Room Sequence.zero
                let state = Decider.fold events

                match Decider.decide (deps.Context()) state envelope with
                | Error refusal -> return Rejected(Refusal.toRejection state.Sequence refusal)
                | Ok decided ->
                    let! appended =
                        deps.Store.Append
                            envelope.Room
                            state.Sequence
                            envelope
                            (decided |> List.map (fun d -> d.Audience, d.Event))

                    match appended with
                    | Duplicate outcome -> return outcome
                    | Conflict _ when remaining > 0 -> return! attempt (remaining - 1)
                    | Conflict current ->
                        return reject current RejectionCode.illegalTransition "The table changed; please review and try again."
                    | Committed [] -> return reject state.Sequence RejectionCode.invalidInput "Nothing to record."
                    | Committed committed ->
                        let first = (List.head committed).Sequence
                        let last = (List.last committed).Sequence
                        do! deps.Notify envelope.Room last

                        return
                            Accepted
                                { CommandId = envelope.CommandId
                                  First = first
                                  Last = last }
            }

        async {
            match! deps.Store.OutcomeOf envelope.CommandId with
            | Some original -> return original
            | None ->
                let isCreation =
                    match envelope.Command with
                    | CreateRoom _ -> true
                    | _ -> false

                let! authentic =
                    if isCreation then
                        async { return true }
                    else
                        deps.Credentials envelope.Room envelope.Issuer envelope.CredentialGeneration

                if not authentic then
                    return reject Sequence.zero RejectionCode.staleCredential "This device's seat credential is no longer valid."
                else
                    return! attempt deps.MaxConflictRetries
        }
