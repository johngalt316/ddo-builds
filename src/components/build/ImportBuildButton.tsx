import { useRef, useState, useMemo } from 'react';
import { explainBuildFileError, parseDDOBuildFile, type DDOBuildImport } from '@/utils/ddoBuildParser';
import { itemRecordToGearItem, loadItemsForSlot } from '@/utils/itemCatalog';
import { useBuildStore } from '@/store/buildStore';
import { useGameDataStore } from '@/store/gameDataStore';
import { nameToId, skillNameToId } from '@/utils/classAdapter';
import { Button } from '@/components/ui/Button';
import styles from './ImportBuildButton.module.css';

type Report = { status: 'success' | 'warning' | 'error'; message: string; file: string; warnings: string[]; info: string[] };

export function ImportBuildButton() {
  const inputRef = useRef<HTMLInputElement>(null);
  const setBuild = useBuildStore(s => s.setBuild);
  const classes  = useGameDataStore(s => s.classes);
  const [report, setReport] = useState<Report | null>(null);
  const [showDetails, setShowDetails] = useState(false);
  const [copied, setCopied] = useState(false);
  const fileName = useRef('');
  const details = useRef<HTMLDialogElement>(null);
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

    fileName.current = file.name;
    setReport(null);
    setCopied(false);
    try {
      await readBuild(await file.text());
    } catch (error) {
      fail(`Something went wrong while reading this file: ${error instanceof Error ? error.message : String(error)}`);
    }
  }

  function fail(reason: string) {
    setReport({ status: 'error', message: 'Could not import this file.', file: fileName.current, warnings: [reason], info: [] });
    setShowDetails(true);
  }

  async function readBuild(text:string){
    const result = parseDDOBuildFile(text, { classSkillsByClassId });

    if (!result) {
      fail(explainBuildFileError(text));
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
    const count = result.warnings.length;
    setReport({
      status: count ? 'warning' : 'success',
      message: count ? `Imported with ${count} warning${count === 1 ? '' : 's'}.` : `Imported "${result.build.name}".`,
      file: fileName.current,
      warnings: result.warnings,
      info: result.info,
    });
  }

  async function copyDetails(r: Report) {
    const text = [`File: ${r.file}`, r.message, ...r.warnings.map(w => `- ${w}`), ...r.info].join('\n');
    try {
      await navigator.clipboard.writeText(text);
      setCopied(true);
    } catch {
      setCopied(false);
    }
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
      {report && (
        <span className={styles.report}>
          <span role="status" className={styles[report.status]}>{report.message}</span>
          <Button variant="secondary" size="sm" onClick={() => setShowDetails(true)}>Details</Button>
          <Button variant="ghost" size="sm" aria-label="Dismiss import message" onClick={() => setReport(null)}>✕</Button>
        </span>
      )}
      {report && showDetails && (
        <dialog
          ref={el => {
            details.current = el;
            if (el && !el.open) el.showModal();
          }}
          aria-label="Import details"
          className={styles.review}
          onClose={() => setShowDetails(false)}
        >
          <h2>{report.message}</h2>
          <p className={styles.file}>{report.file}</p>
          {report.warnings.length > 0 && (
            <ul className={styles.list}>{report.warnings.map((w, i) => <li key={i}>{w}</li>)}</ul>
          )}
          {report.info.map(line => <p key={line}>{line}</p>)}
          <div className={styles.actions}>
            <Button onClick={() => copyDetails(report)}>{copied ? 'Copied' : 'Copy details'}</Button>
            <Button variant="primary" onClick={() => details.current?.close()}>Close</Button>
          </div>
        </dialog>
      )}
    </div>
  );
}
