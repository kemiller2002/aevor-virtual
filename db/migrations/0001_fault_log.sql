-- The fault log (OWNER-2026-12-01-01, AV-061, AV-078): one row per fault the
-- host's Aegis boundary recorded, in the application schema, so an operator can
-- read what failed without the host writing to a file or a service.
--
-- PRIVACY: this table has no column that can hold an exception message, a stack
-- trace, a request body, a credential or gameplay content, and none may be added
-- without a decision that overrides AV-061 and AV-078. fault_type is the .NET
-- type name of the exception; error_code is a stable AEVOR.* or AEGIS.* code;
-- route is the route TEMPLATE (/api/rooms/{room}/events), never the raw path.
-- room_id is the room the request addressed: a random identifier, not a
-- credential, and already part of the path the host logs for an unhandled error.
-- The CHECK constraints bound every column's size so a defect cannot turn it
-- into a place for text.
--
-- BOUND: the table keeps at most its newest 10000 rows. aevor.fault_log_cap()
-- runs after every insert and deletes the older ones, so the table cannot grow
-- without limit and the application role needs no DELETE. To change the cap,
-- add a migration that replaces the function.
CREATE TABLE aevor.fault_log (
    fault_id bigint GENERATED ALWAYS AS IDENTITY,
    occurred_at timestamp with time zone NOT NULL,
    fault_type text NOT NULL,
    error_code text NOT NULL,
    route text,
    http_status integer,
    correlation_id text NOT NULL,
    room_id text,
    CONSTRAINT fault_log_pkey PRIMARY KEY (fault_id),
    CONSTRAINT fault_log_fault_type_size CHECK (char_length(fault_type) BETWEEN 1 AND 200),
    CONSTRAINT fault_log_error_code_size CHECK (char_length(error_code) BETWEEN 1 AND 100),
    CONSTRAINT fault_log_route_size CHECK (route IS NULL OR char_length(route) <= 200),
    CONSTRAINT fault_log_status_range CHECK (http_status IS NULL OR http_status BETWEEN 100 AND 599),
    CONSTRAINT fault_log_correlation_size CHECK (char_length(correlation_id) BETWEEN 1 AND 100),
    CONSTRAINT fault_log_room_size CHECK (room_id IS NULL OR char_length(room_id) <= 100)
);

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

REVOKE ALL ON FUNCTION aevor.fault_log_cap() FROM PUBLIC;

CREATE TRIGGER fault_log_cap
    AFTER INSERT ON aevor.fault_log
    FOR EACH STATEMENT EXECUTE FUNCTION aevor.fault_log_cap();
