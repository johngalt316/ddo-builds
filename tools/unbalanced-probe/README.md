# Unbalanced for Dungeon Helper 5

Unbalanced 0.17.17 uses SDK 5.4.1. Local Reload activates the signed replacement.
Build `Unbalanced.csproj` from this directory in a full checkout. It also
compiles shared code from [ddo-meter](../ddo-meter/) and embeds the repository's
gear catalogs and icons. The website and Worker do not need to be running.
Live and Instance count damage attributed to the active character. An explicit
damage origin takes precedence over the script source. The meter estimates
component amounts from fractions and target maximum HP. Ability assignments
use nearby actions. The website score excludes estimated overkill.
Utilities provides build export and local retention controls. Saved runs expire
after 30 days by default. The menu also offers 7, 14, 60 and 90 days or
Permanent. Changing the interval applies to existing archives at the next
cleanup. Only completed local runs are eligible. The DEV build adds diagnostics.
Create Single Target Trace locks Live to the selected target until death or cancellation.
Instance continues recording all personal damage. Auto Save completions applies to both.
A trace starts reading the active character's build on its first personal damage
event. Single target traces wait for the selected target's first personal hit.
The archive includes the character name in info.json and a build.DDOBuild file
when available. These are personal data. Review upload discloses the name,
build, summary and replay before sending. Earlier recordings can attach the
current build for that upload only. This is labeled attached_later and never
replaces a recorded snapshot. Publishing makes the name, build, summary and replay public. Account management stays private.
Deploy the matching Worker before uploading these runs.

## .DDOBuild compatibility

Keep manual exports and the build stored in a trace compatible with
Maetrim's DDOBuilderV2. Use its existing XML fields and meanings. Never
add plugin-specific elements, attributes or hidden metadata to the file.
In particular, keep game definition IDs and socket IDs out of the XML.
Any extra upload data belongs in the trace envelope.

Check the upstream ItemAugment, EquippedGear and filigree serializers before
changing gear export. Use ItemAugment for socket choices, SelectedLevelIndex
for scaling values and Value for Mythic amounts. Use Personality for the
sentient jewel and Filigree or ArtifactFiligree with the optional Rare flag.
Preserve upstream names. Add aliases in the site data as described in
[DATA_PATCHES.md](../../docs/DATA_PATCHES.md). Test both direct export and
the archived build against the same schema.
Open Replay to select a local recording. Upload Trace starts Discord pairing
when needed and always returns to review before publication.

## Build and distribution

The [combat core](../unbalanced-core/) is compiled into the plugin. Its standalone
runner exercises the damage calculations and saved replays without Dungeon Helper.

Keep signing material outside the repository. Use .NET 10 and PowerShell 7.
The website and signed archive share `TERMS.txt`. Keep each heading and its
paragraph together, with blank lines between sections. Package a new release
when the terms change.
- `dotnet build -c Release` creates the production DLL without probe code.
- `dotnet build -c Release -p:DEV=true` creates a separate DEV build in bin/DEV.
- `dotnet run --project tests -c Release` tests the DEV build.
- `./Bundle.ps1 -Dev` signs a local test package. The DEV option cannot be used with StageDownload.
- `./Bundle.ps1 -StageDownload` signs production and stages a versioned ZIP,
  SHA-256 file and latest.json in public/downloads/unbalanced. Run before
  building the site. The script does not deploy. Never reuse a published version.

## DEV diagnostics

Start full dump records up to five minutes or 256 MiB in
`%LOCALAPPDATA%\DdoMeter\Probes`. Stop and save before reloading. No upload.
It captures script starts and stops, ordered nested fields, numeric and enum
values, anonymous actor references, effect events, hotbar actions, world and
map updates, quest results and object lifecycle. Player and selected or
combat-relevant entities supply attribute snapshots. Use the final delivery
and end records to check read errors, clipping, sequence gaps and truncation.
The developer dump checks the active character's equipped items and backpack.
Only backpack items with Mythic or Reaper bonus indicators produce a
`backpackBonus` record. It includes the definition, base name, flags and
effect fields. These records stay local and are excluded from builds and uploads.

This is a combat SDK dump. It excludes private channels, free text, keystrokes
and raw memory. Treat the files as personal data.

By default, entity max HP is recorded independently of current HP. Only
Solo target HP updates adds a vitals stream for the target selected at start.
That stream is for validation and does not determine the damage amounts.
Ordinary SDK property snapshots can also contain health fields.
`node Damage.mjs path-to-probe.jsonl` reports the originator, flags and fraction
on each damage callback. Estimates use the fraction times max HP and retain
overkill. A late max HP lookup is flagged. Missing max HP remains unknown.
Do not add these rows as hit counts or confirmed totals until overlapping
callbacks, multipliers and rounding have been checked against the game.

## Quest timing

Start the probe outside the dungeon. Portal and map changes arm the clock.
An instance quest ID confirms the run. Preserve the first observed action
even when that ID resolves later. Short consecutive changes in player position
count as movement. Combat, hotbar use, lockpicking and interaction events can
also start the timer. Position changes are a heuristic and may include forced
movement. The SDK can report attempted interactions that the game ignores.
Loading effects, NPC activity and repeated quest XP reports do not start or
finish runs. An internal portal returning the same active quest ID preserves
elapsed time. The character's QuestComplete script stops the timer. Starting
the probe in an existing quest produces a partial timing record.
The journal retains the original timestamps. Use questStart.startedMs and
questEnd.durationMs for the action-based interval.

## English monster names

After a client update run `./MonsterNames.ps1` here with PowerShell 7.6+.
Use -Game or -Sdk to override the installation paths. The script scans
client_gamelogic.dat in batches, selects Monster definitions and resolves
English text through the SDK. Check the unreadable and missing counts.
Ship public/data/monsters.en.json with the site. Keys are decimal template
DIDs, not live instance IDs. Keep duplicate names under their separate IDs.
The file contains no player records. Account history loads it on demand
for target lookups. Unknown IDs should remain distinguishable.
