# Unbalanced for Dungeon Helper 4

For the 0.14.0 **Local probe**, see [recording and review](PROBE.md).

A local Windows plugin for the .NET 8 desktop host. Tested with Dungeon Helper
4.2.0.146. Version 0.1 ran against a live training dummy. The attribution
code was tested by replaying those recordings. Version 0.4 additionally records
script endings and a limited set of character and target properties during
diagnostic traces. These are unverified state observations, excluded from DPS.
Dungeon Helper 5 has a different plugin interface.

See [native damage report findings](DAMAGE_REPORT.md) and the
[supervised validation plan](VALIDATION.md). Version 0.11.1 adds local
damageProbe comparisons to traced combat scripts. No new scoring or upload
is enabled by the probe.

## Export a character in 0.11.2

**Open export folder** opens the folder of the most recent successful export
in this session, including automatic traces. It defaults to `%LOCALAPPDATA%\DdoMeter`.
**Open DDOBuilds** opens https://ddo-builds.com/ without uploading files.
Both shortcuts are disabled in the offline simulator.

While logged in, choose Settings → Export build. Save the local
`.DDOBuild` file and open it with Import .DDOBuild on DDOBuilds.
Review the notes before replacing the editor build. Cancel leaves the
editor unchanged. No upload is needed. The simulator disables export.

The file is a draft. Class order and skill training can be approximate.
Check inferred ability scores, race, alignment, unresolved feats and
partial enhancement selections. Equipped names are matched only when
unique within a slot. The plugin checks cached item references and owned
equipment, excluding cosmetics. The embedded site catalog supplies base
stats, buffs and empty sockets. Verify augments and effects manually.
Enhancement notes report mapped AP separately from ranks. Past lives
use individual counters. A complete epic sphere is inferred only when
the rank counters and sphere total support it. Conflicting totals are
included in the notes. Run `./BuildCatalog.ps1` after site data updates
and before packaging to refresh the embedded lookup.

## Preview the 0.11.2 interface

The preview uses the same Windows Forms dashboard as the DH4 plugin. Run
`dotnet run --project Simulator -c Release` from this folder, or launch
`dist/Simulator/DdoMeterPreview.exe` after packaging. It needs the .NET 8
Windows Desktop runtime. No Dungeon Helper, DDO or network access is needed.
Choose Melee, Caster, Many skills or Idle. Pause freezes time and Replay
returns to the initial encounter. All preview data is synthetic, including
spell attribution, class, quest and difficulty. The simulator cannot write
traces, upload results, or control the game.

The Capture checkbox beside Unbalanced starts enabled. Turning it off freezes live and instance time, exports any active diagnostic trace, and discards pending hit matches. Re-enabling starts with fresh HP baselines and preserves totals.

The default client area is 485 by 400 logical pixels. The preview has a
separate control strip. At 100% scaling Live shows ten 26-pixel
rows with 20-pixel icons. Use the wheel for additional rows. Click a row to
see details. Use arrow keys to change the selection and Escape to clear it.
Ctrl+Tab changes pages. Hits counts observed HP decreases, so a single
entry can combine several hits. Settings shows the character name and heroic class levels, highest first.
Ties are alphabetical. The display name is excluded from zone summaries.
All-fields diagnostics may still contain names.
Show live diagnostics opens a separate window with HP gains, raw loss
and recent signals. It starts off and closes with the meter.
Instance shows recent activity and HP gains only while live diagnostics is on.

Instance provides DPS, DPC and Timeline views. Timeline plots estimated
DPS against elapsed instance time. Switch between attackers and abilities
using the button above the chart. With more than four sources the top
three are shown individually and the rest share the Remaining series.
Hover over a time interval for its total and each contributor's DPS.
Empty intervals include downtime. Interval size doubles as needed to fit
the entire instance in 96 bars. Focus Target filters the timeline as well.
Use the Party scene in the simulator to preview multiple attackers.

The Live duration menu offers 5, 10, 15 and 30 seconds plus 1, 2 and 5 minutes.
The plugin remembers the selection in `%LOCALAPPDATA%\DdoMeter\live-window.txt`.
Changing duration reuses the last five minutes of this instance.

Choose DPC on Live or Instance to rank activities by estimated damage per
matched damaging cast. Repeated hits and multiple targets share one cast
when tied to the same Whirlwind activation, Trip animation or two-handed swing.
A Hate-enhanced swing counts once and includes its full damage. Misses and
unmatched activations are excluded. A dash means the cast count is unavailable.
Live includes a cast when at least one of its matched damage events falls inside
the window, and includes only the damage observed inside that window.

Run `dotnet run --project Simulator -c Release -- --render dist/preview`
to regenerate the example PNGs using an offscreen form.

### Mapping skills to icons

The latest melee field scan exposed numeric icon references in the static
property collections for action, effect and skill definitions. In new
trace exports, `iconIds` maps the definition ID to its image ID. Look up
`Action_Action_m_didIcon`, `Effect_Icon` or `Skill_Icon` in order. For
example, definition 1879289238 (Hate) maps to 1090767013. These are
different from attack counters and script FX IDs.

