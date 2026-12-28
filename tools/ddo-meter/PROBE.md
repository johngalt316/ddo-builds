# Unbalanced 0.14 • Local SDK probe

This is a local diagnostic recorder for Dungeon Helper 4. It starts only when
you press the button. It uses the same SDK callbacks as the meter. It does
not attach a debugger, inspect raw memory, send data or change game controls.

## Compare callback delivery across hosts

Use the same character, target, weapon and game build. Disable Focus Target
for both trials. Start a fresh probe, make ten ordinary attacks, wait two
seconds, then stop. Repeat separately for one special attack. Keep incoming
damage and outgoing attacks separate. Pass one or more JSONL paths to
`node Compare-Delivery.mjs`. The report groups by host, SDK, game, plugin
version and focus setting. Older recordings may show an unknown host.

Look for nonzero source IDs, property collections, and explicit DamageValue
or DamageFlags fields in the same FX category. An ID identifies the source
of the effect. It does not by itself prove who dealt a given amount of damage.
A populated collection can contain unrelated fields. Default scalar values
without a matching property are ignored. A DH5 comparison requires a separately
authorized compatible logger. The existing DH4 plugin cannot load in DH5.

## Record a dummy session

1. Start DDO and Dungeon Helper and check that Unbalanced shows 0.14.2.
   Select one training dummy. Keep Capture enabled. Leave Focus Target
   off for multi-target trials.
2. Choose Settings → Local probe · 5 min. Leave Unbalanced open.
   Let the dummy sit idle for 10 seconds.
3. Press Mark trial before each group. Space isolated swings by at least
   two seconds. Note displayed damage amounts and types, misses and critical
   hits for comparison. Do not expect the same roll twice.

| Trial | Action |
|---|---|
| 1 | Five ordinary swings |
| 2 | Five swings with an elemental rider if available |
| 3 | Activate Hate, swing once, then make an ordinary attack. Repeat three times |
| 4 | Three separate Whirlwind activations. Note how many dummies were in reach |
| 5 | Trip and then 20 seconds of normal auto-attacks |

4. Press Stop probe, then Open export folder. The file lives under
   `%LOCALAPPDATA%\DdoMeter\Probes\probe-*.jsonl`. Do not click Upload Trace.
   It submits a separate run, with a summary and replay, to the website.
5. For another set of trials start another file. Only the first 5 minutes
   or 64 MiB are recorded. Pausing capture, logout, closing the panel or
   unloading the plugin ends recording. If a file has no end record, only
   its complete lines should be used. No automatic deletion of saved files.

## Review

With Node 24 installed, run these commands from the folder containing the
reader. By default it reads the newest local probe. It can also read a named
file or an older diagnostic trace. Trial 0 covers activity before the first mark.

```powershell
node Review-Probe.mjs
node Review-Probe.mjs --trial 3 --timeline
node Review-Probe.mjs --json --timeline
```

Each line in the file has a sequence, elapsed microseconds and milliseconds,
event kind and data. These are local observation times. Sequence breaks ties.
Target aliases are stable within a recording. Changes include the previous
and current values. Samples come from game updates, attack callbacks and
periodic meter ticks. A previous sample may be stale. A baseline is not a hit.

The reader lists HP decreases and nearby hit signals against that actor in
the preceding 450 ms. A nearby signal cannot prove who caused the damage.
Actor names are replaced with per-file aliases. The recorder omits game
chat, character names, raw actor IDs and the All fields text scan. Numeric
IDs for abilities, effects, quests and areas are retained.

Inspect damageProbe on script events to compare property enumeration with
direct and typed reads. Typed zeros can be defaults. Only direct and enumerated
property matches appear under explicit reads. Even a populated field can be
a definition or an intermediate value. Do not add it to measured HP loss.
The recorder cannot expose data that the SDK never delivers.

Check the end record for dropped observations, size limits or errors before
drawing conclusions. A slow disk can cause gaps. The diagnostic queue is
bounded so game callbacks never wait for free disk queue capacity.
