// @vitest-environment happy-dom
//
// Upstream encodes "this source is worth N stacks" by repeating the
// effect's <Type> list N times. Metamagic feats carry three such shared
// groups (Sharp Magic, Lunar Studies, Metamagic Mastery) with every type
// doubled; the matching enhancement adds the odd stack that moves the
// group off the zero slots of its Amount table. Without the enhancement
// the feats alone must contribute nothing.
//
// Also covers the percent-only effect types (HitpointsPercent / ACPercent)
// that upstream 2.0.0.8x introduced in place of `<Percent/>`.

import { describe, it, expect } from 'vitest';
import { runEngine } from '@/engine/runEngine';
import { parseEffect } from '@/utils/effectParser';
import { loadBuild, loadGameData, buildClassSkillsLookup } from './_loadFixtures';

describe('shared stack groups with repeated <Type>', () => {
  const gameData = loadGameData();
  const build = loadBuild('kemton.DDOBuild', buildClassSkillsLookup(gameData));
  const engine = runEngine({ build, ...gameData });

  it('metamagic feats alone grant no Archmage: Metamagic Mastery crit damage', () => {
    const rows = engine.universalSpellCriticalDamage.contributors
      .filter(c => c.source.includes('Metamagic Mastery'));
    expect(rows.reduce((n, c) => n + c.value, 0)).toBe(0);
  });

  it('metamagic feats alone grant no Lunar Studies MRR', () => {
    const rows = engine.mrr.contributors.filter(c => c.source.includes('Lunar Studies'));
    expect(rows.reduce((n, c) => n + c.value, 0)).toBe(0);
  });

  it('feat-side Sharp Magic does not double the enhancement-side sneak dice', () => {
    const rows = engine.sneakAttackDice.contributors
      .filter(c => c.source.startsWith('[F]') && c.source.includes('Sharp Magic'));
    expect(rows.reduce((n, c) => n + c.value, 0)).toBe(0);
  });
});

describe('percent-only effect types', () => {
  const parse = (xml: string) =>
    parseEffect(new DOMParser().parseFromString(xml, 'application/xml').documentElement);

  it('folds HitpointsPercent into Hitpoints + isPercent', () => {
    const e = parse('<Effect><Type>HitpointsPercent</Type><Bonus>Competence</Bonus><AType>Simple</AType><Amount size="1">20</Amount></Effect>');
    expect(e.types).toEqual(['Hitpoints']);
    expect(e.isPercent).toBe(true);
  });

  it('folds ACPercent into ACBonus + isPercent', () => {
    const e = parse('<Effect><Type>ACPercent</Type><Bonus>Feat</Bonus><AType>Stacks</AType><Amount size="3">1 2 3</Amount></Effect>');
    expect(e.types).toEqual(['ACBonus']);
    expect(e.isPercent).toBe(true);
  });

  it('leaves ordinary types untouched', () => {
    const e = parse('<Effect><Type>Hitpoints</Type><Bonus>Feat</Bonus><AType>Simple</AType><Amount size="1">10</Amount></Effect>');
    expect(e.types).toEqual(['Hitpoints']);
    expect(e.isPercent).toBeUndefined();
  });
});