`Display/Skills.cs` groups equivalent IDs and provides label aliases.
The plugin loads PNGs from the SDK's ImageExporter and caches images per
window. The simulator uses the embedded DDOBuilds PNGs listed in
`Display/Assets.props`. Unknown skills keep a neutral placeholder. The
Fury and Might in Order effects have traced image IDs but no bundled art.
A mismatched parent action cannot relabel a hit. Ability attribution and
damage share remain estimates based on HP loss.

## Use

1. With Dungeon Helper closed, extract the ZIP into its installation directory
   (normally `%APPDATA%\Dungeon Helper`). The DLL belongs at
   `plugins\DdoMeter\DdoMeter.dll`. Launch the host and enable Unbalanced.
2. Open the DDOBuilds button. **Live** follows the selected target and
   divides HP loss in the selected window by its duration (default 10 seconds). In v0.5.1,
   a self melee or ranged signal can supply a target when nothing is selected.
   Enable Focus Target under Settings with a valid non-self target selected.
   Capture shows Focus only until focus is cleared or the target disappears.
   Both tabs filter to that target. Clearing focus restores prior totals.
   Hits on other targets during focus are excluded from DPS.
   A signal is visible without an HP decrease. Its amount remains unknown.
3. **Instance** sums observed HP losses across tracked targets. Its DPS uses
   elapsed time including downtime. Version 0.6 also observes up to 64 other
   targets for 450 ms after self melee or ranged signals. Each has its own HP
   baseline. Missing or late updates, overkill, simultaneous hits and HP lost
   before sampling can cause undercounts. The pinned target remains the
   focus for the fight history. Instance totals include additional targets.
   A change of quest ID or a change of area outside a quest starts another
   instance. **Clear all data** clears Live, Instance and previous in-memory
   fights after confirmation. Saved files are retained. Export active traces first.
   Instancing, zone names, skulls and class levels require live validation.
   Difficulty values are provisional. Unknown tiers must not be ranked.
4. **Settings** contains target controls, a 30-second trace, manual instance
   reset and local JSON export. Leave the panel open during capture. Traces
   auto-save to `%LOCALAPPDATA%\DdoMeter`. **Upload Trace** submits a separate run summary and replay. It never sends diagnostic files.
   Use `./Inspect-Trace.ps1` to inspect the latest local capture. No OCR,
   external analyzer, network service, or chat log is required.

### Local field discovery in 0.7.0

Settings → **All fields 30s** saves a separate fieldScan section in the
trace JSON. It includes script starts and stops regardless of source, effect
properties, and available instance, detailed, combined and definition
properties for the player and focused target. The scan includes text, which
can contain names or other personal information. Keep exports local.
There are no keyboard or chat subscriptions. Named identifier fields are
masked where recognized. Raw binary buffers are omitted.

Entity rows show baselines, changes and removals. Definition rows are static
metadata at time zero. Callback rows use a zero-based eventIndex into events.
Paths include numeric property IDs and nested array indices. Null values
can mean unavailable data. Check errors, clipped, limited and truncated
before interpreting absence. Limits are 10,000 events, 100,000 field rows,
about 8 million field characters, 2,048 characters per value and 10 nested
levels. This mode can cost more CPU and disk space than normal tracing.

Run these commands in tools/ddo-meter for the newest trace, or add -Path.

```powershell
./Inspect-Fields.ps1 -Verbose
./Inspect-Fields.ps1 -Timeline -ChangesOnly -Match 'Hate|Attack|Action|Damage|Cooldown'
./Inspect-Fields.ps1 -Timeline -FromMs 1500 -ToMs 2500
```

### Attack investigation in 0.6.4

While tracing, attackSample records available player state at animations,
callbacks, melee hits, hotbar usage and Hate trigger signals. Action definition
IDs are looked up on export. Attack IDs may lag or skip swings. Neither
attack IDs nor cooldown values identify a landed skill on their own.

In 0.7.1, **Melee + Hate** identifies self two-handed melee callbacks with
current parent action 1879289238 (Fighter Ravager Hate). The label covers
the full observed HP loss associated with the swing. The incremental bonus
is unknown. A cooldown change alone never assigns a hit. The sampled attack
ID can repeat across different actions, and the active feat may lag the hit.
Live detection on other classes or weapon styles remains unverified.

### Healing and overkill in 0.6.1

Live and Instance show observed HP gains for self and the current target.
These can include regeneration. HealSpell signals are counted independently,
including when the recipient is already full. The SDK can omit the source,
spell ID and amount. No overhealing or healer attribution is inferred.
Instance JSON includes hpGains and trace JSON includes individual hpGain events.
Raw HP decrease includes the part of a lethal drop below zero. DPS uses
effective HP loss. The Moonlance cold label comes from player confirmation.
The Quench effect remains unclassified.

