/// <reference types="vite/client" />

// Build-time constants injected by `vite.config.ts::define`. See the
// commit-count patch scheme there. Both are string literals.
declare const __APP_VERSION__:     string;
declare const __APP_SHA__:         string;
declare const __APP_COMMIT_DATE__: string;
// Upstream game-data release, from public/data/version.json.
declare const __DATA_VERSION__:    string;
