#!/usr/bin/env node
// Every downloadable asset must be pinned (url + sha256 + license) in tools/assets.json.
import { readFileSync, existsSync } from 'node:fs';

const manifestPath = 'tools/assets.json';
if (!existsSync(manifestPath)) {
  console.log('no asset manifest yet');
  process.exit(0);
}
const manifest = JSON.parse(readFileSync(manifestPath, 'utf8'));
const problems = [];
for (const a of manifest.assets ?? []) {
  for (const key of ['id', 'url', 'sha256', 'license', 'dest']) {
    if (!a[key]) problems.push(`${a.id ?? '?'}: missing ${key}`);
  }
  if (a.license && /^(CC0|CC-BY-4|OFL|MIT|Apache-2)/i.test(a.license) === false) {
    problems.push(`${a.id}: license ${a.license} is not on the allow-list`);
  }
}
if (problems.length) {
  for (const p of problems) console.error('::error::' + p);
  process.exit(1);
}
console.log(`asset manifest ok: ${manifest.assets.length} pinned assets`);