From v0.6.1, **Trace 30s** starts immediately, even without a target. Start it
before casting. A change of selection creates a fresh HP baseline. Exports
without a trace use the prefix `summary-` and lack individual event data.
Version 0.5 and later display the build number on the form and Settings and
store it as `meterVersion`. The running version changes on host restart.

## Testing a damage source

The `traceOnly` field covers the primary target for compatibility. Use
`multiTargetWindow` for primary and additional target totals. The review
page shows primary-target data. Per-instance target aliases such as T1 are
local to the instance and differ from per-trace aliases such as other-1.

Compare isolated basic swings to a named attack against the same target.
Wait for the HP update before the next swing. Inspect the ordered script,
effect, hotbar and HP events. An ID in `abilities` can refer to a static
definition. Its `definitionFields` describe metadata. Neither is a confirmed
component of a particular hit. The audit's `allThree` column counts on-hit
events with a positive amount, type and action in the same property group.
Even those candidates require validation against repeated controlled attacks.

## Interpreting the numbers

Live and Instance measure observed HP loss across all sources. Within each
instance, per-target fights break on target changes, invalid or missing HP,
death, max HP changes, a polling gap over 1.5 seconds or eight idle seconds.
Fight DPS is measured from the sample before the first decrease to the last
decrease with a one-second minimum. The export retains 20 completed fights in
the current instance and summaries for up to 20 previous instances.

Whirlwind inference follows the named monitor, a linked detection script,
and a matching on-hit parent. Trip inference uses the tactical monitor,
trip animation and matching attack detection ID. The SDK IDs are visual
script identifiers. A signal does not establish a successful knockdown.

One melee or ranged on-hit signal within 450 ms before an HP decrease gives
a tentative source and action. Concurrent signals count as ambiguous unless all share the same matched action and cast. Healing,
overkill and simultaneous hits limit accuracy. FX identifiers represent
visuals, not canonical skill IDs. Hotbar references record intent. Neither
proves damage. In two training dummy traces, eight melee signals contained
no direct amount, damage type or action property. The 278 HP decrease agreed
with a player-reported 251 slash and 27 fire. The split cannot be recovered
from HP alone. A missing signal is not proof of a miss.

## Local combat review

Open `Review.html` in a browser and choose one or more exported JSON files.
Select a trace for individual drops or a session fight for its measured DPS.
The delay column compares the nearest unambiguous on-hit signal to the HP
update. The timeline excludes script endings and entity snapshots.

Compare combat log accepts pasted English outgoing damage lines or a local
text file. Short entries like `251 slash` and `27 fire` work on separate lines.
Use only lines for the selected time window and one target. Manual inputs are
independent evidence. Equal totals do not prove that the lines belong to the
same attack. The tool cannot recover missing lines or determine misses.

Save summary produces a local `ddobuilds.review.v1` file. It excludes event
details, IDs and raw text. It includes user-supplied amounts by damage type
only for a complete capture with one matching total and no rejected lines.
Run `node tests/review.mjs` after installing the repository's dev dependencies.

## Data and build

Choose Settings → Connect Discord and confirm the code in your
browser. Use the Dev Staging package for testing. Release builds always
target ddo-builds.com. Each environment has its own Windows-protected
credential. Settings → Upload Trace submits the private summary plus the
timestamped replay. New traces retain the complete DDO client version.
Upload Trace lists completed quest and focused runs together, newest first.
Select Replay to inspect HP changes, or Review upload to confirm before sending.
Instance → Auto Save completions keeps compressed copies under
`%LOCALAPPDATA%\DdoMeter\Completions` until you remove them. It defaults off.
Session history holds up to 20 runs within 64 MiB, always keeping the newest.
Clear all data removes session history and leaves saved files intact.

Focus Target starts at your first detected combat action after arming and
stops at death. The last HP sample may follow the death signal by up to
750 ms without extending the duration. Clear focus to follow other targets.
Focus and pause transitions start separate segments. A quest completion
records the current uninterrupted segment. Only segments with damage and
valid character metadata are eligible. Settings → Count overkill affects local
totals, ability rows and charts. Replay has its own toggle. Both default off.
Leaderboard submissions always count effective loss only.
Local diagnostic exports never go to the server. See the
[staging guide](../../docs/traces/STAGING.md).

Use a Windows .NET 8 or later SDK with the installed VoK.Sdk.dll. Run
`./Package.ps1` to build, test and create the ZIP. Run
`dotnet run --project tests -c Release` for offline checks. Additional arguments
after `--` may point to the original dummy traces for replay. Replay simulates
100 ms polling, so durations can differ slightly from the live display.

The installed SDK and the [public Quest Tracker v1.1.6 example](https://github.com/Kiytan/DDOQT-DHPlugin/tree/1.1.6)
provide the host interface and ZIP layout. See the [DH5 release notes](https://dungeonhelper.com/release-notes/)
for version compatibility.