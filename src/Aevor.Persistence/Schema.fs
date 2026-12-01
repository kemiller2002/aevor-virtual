namespace Aevor.Persistence

/// The names the adapter uses, kept equal to the Strata project in db/ by
/// tests/Aevor.Foundation.Tests/SchemaTests.fs.
[<RequireQualifiedAccess>]
module Schema =
    [<Literal>]
    let Name = "aevor"

    let tables =
        [ "room"; "room_event"; "command_receipt"; "room_checkpoint"; "room_lineage"; "room_purge"; "fault_log" ]

    /// The current version of the stored event payload (AV-080). A change to
    /// an event's meaning adds a version and an upcaster; it never rewrites
    /// stored rows (they are append-only, enforced by a trigger).
    [<Literal>]
    let EventSchemaVersion = 1

    /// Sequence allocation and append happen in one transaction:
    /// 1. UPDATE aevor.room SET last_sequence = last_sequence + @count
    ///    WHERE room_id = @room AND last_sequence = @expected
    ///    (no row updated: Conflict, or the room does not exist);
    /// 2. INSERT the events at @expected + 1 .. @expected + @count;
    /// 3. INSERT the command receipt (a unique violation on command_id means
    ///    the command was already decided: read the receipt, Duplicate);
    /// 4. COMMIT, and only then acknowledge (AV-045).
    let appendProtocol =
        [ "allocate-sequence"; "insert-events"; "insert-receipt"; "commit-then-acknowledge" ]
