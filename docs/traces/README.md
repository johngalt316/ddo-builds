# Unbalanced run archive and public leaderboard

Apply the D1 migrations through `0010_trace_share.sql` before deploying the new Worker and assets.
Publish from Replay → Upload Trace. With no valid credential, the meter opens
the Discord login and device confirmation flow. This only connects the device.
The final publish action sends the name, world (if available), recorded build,
personal summary and replay. Do not attach the diagnostic journal.

New public manifests carry `publication: "public"` and a validated
`build` object containing characterName, source, capturedAt and ddobuild.
Optional `build.gearDetails` records the original equipped item definition,
slot, socket, insert definition and English label separately for later
catalog reconciliation. Keep `ddobuild` and the archived `build.DDOBuild`
compatible with the upstream Maetrim DDOBuilderV2 schema. Never add
custom XML fields for trace metadata or game IDs.
The server retains the XML with the immutable run, stores the per-run build URL
and indexes the client-reported summary in one transaction. Deleting a run
removes its public links. The private owner archive and upload endpoints
still require authentication. Keep the R2 bucket private.

- `/api/leaderboard?type=instance` and `?type=target` return complete public runs.
- `/api/leaderboard/{id}/summary` reads D1. Only `/replay` reads R2 chunks.
- Add `&view=partial` to list unranked recordings separately.
- The character name opens the stored `/b/{shareId}` URL. On publication the
  Worker uses the shared .DDOBuild parser and Share Build encoder. The trace
  row owns the URL and encoded payload so the link lasts until deletion.
  The original XML is available from `/api/leaderboard/{id}/build`.
- `/leaderboards/{id}/replay` opens the public recording.
- `world` is optional. Instance `participation` is solo, party or unknown.
  Neither the roster nor anyone else's damage is exported.
- Full game, meter and schema versions are available in the summary.
- Damage components store raw and effective amounts, flags, cast and definition IDs.
  Rebuild the English dictionaries with CombatNames.ps1 and MonsterNames.ps1.
  Labels are resolved by the browser, independently of scoring.

## Legacy pilot and compatibility

