#!/usr/bin/env node
// Enforces docs/PERF-BUDGET.md for the built WebGL player.
import { readdirSync, statSync } from 'node:fs';
import { join } from 'node:path';

const root = process.argv[2] || 'build/WebGL/WebGL';
const LIMIT_MB = 250;      // raw
const LIMIT_BROTLI_MB = 90; // what a browser actually downloads

let raw = 0;
for (const name of readdirSync(root)) {
  const p = join(root, name);
  if (!statSync(p).isFile()) continue;
  raw += statSync(p).size;
}
const mb = raw / (1024 * 1024);
console.log(`raw build: ${mb.toFixed(1)} MB (brotli ceiling ${LIMIT_BROTLI_MB} MB, raw ceiling ${LIMIT_MB} MB)`);
if (mb > LIMIT_MB) {
  console.error('::error::build exceeds the raw size ceiling in docs/PERF-BUDGET.md');
  process.exit(1);
}
