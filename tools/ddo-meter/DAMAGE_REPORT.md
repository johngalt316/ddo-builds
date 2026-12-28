# Native damage report investigation

Status is static evidence only. Inspected the x64 client on disk with MSVC
DUMPBIN and compared the installed VoK.Sdk.dll file version 4.2.1.0.
No game process was opened, patched or monitored. DDOMeter still measures HP loss.

## Evidence

The installed dndclient64.exe has file version 8200.0054.7019.4009 and SHA-256
`2b830e08f6296decbe8eb09c8fd6d503162a8b9a0de53b7501bb9a6ded2a2c5d`.
The following relative virtual addresses describe code in that file, not
addresses of live objects. The function names below are descriptive.

| Routine | Code RVA | Evidence |
|---|---|---|
| Report formatter | 0x5298E0 | Three UTF-16 format strings referenced by one function. It emits a report header, per-vital type and amount entries, and a represented-types summary. |
| Lookup | 0x529FF0 | Indexes a vital group and compares a 32-bit type key, then reads a single-precision amount from the matched entry. |
| Update | 0x52AD20 | Finds or creates an entry by vital and type and stores a single-precision value. |
| Accumulation fragment | 0x52A240 | Calls lookup, adds a float from a source entry, then calls update. Several contributions of one type could already be combined. |

The formatter, lookup and update are reached through wrappers at 0x32F790,
0x33BE50 and 0x35F9A0 respectively. One registration routine pairs the wrappers
with identifiers 0x0367000A, 0x03670016 and 0x03670015. This suggests an
internal scripting interface. These identifiers are not confirmed SDK FX IDs.
References to floating-text display options were also found in the UI code.
No call chain from a live combat notification to these report functions or
from these functions to floating text was established.

The installed SDK exposes no directly named DamageReport type or matching
event on IDdoEventProvider. The existing trace had no populated properties
on the 73 melee notifications. Neither fact rules out other SDK paths.

## What remains unknown

The report might represent predicted, intermediate, aggregate, mitigated or
final damage. A formatter can exist without ever running during combat. No
persistent report location, lifetime, per-hit trigger, actor identity, target
identity, ability, critical flag or overkill semantics have been established.
Do not map type numbers to the SDK enum or bit flags without independent
examples. Do not count a report and an HP decrease as two hits.

## Recheck after an update

Run `python Inspect-DamageReport.py "path/to/dndclient64.exe"` from this
directory. This read-only check finds candidate references, not function
semantics. The three anchors resolved to the same function RVA for the
installed client and backup 8200.0054.6064.4007. Only the current client
received the detailed disassembly review.

For a future training-dummy session, compare an isolated physical hit, a
physical hit with one elemental rider, and a miss. Keep each observation
separate. Compare the displayed components and measured HP change, and check
whether a candidate source distinguishes attacker, target, and activation.
Until verified, retain estimated attribution and keep these findings out of
leaderboard scoring.