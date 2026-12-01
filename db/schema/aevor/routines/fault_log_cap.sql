-- Trigger function: after every insert, apply the age and row-count limits of
-- aevor.fault_log_expire(). SECURITY DEFINER so the purge runs as the table's
-- owner: the application role may INSERT and nothing else, yet the table stays bounded.
CREATE FUNCTION aevor.fault_log_cap() RETURNS trigger
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, aevor
AS $$
BEGIN
    PERFORM aevor.fault_log_expire();
    RETURN NULL;
END;
$$;
