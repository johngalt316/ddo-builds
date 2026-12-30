import { readFileSync } from 'node:fs';
import { expect, it } from 'vitest';

it('sends API requests to the Worker, not the single-page fallback',()=>{
  // A run_worker_first list without /api/* serves the home page for every API request.
  expect(readFileSync('wrangler.jsonc','utf8')).toMatch(/"run_worker_first": \[[^\]]*"\/api\/\*"/);
});
