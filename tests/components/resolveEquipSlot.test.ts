// Regression for "picking a ring for the right slot always overwrote the left".
// The picker discarded which slot the user clicked and primaryGearSlot hardcodes
// Ring → Ring1 / Weapon1 → MainHand, so Ring2 and OffHand were unreachable from
// the GUI (import bypassed this path, which is why import worked).

import { describe, it, expect } from 'vitest';
import { resolveEquipSlot } from '@/components/gear/equipSlot';

describe('resolveEquipSlot', () => {
  it('equips a ring into the clicked ring slot, not always Ring1', () => {
    expect(resolveEquipSlot(['Ring'], 'Ring2')).toBe('Ring2');
    expect(resolveEquipSlot(['Ring'], 'Ring1')).toBe('Ring1');
  });

  it('equips a weapon into the clicked hand', () => {
    expect(resolveEquipSlot(['Weapon1', 'Weapon2'], 'OffHand')).toBe('OffHand');
    expect(resolveEquipSlot(['Weapon1', 'Weapon2'], 'MainHand')).toBe('MainHand');
  });

  it('falls back to the primary slot for the toolbar "any" search', () => {
    expect(resolveEquipSlot(['Ring'], undefined)).toBe('Ring1');
    expect(resolveEquipSlot(['Weapon1', 'Weapon2'], undefined)).toBe('MainHand');
  });

  it('ignores a target the item cannot occupy', () => {
    // clicked Ring2 but picked a helmet from an "any" list → equip where it fits
    expect(resolveEquipSlot(['Helmet'], 'Ring2')).toBe('Helmet');
  });

  it('passes single-slot items straight through with or without a target', () => {
    expect(resolveEquipSlot(['Gloves'], 'Gloves')).toBe('Gloves');
    expect(resolveEquipSlot(['Belt'], undefined)).toBe('Belt');
  });
});
