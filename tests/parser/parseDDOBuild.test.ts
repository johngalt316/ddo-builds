// @vitest-environment happy-dom
import { describe, it, expect } from 'vitest';
import { existsSync, readFileSync, readdirSync } from 'node:fs';
import { resolve } from 'node:path';
import { parseDDOBuildFile } from '@/utils/ddoBuildParser';
import { parseClassXml } from '@/utils/ddoXmlParser';
import { nameToId, skillNameToId } from '@/utils/classAdapter';

const FIXTURES = resolve(__dirname, '../fixtures');
const SNAPSHOTS = resolve(__dirname, '../snapshots');
const CLASSES_DIR = resolve(__dirname, '../../public/data/Classes');

// Load classSkills from class XMLs so the parser can correctly halve cross-
// class skill SP into ranks (1 SP/rank for class skills, 2 SP/rank otherwise).
function buildClassSkillsLookup(): Record<string, string[]> {
  const out: Record<string, string[]> = {};
  for (const f of readdirSync(CLASSES_DIR)) {
    if (!f.endsWith('.xml')) continue;
    const parsed = parseClassXml(readFileSync(resolve(CLASSES_DIR, f), 'utf8'));
    if (!parsed) continue;
    out[nameToId(parsed.name)] = parsed.classSkills.map(skillNameToId);
  }
  return out;
}

const classSkillsByClassId = buildClassSkillsLookup();

function parseFixture(filename: string) {
  const xml = readFileSync(resolve(FIXTURES, filename), 'utf8');
  const result = parseDDOBuildFile(xml, { classSkillsByClassId });
  if (!result) throw new Error(`parseDDOBuildFile returned null for ${filename}`);
  return result;
}

describe('parseDDOBuildFile snapshots', () => {
  it('kemton.DDOBuild parses to a stable build object', async () => {
    const result = parseFixture('kemton.DDOBuild');
    await expect(JSON.stringify(result, null, 2)).toMatchFileSnapshot(
      resolve(SNAPSHOTS, 'kemton.DDOBuild.snap.json'),
    );
  });

  it('zentek.DDOBuild parses to a stable build object', async () => {
    const result = parseFixture('zentek.DDOBuild');
    await expect(JSON.stringify(result, null, 2)).toMatchFileSnapshot(
      resolve(SNAPSHOTS, 'zentek.DDOBuild.snap.json'),
    );
  });
});

describe('parseDDOBuildFile — metamagic promotion', () => {
  // DDOBuilderV2 stores active metamagics inside <ActiveStances>. Our build
  // state separates them into `activeMetamagics` so the DPS pane can apply
  // per-cast SP surcharges + damage modifiers. The parser must promote any
  // known metamagic name out of activeStances into activeMetamagics.

  it('promotes Quicken Spell and Empower Healing Spell from activeStances', () => {
    const result = parseFixture('zentek.DDOBuild');
    expect(result?.build.activeMetamagics).toContain('Quicken Spell');
    expect(result?.build.activeMetamagics).toContain('Empower Healing Spell');
  });

  it('leaves true stances (Light Armor, Favored Weapon, etc.) in activeStances', () => {
    const result = parseFixture('zentek.DDOBuild');
    expect(result?.build.activeStances).toContain('Light Armor');
    expect(result?.build.activeStances).toContain('Favored Weapon');
    expect(result?.build.activeStances).toContain('Ranged Combat');
  });

  it('only promotes recognized metamagic names — true stances stay out', () => {
    // Metamagic-promoted entries should not duplicate generic stance names.
    const result = parseFixture('zentek.DDOBuild');
    const metamagics = result?.build.activeMetamagics ?? [];
    // Sanity: nothing in activeMetamagics should look like a stance.
    expect(metamagics).not.toContain('Light Armor');
    expect(metamagics).not.toContain('Ranged Combat');
    expect(metamagics).not.toContain('Favored Weapon');
    expect(metamagics).not.toContain('Eladrin');
  });
});

const meterPath = resolve('tools/ddo-meter/dist/DragonLord.DDOBuild');
it.runIf(existsSync(meterPath))('reads the local meter replay export', () => {
  const result = parseDDOBuildFile(readFileSync(meterPath, 'utf8'), { classSkillsByClassId })!;
  expect(result.notes).toMatch(/^DDOMeter draft/);
  const build = result.build;
  expect(build.levelClasses).toEqual(Array(8).fill('dragon_lord'));
  expect(build.abilityScores).toEqual({ STR:18, DEX:13, CON:13, INT:8, WIS:8, CHA:16 });
  expect(build.skillRanks).toMatchObject({ intimidate:11, tumble:2.5, use_magic_device:2 });
  expect(build.feats).toHaveLength(1);
  expect(build.enhancementSets[0]?.enhancements.length).toBeGreaterThan(0);
  for (const [type, count] of Object.entries({ Heroic:54, Racial:48, Iconic:33, Epic:54 })) {
    expect(build.specialFeats?.filter(f => f.type === type + 'PastLife').reduce((n,f) => n + f.rank,0)).toBe(count);
  }
});
