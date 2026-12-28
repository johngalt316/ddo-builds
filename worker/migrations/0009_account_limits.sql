-- Zero is unlimited. Usage is still recorded for all accounts.
ALTER TABLE trace_accounts ADD COLUMN daily_upload_limit INTEGER NOT NULL DEFAULT 3
  CHECK(typeof(daily_upload_limit)='integer' AND daily_upload_limit BETWEEN 0 AND 9007199254740991);

UPDATE trace_accounts SET daily_upload_limit=max(3, min(9007199254740991,
  (SELECT daily_limit FROM trace_upload_allowlist WHERE owner_id=trace_accounts.owner_id)))
WHERE owner_id IN (SELECT owner_id FROM trace_upload_allowlist);

-- Legacy standalone credentials may have no Discord account.
CREATE VIEW trace_daily_limits AS
  SELECT owner_id,daily_upload_limit AS daily_limit FROM trace_accounts
  UNION ALL
  SELECT owner_id,max(3,daily_limit) FROM trace_upload_allowlist l
  WHERE NOT EXISTS (SELECT 1 FROM trace_accounts a WHERE a.owner_id=l.owner_id);

DROP TRIGGER trace_charge_upload;

CREATE TRIGGER trace_charge_upload AFTER INSERT ON trace_runs
BEGIN
  INSERT INTO trace_daily_usage(owner_id,day_utc,uploads)
  VALUES (NEW.owner_id,date('now'),1)
  ON CONFLICT(owner_id) DO UPDATE SET
    uploads=CASE WHEN day_utc=excluded.day_utc THEN uploads+1 ELSE 1 END,
    day_utc=excluded.day_utc;
  SELECT RAISE(ABORT,'daily upload limit') WHERE
    (SELECT uploads FROM trace_daily_usage WHERE owner_id=NEW.owner_id) >
    NULLIF(COALESCE((SELECT daily_limit FROM trace_daily_limits WHERE owner_id=NEW.owner_id),3),0);
END;

DROP TRIGGER trace_apply_limit_link;

CREATE TRIGGER trace_apply_limit_link AFTER UPDATE OF redeemed_by ON trace_limit_links
WHEN OLD.redeemed_by IS NULL AND NEW.redeemed_by IS NOT NULL
BEGIN
  UPDATE trace_accounts SET daily_upload_limit=NEW.daily_limit
    WHERE owner_id=NEW.redeemed_by AND daily_upload_limit BETWEEN 1 AND NEW.daily_limit-1;
  INSERT INTO trace_upload_allowlist(owner_id,daily_limit)
    SELECT NEW.redeemed_by,NEW.daily_limit
    WHERE NOT EXISTS (SELECT 1 FROM trace_accounts WHERE owner_id=NEW.redeemed_by)
    ON CONFLICT(owner_id) DO UPDATE SET daily_limit=max(daily_limit,excluded.daily_limit);
END;
