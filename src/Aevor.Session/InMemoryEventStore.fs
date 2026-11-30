namespace Aevor.Session

open System
open Aevor.Contracts

/// An in-memory EventStore with the same contract as the PostgreSQL adapter:
/// atomic append at an expected sequence, gap-free sequences per room, and a
/// receipt per command id. Used by tests and by the isolated practice room;
/// never by a live table (AV-138, AV-119).
[<RequireQualifiedAccess>]
module InMemoryEventStore =
    type private Data =
        { Events: Map<RoomId, EventEnvelope list>
          Receipts: Map<CommandId, Receipt> }

    let create (now: unit -> DateTimeOffset) : EventStore =
        let gate = obj ()

        let mutable data =
            { Events = Map.empty
              Receipts = Map.empty }

        let eventsOf room =
            data.Events |> Map.tryFind room |> Option.defaultValue []

        let append room expected (command: CommandEnvelope) decided =
            lock gate (fun () ->
                match data.Receipts.TryFind command.CommandId with
                | Some receipt -> Duplicate receipt.Outcome
                | None ->
                    let existing = eventsOf room

                    let current =
                        existing |> List.tryLast |> Option.map _.Sequence |> Option.defaultValue Sequence.zero

                    if current <> expected then
                        Conflict current
                    else
                        let appended =
                            decided
                            |> List.mapi (fun i (audience, event) ->
                                { Room = room
                                  Sequence = Sequence(Sequence.value current + int64 i + 1L)
                                  EventId = EventId(Guid.NewGuid())
                                  CausedBy = command.CommandId
                                  Issuer = command.Issuer
                                  RecordedAt = now ()
                                  Audience = audience
                                  Event = event })

                        let outcome =
                            match appended with
                            | [] -> None
                            | _ ->
                                Some(
                                    Accepted
                                        { CommandId = command.CommandId
                                          First = (List.head appended).Sequence
                                          Last = (List.last appended).Sequence }
                                )

                        data <-
                            { Events = data.Events.Add(room, existing @ appended)
                              Receipts =
                                match outcome with
                                | Some o ->
                                    data.Receipts.Add(
                                        command.CommandId,
                                        { Room = room
                                          Issuer = command.Issuer
                                          Outcome = o }
                                    )
                                | None -> data.Receipts }

                        Committed appended)

        { ReadAfter =
            fun room after ->
                async {
                    return
                        lock gate (fun () ->
                            eventsOf room |> List.filter (fun e -> Sequence.value e.Sequence > Sequence.value after))
                }
          Append = fun room expected command decided -> async { return append room expected command decided }
          OutcomeOf = fun id -> async { return lock gate (fun () -> data.Receipts.TryFind id |> Option.map _.Outcome) }
          RecordRejection =
            fun command rejection ->
                async {
                    return
                        lock gate (fun () ->
                            match data.Receipts.TryFind command.CommandId with
                            | Some receipt -> receipt.Outcome
                            | None when not (data.Events.ContainsKey command.Room) -> Rejected rejection
                            | None ->
                                data <-
                                    { data with
                                        Receipts =
                                            data.Receipts.Add(
                                                command.CommandId,
                                                { Room = command.Room
                                                  Issuer = command.Issuer
                                                  Outcome = Rejected rejection }
                                            ) }

                                Rejected rejection)
                }
          ReceiptOf = fun id -> async { return lock gate (fun () -> data.Receipts.TryFind id) } }
