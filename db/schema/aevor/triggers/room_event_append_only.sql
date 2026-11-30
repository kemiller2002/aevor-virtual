CREATE TRIGGER room_event_append_only
    BEFORE UPDATE OR DELETE ON aevor.room_event
    FOR EACH ROW EXECUTE FUNCTION aevor.forbid_event_mutation();
