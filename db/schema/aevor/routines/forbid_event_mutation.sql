-- Events are never updated or deleted; a correction is a new linked event
-- (AV-050). Enforced in the database as well as in the application.
CREATE FUNCTION aevor.forbid_event_mutation() RETURNS trigger
    LANGUAGE plpgsql
AS $$
BEGIN
    RAISE EXCEPTION 'aevor.room_event is append-only';
END;
$$;
