-- One row per room. last_sequence is the room's sequence allocator: the
-- session host advances it in the same transaction that inserts the events,
-- guarded by the sequence it decided against (optimistic concurrency, AV-047),
-- so sequences are gap-free and allocated only on commit (AV-043, AV-158).
CREATE TABLE aevor.room (
    room_id text NOT NULL,
    name text NOT NULL,
    rules_package text NOT NULL,
    rules_revision integer NOT NULL,
    created_at timestamp with time zone NOT NULL,
    last_sequence bigint NOT NULL DEFAULT 0,
    CONSTRAINT room_pkey PRIMARY KEY (room_id),
    CONSTRAINT room_last_sequence_nonnegative CHECK (last_sequence >= 0),
    CONSTRAINT room_name_length CHECK (char_length(name) BETWEEN 1 AND 120)
);
