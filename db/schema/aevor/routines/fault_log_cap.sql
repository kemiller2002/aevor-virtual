-- SECURITY DEFINER so the purge runs as the table's owner: the application
-- role may INSERT and nothing else, yet the table stays bounded.
CREATE FUNCTION aevor.fault_log_cap() RETURNS trigger
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, aevor
AS $$
BEGIN
    DELETE FROM aevor.fault_log
     WHERE fault_id IN (SELECT fault_id FROM aevor.fault_log ORDER BY fault_id DESC OFFSET 10000);
    RETURN NULL;
END;
$$;
-- EXECUTE is revoked from PUBLIC by deploy/sql/grants.sql (Strata does not model PUBLIC grants).
