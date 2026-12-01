-- The privileged purge path (AV-065, DF-AEVOR-2026-0012): removes every row
-- of one room and records a tombstone outside it, in one transaction. Only a
-- session whose login role inherits aevor_purger (pg_has_role USAGE: a creator's
-- non-inherited admin membership does not count) may run it; the
-- application role is not. A room whose history a fork still shares is
-- refused until its forks are purged.
CREATE FUNCTION aevor.purge_room(p_room text, p_requested_by text) RETURNS jsonb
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
