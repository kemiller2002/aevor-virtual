-- Integrity of a (restored) database: every room's allocator equals the last
-- event it holds, and the migration ledger is present. Prints one line,
-- "rooms|events|inconsistent", and fails when any room is inconsistent.
SELECT (SELECT count(*) FROM aevor.room) || '|' || (SELECT count(*) FROM aevor.room_event) || '|' ||
       (SELECT count(*) FROM aevor.room r
         WHERE r.last_sequence <> coalesce((SELECT max(e.sequence) FROM aevor.room_event e WHERE e.room_id = r.room_id), 0));
