-- A room forked from a saved point of another room (AV-149, AV-150;
-- DF-AEVOR-2026-0011). The fork owns only the events after parent_sequence;
-- its state is the parent's history up to parent_sequence plus its own
-- events, so shared history is stored, and counted, once. Access grants,
-- credentials and invitations are the fork's own. change records the
-- experimental change; rules_* the revision the fork plays under.
CREATE TABLE aevor.room_lineage (
    room_id text NOT NULL,
    parent_room_id text NOT NULL,
    parent_sequence bigint NOT NULL,
    rules_package text NOT NULL,
    rules_revision integer NOT NULL,
    change text NOT NULL,
    created_by text NOT NULL,
    created_at timestamp with time zone NOT NULL,
    CONSTRAINT room_lineage_pkey PRIMARY KEY (room_id),
    CONSTRAINT room_lineage_room_fkey FOREIGN KEY (room_id) REFERENCES aevor.room (room_id),
    CONSTRAINT room_lineage_parent_fkey FOREIGN KEY (parent_room_id) REFERENCES aevor.room (room_id),
    CONSTRAINT room_lineage_parent_sequence_nonnegative CHECK (parent_sequence >= 0),
    CONSTRAINT room_lineage_change_length CHECK (char_length(change) BETWEEN 1 AND 500)
);
