-- Events are never updated or deleted; a correction is a new linked event
-- (AV-050). Enforced in the database as well as in the application. The only
-- exception is aevor.purge_room (AV-065, DF-AEVOR-2026-0012): while it runs,
-- the transaction-local setting aevor.purge_room names the one room whose
-- whole history it is removing. Setting it from an ordinary session does not
-- help: the application role holds no DELETE privilege on aevor.room_event.
CREATE FUNCTION aevor.forbid_event_mutation() RETURNS trigger
    LANGUAGE plpgsql
AS $$
BEGIN
    IF TG_OP = 'DELETE' AND OLD.room_id = current_setting('aevor.purge_room', true) THEN
        RETURN OLD;
    END IF;
    RAISE EXCEPTION 'aevor.room_event is append-only';
END;
$$;
