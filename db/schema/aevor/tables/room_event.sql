-- The durable, append-only gameplay log (AV-043, AV-074, AV-119, AV-121).
-- audience is stored with every event so every read path applies the same
-- visibility rule (AV-060). payload is the versioned event (AV-080).
CREATE TABLE aevor.room_event (
    room_id text NOT NULL,
    sequence bigint NOT NULL,
    event_id uuid NOT NULL,
    command_id uuid NOT NULL,
    issuer_seat text NOT NULL,
    recorded_at timestamp with time zone NOT NULL,
    audience jsonb NOT NULL,
    schema_version integer NOT NULL,
    payload jsonb NOT NULL,
    CONSTRAINT room_event_pkey PRIMARY KEY (room_id, sequence),
    CONSTRAINT room_event_event_id_key UNIQUE (event_id),
    CONSTRAINT room_event_room_fkey FOREIGN KEY (room_id) REFERENCES aevor.room (room_id),
    CONSTRAINT room_event_sequence_positive CHECK (sequence > 0)
);
