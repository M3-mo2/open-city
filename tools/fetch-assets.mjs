#!/usr/bin/env node
// Downloads every CC0 pack pinned in tools/assets.json, verifies its sha256 and unpacks it into
// Assets/ThirdParty/<pack>/ (gitignored, never committed). A hash mismatch is a hard refusal: the partial file is
// deleted and the process exits non-zero, so a tampered or truncated download can never reach Unity.
//
// Usage:
//   node tools/fetch-assets.mjs                 fetch every pack
//   node tools/fetch-assets.mjs --only kenney-car-kit,kenney-city-kit-suburban
//   node tools/fetch-assets.mjs --check         verify the cache + Assets/ThirdParty without downloading
//   node tools/fetch-assets.mjs --force         re-download even when the cache already matches
//   node tools/fetch-assets.mjs --list          print the manifest, fetch nothing
//
// Cache: $OPEN_CITY_ASSET_CACHE, else ~/work/oc-assets-cache. Archives live there, never in the repo.
//
// HTTP goes through curl when it is installed: kenney.nl answers Node's own TLS fingerprint with 404 and a bot wall,
// which is exactly the kind of failure that must not be disguised as a hash mismatch. Node still does the hashing.

import { createHash } from 'node:crypto';
import { createReadStream, existsSync, mkdirSync, readFileSync, rmSync, copyFileSync, writeFileSync } from 'node:fs';
import { homedir } from 'node:os';
import { basename, dirname, join, resolve } from 'node:path';
import { execFileSync } from 'node:child_process';
import { Readable } from 'node:stream';

const REPO = resolve(dirname(new URL(import.meta.url).pathname), '..');
const MANIFEST = join(REPO, 'tools', 'assets.json');
const THIRD_PARTY = join(REPO, 'Assets', 'ThirdParty');
const SOURCES = join(THIRD_PARTY, 'SOURCES.md');
const UA = 'Mozilla/5.0 (X11; Linux x86_64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120 Safari/537.36';

const argv = process.argv.slice(2);
const has = (flag) => argv.includes(flag);
const argValue = (flag) => {
  const i = argv.indexOf(flag);
  return i >= 0 ? argv[i + 1] : undefined;
};

const cacheDir = resolve(process.env.OPEN_CITY_ASSET_CACHE || join(homedir(), 'work', 'oc-assets-cache'));
const only = (argValue('--only') || '').split(',').map((s) => s.trim()).filter(Boolean);

const manifest = JSON.parse(readFileSync(MANIFEST, 'utf8'));
if (!Array.isArray(manifest.assets) || manifest.assets.length === 0) {
  console.error('::error::tools/assets.json pins no assets');
  process.exit(1);
}

if (has('--list')) {
  for (const a of manifest.assets) console.log(`${a.id}\t${a.license}\t${a.bytes} B\t${a.role}\t${a.sha256}`);
  process.exit(0);
}

const selected = only.length ? manifest.assets.filter((a) => only.includes(a.id)) : manifest.assets;
if (only.length && selected.length !== only.length) {
  const known = manifest.assets.map((a) => a.id);
  console.error(`::error::unknown pack id(s): ${only.filter((id) => !known.includes(id)).join(', ')}`);
  process.exit(1);
}

// ---------------------------------------------------------------- http

let curlAvailable = true;
try {
  execFileSync('curl', ['--version'], { stdio: 'ignore' });
} catch {
  curlAvailable = false;
}

function curl(args) {
  return execFileSync('curl', ['-sSL', '--fail', '--retry', '2', '--retry-delay', '2', '-A', UA, ...args], {
    encoding: 'utf8',
    maxBuffer: 8 * 1024 * 1024
  });
}

async function getJson(url, referer) {
  if (curlAvailable) return JSON.parse(curl(['-e', referer, '-H', 'accept: application/json', url]));
  const res = await fetch(url, { headers: { 'user-agent': UA, referer, accept: 'application/json' } });
  if (!res.ok) throw new Error(`GET ${url} -> ${res.status}`);
  return res.json();
}

async function download(url, dest, referer) {
  mkdirSync(dirname(dest), { recursive: true });
  const tmp = dest + '.part';

  if (curlAvailable) {
    curl(['-e', referer, '-o', tmp, url]);
    return tmp;
  }

  const res = await fetch(url, { headers: { 'user-agent': UA, referer } });
  if (!res.ok || !res.body) throw new Error(`GET ${url} -> ${res.status} ${res.statusText}`);
  const hashStream = [];
  for await (const chunk of Readable.fromWeb(res.body)) hashStream.push(chunk);
  writeFileSync(tmp, Buffer.concat(hashStream));
  return tmp;
}

function sha256Of(path) {
  const hash = createHash('sha256');
  const stream = createReadStream(path);
  return new Promise((res, rej) => {
    stream.on('data', (chunk) => hash.update(chunk));
    stream.on('end', () => res(hash.digest('hex')));
    stream.on('error', rej);
  });
}

// ---------------------------------------------------------------- resolve

/**
 * Kenney signs one download link per request and rejects requests without a referer, so a pinned URL expires within
 * days. Re-mint it from the public download-link endpoint instead of failing the build.
 */
async function resolveUrl(asset) {
  if (asset.resolve?.kind === 'kenney') {
    const body = await getJson(`https://kenney.nl/download-link/${asset.resolve.path}`, asset.landing);
    if (!body.url) throw new Error(`kenney download-link returned no url: ${JSON.stringify(body)}`);
    return body.url;
  }

  return asset.url;
}

