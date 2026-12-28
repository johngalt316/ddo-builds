# Checking the native damage report against DDO

The disassembly shows a report with amounts keyed by vital and type. We
still need to establish when it exists, what its numbers mean, and whether
Dungeon Helper can deliver it. The formatter may run only for debugging.
The current meter cannot read a native report.

## Before starting the game test

1. Check client and SDK build numbers against DAMAGE_REPORT.md. Repeat the
   offline anchor check if the client changed. Confirm the installed meter
   version on the title bar. Use a separate local diagnostic build.
2. With 0.14.0 loaded, use [Settings → Local probe](PROBE.md) for the marked trials.
   For the shorter JSON format choose Settings → Trace 30s and let it auto-save.
   Upload Trace is separate and never needed for this procedure.
   Use the normal trace, not All fields, for the first test. In the resulting
   local JSON inspect events[].data.damageProbe on melee and other combat
   scripts. The state distinguishes no_collection, no_dictionary, empty,
   populated or dictionary_error. Compare enumerated, direct and typed reads
   for DamageValue, DamageFlags, Magic_Damage_Type and vfxDamageType.
   Getter errors are listed separately. Typed defaults alone are insufficient
   evidence. Effect callbacks expose lists rather than the same collection
   interface. Inspect their recorded fields separately. The probe does not
   collect raw memory, character names or chat.
3. Ask the Dungeon Helper maintainers whether a supported event can expose
   the client report before text formatting. Request a read-only snapshot
   of a single event including a correlation ID, source, target, ability,
   vital, type, amount and processing stage. Check whether its type keys
   use flags or ordinal IDs. Treat missing fields as unknown. Never infer
   the report from a formatter address. If no report interface exists,
   record that result and keep the HP estimator separate.

## Short supervised session

Stay at a training dummy. No quests, consumables, chat or other players'
data needed. Use the combat log and floating text only as manual reference
observations. Run one short local trace per row. Separate isolated swings
by at least two seconds. Record exact displayed numbers, target label,
relative time, before/after HP and whether an attack missed or crit.
Do not reuse expected numbers from earlier sessions.

| Trial | Observation that matters |
|---|---|
| Idle for 10 seconds | No spurious damage events or reused report |
| Five isolated physical hits | Per-hit values change with rolls, not just weapon dice |
| Five hits with a known elemental rider if available | Two distinct components, each matching its displayed type and amount |
| Miss or fully resisted hit if observed | No stale component carried forward, distinguish zero from missing |
| One Hate swing and one ordinary swing | Correct activation association without counting the bonus twice |
| Whirlwind against two dummies if available | One cast, distinct recipients, no duplicate damage from repeated notifications |

Repeat with different rolls. Compare candidate data with a second trace
without changing the mapping. Test the timing and identity of repeated
callbacks. Reject any mapping based only on one matching total, an animation
or guesses about enum numbers. Compare effective HP loss separately from
reported damage, particularly at zero HP, on resisted hits and overkill.
A type-level total alone cannot separate two same-type riders.

## Decision

Keep diagnostic reports local. Mark a component source provisional only
when each isolated test and repeat has a matching recipient, type and amount,
with no extra reports. Document rounding, mitigation and any miss/crit gaps.
Verify attribution separately with consenting players before describing any
score as personal DPS. Until then use estimated HP deltas and no rankings.
For a future report schema keep the observation linked to its HP delta,
never add the two amounts together. No new upload type is needed.