One completed upload represents one recording. See the [staging guide](STAGING.md). The only values of `type` are
`instance` and `target`. The Worker implements the archive behind optional
bindings. Production and staging have separate D1 databases, R2 buckets,
KV namespaces, browser sessions and DDOMeter tokens. Production uses
[ddo-builds.com](https://ddo-builds.com/account) and the release plugin.
Register `https://ddo-builds.com/api/auth/discord/callback` in Discord in
addition to the staging redirect. See the
[account instructions](STAGING.md).

| Type | Start and end | Included data | Comparison key |
|---|---|---|---|
| [Instance](run.example.json) | One quest entry until completion, exit or manual stop | All observed targets in that run, including downtime | Quest DID, tier, difficulty, skull count, game build, score revision |
| [Target](target.example.json) | First attack after Create Single Target Trace until the selected target dies | Only that target's signals and losses, plus associated casts | Target definition DID, context, duration bracket, game build, score revision |

Target records may be outside quests. A target numbered 1 is local to the
recording, never a persistent identity. A different dummy starts a new record
even if it shares the same definition. A selection change alone does not change
focus. Never turn a target recording into an instance upload by editing its type.

## Client boundary

Keep `ddobuilds.target.v1` diagnostics local. Current JSON can mix historical
instances with a 30-second sample and unfiltered text. Do not upload it or
attempt to reconstruct full runs from its totals or chart bars. Build a new
allowlisted event stream at observation time. Keep a bounded on-disk spool
for long runs and finalize an immutable record with its own UUID. Export and
upload are separate actions. Only send after an explicit upload action.

A single target recording can run alongside instance capture. Explorer
zones permit rolling Live and single target recordings only. Clear all data discards unsaved recordings. A timed
diagnostic trace, a Live rolling window, a character build, a chart and a
batch of runs are never upload types.

## Data conventions

* Use UTC for start time and monotonic elapsed milliseconds from recording
  start for events. Sequence numbers start at 1 and break ties. Include
  downtime and paused time in duration. Store missing intervals as
  `{fromMs,toMs,reason}` with enumerated reasons. The existing meter clock
  excludes pauses, so the archive needs its own clock.
* Scope actor IDs and target IDs separately per run. Actor 1 means self,
  higher numbers are other observed sources and null means unknown.
  Do not assume an actor is a party member. Use numeric definition IDs and
  allowlisted action keys, never raw entity IDs, character names, logs, notes,
  property dictionaries or arbitrary text. The pilot requires a null build
  snapshot ID until owned, immutable build snapshots are supported.
* Keep quest DID separate from area DID. Use null for missing tier, difficulty
  and skulls. Only Reaper can have skulls, from 1 through 10. Store every
  heroic class and archetype with its level. Keep total character level separate.
* Keep a cast, a hit signal and a target HP decrease distinct. No cast ID is
  better than an invented one. One Whirlwind activation or Hate-enhanced swing
  can have several hit signals on several targets. A Hate estimate includes
  the whole swing. Never add it again as bonus damage.
* Effective loss is before HP minus after HP clamped at zero for overkill.
  Keep ambiguous losses in observed totals only. A gain is effective healing
  or regeneration, not a rolled healing spell. Never infer damage components.
  New measurements require an explicit schema and scoring revision.
* The meter reports scores. The server checks arithmetic and derives DPS from totals and duration. Estimated personal DPS is self-attributed
  effective loss divided by full elapsed seconds. Observed DPS also includes
  other and unknown sources. DPC uses unique matched damaging casts per
  action. Missing cast counts stay null. A single event can contribute to
  several views but only once to the total. The example instance gives 400
  observed loss, 350 estimated self loss, 50 ambiguous loss, 35 personal DPS
  and 350 Whirlwind DPC.

## Private API

Each authenticated account gets **three successful uploads per UTC day**, shared
by Instance and Target across characters, devices and tokens. The database
clock determines the day. Quotas reset at 00:00 UTC. No forum verification
is required. An account limit change grants no extra
read, delete, administration or ranking permissions.

Failed requests and identical retries of a saved run do not consume another
slot. Removing a recording does not restore a slot. If a run is deleted and
later uploaded again, it counts as a new upload. The API returns HTTP 429
with `Retry-After`, `dailyLimit`, `used`, `remaining` and `resetsAt` when
exhausted. The separate IP limiter can also return 429 for excessive traffic.

### Single-use invitations

Apply [migration 0003](../../worker/migrations/0003_limit_links.sql) after the
two archive migrations. For the pilot, authorize a dedicated admin token by
inserting its existing token digest into `trace_link_admins`. Never grant
this role to a plugin token. Open `/admin/upload-links` and enter the admin
pilot token. Choose the new total daily limit and a redemption window of
1, 7 or 30 days. Copy and send the link privately. The page shows the last
50 links issued by this account and allows revoking unused links.

The secret is in the URL fragment. It is sent in a POST body only when the
recipient previews or accepts. The pilot requires the recipient's own token.
Opening the page does not spend the link. The first eligible account that
confirms gets the higher limit until an admin changes it. Today's upload
count is preserved. A link cannot downgrade a limit or confer admin access.
The database stores only the link digest. Lost links must be reissued.

### Direct administration

Manage exceptions directly in the private D1 database. Use the stable
account owner ID shared across all its credentials. For example, grant five
uploads per UTC day, or remove that exception with the second statement.
Changes apply immediately and preserve the current day's usage.
A value of zero removes the daily cap. The API returns null for both
`dailyLimit` and `remaining` on unlimited accounts. Archive limits still apply.

```sql
UPDATE trace_accounts SET daily_upload_limit=5 WHERE owner_id='example-owner';
UPDATE trace_accounts SET daily_upload_limit=3 WHERE owner_id='example-owner';
```

The following archive management routes require an expiring bearer token.
The single POST accepts uncompressed JSON up to 4 MiB and 50,000 events, 24 hours,
1,000 gaps and 64 attributed actor/action pairs per recording. A soft quota
checks 500 recordings and 256 MiB compressed per owner before a new write.
Concurrent uploads may exceed this soft quota. These are pilot defaults.

| Route | Result |
|---|---|
| POST /api/runs | 201 with server ID, 200 for identical retries, 429 at the daily limit and 409 on content conflicts or storage quota |
| GET /api/runs/quota | Current account's daily limit, used and remaining slots, and UTC reset time |
| GET /api/runs | Latest 50 owner summaries, including split, quality and attributed amounts |
| GET /api/runs/{id} | Original validated JSON replay, including events |
| DELETE /api/runs/{id} | 204 after object and index deletion |

List filters include `type`, `class` (base or archetype), `level`, `quest` and
`target` (numeric definition IDs), `tier`, `difficulty`, `skulls` and `offset`.
For example, `/api/runs?type=instance&difficulty=reaper&skulls=1&class=dragon_lord`.
Null difficulties never match R1. The [validator](../../worker/run-contract.ts)
defines the current allowed keys and values. Source and completion are client
claims, even when all checks pass. Matching uses one distinct cast per
target within 450 ms. A gap clears pending hit signals.

## Resumable uploads

Use the same private bearer credential and run schema. All request bodies use
uncompressed UTF-8 JSON without a BOM. Either upload method produces one replay.
The existing single POST remains limited to 4 MiB and 50,000 events.

1. Split the finalized events into 1–32 nonempty arrays, at most 2 MiB and
   32,000 events each. Include array brackets and separators in the byte count.
   Keep sequence numbers, timestamps, and IDs global. Compute lowercase SHA-256
   hex over the exact UTF-8 bytes of each array in order. Retain those bytes for retries.
2. POST `/api/runs/uploads` with `{"header":{...},"summary":{...},"sha256":["...", "..."]}`.
   Header is the run object without events. Summary contains revision hp-v1,
   total, self, other, unknown, gains, hits, targetMaxHp (nullable), and
   abilities. Each row contains actor, action, did, amount, drops and casts.
   The server checks totals against ability rows. These are client claims.
   The replay may include observed_loss with before/after HP, actor, action,
   abilityDid and cast, with nulls where attribution is uncertain.
   It may also include move events (block, room, x, y, z, heading) and death events
   (target, targetDid, block, room, x, y, z). Heading is 0 to 359 or null. Block is the
   game's 0x802RXXYY dungeon block. These do not affect scores.
   GET /api/runs/{id}/summary reads D1 only. GET /api/runs/{id} streams
   the detailed replay from R2. The manifest limit is 640 KiB, including up to 256 KiB of build XML.
   Save the returned uploadId. One active session per account lasts 24 hours.
   Reposting the same manifest resumes it. A different pending upload returns
   409 with its ID. Cancel it explicitly or wait for expiry.
3. GET `/api/runs/uploads/{uploadId}` for missing zero-based indexes.
   PUT each missing array to `/api/runs/uploads/{uploadId}/{index}`.
   A first write returns 201 and identical retries return 200. A checksum or
   event format error returns 422. DELETE the session to abandon it.
4. POST `/api/runs/uploads/{uploadId}/complete` with no body. The Worker
   checks sequence and elapsed-time boundaries via R2 metadata without reading
   event bodies. All uploads require replay parts. Only a successful database insert spends quota.
   Retry the same completion URL after a lost response to recover the saved ID.
   Missing parts return 409 and invalid runs return 422. No diagnostic fields
   are accepted. The final cap is 4 MiB for the combined gzip sizes of the manifest and replay parts. The raw event ceiling is 64 MiB across 32 parts. Cast
   IDs remain limited to 1–50,000. Do not restart numbering in a new part.

## Storage and rollout

1. Keep public share links separate. The pilot uses a dedicated user token.
2. Validate allowed fields before storing each part. D1 stores the manifest,
   class split, scores and ability rows. Each part stays compressed in R2.
   The old single POST remains available for legacy event-only ingestion.
3. The same owner, run UUID and identical manifest recover a completed upload.
   Hourly staging cleanup removes abandoned parts for expired sessions.
4. The public board requires explicit publication and a complete run.
   Scores are self-reported. Keep target and instance rankings separate.

For a private staging pilot, create a dedicated D1 database (`RUN_DB`),
private R2 bucket (`RUN_FILES`) and separate IP rate limit (`RUN_LIMITER`).
Apply [the archive migration](../../worker/migrations/0001_runs.sql) then
[the daily quota migration](../../worker/migrations/0002_upload_limits.sql)
to that dedicated database, then migrations 0003 through 0006. The second migration counts existing records
received today and installs the atomic insert trigger. Without all three bindings
the archive returns 404. The pilot token table stores a SHA-256 hex digest
of a random 32-byte token encoded as lowercase hex, an opaque owner ID and
expiry in Unix seconds. Hash the token's hex text. Never commit the token,
send it in a URL or bundle it into a browser or plugin. Delete its row to
revoke it. The separate Discord account flow issues limited DDOMeter tokens.

Before wider rollout decide retention and
how to establish quest entry, completion and difficulty from verified traces.
See [Cloudflare storage choices](https://developers.cloudflare.com/workers/platform/storage-options/).

Run `node docs/traces/check.mjs` with Node 24 for contract and SQLite checks.
Run `npm test -- tests/runs.test.ts` for the bundled Worker and local Miniflare
D1/R2 integration. The two examples intentionally use simulation origin.
The HTTP handler rejects those files. Only the isolated tests create
live-shaped synthetic inputs and temporary credentials.
