// Pure slot-resolution helpers for the gear picker. Kept out of FindGearDialog
// so they can be unit-tested and shared without tripping react-refresh's
// only-export-components rule (same reason useHoverAnchor lives in its own file).

import { slotToShardName } from '@/utils/itemCatalog';
import type { GearSlot } from '@/types/build';

/**
 * Map a canonical item slot tag → the build-side GearSlot to equip to.
 * For two-slot weapons / rings the user clicks an item — we pick the
 * primary slot. They can move it to the other slot via the regular
 * ItemPickerDialog if needed.
 */
export function primaryGearSlot(slots: string[]): GearSlot | null {
  if (slots.includes('Weapon1')) return 'MainHand';
  if (slots.includes('Weapon2')) return 'OffHand';
  if (slots.includes('Ring')) return 'Ring1';
  const s = slots[0];
  if (!s) return null;
  if (s === 'Helmet' || s === 'Goggles' || s === 'Necklace' || s === 'Trinket'
   || s === 'Cloak'  || s === 'Belt'    || s === 'Bracers'  || s === 'Gloves'
   || s === 'Boots'  || s === 'Armor'   || s === 'Quiver'   || s === 'Arrow') {
    return s as GearSlot;
  }
  return null;
}

/** Resolve where a picked item should be equipped: the slot the user clicked
 *  when the item can go there, otherwise the item's primary slot. This is the
 *  fix for "picking for Ring2 always overwrote Ring1" — the click target was
 *  discarded and primaryGearSlot hardcodes Ring → Ring1. The item's `slots`
 *  carry the canonical tag (Ring, Weapon1, …), which is what slotToShardName
 *  maps a build slot to. */
export function resolveEquipSlot(itemSlots: string[], targetSlot?: GearSlot): GearSlot | null {
  const tag = targetSlot ? slotToShardName(targetSlot) : null;
  if (targetSlot && tag && itemSlots.includes(tag)) return targetSlot;
  return primaryGearSlot(itemSlots);
}
