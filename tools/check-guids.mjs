#!/usr/bin/env node
// Unity identity check for a repo edited outside the editor. A duplicate GUID makes Unity silently repoint one asset
// at another, so this is a hard failure; the rest is reported as warnings because the repo deliberately lets Unity
// mint metas for plain scripts on first import.
//
// Hard failures:
//   - two .meta files with the same GUID
//   - a .meta with no asset beside it
//   - --guid <hex32> that is not present exactly once
// Warnings:
//   - an asset a Unity importer will see without a .meta
//   - a .asset whose m_Script GUID resolves to nothing in Assets (package scripts live in Packages/)
//
// Usage:
//   node tools/check-guids.mjs
//   node tools/check-guids.mjs --guid 8ba8cb9a92c24f068870f6f076fc2e4c

import { readdirSync, readFileSync, statSync } from 'node:fs';
import { join, relative } from 'node:path';

const ROOT = 'Assets';
const UNITY_ASSET = /\.(cs|asset|mat|unity|asmdef|prefab|shader|controller|anim|physicMaterial)$/;

function walk(dir, out = []) {
  for (const entry of readdirSync(dir)) {
    const full = join(dir, entry);
    if (statSync(full).isDirectory()) walk(full, out);
    else out.push(full);
  }
  return out;
}

const files = walk(ROOT);
const assets = new Set(files.filter((f) => !f.endsWith('.meta')));
const guids = new Map();
const errors = [];
const warnings = [];

for (const file of files) {
  if (!file.endsWith('.meta')) continue;
  const match = /^guid: ([0-9a-f]{32})$/m.exec(readFileSync(file, 'utf8'));
  if (!match) {
    errors.push(`${file}: no guid line`);
    continue;
  }

  const list = guids.get(match[1]) ?? [];
  list.push(file);
  guids.set(match[1], list);

  const asset = file.slice(0, -'.meta'.length);
  if (!assets.has(asset)) errors.push(`${file}: orphan meta, ${relative('.', asset)} does not exist`);
}

for (const [guid, paths] of guids) {
  if (paths.length > 1) {
    const dupes = paths.filter((p) => p.endsWith('.meta') && p !== paths[0]);
    errors.push(`guid ${guid} is used by ${paths.length} assets: ${[paths[0], ...dupes].join(', ')}`);
  }
}

for (const asset of assets) {
  if (UNITY_ASSET.test(asset) && !files.includes(asset + '.meta')) {
    warnings.push(`${asset}: no .meta yet (Unity mints one on import; fine unless another asset references it)`);
  }
}

for (const asset of assets) {
  if (!asset.endsWith('.asset')) continue;
  for (const match of readFileSync(asset, 'utf8').matchAll(/m_Script: \{fileID: \d+, guid: ([0-9a-f]{32}), type: 3\}/g)) {
    if (!guids.has(match[1])) warnings.push(`${asset}: m_Script guid ${match[1]} is not in Assets (package script?)`);
  }
}

const wantIndex = process.argv.indexOf('--guid');
if (wantIndex > 0) {
  const want = process.argv[wantIndex + 1];
  if (!/^[0-9a-f]{32}$/.test(want ?? '')) errors.push('--guid needs 32 lowercase hex characters');
  else if ((guids.get(want) ?? []).length !== 1) {
    errors.push(`guid ${want} appears ${(guids.get(want) ?? []).length} times, expected exactly once`);
  } else console.log(`guid ok: ${want} -> ${guids.get(want)[0]}`);
}

for (const warning of warnings) console.log(`warn  ${warning}`);
if (errors.length) {
  for (const error of errors) console.error(`::error::${error}`);
  process.exit(1);
}

console.log(`guid check ok: ${guids.size} unique guids, no duplicates (${warnings.length} warnings)`);
