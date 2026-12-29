# Unbalanced combat core

The plugin and the .NET 10 console runner compile the same C# sources through
`Core.props`. The core has no Dungeon Helper, Windows, or ImGui dependencies.
The release still ships as one plugin assembly.

## Run offline

From the repository root, run the three-target test or check one or more local
completion ZIPs. These commands never connect to the game or upload a trace.

```powershell
dotnet run --project tools/unbalanced-core/standalone -c Release
dotnet run --project tools/unbalanced-core/standalone -c Release -- "path/to/completion.zip"
```

The sample feeds recorded fractions and scripted actions into `ICombatSink`.
Expected results are 12 components, 491 effective damage, 747 raw and 81 raw fire.
For ZIPs the runner checks the part hashes, compares the decoded personal damage
with the saved summary and verifies the timeline sum. It uses the English ability
catalog and falls back to the numeric ability ID. ZIP replay retains recorded
attribution and cannot recover missing source information.

## Source boundary

- The host filters ownership, resolves target scales and spell metadata, and
  supplies monotonic millisecond timestamps. IDs only need to be stable within a run.
- `CombatRun` consumes those inputs, deduplicates callbacks, estimates effective
  damage, tracks deaths and assigns nearby actions. Call `Flush` regularly and
  once with `finish: true` after pending target lookups settle.
- With `Strict` set, `CombatRun` uses the claim queue instead of the nearest action.
  `Confirm` names the attack behind a hit, `NextHit` queues a buff such as Adrenaline,
  and `NoDamage` records misses, dodges and absorbed hits in `Rolls`.
- `DamageMerge` pairs damage scripts with exact combat results before they reach
  `CombatRun`. The host supplies both and marks the targets the player attacked.
- `PersonalRun` adds zone, character, party and publication state for the plugin.
  The SDK remains the live source. The timeline and breakdown use the same
  component amounts in each host.

Without `Strict`, the ability label is an estimate. A delayed hit may be unassigned
or credited to a more recent cast. With it, only confirmed names are certain and
guesses are labelled (inferred). The [plugin README](../unbalanced-probe/README.md)
describes the rules. Never infer a mantle from its toggle state alone.
