-- What a purge of one room would remove, as counts per table plus the forks
-- that depend on its history (AV-065: show the scope before execution).
CREATE FUNCTION aevor.room_scope(p_room text) RETURNS jsonb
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