/**
 * The pinned URL is tried first — it is the URL the sha256 in the manifest was taken from. The re-minted link is only
 * a fallback for when that one has expired. A body that arrives but hashes wrong is never retried from another
 * mirror: that is a refusal, not a routing problem.
 */
async function downloadFromAnyMirror(asset, cachePath) {
  const urls = [asset.url];
  if (asset.resolve?.kind === 'kenney') {
    try {
      const fresh = await resolveUrl(asset);
      if (fresh !== asset.url) urls.push(fresh);
    } catch (err) {
      console.error(`::warning::${asset.id}: could not re-mint the download link (${err.message})`);
    }
  }

  const errors = [];
  for (const url of urls) {
    console.log(`fetch  ${asset.id}\n       ${url}`);
    try {
      return await download(url, cachePath, asset.landing);
    } catch (err) {
      errors.push(`${url} -> ${err.message}`);
    }
  }

  throw new Error(errors.join(' | ') + (asset.resolve?.kind === 'kenney'
    ? "\n  kenney.nl answers 403/404 to a client it has rate-limited; the pinned sha256 still identifies the file, so retry later or restore it from the cache with --check."
    : ''));
}

// ---------------------------------------------------------------- unpack

function unpack(asset, archivePath) {
  const dest = join(REPO, asset.dest);
  rmSync(dest, { recursive: true, force: true });
  mkdirSync(dest, { recursive: true });

  if (asset.archive === 'zip') {
    try {
      execFileSync('unzip', ['-oq', archivePath, '-d', dest], { stdio: 'inherit' });
    } catch (err) {
      if (err.code !== 'ENOENT') throw err;
      execFileSync('python3', ['-m', 'zipfile', '-e', archivePath, dest], { stdio: 'inherit' });
    }
    return dest;
  }

  copyFileSync(archivePath, join(dest, basename(asset.url)));
  return dest;
}

// ---------------------------------------------------------------- sources.md

function writeSources(rows) {
  const lines = [
    '# Third-party sources',
    '',
    'Generated by `tools/fetch-assets.mjs` from `tools/assets.json` — do not edit by hand.',
    '',
    'Every pack below is CC0 1.0. The binaries are **not** in git: this file and the `.meta` files are the only',
    'tracked content under `Assets/ThirdParty/`. Re-run the fetcher to restore them.',
    '',
    `Cache: \`${cacheDir}\`  `,
    `Generated: ${new Date().toISOString()}`,
    '',
    '| Pack | Role | Licence | Origin | Bytes | sha256 | In cache |',
    '|---|---|---|---|---|---|---|',
    ...rows.map(
      (r) =>
        `| ${r.a.name} (\`${r.a.id}\`) | ${r.a.role} | [${r.a.license}](${r.a.licenseUrl}) | ${r.a.landing} | ${r.a.bytes} | \`${r.a.sha256}\` | ${r.cached ? 'yes' : 'no'} |`
    ),
    '',
    '## Licence text',
    '',
    ...rows.map((r) => `- **${r.a.name}** — ${r.a.licenseText}`),
    '',
    '## Import',
    '',
    'See `docs/ASSETS.md` for which pack feeds which role, the import settings and the naming the generator expects.'
  ];
  mkdirSync(THIRD_PARTY, { recursive: true });
  writeFileSync(SOURCES, lines.join('\n') + '\n');
}

// ---------------------------------------------------------------- main

const rows = [];
let failures = 0;

for (const asset of manifest.assets) {
  const ext = asset.archive === 'zip' ? 'zip' : basename(asset.url).split('.').pop();
  const cachePath = join(cacheDir, `${asset.id}.${ext}`);
  const cached = existsSync(cachePath) && (await sha256Of(cachePath)) === asset.sha256;

  if (has('--check')) {
    console.log(`${cached ? 'ok  ' : 'MISS'} ${asset.id}  cache=${cachePath}  dest=${existsSync(join(REPO, asset.dest)) ? 'present' : 'missing'}`);
    if (!cached) failures++;
    rows.push({ a: asset, cached });
    continue;
  }

  if (!selected.includes(asset) || (cached && !has('--force'))) {
    rows.push({ a: asset, cached });
    if (!selected.includes(asset)) continue;
    console.log(`cached ${asset.id}  ${asset.bytes} B  sha256 ${asset.sha256}`);
    unpack(asset, cachePath);
    continue;
  }

  let tmp;
  try {
    tmp = await downloadFromAnyMirror(asset, cachePath);
  } catch (err) {
    console.error(`::error::${asset.id}: download failed: ${err.message}`);
    failures++;
    rows.push({ a: asset, cached: false });
    continue;
  }

  const got = await sha256Of(tmp);
  if (got !== asset.sha256) {
    rmSync(tmp, { force: true });
    console.error(`::error::${asset.id}: sha256 mismatch, refusing.\n  expected ${asset.sha256}\n  got      ${got}`);
    failures++;
    rows.push({ a: asset, cached: false });
    continue;
  }

  rmSync(cachePath, { force: true });
  copyFileSync(tmp, cachePath);
  rmSync(tmp, { force: true });

  const dest = unpack(asset, cachePath);
  console.log(`ok     ${asset.id}  ${asset.bytes} B  sha256 ${got}\n       -> ${dest}`);
  rows.push({ a: asset, cached: true });
}

if (!has('--check')) writeSources(rows);

if (failures > 0) {
  console.error(`\n${failures} pack(s) failed. Nothing unverified was unpacked into the project.`);
  process.exit(1);
}

console.log(`\n${rows.filter((r) => r.cached).length}/${rows.length} pack(s) verified, cache ${cacheDir}`);
