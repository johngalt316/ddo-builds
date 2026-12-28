import { useRef, useState, useMemo } from 'react';
import { parseDDOBuildFile, type DDOBuildImport } from '@/utils/ddoBuildParser';
import { itemRecordToGearItem, loadItemsForSlot } from '@/utils/itemCatalog';
import { useBuildStore } from '@/store/buildStore';
import { useGameDataStore } from '@/store/gameDataStore';
import { nameToId, skillNameToId } from '@/utils/classAdapter';
import { Button } from '@/components/ui/Button';
import styles from './ImportBuildButton.module.css';

type Status = 'idle' | 'success' | 'error';

export function ImportBuildButton() {
  const inputRef = useRef<HTMLInputElement>(null);
  const setBuild = useBuildStore(s => s.setBuild);
  const classes  = useGameDataStore(s => s.classes);
  const [status, setStatus] = useState<Status>('idle');
  const [message, setMessage] = useState('');
  const [draft, setDraft] = useState<DDOBuildImport | null>(null);
  const dialog = useRef<HTMLDialogElement>(null);

  // Class-skills lookup — parser uses this to halve cross-class SP into ranks.
  const classSkillsByClassId = useMemo(() => {
    const out: Record<string, string[]> = {};
    for (const c of classes) {
      out[nameToId(c.name)] = c.classSkills.map(skillNameToId);
    }
    return out;
  }, [classes]);

  function handleClick() {
    inputRef.current?.click();
  }

  async function handleFile(e: React.ChangeEvent<HTMLInputElement>) {
    const file = e.target.files?.[0];
    if (!file) return;

    // Reset so the same file can be re-imported
    e.target.value = '';

    await readBuild(await file.text());
  }

  async function readBuild(text:string){
    const result = parseDDOBuildFile(text, { classSkillsByClassId });

    if (!result) {
      setStatus('error');
      setMessage('Could not parse file — make sure it is a valid .DDOBuild file.');
      setTimeout(() => setStatus('idle'), 4000);
      return;
    }

    if (/^(?:Unbalanced|DDOMeter) draft\./.test(result.notes)) {
      // The meter knows equipped names. Only use unique catalog matches
      // from the correct slot, and never send player data to a service.
      for (const set of result.build.gearSets) {
        set.items = await Promise.all(set.items.map(async item => {
          if (item.buffs.length || item.icon) return item;
          const matches = (await loadItemsForSlot(item.slot)).filter(i => i.name === item.name);
          if (matches.length === 1) return itemRecordToGearItem(matches[0]!, item.slot);
          result.warnings.push(`Check ${item.name} in ${item.slot}. Only the item name was imported.`);
          return item;
        }));
      }
      setDraft(result);
      return;
    }
    apply(result);
  }

  function apply(result: DDOBuildImport) {
    // Ensure selectedEnhancementTrees on the active set is populated from
    // the import's tree data (fallback to deriving from enhancements when
    // the .DDOBuild file lacked an explicit list).
    const sets = result.build.enhancementSets;
    const activeName = result.build.activeEnhancementSet;
    const buildToSet = {
      ...result.build,
      enhancementSets: sets.map(s => {
        if (s.name !== activeName) return s;
        if (s.selectedEnhancementTrees.length > 0) return s;
        return {
          ...s,
          selectedEnhancementTrees: s.enhancements.map(e => e.treeId),
        };
      }),
    };
    setBuild(buildToSet);
    setStatus('success');

    if (result.warnings.length > 0) {
      setMessage(`Imported with ${result.warnings.length} warning(s): ${result.warnings[0]}`);
    } else {
      setMessage(`"${result.build.name}" imported successfully.`);
    }
    setTimeout(() => setStatus('idle'), 4000);
  }

  return (
    <div className={styles.wrapper}>
      <input
        ref={inputRef}
        type="file"
        accept=".DDOBuild"
        className={styles.hiddenInput}
        onChange={handleFile}
        aria-label="Import .DDOBuild file"
      />
      <Button variant="secondary" size="sm" onClick={handleClick}>
        Import .DDOBuild
      </Button>
      {draft && (
        <dialog
          ref={el => {
            dialog.current = el;
            if (el && !el.open) el.showModal();
          }}
          aria-label="Review Unbalanced build"
          className={styles.review}
          onClose={() => setDraft(null)}
        >
          <h2>Review Unbalanced build</h2>
          <p>{draft.build.name} · {draft.build.levelClasses?.length} heroic levels</p>
          <p>{draft.build.feats.length} trained feats · {draft.build.specialFeats?.reduce((sum, f) => sum + f.rank, 0)} past-life ranks · {draft.build.gearSets[0]?.items.length ?? 0} equipped items</p>
          <div className={styles.notes}>{[draft.notes, ...draft.warnings].join('\n')}</div>
          <p>Importing replaces the current editor build.</p>
          <div className={styles.actions}>
            <Button onClick={() => dialog.current?.close()}>Cancel</Button>
            <Button variant="primary" onClick={() => { dialog.current?.close(); apply(draft); }}>Import draft</Button>
          </div>
        </dialog>
      )}
      {status !== 'idle' && (
        <span className={status === 'error' ? styles.error : styles.success}>
          {message}
        </span>
      )}
    </div>
  );
}
