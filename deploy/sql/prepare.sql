-- Objects every deployment needs before the Strata files run; idempotent.
-- aevor_purger is the NOLOGIN role whose members may run aevor.purge_room
-- (AV-065, DF-AEVOR-2026-0012). Login roles and their passwords are the
-- owner's, created out of band: this file never creates one.
CREATE SCHEMA IF NOT EXISTS aevor;
CREATE SCHEMA IF NOT EXISTS aevor_deploy;
CREATE TABLE IF NOT EXISTS aevor_deploy.schema_migration (
    file text NOT NULL PRIMARY KEY,
    sha256 text NOT NULL,
    applied_at timestamp with time zone NOT NULL DEFAULT now()
);
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'aevor_purger') THEN
        CREATE ROLE aevor_purger NOLOGIN;
    END IF;
END
$$;
