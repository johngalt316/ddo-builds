ALTER TABLE trace_runs ADD COLUMN build_encoded TEXT;

CREATE UNIQUE INDEX trace_build_url ON trace_runs(build_url) WHERE build_url IS NOT NULL;
