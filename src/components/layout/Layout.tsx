import { Outlet, NavLink } from 'react-router-dom';
import styles from './Layout.module.css';

export function Layout() {
  return (
    <div className={styles.root}>
      <header className={styles.header}>
        <div className={styles.brand}>
          <span className={styles.brandIcon}>⚔️</span>
          <span className={styles.brandName}>DDO Replay Tracker</span>
        </div>
        <nav className={styles.nav}>
          <NavLink to="/" end className={({ isActive }) => isActive ? styles.navLinkActive : styles.navLink}>
            Home
          </NavLink>
          <NavLink to="/builder" className={({ isActive }) => isActive ? styles.navLinkActive : styles.navLink}>
            Builder
          </NavLink>
          <NavLink to="/leaderboards" className={({ isActive }) => isActive ? styles.navLinkActive : styles.navLink}>
            Leaderboards
          </NavLink>
          <NavLink to="/dungeons" className={({ isActive }) => isActive ? styles.navLinkActive : styles.navLink}>
            Dungeons
          </NavLink>
          <NavLink to="/account" className={({ isActive }) => isActive ? styles.navLinkActive : styles.navLink}>
            Account
          </NavLink>
        </nav>
      </header>
      <main className={styles.main}>
        <Outlet />
      </main>
      <footer className={styles.footer}>
        <p>DDO Replay Tracker — a fan-made hobby project. Not affiliated with Standing Stone Games. <NavLink to="/terms">Terms of Use</NavLink></p>
        <p className={styles.version} title="Auto-bumped on every push">
          v{__APP_VERSION__} · <code>{__APP_SHA__}</code> · {__APP_COMMIT_DATE__}
        </p>
        <p className={styles.version} title="Upstream game-data release this site is synced to">
          Game data: {__DATA_VERSION__}
        </p>
      </footer>
    </div>
  );
}
