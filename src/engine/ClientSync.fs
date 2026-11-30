namespace Aevor.Engine

open Aevor.Contracts

/// The browser-side engine's view of synchronization (EQ-088 builds on it;
/// EQ-087 owns the server half). Pure: the Limen kernel performs the HTTP and
/// IndexedDB effects and reports results; this module only decides
/// (docs/architecture/delivery-and-sync.md, offline-boundary.md).
type ClientSync =
    { Cursor: Cursor
      /// Events applied, in sequence order, already redacted by the server.
      Applied: ProjectedEvent list
      /// Submissions by their original command id (AV-046, AV-126).
      Submissions: Map<CommandId, SubmissionStatus>
      Connected: bool }

[<RequireQualifiedAccess>]
module ClientSync =
    let start (room: RoomId) =
        { Cursor = Cursor.start room
          Applied = []
          Submissions = Map.empty
          Connected = false }

    /// Applies a catch-up page. Events at or before the cursor are ignored, so
    /// a repeated or overlapping page is harmless (AV-045, AV-048).
    let applyCatchUp (response: CatchUpResponse) (sync: ClientSync) =
        let after = Sequence.value sync.Cursor.After

        let fresh =
            response.Events |> List.filter (fun e -> Sequence.value e.Sequence > after)

        let confirmed =
            fresh
            |> List.fold
                (fun (submissions: Map<CommandId, SubmissionStatus>) event ->
                    match submissions.TryFind event.CausedBy with
                    | Some Pending
                    | Some Unknown
                    | Some SubmissionStatus.Disconnected ->
                        submissions.Add(
                            event.CausedBy,
                            Confirmed
                                { CommandId = event.CausedBy
                                  First = event.Sequence
                                  Last = event.Sequence }
                        )
                    | _ -> submissions)
                sync.Submissions

        { sync with
            Applied = sync.Applied @ fresh
            Cursor =
                if Sequence.value response.Next.After > after then
                    response.Next
                else
                    sync.Cursor
            Submissions = confirmed }

    /// A new submission is pending until the server acknowledges it.
    let submitted (id: CommandId) (sync: ClientSync) =
        { sync with
            Submissions = sync.Submissions.Add(id, Pending) }

    /// The server's answer for a command id (fresh or from a retry).
    let answered (id: CommandId) (outcome: CommandOutcome) (sync: ClientSync) =
        let status =
            match outcome with
            | Accepted ack -> Confirmed ack
            | Rejected rejection -> Refused rejection

        { sync with
            Submissions = sync.Submissions.Add(id, status) }

    /// The connection dropped: pending submissions become Unknown and are
    /// resolved by asking for the outcome of the same id on reconnect, never by
    /// resubmitting under a new id (AV-046, AV-126).
    let disconnected (sync: ClientSync) =
        { sync with
            Connected = false
            Submissions =
                sync.Submissions
                |> Map.map (fun _ status ->
                    match status with
                    | Pending -> SubmissionStatus.Unknown
                    | other -> other) }

    /// Shared actions are enabled only once connected and caught up
    /// (AV-048, AV-126, AV-127).
    let canSubmitSharedAction (sync: ClientSync) =
        sync.Connected
        && not (sync.Submissions |> Map.exists (fun _ s -> s = Unknown))
