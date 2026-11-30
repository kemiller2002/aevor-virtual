-- Room invites (AV-002, AV-003, AV-004). An invite admits a new seat with a
-- server-chosen id; it can never reclaim an existing seat. Only the hash of
-- the invite secret is stored; the GM can revoke an invite.
CREATE TABLE aevor.room_invite (
    invite_id text NOT NULL,
    room_id text NOT NULL,
    secret_hash text NOT NULL,
    created_at timestamp with time zone NOT NULL,
    revoked_at timestamp with time zone,
    CONSTRAINT room_invite_pkey PRIMARY KEY (invite_id),
    CONSTRAINT room_invite_secret_hash_key UNIQUE (secret_hash),
    CONSTRAINT room_invite_room_fkey FOREIGN KEY (room_id) REFERENCES aevor.room (room_id)
);
