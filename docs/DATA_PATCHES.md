# Data Patches Ledger

## Progression checks outside the XML mirror

Follow the [sync checklist](../external/README.md#update-workflow) for each
release. Record changes affecting the planner even if no XML patch is needed.

- **2.0.0.82 through 2.0.0.88** — Upstream changed `BUILD_START_LEVEL` from
  34 to 36 in 2.0.0.82. The web planner's live cap was still 34. Legendary
  class level 6 grants one Epic Feat at character level 36, alongside the
  regular ability increase. Level 35 grants no selectable feat. Keep the
  planning ceiling at 40 and preserve saved builds at their recorded level.

> **Ownership model (2026-05):** `public/data/` is now our authoritative
> data source. We pull upstream DDOBuilderV2 changes in selectively via
> `external/ddobuilderv2/` (see `external/README.md`) instead of
> mirroring blindly. Many entries below describe the **historical
> reason** an override was needed; the actual fix lives directly in
> `public/data/` now. They're kept for context so future syncs know not
> to silently revert them.

Tracks places where our data deliberately diverges from upstream
DDOBuilderV2 / wiki because the source values don't match observed
in-game behavior. Each entry should eventually be filed upstream so
the divergence narrows over time.

Each row describes:
- **Patch site** – the file + symbol where the override lives.
- **Symptom** – what the unpatched data produced.
- **Override** – what we apply instead.
- **Why** – the source of truth (in-game observation, wiki, etc.).
- **Upstream** – link or note for filing the bug; `—` if not yet filed.

---

## Enhancement AP costs

Keep these corrections in `public/data/EnhancementTrees` during upstream
syncs. The installed game definitions report the following Benefit_Cost
values. Run `tools/ddo-meter/BuildCatalog.ps1` after changes and check the
exported totals against Dungeon Helper's ActionPointSpend per tree.

| Tree | Internal name | Game definition | Corrected AP |
|---|---|---|---|
| Ravager (Fighter) | DLRavHate | 1879289238 | 2 → 1 |
| Duergar | DuergarDwarvenWeaponTrainingIII | 1879151640 | 1 → 2 |
| Duergar | DuergarFavoredEnemies (Favored Enemy: Monstrous Humanoid selection only) | 1879304846 | 2 → 1 |
| Grim Barricade | GrimReapersLuck | 1879237158 | 1 → 2 |

Selected enhancement IDs map to DDOBuilder training identifiers in
`tools/ddo-meter/EnhancementIds.json`. Count only purchased IDs. AP budgets
and unspent, level-gated Reaper points do not constitute purchases.

## Items (`src/utils/ddoBuildModel.ts`)

### Unbalanced equipment names

**Compatibility requirement** — keep exported .DDOBuild files readable by
Maetrim's original DDOBuilderV2. Do not extend the XML schema. Keep plugin-only
data such as GameId, GameInsert and SlotId outside the XML, including the
build inside a trace archive. Verify fields against the upstream serializers.

Manual imports and Worker uploads share the same parser. Add alternative labels in
`src/utils/gearAliases.json`. Match the original name first and use aliases only when no compatible match exists. Preserve both source XML and catalog labels. Record verified English labels in `src/utils/gearNames.en.json`.
Use definition IDs for variant-specific corrections. Never infer a bonus from the
presence of a socket. Regenerate `src/utils/socketCatalog.json` with
`node scripts/buildSocketCatalog.mjs` after editing augment or filigree XML.
The site build runs this step automatically. Existing saved share snapshots
retain the mapping that was used when they were created.

| Observed game data | Website mapping | Evidence |
|---|---|---|
| Topaz of Greater Evocation | Topaz of Spell Focus, Evocation +6 | Game definition 1879171762 specifies +6 DC and minimum level 24 |
| Iceclaw | Iceclaw, Wisdom | Game definition 1879281102 specifies +2 exceptional Wisdom |
| Scale, Fang and Claw Cold Spell Crit Damage | Corresponding Cold Spell Critical Damage | Equipped definitions and matching accessory sockets |
| Scale of Wisdom on artifact boots | Artifact Scale +15 Wisdom | Definition 1879281210 and artifact socket catalog |
| Festive Wisdom, Charisma and Constitution diamonds | Corresponding +2 Festive entries | Game labels include +2 |
| Topaz of Feather Falling | Topaz of Feather Fall | Definition 1879173155 and matching yellow socket |
| Ruby of Devotion 153 | Ruby of Positive Spell Power +153 | Definition 1879279131 and matching tier |
| Crackshot Negotiator Reflex (Rare) | Crackshot Negotiator +2 Reflex Saves, Rare | Definition 1879253696 and unique Reflex entry |
| Legendary Dread Isle's Curse set bonus | Catalog set name without prefix | Set bonus socket |
| Filigree names without amounts | Match unique set and stat, preserve Rare and original order | Weapon and artifact definitions, including shared set filigrees |

### Mythic and Reaper item effects

Use the equipped item's examination effect ID. A presence flag alone does
not establish the effect or value. `src/utils/mythicEffects.json` records
the power or resistance bonus and magnitude from game definitions
1879211624 through 1879211649. The shared parser's `reaperEffects` map
uses the English effect descriptions for 1879235942–1879235945 and
1879278100. The +3 power bonus includes spell power. The +5 ring bonus
covers only melee and ranged power. Validate changes against
`tests/gearSnapshot.test.ts` and the current game definitions.

### Item buff patches (`ITEM_BUFF_PATCHES`)

Applied at `.DDOBuild` parse time when an item with the keyed name is loaded
into a gear set. Mutates the parsed `GearBuff[]` in place.

| Item | Symptom | Override | Why | Upstream |
|---|---|---|---|---|
| Driftwood (off-hand Rune Arm) | `Impulse` Quality reads as `+36` from the data. | Force Quality Impulse to `+31`. | In-game tooltip / character sheet shows `+31`. | — |
| Legendary Goggles of the Archer | Upstream `.item` data lists `Doubleshot` (`bonusType: Enhancement`) at `+9`; in-game tooltip + verified character sheet show `+10`. | Bumped JSON catalog (`public/data/items/by-slot/Goggles.json`) value1 9 → 10. Same fix mirrored in `ITEM_BUFF_PATCHES` so re-importing a `.DDOBuild` with the goggles re-applies the override if the JSON catalog is regenerated from upstream. | User-verified against zentek's live character; in-game Doubleshot was 1 higher than the engine produced after Dark Imbuement was added. | — |

---

## Augments (baked into `public/data/Augments/`)

Historical override that lived in `src/utils/ddoXmlParser.ts::AUGMENT_EFFECT_PATCHES`.
Retired 2026-05-04 — the fix is now inline in the XML, marked with a
`<!-- ddo-builds patch: ... -->` comment.

| Augment | Symptom | Fix in XML | Why |
|---|---|---|---|
| Solar Gem of Spell Critical Damage (Legendary) (`SunAndMoon.Augments.xml`) | Upstream codes the effect as `SpellCriticalDamage` with `<Item>All</Item>`, which our breakdown engine routes per-element. | Promoted `<Type>` to `UniversalSpellCriticalDamage`; removed the per-element `<Item>` filter. | In-game it acts as a true universal-pool bonus (shows under Universal Spell Critical Damage on the character sheet). |

---

## SLA charges (baked into class XML)

Historical override that lived in `src/engine/dps/slaCharges.ts::SLA_CHARGE_PATCHES`.
Retired 2026-05-04 — the per-rest charge count is now stored directly in
the SLA effect's `<Amount>` table (slot 0). The engine reads
`effect.amount?.[0]` with no patch table.

| Source | Spell | Charges/rest | Where it lives now |
|---|---|---|---|
| Past Life: Arcane Initiate | Magic Missile | 10 | `Wizard.class.xml` — `<Amount size="4">10 0 0 0</Amount>` on the matching `SpellLikeAbility` effect. |

`charges = 0` still means unlimited; the timeline only enforces a cap when this
value is > 0.

---

## Spell cooldowns (baked into `Spells.xml`)

Upstream `Spells.xml` never carries `<Cooldown>` on damaging spells — values
only appear (sometimes) in description prose. Historically we maintained
cooldowns in a JSON overlay (`scripts/spell-cooldowns.json` +
`spell-cooldown-overrides.json`) and re-injected them via merge scripts
on every refresh.

Retired 2026-05-04. Cooldowns now live directly inside each `<Spell>`
block (202 entries) and are read like any other field. To change a value,
edit `public/data/Spells.xml` directly.

> ⚠ Most non-overridden values were originally LEVEL-BASED DEFAULTS —
> guesses, not verified. Treat them as starting points. When you confirm
> a value in-game, edit `Spells.xml` directly and add a
> `<!-- ddo-builds patch: ... verified ... -->` comment so future syncs
> know it's intentional.

---

## Enhancement trees (baked into `public/data/EnhancementTrees/`)

Historical override that lived in `src/utils/ddoXmlParser.ts::ENHANCEMENT_TREE_PATCHES`.
Retired 2026-05-04 — the fix is now inline in the XML, marked with a
`<!-- ddo-builds patch: ... -->` comment.

| Tree | Symptom | Fix in XML | Why |
|---|---|---|---|
| Shiradi Champion (`ShiradiChampion.tree.xml`) | Every core's `SpellPower` effect lists `Force / Physical / Untyped` as `<Item>` but omits `Chaos`. | Added `<Item>Chaos</Item>` to each of the 7 affected `SpellPower` effects (5 cores + 1 selector child + 1 stacks variant). | In-game cores apply Chaos spell power alongside Force. |

---

## Inline XML edits

Direct mutations to `public/data/EnhancementTrees/*.tree.xml`. Used when
the upstream encoding requires engine support we don't have yet — easier
to reshape the data into a form the existing engine handles than to add
a new evaluator path. Restore the original block on each upstream XML
refresh.

| File | Site | Symptom | Override | Why |
|---|---|---|---|---|
| `Rogue_ArcaneTrickster.tree.xml` | `Arcane Trickster: Sharp Magic` effect | Single `AType=Stacks` effect with `<Amount size="31">0 0 1 0 2 0 …</Amount>` indexed by metamagic-feat count — our engine looks up `amount[rankCount-1]=amount[0]=0` instead of `amount[2 × metamagicCount]`. | Replaced with 11 `AType=FeatCount` effects, one per metamagic feat (`Empower Spell`, `Maximize Spell`, …, `Eschew Materials`), each granting `+1 SneakAttackDice` when its feat is trained. Net behavior matches "+1 sneak die per metamagic feat trained" without needing a new evaluator. | The description says "+1 Sneak Attack dice for every Metamagic feat you've trained." Enhancement is unique enough that a one-off XML reshape is cheaper than implementing generic stack-source counting. |
| `Classes/Epic.class.xml` | `Improved Martial Arts` — both `Weapon_BaseDamage` effects | Upstream 2.0.0.87 removed `<ApplyAsItemEffect />` from the +1[W] Handwraps effect and the +0.5[W] effect that lists ~40 Ki weapon types. Our `weaponBaseDamage` breakdown is not weapon-target-aware, so without the flag every per-weapon row stacks and a monk gains +20.5[W]. | Re-added `<ApplyAsItemEffect />` to both effects (marked with a `<!-- ddo-builds patch -->` comment) so the rows compete as Highest-Only `Feat` bonuses, as they did before the 2026-12 sync. | The description is "+1[W] with Handwraps, +0.5[W] with other Ki weapons" — only one row can ever apply. Drop this patch once the engine filters `Weapon_*` bonuses by the equipped weapon. |
| `Rogue_Mechanic.tree.xml` | `Mechanic: Improved Detection` (`MechCore4`) `SneakAttackDice` effect | The `<Requirement><Type>Stance</Type><Item>Ranged</Item></Requirement>` references a stance named `Ranged`, which doesn't exist in `Stances.xml` (the auto-stance for using a ranged weapon is `Ranged Combat`). Effect never fires. | Rename `<Item>Ranged</Item>` → `<Item>Ranged Combat</Item>` so the requirement matches the actual auto-stance name. | Description says "1 extra Sneak Attack die with bows, crossbows, and thrown weapons" — gating on ranged combat is correct; only the stance label was wrong. Likely an upstream typo. |
| `Spells.xml` Epic Strike spells | Almost every Epic Strike (Nightmare Lance, all six Dragon Breaths, Galvanic Blast, Sonic Boom, Carrion Swarm, Spring to Summer, Storm Catcher, Drifting Lotus, Orchid Blossom, Strike a Chord, The Pluck of a String, The Sword Sings, Fey Lights) has no `<Spell>` entry in `Spells.xml`. Pillars (Flame, Sun) and Magus eclipse strikes (Gloomspear, Moon Lance) had stub entries with no `<SpellDamage>`. Net: ~20 Epic Strikes never surfaced in the rotation palette (`if (data.damages.length === 0) continue` drops them). | Added 21 full `<Spell>` entries with damage dice / element / school / metamagic flags / cooldown / MaxCasterLevel pulled from each enhancement's description prose. Each is marked with a `<!-- ddo-builds patch: Epic Strike spell wiring -->` comment. Damage-only — heals / buffs (Healing Pillar, Mending Burst, Consecration, Adrenaline, Guard Up, etc.) and pure physical strikes (Dire Charge, Pin, Shadowstrike, …) are intentionally not wired since they don't fit the spell-damage model. | DDOBuilderV2 doesn't track Epic Strike damage at all (their UI only displays enhancements as enhancements). Our DPS calculator needs proper `<SpellDamage>` data on each strike to surface them in the rotation. |
| All Epic Strike clickies + an explicit allowlist (Hunt's End, Boulder's Might, Conjure Stone, Beguiling Charm) — `scripts/patchEpicStrikes.mjs` | Same shape as Nightmare Lance: `<Clickie/>` enhancement, no upstream `SpellLikeAbility>` wiring. | Run `node scripts/patchEpicStrikes.mjs` after each upstream tree refresh. The script walks every EnhancementSelection / EnhancementTreeItem and inserts a SpellLikeAbility effect when the description contains "Epic Strike" or the name is in `EXTRA_NAMES`. Cost + cooldown are parsed from description prose. | Idempotent (skips entries already wired). Tightly scoped on purpose: blanket-wiring every `<Clickie/>` would inflate the SLA list with passive feature toggles, weapon-attack augments, action boosts (which are charge-limited SLAs to be modeled later), summons, etc. that don't belong in the magic rotation palette. Add new names to `EXTRA_NAMES` as users surface them. |
| `Spells.xml` + `Wizard.class.xml` Past Life: Arcane Initiate | The Past Life: Arcane Initiate feat grants a Magic Missile SLA that caps at **10 missiles** (vs the regular spell's 5) per the feat description. With both wired as the same "Magic Missile" spell, our engine + spell rules conflated them — 5-missile cap, half the projectile count, half the per-cast Magical Ambush triggers. | (1) Add a distinct `<Spell><Name>Arcane Initiate</Name>` entry in `Spells.xml` with the same per-missile dice as Magic Missile. (2) Repoint the `<SpellLikeAbility>` effect in `Wizard.class.xml` from `<Item>Magic Missile</Item>` → `<Item>Arcane Initiate</Item>`. (3) Register a spell rule in `spellRules.ts` for "Arcane Initiate" with the 10-missile cap. | Reference spreadsheet's "Arcane Initiate (base)" row shows 10 hits at CL 20 (vs Magic Missile's 5). The feat description: "For every 2 caster levels beyond first you gain an additional missile, maximum 10 missiles." Per-missile dice match regular MM (1d2+B, B = 3 + floor(CL/2)) — only the cap differs. |
| Engine-side cooldown grouping for Epic Strikes | Epic Strikes share a cooldown pool: firing any one puts every other Epic Strike onto its cooldown. Without grouping the engine treats them as independent CDs and a rotation can spam them in parallel. | `MagicAbility.cooldownGroup = 'epic-strike'` is set in `getMagicAbilities` whenever the SLA's source label matches `Epic Strike\s*→`. `resolveTimeline` and `findFirstAvailableSlot` in `src/engine/dps/timing.ts` track a `groupReady` map and clamp each cast's start time to `max(ownReady, groupReady)`. | Implemented in code, no XML patch required — the destiny trees use a uniform "Epic Strike → ChosenStrike" source pattern that's stable to detect against. |
| `Machrotechnic.tree.xml` (Efficiency Drive), `Alchemist_Apothecary.tree.xml` (Apothecary's Satchel), `Augments/Reaper.Augments.xml` (+3% SP cost reduction reaper ring augment), `Races/DarkBargainer.race.xml` (Form of Pain — 2 sites) | Upstream emits these as `<Type>SpellCostReduction</Type>` (some with a `<Percent/>` flag, some without). The rest of DDOBuilderV2's data uses `<Type>SpellPointCostPercent</Type>` for the same effect — net result: our SP-cost aggregator (which keys off effect type by name) silently ignored these reductions, undercounting the user's effective SP-cost percent. | Renamed `<Type>SpellCostReduction</Type>` → `<Type>SpellPointCostPercent</Type>` and dropped the now-redundant `<Percent/>` flag where present. All five sites are semantically percent reductions per their in-game tooltips, so the rename is safe. | All five descriptions read like percent reductions (e.g. "Spells you cast cost 5% less Spell Points", "+3/6/9% Spell Cost Reduction"). Standardizing on the dominant type name lets the existing aggregator pick them all up via the canonical path. |
| `Spells.xml` Force Missiles `<MaxCasterLevel>` | Upstream catalog had MCL 12 — the legacy DDO cap before the post-Update-78 caster-level expansions. Pure caster classes have CL/MCL 20 baseline in modern DDO; with Epic Knowledge (+5) and Legendary Knowledge (+5) feats this lifts the per-missile dice scaling to CL 30. Engine clamped per-missile dice growth at CL 12, so kemton's Force Missiles cast at CL 27 was using CL 12's dice (8% damage low). | Bumped `<MaxCasterLevel>` from 12 → 20 to match the modern arcane-spell baseline. | In-game observation that arcane spells continue scaling per-missile dice past CL 12 with feat MCL boosts. Missile count is capped at 4 by the spell-rule formula (`1 + floor(CL/4)`, clamped to 4) which already plateaus at CL 12 — so this patch only affects per-missile dice growth, not projectile count. There are ~140 other spells in the catalog with MCL < 20 (cantrips, lower-tier spells); only Force Missiles is patched here since it's the only one verified against in-game behavior so far. |
| `Spells.xml` Death Aura `<MaxCasterLevel>` | Upstream MCL=1 is a stub/typo — the spell scales 2d4 + 1/CL with no nuance noted on the wiki. ddowiki.com/page/Death_Aura confirms "max 2d4+10 at caster level 20" and the Maximum-caster-level table lists Death Aura at MCL 20 (Sorc/Wiz, 4th level, Negative). | Bumped `<MaxCasterLevel>` from 1 → 20. | Wiki cross-checked against the dedicated Death Aura page + the MCL summary table; both agree on 20. The "1" in the upstream catalog is the only outlier. |
| `Spells.xml` Greater Death Aura `<MaxCasterLevel>` | Upstream MCL=10. The description's "max 10" refers to the per-CL bonus damage cap (3d4 + 1/CL up to +10), not the spell-level MCL. ddowiki.com/page/Greater_Death_Aura confirms "max 3d4+10 at caster level 20". | Bumped `<MaxCasterLevel>` from 10 → 20 so per-CL bonus damage continues scaling up to its +10 cap. | The spell description itself indicates the +10 cap is reached at CL 20, not CL 10 — the upstream MCL was conflating the two caps. |
| `Spells.xml` Hunt's End wiring | Shiradi Champion's T5 selector "Beguile or Hunt's End" emits a `<SpellLikeAbility><Item>Hunt's End</Item></SpellLikeAbility>` (added by `patchEpicStrikes.mjs`), but no matching `<Spell>` entry exists upstream — the SLA pipeline drops it because `spellByName.get("Hunt's End")` is `undefined`, so the ability never reaches the Ranged rotation palette. | Added a `<Spell><Name>Hunt's End</Name>` entry modeled as a 1-hit ranged `<WeaponAttack>`: `<Scalar>3.5</Scalar>` (+250% damage) and `<CritRangeBonus>20</CritRangeBonus>`, matching the enhancement description verbatim. Marked `<PlaceholderDamage/>` since it's pure weapon damage with no dice rolls. | DDOBuilderV2 doesn't surface SLA damage at all — they only render the enhancement entry — so the catalog never had a Hunt's End spell. Mirrors the pattern used for Pluck of a String / Strike a Chord etc. |
| `src/engine/dps/abilities.ts::inferAttackMode` ranged-weapon variants | Description prose for Inquisitive `Shoot First` reads "Shoot First: Bow or Crossbow Attack: …", not the canonical "Ranged Attack:". The base regex (`/\branged attack:/i`) didn't match, so the ability ended up tagged `attackMode='magic'` and the Ranged editor's filter dropped it. | Extended `inferAttackMode` with a second pattern: `/\b(?:bow\|crossbow\|thrown\|shuriken)(?:\s+(?:or\|and\|&\|,)\s+…)?\s+attack:/i`. Catches "Bow Attack:", "Crossbow Attack:", "Bow or Crossbow Attack:", "Bow and Crossbow Attack:", etc. without false-positive risk on the no-colon descriptive phrasing. | Code-side fix, no XML rewrite — Inquisitive isn't the only tree that uses weapon-keyword attack markers, so a regex extension is more durable than re-prose'ing the upstream description. |
| `src/engine/dps/abilities.ts::collectClickieAbilities` action/reaper-boost category override | Inquisitive `No Holds Barred` has `<Category>cc</Category>` in upstream Inquisitive.tree.xml even though it's an Action Boost self-buff (`<UsesActionBoostCharge/>`, "Action Boost: …reload itself for 18 seconds"). With category 'cc' the ability lands in the CC tab and gets `attackMode='magic'`, so it never appears in the Ranged editor's Boost row. | After parsing `item.category`, override to `category='boost'` (and `placeholderDamage=false`) whenever `item.usesActionBoostCharge` or `item.usesReaperCharge` is true. Action-boost / reaper-boost charge users are buffs by definition. | The XML's `<Category>cc</Category>` on No Holds Barred is an upstream tagging bug — every other entry with `<UsesActionBoostCharge/>` (Deepwood Stalker, Battle Engineer, etc.) carries `<Category>boost</Category>`. A code-side override means we patch No Holds Barred without forking the upstream tree XML, and any future similarly mistagged action boost stays correct. |
| `Fatesinger.tree.xml`, `Inquisitive.tree.xml`, `Artificer_BattleEngineer.tree.xml`, `Cleric_Warpriest.tree.xml`, `FavoredSoul_WarSoul.tree.xml`, `Spells.xml` Ranged clickie damage | Selector-option clickies for several ranged-attack abilities (Arrow of Discord, Caustic Shot, Shatter Defenses Crossbow, Shoot First, Smite Foe Ranged, The Pluck of a String) carried `<PlaceholderDamage/>` but no `<WeaponAttack>` block, so the Ranged editor's damage map produced zero DPC for each — the abilities showed up in the rotation palette but contributed nothing. Their melee twins had the same problem. | Added inline `<WeaponAttack><Hits>1</Hits><Scalar>X</Scalar>[<CritRangeBonus>N</CritRangeBonus>]</WeaponAttack>` blocks per the in-game description prose: Arrow of Discord 1.2 (+2 crit range), Blade of Discord 1.3 (+2), Caustic Shot/Strike 1.3 (rank-3 max; +3d6 acid + 6d6 rust elemental damage unmodeled), Shatter Defenses Crossbow/Melee 1.5 (rank-3 max), Shoot First 1.4 (Shot Wound DoT unmodeled), Smite Foe Melee/Ranged 1.2, The Pluck of a String 1.3 with +4 crit range (the 2d10/CL Sonic spell damage remains modeled via `<SpellDamage>`), The Sword Sings 1.5 +4 crit range. | DDOBuilderV2 doesn't model SLA / clickie damage at all; they just render the description prose. Our ranged DPS pipeline reads `WeaponAttack.scalar` to compute per-cast damage, so we have to add the scalars somewhere. Inlining them on the source XML keeps the patches localized and visible to anyone editing the tree files. |
| `Shadowdancer.tree.xml` Dark Imbuement selection (Epic Strike Upgrade I) | Upstream encodes Dark Imbuement with no Doubleshot / Doublestrike effect — only the sibling "Meld into Darkness" selection has the +2% Destiny-typed effect. In-game both selections grant the +2% bonus; only Meld documents it. Verified against the user's zentek build: in-game Doubleshot was 132 with Dark Imbuement picked vs. our 129 (+2 missing on each axis). | Added a `<Effect>` block to the Dark Imbuement `<EnhancementSelection>` matching Meld into Darkness: `<Type>Doublestrike</Type><Type>Doubleshot</Type><Bonus>Destiny</Bonus><Amount>2</Amount>`. The +1 rounding-axis delta the user noted is independent. | Wiki notes the hidden +2% on the Shadowdancer page; DDOBuilderV2's XML only captures it on Meld into Darkness. Both selections share the Epic Strike Upgrade I node so they should have identical passive deltas — only the active proc differs (untyped sneak damage vs dodge cap bypass). |

---

## How to add a new patch

The default is to **edit the XML in `public/data/` directly** and mark
the edit with an inline `<!-- ddo-builds patch: see docs/DATA_PATCHES.md
"<title>" -->` comment so the next person can find context. Then add a
row to the matching table above.

1. Make the change in the appropriate `public/data/` file.
2. Add a `<!-- ddo-builds patch: ... -->` comment immediately above the
   edit. Reference the table heading in `DATA_PATCHES.md`.
3. Add (or update) a table row above. Fill in the Why with whatever
   evidence you have (screenshot path, wiki link, in-game observation).
4. Update snapshots: `npm test -- --run -u`.
5. When upstream fixes the same issue, drop the patch comment + the
   table row and re-snapshot.

### When XML can't express it

A handful of patches still live in code because the engine doesn't
support the upstream encoding directly (e.g. `ITEM_BUFF_PATCHES` for
`.DDOBuild` files we don't own, or the Epic Strike cooldown grouping in
`src/engine/dps/timing.ts`). Keep those tightly scoped and document them
in the table above.
