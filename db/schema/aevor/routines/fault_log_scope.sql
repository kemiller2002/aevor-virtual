-- How many fault-log rows carry one operational correlation id: what a purge of
-- that room would remove from the fault log. SECURITY DEFINER because the
-- application role cannot read the table; it returns a count and nothing else.
CREATE FUNCTION aevor.fault_log_scope(p_correlation text) RETURNS bigint
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, aevor
AS $$
    SELECT count(*) FROM aevor.fault_log WHERE room_correlation = p_correlation;
$$;
