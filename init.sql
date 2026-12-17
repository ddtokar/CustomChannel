-- Minimal schema for the current happy path: store each received Pub/Sub message.
-- Applied by the postgres image only when the data volume is empty (first initialization).
-- message_id is intentionally not UNIQUE: deduplication is out of scope for now.

CREATE TABLE IF NOT EXISTS received_messages
(
    id         BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    message_id TEXT NOT NULL,
    text       TEXT NOT NULL
);
