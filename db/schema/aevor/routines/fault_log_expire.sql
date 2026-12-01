-- Bounds the fault log: removes rows older than 14 days and rows beyond the
-- newest 10000, whichever removes a row first (OWNER decision 18). Returns how
-- many it removed. The row cap counts only rows still within the age limit. SECURITY DEFINER so the application role, which may only
-- INSERT, can still keep the table bounded: the trigger calls it after every
-- insert and the host calls it hourly. EXECUTE is granted by deploy/sql/grants.sql.
CREATE FUNCTION aevor.fault_log_expire() RETURNS bigint
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, aevor
AS $$
DECLARE
    removed bigint;
BEGIN
    WITH gone AS (
        DELETE FROM aevor.fault_log
         WHERE occurred_at < now() - interval '14 days'
            OR fault_id IN (SELECT fault_id FROM aevor.fault_log
                             WHERE occurred_at >= now() - interval '14 days'
                             ORDER BY fault_id DESC OFFSET 10000)
        RETURNING 1)
    SELECT count(*) INTO removed FROM gone;
    RETURN removed;
END;
$$;
