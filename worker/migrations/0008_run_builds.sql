ALTER TABLE trace_runs ADD COLUMN build_url TEXT;

ALTER TABLE trace_runs ADD COLUMN character_name TEXT;

ALTER TABLE trace_runs ADD COLUMN world TEXT;

ALTER TABLE trace_runs ADD COLUMN participation TEXT CHECK(participation IN ('solo','party','unknown'));

UPDATE trace_runs SET participation='unknown' WHERE upload_type='instance';

ALTER TABLE trace_runs ADD COLUMN build_source TEXT CHECK(build_source IN ('first_damage','attached_later'));

UPDATE trace_runs SET build_snapshot_id=id,
  character_name=json_extract(client_manifest,'$.build.characterName'),
  build_source=json_extract(client_manifest,'$.build.source')
WHERE client_manifest IS NOT NULL AND json_type(client_manifest,'$.build.ddobuild')='text';

CREATE INDEX trace_public_board ON trace_runs(upload_type,quest_did,target_did) WHERE build_url IS NOT NULL AND deleting=0;

CREATE INDEX trace_history ON trace_runs(owner_id,started_at DESC,id DESC) WHERE deleting=0;
