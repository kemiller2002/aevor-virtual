-- The application role of DF-AEVOR-2026-0012: reads, inserts and the few
-- updates it needs, never DELETE. Run with -v app_role=<existing role>.
GRANT USAGE ON SCHEMA aevor TO aevor_purger, :"app_role";
GRANT SELECT, INSERT ON ALL TABLES IN SCHEMA aevor TO :"app_role";
GRANT UPDATE ON aevor.room, aevor.seat_credential, aevor.room_invite, aevor.seat_recovery TO :"app_role";
-- The fault log (OWNER-2026-12-01-01): the application may only add rows. It
-- cannot read them back (an operator reads them with their own login) and
-- cannot delete: aevor.fault_log_cap(), SECURITY DEFINER, bounds the table.
-- migrate.sh runs this after the migrations, so the table exists.
REVOKE ALL ON aevor.fault_log FROM :"app_role";
GRANT INSERT ON aevor.fault_log TO :"app_role";
-- fault_log_cap is SECURITY DEFINER and only the trigger needs it; Strata does not model PUBLIC grants, so the revoke lives here (idempotent).
REVOKE ALL ON FUNCTION aevor.fault_log_cap() FROM PUBLIC;
