import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import styles from './Home.module.css';

export function Home() {
  // Some visitors ask their system for less motion. They can still press play.
  const [still]=useState(()=>!!window.matchMedia?.('(prefers-reduced-motion: reduce)').matches);
  const [release,setRelease]=useState<{version:string;url:string;bytes:number}>();
  useEffect(()=>{
    const controller=new AbortController();
    fetch('/downloads/unbalanced/latest.json',{signal:controller.signal,cache:'no-store'})
      .then(r=>r.json()).then(d=>{
        if(/^\/downloads\/unbalanced\/Unbalanced_[\d.]+\.zip$/.test(d.url))setRelease(d);
      }).catch(()=>{});
    return ()=>controller.abort();
  },[]);
  return (
    <div className={styles.page}>
      <div className={styles.alphaBanner} role="alert">
        <span className={styles.alphaTag}>Alpha</span>
        <span>
          Active development. Numbers may be wrong, layouts may shift, and saved
          builds may need re-importing as the data model evolves. Report issues
          at{' '}
          <a
            href="https://github.com/johngalt316/ddo-builds/issues"
            target="_blank"
            rel="noopener noreferrer"
          >
            github.com/johngalt316/ddo-builds/issues
          </a>
          .
        </span>
      </div>

      <section className={styles.hero}>
        <div>
          <h1 className={styles.title}>DDO Replay Tracker</h1>
          <p className={styles.subtitle}>
            Record your quests in <em>Dungeons &amp; Dragons Online</em> with Unbalanced and replay them in 3D.
            Watch leaderboard runs, inspect their builds, or plan your next character.
          </p>
          {release && (
            <form id="download" className={styles.download} method="post" action={release.url}>
              <label className={styles.consent}>
                <input type="checkbox" name="agree" value={release.version} required autoComplete="off" />
                <span>
                  I have read and agree to the{' '}
                  <Link to="/terms" target="_blank" rel="noopener">Terms of Use</Link>{' '}
                  and understand that I use Unbalanced at my own risk.
                </span>
              </label>
              <button className={styles.cta} type="submit">Download Unbalanced ↓</button>
              <p className={styles.release}>
                Dungeon Helper 5 · v{release.version} · {(release.bytes/1048576).toFixed(2)} MiB
              </p>
            </form>
          )}
          <div className={styles.actions}>
            <Link to="/leaderboards">View leaderboards</Link>
            <Link to="/dungeons">Dungeon maps</Link>
            <Link to="/builder">Open the builder</Link>
          </div>
          {release && <>
              <p className={styles.release}>
                <strong>Why is there an .exe in the ZIP?</strong>{' '}
                <code>UnbalancedMaps.exe</code> builds the 3D dungeon maps. It runs only when you choose to generate maps
                in the plugin. It reads your DDO game files, saves the maps on your PC and makes no network connections.
                It is separate so that building maps doesn’t make the game stutter, and it closes when the game does.{' '}
                <a href="https://github.com/johngalt316/ddo-builds/tree/master/tools/unbalanced-maps">View its source</a>.
              </p>
              <p className={styles.release}>
                <strong>Use Unbalanced at your own risk.</strong>{' '}
                Chrome may flag this ZIP because it isn’t commonly downloaded.{' '}
                You can check the <a href={release.url + '.sha256'}>SHA-256 checksum</a>{' '}
                and review the <a href="https://github.com/johngalt316/ddo-builds/tree/master/tools/unbalanced-probe">plugin source</a>.
              </p>
          </>}
          <p className={styles.release}>Record and replay locally without an account. <Link to="/account">Log in via Discord</Link> to publish your character, build and replay.</p>
        </div>
        <video className={styles.preview} src="/videos/the-pit-home.mp4" poster="/videos/the-pit-home.jpg"
          width="1280" height="720" controls muted loop playsInline autoPlay={!still}
          aria-label="A run through The Pit replayed in 3D, first on the site's simplified map and then on detailed local map data" />
      </section>

      <section className={styles.features}>
        <article className={styles.feature}>
          <header className={styles.featureHeader}>
            <h2>Build Planner</h2>
            <span className={styles.featureStatus}>Heroic · Epic · Legendary</span>
          </header>
          <p>
            Three-class multiclass with accurate BAB, saves, hit dice, and spell
            slots. 32-point buy with live cost feedback. Feats, skills,
            enhancement trees, epic destinies, reaper trees, and gear. Multiple
            enhancement sets and gear sets per build for{' '}
            <em>&ldquo;what if I respec&rdquo;</em> comparisons.
          </p>
        </article>

        <article className={styles.feature}>
          <header className={styles.featureHeader}>
            <h2>Import &amp; Share</h2>
            <span className={styles.featureStatus}>Build links · .DDOBuild files</span>
          </header>
          <p>
            Import existing builds from Maetrim&apos;s DDOBuilderV2{' '}
            <code>.DDOBuild</code> XML, or build from scratch. The entire build
            is encoded in the URL — copy the link to share a complete character
            with party members or the forums.
          </p>
        </article>
      </section>

      <footer className={styles.attribution}>
        <p>
          Open source under the{' '}
          <a
            href="https://github.com/johngalt316/ddo-builds"
            target="_blank"
            rel="noopener noreferrer"
          >
            MIT license
          </a>
          . Game data and item images sourced from{' '}
          <a
            href="https://github.com/Maetrim/DDOBuilderV2"
            target="_blank"
            rel="noopener noreferrer"
          >
            Maetrim&apos;s DDOBuilderV2
          </a>
          .
        </p>
        <p className={styles.attributionDim}>
          Dungeons &amp; Dragons Online is © Standing Stone Games. This site is a
          fan-made tool, not affiliated with or endorsed by Standing Stone Games
          or Daybreak Game Company.
        </p>
      </footer>
    </div>
  );
}
