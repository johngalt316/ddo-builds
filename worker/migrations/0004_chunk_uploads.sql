ALTER TABLE trace_runs ADD COLUMN upload_session TEXT;

CREATE UNIQUE INDEX trace_upload_session ON trace_runs(upload_session) WHERE upload_session IS NOT NULL;

CREATE TABLE trace_staging (
  owner_id TEXT PRIMARY KEY NOT NULL,
  id TEXT NOT NULL UNIQUE,
  manifest TEXT NOT NULL,
  expires INTEGER NOT NULL
);
