// @vitest-environment happy-dom
//
// Regression: an item that grants a feat via the item-buff catalog must not
// crash the engine. The catalog's GrantFeat effects (e.g. FeatQuickDraw on the
// Attunement Gauntlets / Mastermaker's Fingers) carry no <Requirements> block,
// so mergeRequirements received `undefined` and threw while spreading
// `...b.allOf`, taking down the whole build view. 13 feat-granting buff types
// across the item set hit this path; gloves were just the ones reported.

import { describe, it, expect, beforeAll } from 'vitest';
import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { runEngine } from '@/engine/runEngine';
import { itemRecordToGearItem } from '@/utils/itemCatalog';
import type { GearItem } from '@/types/build';
import {
  loadBuild, loadGameData, buildClassSkillsLookup, type GameData,
} from './_loadFixtures';

const GLOVES = resolve(__dirname, '../../public/data/items/by-slot/Gloves.json');

function loadGloves(): any[] {
  const raw = readFileSync(GLOVES, 'utf8');
  return JSON.parse(raw.charCodeAt(0) === 0xFEFF ? raw.slice(1) : raw);
}

describe('items that grant a feat via the buff catalog', () => {
  let gd: GameData;
  let skills: Record<string, string[]>;
  beforeAll(() => {
    gd = loadGameData();          // ~8.5s; load ONCE, not per-test
    skills = buildClassSkillsLookup(gd);
  }, 60_000);

  function equip(item: GearItem) {
    const build = loadBuild('zentek.DDOBuild', skills);
    const set = build.gearSets.find(g => g.name === build.activeGearSet)
              ?? build.gearSets[0];
    set.items = set.items.filter(i => i.slot !== 'Gloves');
    set.items.push(item);
    return runEngine({ build, ...gd });
  }

  for (const name of ['Attunement Gauntlets', "Mastermaker's Fingers"]) {
    it(`equipping ${name} does not throw`, () => {
      const rec = loadGloves().find(g => g.name === name);
      expect(rec, `${name} present in catalog`).toBeTruthy();
      const r = equip(itemRecordToGearItem(rec, 'Gloves'));
      // The grant resolves and its own effect lands: Quick Draw grants
      // WeaponAlacrityClass on Thrown, and the glove's Magnetism (Electric SP)
      // must survive. A non-crashing run that dropped the buffs would be a
      // silent regression, so assert the spell power actually applied.
      expect(r.spellPowers.Electric.total).toBeGreaterThan(0);
      expect(r.diagnostics).toBeTruthy();
    });
  }

  it('a synthetic FeatQuickDraw-only glove also survives', () => {
    const item: GearItem = {
      slot: 'Gloves', name: 'Probe QuickDraw', icon: '', minLevel: 15,
      augmentSlots: [], buffs: [{ type: 'FeatQuickDraw', bonusType: 'Enhancement' }],
    };
    expect(() => equip(item)).not.toThrow();
  });
});
