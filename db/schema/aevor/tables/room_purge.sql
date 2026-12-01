-- The audit tombstone of a purged room (AV-065, DF-AEVOR-2026-0012). It lives
-- outside the room, so it survives the purge, and holds only the room id, who
-- asked, when, and the counts that were removed: no gameplay content.
CREATE TABLE aevor.room_purge (
    purge_id bigint GENERATED ALWAYS AS IDENTITY,
    room_id text NOT NULL,
    requested_by text NOT NULL,
    purged_at timestamp with time zone NOT NULL,
    scope jsonb NOT NULL,
    CONSTRAINT room_purge_pkey PRIMARY KEY (purge_id)
);
