-- Seat credentials (AV-003, AV-005, AV-063; DF-AEVOR-2026-0010). Only the
-- SHA-256 hash of a bearer token is stored; the token itself exists once, in
-- the response that hands it to a device. Recovery issues a new generation
-- and revokes older ones; removal revokes every credential of the seat.
CREATE TABLE aevor.seat_credential (
    token_hash text NOT NULL,
    room_id text NOT NULL,
    seat_id text NOT NULL,
    generation integer NOT NULL,
    issued_at timestamp with time zone NOT NULL,
    revoked_at timestamp with time zone,
    CONSTRAINT seat_credential_pkey PRIMARY KEY (token_hash),
    CONSTRAINT seat_credential_room_fkey FOREIGN KEY (room_id) REFERENCES aevor.room (room_id),
    CONSTRAINT seat_credential_generation_positive CHECK (generation > 0)
);
