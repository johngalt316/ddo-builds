-- Grant only a dedicated administrator credential the right to issue links.
CREATE TABLE trace_link_admins (
  token_sha256 TEXT PRIMARY KEY NOT NULL REFERENCES trace_tokens(token_sha256) ON DELETE CASCADE
);

CREATE TABLE trace_limit_links (
  id TEXT PRIMARY KEY NOT NULL,
  code_sha256 TEXT UNIQUE NOT NULL CHECK(length(code_sha256)=64),
  issuer TEXT NOT NULL,
  daily_limit INTEGER NOT NULL CHECK(typeof(daily_limit)='integer' AND daily_limit>1),
  created_unix INTEGER NOT NULL DEFAULT (unixepoch()),
  expires_unix INTEGER NOT NULL CHECK(expires_unix>created_unix),
  redeemed_by TEXT,
  redeemed_unix INTEGER,
  revoked_unix INTEGER,
  CHECK((redeemed_by IS NULL)=(redeemed_unix IS NULL)),
  CHECK(revoked_unix IS NULL OR redeemed_by IS NULL)
);

CREATE INDEX trace_limit_issuer ON trace_limit_links(issuer,created_unix DESC);

-- Redeem and increase the account limit in a single statement. The usage
-- counter is deliberately independent of the allowlist.
CREATE TRIGGER trace_apply_limit_link AFTER UPDATE OF redeemed_by ON trace_limit_links
WHEN OLD.redeemed_by IS NULL AND NEW.redeemed_by IS NOT NULL
BEGIN
  INSERT INTO trace_upload_allowlist(owner_id,daily_limit)
  VALUES (NEW.redeemed_by,NEW.daily_limit)
  ON CONFLICT(owner_id) DO UPDATE SET daily_limit=max(daily_limit,excluded.daily_limit);
END;
