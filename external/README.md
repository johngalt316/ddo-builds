# external/

Read-only snapshots of upstream data sources. **Don't edit anything in
this directory directly** — these mirrors exist only as diff baselines
for syncing upstream changes into our authoritative copies elsewhere
in the tree.

## Subdirectories

| Path | Source | Used by | Sync command |
|---|---|---|---|
| `ddobuilderv2/` | [Maetrim/DDOBuilderV2](https://github.com/Maetrim/DDOBuilderV2) `Output/DataFiles/` | `public/data/` | `npm run sync-upstream` |

## Why this exists

`public/data/` started as a verbatim copy of DDOBuilderV2's data. Over
time we've fixed enough bugs and extended the schema enough (Sharp Magic
fan-out, Mechanic stance rename, Epic Strike SLA wiring, multi-projectile
spell rules, the Nightmare Lance entry, …) that **our copy is now the
source of truth**, not theirs. We still want a way to pull in their
fixes, but as a curated merge — never a blind overwrite.

## Update workflow

```bash
# 0. Pull the sibling DDOBuilderV2 clone first so it's at HEAD.
git -C ../DDOBuilderV2 pull

# 1. Read the previous commit from external/ddobuilderv2/SYNC.md before applying.
#    Substitute that hash for OLD in both commands.
git -C ../DDOBuilderV2 diff OLD HEAD -- ChangeHistory.txt DDOBuilder/stdafx.h
git -C ../DDOBuilderV2 diff --stat OLD HEAD -- DDOBuilder/

# Dry-run shows what they changed since the pinned commit.
npm run sync-upstream

# 2. Refresh external/ddobuilderv2/ + bump SYNC.md.
npm run sync-upstream -- --apply

# 3. Review with git — what THEY changed lives in external/.
git diff external/ddobuilderv2/

# 4. Manually merge curated changes into public/data/ (the
#    authoritative copy). For each interesting upstream change:
#      git diff external/ddobuilderv2/Spells.xml public/data/Spells.xml
#    edit the relevant block in public/data/, commit.

# 5. Snapshot tests catch silent regressions:
#    npm test
```

Review every intervening release in `ChangeHistory.txt`, including changes
outside the XML mirror. Follow any rule changes into the upstream C++ code.
Record the versions checked, relevant changes, local fixes, and any pending
differences in the sync notes, even when the XML diff is empty.

For a level change, compare `BUILD_START_LEVEL` in `DDOBuilder/stdafx.h` with
the actual progression in `Classes/Epic.class.xml` and
`Classes/Legendary.class.xml`. A starting level and a maximum can differ.
Check the planner controls, feat choices, ability increases, imports and
exports. Test immediately below and at the new cap. Preserve older saved
levels and the engine's separate planning ceiling.

By default the source path is `../DDOBuilderV2/Output/DataFiles`. Pass
`--source=<path>` to override (`npm run sync-upstream -- --source=…`).

See `docs/DATA_PATCHES.md` for the historical patch ledger — every
entry there is already baked into `public/data/`. Use the ledger as a
"things to look out for during merges" reference, not a re-apply
checklist.
