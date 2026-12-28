// Executable contract examples, not an HTTP handler. Run with Node 24.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { DatabaseSync } from 'node:sqlite';

const read = file => readFileSync(new URL(file, import.meta.url), 'utf8');
const instance = JSON.parse(read('run.example.json'));
const target = JSON.parse(read('target.example.json'));
const positive = n => Number.isSafeInteger(n) && n > 0;
const fields = (obj, allowed) => assert.deepEqual(Object.keys(obj).sort(), allowed.split(' ').sort());

// Scope checks are independent from authentication, full type validation and scoring.
function checkScope(run, fixture = false) {
  assert.equal(run.schema, 'ddobuilds.run.v1');
  assert.ok(['instance', 'target'].includes(run.type));
  assert.equal(run.origin, fixture ? 'simulation' : 'live');
  const focused = run.type === 'target';
  fields(run, 'schema type runId origin meterVersion gameBuild startedAt durationMs endReason quest character capture events' +
    (focused ? ' target' : ''));
  fields(run.quest, 'did areaDid tier difficulty skulls');
  fields(run.capture, 'complete gaps truncated errors measurement attribution');
  fields(run.character, 'level classes buildSnapshotId');
  for (const c of run.character.classes) fields(c, 'base archetype levels');
  assert.ok(positive(run.durationMs));
  if (focused) {
    fields(run.target, 'id did');
    assert.equal(run.target.id, 1);
    assert.ok(run.target.did === null || positive(run.target.did));
  } else {
    assert.ok(positive(run.quest.did));
  }
  const keys = {
    cast: 'cast actor action abilityDid',
    hit_signal: 'cast actor target fx secondaryFx',
    hp_loss: 'target before after cast match',
    hp_gain: 'recipient before after'
  };
  let last = 0, losses = 0;
  const casts = new Map(), hits = new Map(), used = new Set();
  let self = 0, total = 0;
  for (const [index, e] of run.events.entries()) {
    assert.ok(Object.hasOwn(keys, e.kind));
    fields(e, 'seq ms kind ' + keys[e.kind]);
    assert.equal(e.seq, index + 1);
    assert.ok(Number.isSafeInteger(e.ms) && e.ms >= last && e.ms <= run.durationMs);
    last = e.ms;
    if ('target' in e) assert.ok(focused ? e.target === 1 : positive(e.target));
    if (e.kind === 'cast') {
      assert.ok(positive(e.cast) && !casts.has(e.cast));
      casts.set(e.cast, e.actor);
    }
    if (e.kind === 'hit_signal' && e.cast !== null) {
      assert.equal(casts.get(e.cast), e.actor);
      hits.set([e.cast,e.target].join('/'), e.ms);
    }
    if (e.kind === 'hp_gain') {
      assert.ok(e.recipient === 'self' && e.after > e.before);
    }
    if (e.kind !== 'hp_loss') continue;
    losses++;
    const amount = e.before - Math.max(0, e.after);
    assert.ok(positive(amount));
    total += amount;
    if (e.cast === null) {
      assert.ok(['ambiguous','unmatched'].includes(e.match));
      continue;
    }
    const key = [e.cast,e.target].join('/');
    assert.ok(e.match === 'estimated' && e.ms - hits.get(key) <= 450);
    hits.delete(key);
    if (casts.get(e.cast) === 1) {
      self += amount;
      used.add(e.cast);
    }
  }
  assert.ok(losses > 0);
  return [total, self, used.size];
}

assert.deepEqual(checkScope(instance, true), [400,350,1]);
assert.deepEqual(checkScope(target, true), [350,350,1]);
for (const example of [target,instance]) {
  const liveShape = {...example,origin:'live'};
  assert.deepEqual(checkScope(liveShape),checkScope(example,true));
}
assert.throws(() => checkScope(instance));
assert.throws(() => checkScope(target));
for (const type of ['diagnostic','mixed','build','summary','live',null]) {
  assert.throws(() => checkScope({...instance, type}, true));
}
assert.throws(() => checkScope({...target, events:instance.events}, true));
assert.throws(() => checkScope({...instance, quest:target.quest}, true));
assert.throws(() => checkScope({...instance, fieldScan:{}}, true));
assert.throws(() => checkScope({...instance, target:target.target}, true));

const db = new DatabaseSync(':memory:');
db.exec(read('../../worker/migrations/0001_runs.sql'));
db.exec(read('../../worker/migrations/0002_upload_limits.sql'));
db.exec(read('../../worker/migrations/0003_limit_links.sql'));
db.exec(read('../../worker/migrations/0004_chunk_uploads.sql'));
db.exec(read('../../worker/migrations/0005_client_summary.sql'));
db.exec(read('../../worker/migrations/0006_discord.sql'));
db.exec(read('../../worker/migrations/0007_meter_pairing.sql'));
const insert = db.prepare(`INSERT INTO trace_runs
  (id,owner_id,client_run_id,object_key,content_sha256,schema_version,meter_version,
   upload_type,started_at,duration_ms,quest_did,character_level,capture_complete,measurement,attribution,stored_bytes)
  VALUES (?,'test',?,?, 'test','v1','test',?,'test',10000,?,8,0,'target_hp_delta','test',100)`);
const add = (id, type, quest, client = id) => insert.run(id,client,id,type,quest);
add('a','instance',123);
assert.throws(() => add('b','target',null),/daily upload limit/);
db.exec("INSERT INTO trace_upload_allowlist VALUES ('test',2)");
add('b','target',null);
assert.throws(() => add('c','mixed',123));
assert.throws(() => add('d','instance',null));
assert.throws(() => add('e','instance',123,'a'));
db.close();
console.log('Both scope examples, damage totals, invalid cases and SQLite constraints passed.');
