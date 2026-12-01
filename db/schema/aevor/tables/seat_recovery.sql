-- GM-authorized seat recovery codes (AV-005). A code grants one credential of
-- the recovered generation to a replacement device, once. Only its hash is
-- stored.
CREATE TABLE aevor.seat_recovery (
    code_hash text NOT NULL,
    room_id text NOT NULL,
    seat_id text NOT NULL,
    generation integer NOT NULL,
    created_at timestamp with time zone NOT NULL,
    redeemed_at timestamp with time zone,
    CONSTRAINT seat_recovery_pkey PRIMARY KEY (code_hash),
    CONSTRAINT seat_recovery_room_fkey FOREIGN KEY (room_id) REFERENCES aevor.room (room_id)
);
