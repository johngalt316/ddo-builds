CREATE TABLE trace_accounts (
  owner_id TEXT PRIMARY KEY NOT NULL,
  discord_id TEXT NOT NULL UNIQUE,
  username TEXT NOT NULL,
  created_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP
);

CREATE TABLE trace_sessions (
  digest TEXT PRIMARY KEY NOT NULL,
  owner_id TEXT NOT NULL REFERENCES trace_accounts(owner_id) ON DELETE CASCADE,
  expires INTEGER NOT NULL
);

CREATE INDEX trace_sessions_expiry ON trace_sessions(expires);

CREATE TABLE trace_meter_keys (
  digest TEXT PRIMARY KEY NOT NULL,
  owner_id TEXT NOT NULL UNIQUE REFERENCES trace_accounts(owner_id) ON DELETE CASCADE,
  expires INTEGER NOT NULL
);