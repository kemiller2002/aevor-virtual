CREATE TRIGGER fault_log_cap
    AFTER INSERT ON aevor.fault_log
    FOR EACH STATEMENT EXECUTE FUNCTION aevor.fault_log_cap();
