-- Only administrators with database access manage this allowlist.
CREATE TABLE trace_upload_allowlist (
  owner_id TEXT PRIMARY KEY NOT NULL,
  daily_limit INTEGER NOT NULL CHECK(typeof(daily_limit)='integer' AND daily_limit > 1)
);

-- Keep one counter per account, independent of the owner's saved files.
CREATE TABLE trace_daily_usage (
  owner_id TEXT PRIMARY KEY NOT NULL,
  day_utc TEXT NOT NULL,
  uploads INTEGER NOT NULL CHECK(uploads > 0)
);

INSERT INTO trace_daily_usage(owner_id,day_utc,uploads)
SELECT owner_id,date('now'),count(*) FROM trace_runs
WHERE date(received_at)=date('now') GROUP BY owner_id;

-- Charge the upload in the same transaction as the run and score inserts.
-- A failed batch rolls back the counter. Deleting a recording never refunds it.
CREATE TRIGGER trace_charge_upload AFTER INSERT ON trace_runs
BEGIN
  INSERT INTO trace_daily_usage(owner_id,day_utc,uploads)
  VALUES (NEW.owner_id,date('now'),1)
  ON CONFLICT(owner_id) DO UPDATE SET
    uploads=CASE WHEN day_utc=excluded.day_utc THEN uploads+1 ELSE 1 END,
    day_utc=excluded.day_utc;
  SELECT RAISE(ABORT,'daily upload limit') WHERE
    (SELECT uploads FROM trace_daily_usage WHERE owner_id=NEW.owner_id) >
    COALESCE((SELECT daily_limit FROM trace_upload_allowlist WHERE owner_id=NEW.owner_id),1);
END;
