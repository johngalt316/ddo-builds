ALTER TABLE trace_runs ADD COLUMN client_manifest TEXT;

ALTER TABLE trace_runs ADD COLUMN hits INTEGER;

ALTER TABLE trace_runs ADD COLUMN target_max_hp INTEGER;

ALTER TABLE trace_runs ADD COLUMN replay_parts INTEGER NOT NULL DEFAULT 0;

CREATE TRIGGER trace_finish_parts AFTER INSERT ON trace_runs
WHEN NEW.upload_session IS NOT NULL AND NEW.client_manifest IS NOT NULL
BEGIN
  DELETE FROM trace_staging WHERE owner_id=NEW.owner_id AND id=NEW.upload_session AND expires>unixepoch();
  SELECT RAISE(ABORT,'stale upload') WHERE changes()<>1;
END;
