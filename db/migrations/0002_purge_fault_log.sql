-- A purged room leaves no fault-log rows behind (DF-AEVOR-2026-0012, AV-065):
-- aevor.fault_log.room_id names a room, so deleting the room deletes those rows.
-- Replaces aevor.room_scope (the purge report now counts 'fault_log') and
-- aevor.purge_room (it deletes them) from the baseline, which stays unedited.
-- purge_room is SECURITY DEFINER, so the application role stays INSERT-only.

-- What a purge of one room would remove, as counts per table plus the forks
-- that depend on its history (AV-065: show the scope before execution).
CREATE OR REPLACE FUNCTION aevor.room_scope(p_room text) RETURNS jsonb
    LANGUAGE sql
    STABLE
AS $$
    SELECT jsonb_build_object(
        'room', (SELECT count(*) FROM aevor.room WHERE room_id = p_room),
        'events', (SELECT count(*) FROM aevor.room_event WHERE room_id = p_room),
        'receipts', (SELECT count(*) FROM aevor.command_receipt WHERE room_id = p_room),
        'checkpoints', (SELECT count(*) FROM aevor.room_checkpoint WHERE room_id = p_room),
        'credentials', (SELECT count(*) FROM aevor.seat_credential WHERE room_id = p_room),
        'invites', (SELECT count(*) FROM aevor.room_invite WHERE room_id = p_room),
        'recoveries', (SELECT count(*) FROM aevor.seat_recovery WHERE room_id = p_room),
        'fault_log', (SELECT count(*) FROM aevor.fault_log WHERE room_id = p_room),
        'forks', (SELECT count(*) FROM aevor.room_lineage WHERE parent_room_id = p_room));
$$;

-- The privileged purge path (AV-065, DF-AEVOR-2026-0012): removes every row
-- of one room and records a tombstone outside it, in one transaction. Only a
-- session whose login role inherits aevor_purger (pg_has_role USAGE: a creator's
-- non-inherited admin membership does not count) may run it; the
-- application role is not. A room whose history a fork still shares is
-- refused until its forks are purged.
CREATE OR REPLACE FUNCTION aevor.purge_room(p_room text, p_requested_by text) RETURNS jsonb
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, aevor
AS $$
DECLARE
    removed jsonb;
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'aevor_purger')
       OR NOT pg_has_role(session_user, 'aevor_purger', 'USAGE') THEN
        RAISE EXCEPTION 'purging a room requires the aevor_purger role' USING ERRCODE = '42501';
    END IF;
    removed := aevor.room_scope(p_room);
    IF (removed ->> 'room')::int = 0 THEN
        RAISE EXCEPTION 'no such room' USING ERRCODE = 'P0002';
    END IF;
    IF (removed ->> 'forks')::int > 0 THEN
        RAISE EXCEPTION 'the room has forks; purge them first' USING ERRCODE = '2BP01';
    END IF;
    PERFORM set_config('aevor.purge_room', p_room, true);
    DELETE FROM aevor.seat_recovery WHERE room_id = p_room;
    DELETE FROM aevor.room_invite WHERE room_id = p_room;
    DELETE FROM aevor.seat_credential WHERE room_id = p_room;
    DELETE FROM aevor.room_checkpoint WHERE room_id = p_room;
    DELETE FROM aevor.command_receipt WHERE room_id = p_room;
    DELETE FROM aevor.room_event WHERE room_id = p_room;
    DELETE FROM aevor.fault_log WHERE room_id = p_room;
    DELETE FROM aevor.room_lineage WHERE room_id = p_room;
    DELETE FROM aevor.room WHERE room_id = p_room;
    PERFORM set_config('aevor.purge_room', '', true);
    INSERT INTO aevor.room_purge (room_id, requested_by, purged_at, scope)
        VALUES (p_room, p_requested_by, now(), removed);
    RETURN removed;
END;
$$;
