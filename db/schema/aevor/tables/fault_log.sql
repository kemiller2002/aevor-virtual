-- The fault log (OWNER-2026-12-01-01, AV-061, AV-078): one row per fault the
-- host's Aegis boundary recorded, in the application schema, so an operator can
-- read what failed without the host writing to a file or a service.
--
-- PRIVACY: this table has no column that can hold an exception message, a stack
-- trace, a request body, a credential or gameplay content, and none may be added
-- without a decision that overrides AV-061 and AV-078. fault_type is the .NET
-- type name of the exception; error_code is a stable AEVOR.* or AEGIS.* code;
-- route is the route TEMPLATE (/api/rooms/{room}/events), never the raw path.
-- room_correlation is an OPERATIONAL CORRELATION ID (OWNER decision 18): the
-- first 16 bytes, in hex, of HMAC-SHA256 keyed with a host-only operational key
-- over the room id. It is opaque and non-joinable: nothing outside this table
-- and the operator's own recomputation (deploy/room-correlation.sh, which needs
-- the key) turns it back into a room, it is not a room id and grants no access,
-- and it is never written to research exports or metric labels. NULL when the
-- host has no key configured. room_id is RETIRED: it was written by WI-0190
-- (#76) and is never written now; db/migrations/0001_clear_fault_room_ids.sql
-- clears old values. The column stays because Strata never drops one
-- (DF-AEVOR-2026-0022); removing it is a manual owner decision.
-- The CHECK constraints bound every column's size so a defect cannot turn it
-- into a place for text.
--
-- BOUND: a row goes at 10000 newer rows or 14 days, whichever removes it first
-- (aevor.fault_log_expire(), run after every insert and hourly by the host), so
-- the table cannot grow without limit and the application role needs no DELETE.
-- To change either limit, edit that routine in this project.
CREATE TABLE aevor.fault_log (
    fault_id bigint GENERATED ALWAYS AS IDENTITY,
    occurred_at timestamp with time zone NOT NULL,
    fault_type text NOT NULL,
    error_code text NOT NULL,
    route text,
    http_status integer,
    correlation_id text NOT NULL,
    room_id text,
    room_correlation text,
    CONSTRAINT fault_log_pkey PRIMARY KEY (fault_id),
    CONSTRAINT fault_log_fault_type_size CHECK (char_length(fault_type) BETWEEN 1 AND 200),
    CONSTRAINT fault_log_error_code_size CHECK (char_length(error_code) BETWEEN 1 AND 100),
    CONSTRAINT fault_log_route_size CHECK (route IS NULL OR char_length(route) <= 200),
    CONSTRAINT fault_log_status_range CHECK (http_status IS NULL OR http_status BETWEEN 100 AND 599),
    CONSTRAINT fault_log_correlation_size CHECK (char_length(correlation_id) BETWEEN 1 AND 100),
    CONSTRAINT fault_log_room_size CHECK (room_id IS NULL OR char_length(room_id) <= 100),
    CONSTRAINT fault_log_correlation_shape CHECK (room_correlation IS NULL OR room_correlation ~ '^[0-9a-f]{32}$')
);
