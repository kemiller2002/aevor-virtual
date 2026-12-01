-- Deletes the fault-log rows of one purged room, found by its operational
-- correlation id (AV-065, DF-AEVOR-2026-0012, OWNER decision 18). Only a session
-- whose login role inherits aevor_purger may run it, as for aevor.purge_room;
-- the host computes the id from the room id with its operational key, and calls
-- this right after the room's purge. Safe to repeat. Returns the rows removed.
CREATE FUNCTION aevor.purge_fault_log(p_correlation text) RETURNS bigint
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, aevor
AS $$
DECLARE
    removed bigint;
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'aevor_purger')
       OR NOT pg_has_role(session_user, 'aevor_purger', 'USAGE') THEN
        RAISE EXCEPTION 'purging a room requires the aevor_purger role' USING ERRCODE = '42501';
    END IF;
    WITH gone AS (DELETE FROM aevor.fault_log WHERE room_correlation = p_correlation RETURNING 1)
    SELECT count(*) INTO removed FROM gone;
    RETURN removed;
END;
$$;
