-- Dedicated archive database. Private pilot credentials are provisioned out of band.
CREATE TABLE trace_tokens (
  token_sha256 TEXT PRIMARY KEY NOT NULL CHECK(length(token_sha256)=64),
  owner_id TEXT NOT NULL,
  expires_unix INTEGER NOT NULL
);
CREATE TABLE trace_runs (
  id TEXT PRIMARY KEY NOT NULL,
  owner_id TEXT NOT NULL,
  client_run_id TEXT NOT NULL,
  object_key TEXT NOT NULL UNIQUE,
  content_sha256 TEXT NOT NULL,
  schema_version TEXT NOT NULL,
  meter_version TEXT NOT NULL,
  game_build TEXT,
  upload_type TEXT NOT NULL CHECK(upload_type IN ('instance','target')),
  target_did INTEGER CHECK(target_did IS NULL OR target_did > 0),
  visibility TEXT NOT NULL DEFAULT 'private' CHECK(visibility = 'private'),
  stored_bytes INTEGER NOT NULL CHECK(stored_bytes > 0),
  deleting INTEGER NOT NULL DEFAULT 0 CHECK(deleting IN (0,1)),
  started_at TEXT NOT NULL,
  received_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,
  duration_ms INTEGER NOT NULL CHECK(duration_ms > 0),
  quest_did INTEGER,
  area_did INTEGER,
  tier TEXT,
  difficulty TEXT,
  skulls INTEGER CHECK(skulls IS NULL OR (difficulty IS 'reaper' AND skulls BETWEEN 1 AND 10)),
  character_level INTEGER NOT NULL CHECK(character_level > 0),
  build_snapshot_id TEXT,
  capture_complete INTEGER NOT NULL CHECK(capture_complete IN (0,1)),
  measurement TEXT NOT NULL,
  attribution TEXT NOT NULL,
  UNIQUE(owner_id, client_run_id),
  CHECK(upload_type='target' OR (quest_did IS NOT NULL AND quest_did > 0 AND target_did IS NULL))
);
CREATE INDEX trace_owner_history ON trace_runs(owner_id, started_at DESC);
CREATE INDEX trace_quest ON trace_runs(quest_did,tier,difficulty,skulls,character_level) WHERE upload_type='instance';
CREATE INDEX trace_target ON trace_runs(target_did,character_level,duration_ms) WHERE upload_type='target';

CREATE TABLE trace_classes (
  run_id TEXT NOT NULL REFERENCES trace_runs(id) ON DELETE CASCADE,
  base_class TEXT NOT NULL,
  archetype TEXT,
  levels INTEGER NOT NULL CHECK(levels BETWEEN 1 AND 20),
  PRIMARY KEY(run_id,base_class)
);
CREATE INDEX trace_class_lookup ON trace_classes(base_class,archetype,levels,run_id);

-- One derived result per scoring revision. All v1 runs start unranked.
CREATE TABLE trace_scores (
  run_id TEXT NOT NULL REFERENCES trace_runs(id) ON DELETE CASCADE,
  revision TEXT NOT NULL,
  observed_loss INTEGER NOT NULL CHECK(observed_loss >= 0),
  self_estimate INTEGER NOT NULL CHECK(self_estimate >= 0),
  other_estimate INTEGER NOT NULL CHECK(other_estimate >= 0),
  unattributed INTEGER NOT NULL CHECK(unattributed >= 0),
  self_hp_gained INTEGER NOT NULL CHECK(self_hp_gained >= 0),
  eligibility TEXT NOT NULL DEFAULT 'unranked' CHECK(eligibility = 'unranked'),
  reason TEXT NOT NULL,
  CHECK(observed_loss = self_estimate + other_estimate + unattributed),
  PRIMARY KEY(run_id,revision)
);
CREATE TABLE trace_abilities (
  run_id TEXT NOT NULL,
  revision TEXT NOT NULL,
  actor INTEGER NOT NULL,
  action_key TEXT NOT NULL,
  ability_did INTEGER,
  effective_loss INTEGER NOT NULL CHECK(effective_loss >= 0),
  drops INTEGER NOT NULL CHECK(drops >= 0),
  matched_casts INTEGER CHECK(matched_casts IS NULL OR matched_casts > 0),
  PRIMARY KEY(run_id,revision,actor,action_key),
  FOREIGN KEY(run_id,revision) REFERENCES trace_scores(run_id,revision) ON DELETE CASCADE
);
