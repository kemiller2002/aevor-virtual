-- A checkpoint of authoritative (hidden-inclusive) room state at a sequence.
-- A checkpoint plus the events after it must reconstruct the same state
-- (AV-121). Server-side only; never sent to a client (AV-124).
CREATE TABLE aevor.room_checkpoint (
    room_id text NOT NULL,
    sequence bigint NOT NULL,
    schema_version integer NOT NULL,
    state jsonb NOT NULL,
    created_at timestamp with time zone NOT NULL,
    CONSTRAINT room_checkpoint_pkey PRIMARY KEY (room_id, sequence),
    CONSTRAINT room_checkpoint_room_fkey FOREIGN KEY (room_id) REFERENCES aevor.room (room_id)
);
