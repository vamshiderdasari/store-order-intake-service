PRAGMA foreign_keys = ON;

CREATE TABLE IF NOT EXISTS processed_messages (
    message_id TEXT PRIMARY KEY,
    original_decision TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS orders (
    order_id TEXT PRIMARY KEY,
    latest_processed_version INTEGER NOT NULL,
    accepted_version INTEGER,
    accepted_payload TEXT,
    CHECK (latest_processed_version > 0),
    CHECK (accepted_version IS NULL OR accepted_version > 0)
);

CREATE TABLE IF NOT EXISTS committed_load (
    store_id TEXT NOT NULL,
    ship_date TEXT NOT NULL,
    orders INTEGER NOT NULL,
    items INTEGER NOT NULL,
    PRIMARY KEY (store_id, ship_date),
    CHECK (orders >= 0),
    CHECK (items >= 0)
);

CREATE TABLE IF NOT EXISTS decisions (
    decision_id TEXT PRIMARY KEY,
    message_id TEXT NOT NULL,
    order_id TEXT NOT NULL,
    evaluated_version INTEGER NOT NULL,
    outcome TEXT NOT NULL,
    reason_codes TEXT NOT NULL,
    validation_details TEXT NOT NULL,
    created_at TEXT NOT NULL,
    CHECK (evaluated_version > 0),
    CHECK (outcome IN ('accepted', 'rejected'))
);

CREATE INDEX IF NOT EXISTS ix_decisions_message_id
    ON decisions(message_id);

CREATE TABLE IF NOT EXISTS outbox (
    event_id TEXT PRIMARY KEY,
    decision_id TEXT NOT NULL,
    event_type TEXT NOT NULL,
    serialized_event TEXT NOT NULL,
    delivery_status TEXT NOT NULL,
    attempts INTEGER NOT NULL DEFAULT 0,
    last_error TEXT,
    CHECK (delivery_status IN ('pending', 'delivered')),
    CHECK (attempts >= 0),
    FOREIGN KEY (decision_id) REFERENCES decisions(decision_id)
);
