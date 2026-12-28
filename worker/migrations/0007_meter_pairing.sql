CREATE TABLE trace_pairings (
  code_hash TEXT PRIMARY KEY NOT NULL,
  device_hash TEXT NOT NULL UNIQUE,
  expires INTEGER NOT NULL
);

CREATE INDEX trace_pairing_expiry ON trace_pairings(expires);

CREATE TRIGGER consume_meter_pairing AFTER INSERT ON trace_meter_keys
BEGIN
  DELETE FROM trace_pairings WHERE device_hash=NEW.digest;
END;

CREATE TRIGGER consume_replacement_pairing AFTER UPDATE OF digest ON trace_meter_keys
BEGIN
  DELETE FROM trace_pairings WHERE device_hash=NEW.digest;
END;
