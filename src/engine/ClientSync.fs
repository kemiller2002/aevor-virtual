namespace Aevor.Engine

open Aevor.Contracts

/// The browser-side engine's view of synchronization (EQ-088 builds on it;
/// EQ-087 owns its semantics). Pure: the Limen kernel performs the HTTP and
/// IndexedDB effects and reports results; this module only decides
/// (docs/architecture/delivery-and-sync.md, offline-boundary.md).
///
/// A submission is Pending until answered, then Confirmed or Refused. A
/// dropped connection turns Pending into Unknown; an Unknown submission is
/// resolved only by asking for the outcome of its original id, or by seeing
/// an event it caused (AV-046, AV-126). After a (re)connection the client is
/// not Reconciled until a catch-up page comes back empty: only then, with no
/// Unknown left, are shared actions enabled again (AV-048, AV-127).
type ClientSync =
    { Cursor: Cursor
      /// Events applied, in sequence order, already redacted by the server.
      Applied: ProjectedEvent list
      /// Submissions by their original command id (AV-046, AV-126).
      Submissions: Map<CommandId, SubmissionStatus>
      Connected: bool
      /// True once caught up since the last (re)connection.
      Reconciled: bool }

/// What the offline store keeps for one (device, room, seat): the seat's
/// projected view, its cursor, and the ids still awaiting an outcome
/// (AV-124, AV-126). Never credentials, never another seat's content.
type OfflineView =
    { Applied: ProjectedEvent list
      Unresolved: CommandId list }

[<RequireQualifiedAccess>]
module ClientSync =
    /// The `Snapshot<OfflineView>` schema this engine writes and reads.
    [<Literal>]
    let OfflineVersion = 1

    let start (room: RoomId) =
        { Cursor = Cursor.start room
          Applied = []
          Submissions = Map.empty
          Connected = false
          Reconciled = false }

    let private confirm (events: ProjectedEvent list) (submissions: Map<CommandId, SubmissionStatus>) =
        events
        |> List.fold
            (fun (acc: Map<CommandId, SubmissionStatus>) event ->
                match acc.TryFind event.CausedBy with
                | Some Pending
                | Some Unknown
                | Some SubmissionStatus.Disconnected ->
                    acc.Add(
                        event.CausedBy,
                        Confirmed
                            { CommandId = event.CausedBy
                              First = event.Sequence
                              Last = event.Sequence }
                    )
                | _ -> acc)
            submissions

    /// Applies a catch-up page. Events at or before the cursor are ignored, so
    /// a repeated or overlapping page is harmless (AV-045, AV-048). An empty
    /// page while connected means caught up: the client is reconciled.
    let applyCatchUp (response: CatchUpResponse) (sync: ClientSync) =
        let after = Sequence.value sync.Cursor.After

        let fresh =
            response.Events |> List.filter (fun e -> Sequence.value e.Sequence > after)

        { sync with
            Applied = sync.Applied @ fresh
            Cursor =
                if Sequence.value response.Next.After > after then
                    response.Next
                else
                    sync.Cursor
            Submissions = confirm fresh sync.Submissions
            Reconciled = sync.Connected && response.Events.IsEmpty && not response.SnapshotRequired }

    /// Replaces the view with a fresh authorized snapshot (AV-127), after
    /// `SnapshotRequired` or on a cold start. A catch-up must still follow.
    let applySnapshot (snapshot: Snapshot<ProjectedEvent list>) (sync: ClientSync) =
        { sync with
            Applied = snapshot.View
            Cursor = snapshot.Cursor
            Submissions = confirm snapshot.View sync.Submissions
            Reconciled = false }

    /// A new submission is pending until the server acknowledges it.
    let submitted (id: CommandId) (sync: ClientSync) =
        { sync with
            Submissions = sync.Submissions.Add(id, Pending) }

    /// The server's answer for a command id (fresh, from a retry, or from an
    /// outcome query).
    let answered (id: CommandId) (outcome: CommandOutcome) (sync: ClientSync) =
        let status =
            match outcome with
            | Accepted ack -> Confirmed ack
            | Rejected rejection -> Refused rejection

        { sync with
            Submissions = sync.Submissions.Add(id, status) }

    /// The outcome query found no receipt: the command never committed. It is
    /// Pending again and may be sent again under the same id, never a new one.
    let notDecided (id: CommandId) (sync: ClientSync) =
        match sync.Submissions.TryFind id with
        | Some Unknown -> { sync with Submissions = sync.Submissions.Add(id, Pending) }
        | _ -> sync

    /// The ids whose outcome must be asked for after reconnecting.
    let unresolved (sync: ClientSync) =
        sync.Submissions
        |> Map.toList
        |> List.choose (fun (id, status) -> if status = Unknown then Some id else None)

    /// The connection dropped: pending submissions become Unknown (AV-046).
    let disconnected (sync: ClientSync) =
        { sync with
            Connected = false
            Reconciled = false
            Submissions =
                sync.Submissions
                |> Map.map (fun _ status ->
                    match status with
                    | Pending -> SubmissionStatus.Unknown
                    | other -> other) }

    /// The connection is back and the seat reauthorized; play waits for
    /// reconciliation (AV-048, AV-127).
    let reconnected (sync: ClientSync) =
        { sync with
            Connected = true
            Reconciled = false }

    /// The seat was revoked or removed (a 401/403 on reconnect): the cached
    /// view is discarded (AV-127). The engine also deletes the offline record.
    let revoked (sync: ClientSync) = start sync.Cursor.Room

    /// Shared actions are enabled only once connected, caught up and with no
    /// unresolved submission (AV-048, AV-126, AV-127).
    let canSubmitSharedAction (sync: ClientSync) =
        sync.Connected
        && sync.Reconciled
        && not (sync.Submissions |> Map.exists (fun _ s -> s = Unknown))

    /// The record for the offline store, written in one transaction with its
    /// cursor (AV-124).
    let toOffline (sync: ClientSync) : Snapshot<OfflineView> =
        { SchemaVersion = OfflineVersion
          Cursor = sync.Cursor
          View =
            { Applied = sync.Applied
              Unresolved =
                sync.Submissions
                |> Map.toList
                |> List.choose (fun (id, status) ->
                    match status with
                    | Pending
                    | Unknown
                    | SubmissionStatus.Disconnected -> Some id
                    | _ -> None) } }

    /// A cold start from the offline record (AV-125): disconnected, with every
    /// unresolved submission Unknown. An incompatible or inconsistent record is
    /// an error, and the server save stays authoritative (AV-129).
    let fromOffline (room: RoomId) (record: Snapshot<OfflineView>) : Result<ClientSync, string> =
        let sequences = record.View.Applied |> List.map (fun e -> Sequence.value e.Sequence)
        let last = List.tryLast sequences |> Option.defaultValue 0L

        if record.SchemaVersion <> OfflineVersion then
            Error $"The offline copy is version {record.SchemaVersion}; this app reads version {OfflineVersion}."
        elif record.Cursor.Room <> room then
            Error "The offline copy belongs to another table."
        elif sequences <> List.sort sequences || last <> Sequence.value record.Cursor.After then
            Error "The offline copy is inconsistent with its cursor."
        else
            Ok
                { start room with
                    Cursor = record.Cursor
                    Applied = record.View.Applied
                    Submissions = record.View.Unresolved |> List.map (fun id -> id, Unknown) |> Map.ofList }

    /// The IndexedDB key: one record per (room, seat) on a device (AV-124).
    let offlineKey (RoomId room) (SeatId seat) = $"aevor/{room}/{seat}"
