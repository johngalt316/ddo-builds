# Unbalanced for Dungeon Helper 5

Unbalanced 0.21.0 uses SDK 5.4.1. Local Reload activates the signed replacement.
Build `Unbalanced.csproj` from this directory in a full checkout. It also
compiles shared code from [ddo-meter](../ddo-meter/) and embeds the repository's
gear catalogs and icons. The website and Worker do not need to be running.
The damage meter (Live, Instance and in-game playback) is only in development builds. Production records, saves
and uploads runs, and builds dungeon maps. Its meter code is not compiled in, and Bundle.ps1 checks that.

Live and Instance count damage attributed to the active character. An explicit
damage origin takes precedence over the script source. Amounts come from combat
results when available, otherwise from fractions and target maximum HP. See
[Combat results meter](#combat-results-meter) for how hits are assigned. The website score excludes estimated overkill.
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

## Dungeon maps

Utilities can build maps for the [dungeon viewer](../dungeon-viewer/) from the installed game: every dungeon, or the
one you are in. Maps go to `Documents\Unbalanced\Maps` and saved runs to `Documents\Unbalanced\Runs`; browsers cannot
open AppData. If Documents is inside OneDrive, both go to `Unbalanced` in the user folder instead. Runs saved by older
versions move there on the first start. The website's Dungeons page reads this folder.
 They contain game geometry and textures, so they stay on the
PC and are never uploaded. Finished maps are skipped next time until the game updates. Outdoor areas are not supported.

The work runs in a separate signed program, [UnbalancedMaps](../unbalanced-maps/), at the lowest priority. Inside the
game its memory use caused pauses of 50 to 110 ms. It reads the game folder, writes only to the maps folder, makes no
network connections, and closes with the game.

## Movement and monster deaths

Instance runs record the player's position up to five times a second, and the position of every monster
that dies nearby. Positions use the game's dungeon block and room numbers. Other players are never
recorded. Towns, explorer areas and single target traces have no path.
The local archive holds path.json with monster names for the [dungeon viewer](../dungeon-viewer/).
Uploads carry the same points as move and death events with numeric IDs only, and are public like the
rest of the replay. Deploy the matching Worker first, because older ones reject these events.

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
Open Runs to select a local recording. Upload Trace starts Discord pairing
when needed and always returns to review before publication.

## Build and distribution

The [combat core](../unbalanced-core/) is compiled into the plugin. Its standalone
runner exercises the damage calculations and saved replays without Dungeon Helper.

Keep signing material outside the repository. Use .NET 10 and PowerShell 7.
The website and signed archive share `TERMS.txt`. Keep each heading and its
paragraph together, with blank lines between sections. Package a new release
when the terms change.
- `dotnet build -c Release ../unbalanced-maps` creates the map builder. Bundle.ps1 needs it.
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
DEV full dumps record changed targetHp values on observed non-player entities
and poll the selected one about every 100 ms. Lock HP sampling to selection
keeps polling the initial target and adds its vitals stream. Select it before
starting the dump. HP changes alone cannot establish ownership or ability.
The delivery record counts accepted, other and unknown callbacks by event.
For known non-player targets, damageFilter marks the rejected callback time
and whether the script source or combat attacker pointed to the local player.
By default, other scripts without a personal source or originator are not
recorded or counted. Include unattributed scripts writes them as otherScript
and otherScriptEnd, with the same fields and anonymous references. It is off
by default and can include activity by nearby players, so prefer a solo fight.
The delivery record counts them separately as unattributed. If the
end record shows no drops and delivery shows no errors, a script missing
from this dump was not delivered to the plugin.
Include combat results (experimental, DEV only, off by default) records the
server's combat feedback, message 0x0518:0x0010, as combatResult. The SDK has no
event for it. The reader copies Dungeon Helper's own recent-message list through
reflection, without hooks or patches, and keeps only that message. This is not a
supported interface. A host update can remove it, in which case combatFeed
reports available false and the dump continues. See Combat results meter for the
known fields.
A message with an unexpected layout is written as combatUnread. combatMissed counts any
messages, of every type, that left the list before they were read.
These recordings stay local and do not affect DPS.

Ordinary SDK property snapshots can also contain health fields.
`node Damage.mjs path-to-probe.jsonl` reports the originator, flags and fraction
on each damage callback. Estimates use the fraction times max HP and retain
overkill. A late max HP lookup is flagged. Missing max HP remains unknown.
Do not add these rows as hit counts or confirmed totals until overlapping
callbacks, multipliers and rounding have been checked against the game.

## Combat results meter

The meter reads combat results whenever capture is on. It copies Dungeon Helper's own
recent-message list through reflection, without hooks or patches. This is not a
supported interface. If a host update removes it, the meter uses damage scripts alone.

**Source.** Damage scripts skip some hits, can be missing altogether, and report
damage before reduction. Combat results report the hit points lost. When both
describe a hit, the result's amount is used. Results do not name an attacker. The
game appears to send them only for the player and their summons, so they are also used
in parties, but this has not been checked with a party dump. Only targets the player
has attacked count. A summon's hits on those targets can be included, usually as
additional hits. In the DEV build, Show live diagnostics displays the active source.

**Claims.** Attacks and spells queue claims on incoming results.

1. A melee hit script or swing callback names the exact attack. No extra label.
2. Otherwise the oldest action with a matching element takes the next hit on each
   target, labelled (inferred).
3. Everything else is DoT / Additional Hits, by element.

Elements in one message are one attack and are claimed together. Spell elements
come from the harmful damage effects in the game definition, so buffs, boosts and
control never claim a hit. Weapon attacks are recognised by a foe target plus an
attack script, attack selector or weapon damage multiplier. Some Epic Strikes, such as
The Pluck of a String, fire an ordinary attack and are named by its parent action. Adrenaline takes the
next physical hit from a basic swing within 9 seconds, but not from a named attack.
An attack without damage uses up its claim.

**Rates.** Each weapon attack counts once per target, by melee (including unarmed),
ranged or thrown. Hover over an ability for its rates, average targets per activation
and DPT, the damage per target per activation.

Known fields of each result:

| Field | Meaning |
|---|---|
| `type` | Damage type bits, as in `DamageFlags` |
| `values[2]` | Hit points lost |
| `values[3]` | Weapon strikes. 0 for spells and extra elements. 2 looks like a doublestrike |
| `values[4]` | Flags: 0x20 miss, 0x100000 grazing hit, 0x20000000 dodge |

Misses were recorded on training dummies. Grazing hits and dodges were recorded only
against players. Ranged and thrown results have not been recorded. Saved replays and
uploads keep the ability but not the (inferred) label, and show additional hits as
Unassigned.

## Target DPS

With Live or Instance grouped by Target, each row's DPS is its damage divided by the
time the target was alive after first taking damage. Targets that share a name share a
row, and their times are added together. Each target counts for at least one second.
Live only counts the part inside its window. A target that survives or is left behind
counts as alive until the run ends. The total above the list, other groupings and
Replay divide by the full interval.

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
