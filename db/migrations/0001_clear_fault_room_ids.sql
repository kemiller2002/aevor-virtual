-- Data step (DF-AEVOR-2026-0022): fault_log.room_id is retired in favour of the
-- opaque room_correlation (OWNER decision 18). Rows written before that carry a
-- raw room id; clear it. Safe to repeat: it touches only rows that still have one.
UPDATE aevor.fault_log SET room_id = NULL WHERE room_id IS NOT NULL;
