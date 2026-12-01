-- The application role of DF-AEVOR-2026-0012: reads, inserts and the few
-- updates it needs, never DELETE. Run with -v app_role=<existing role>.
GRANT USAGE ON SCHEMA aevor TO aevor_purger, :"app_role";
GRANT SELECT, INSERT ON ALL TABLES IN SCHEMA aevor TO :"app_role";
GRANT UPDATE ON aevor.room, aevor.seat_credential, aevor.room_invite, aevor.seat_recovery TO :"app_role";
