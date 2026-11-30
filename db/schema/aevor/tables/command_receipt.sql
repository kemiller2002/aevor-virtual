-- One receipt per decided command id, written in the same transaction as its
-- events: a retry of the same command id returns this outcome instead of
-- acting twice (AV-019, AV-046, AV-115, AV-157). A refusal of an
-- authenticated command is recorded too (first/last_sequence NULL), so its
-- outcome is as stable as an acceptance. issuer_seat limits who may read the
-- outcome to the seat that issued the command (AV-060).
CREATE TABLE aevor.command_receipt (
    command_id uuid NOT NULL,
    room_id text NOT NULL,
    issuer_seat text NOT NULL,
    outcome jsonb NOT NULL,
    first_sequence bigint,
    last_sequence bigint,
    recorded_at timestamp with time zone NOT NULL,
    CONSTRAINT command_receipt_pkey PRIMARY KEY (command_id),
    CONSTRAINT command_receipt_room_fkey FOREIGN KEY (room_id) REFERENCES aevor.room (room_id)
);
