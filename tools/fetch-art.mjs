#!/usr/bin/env node
// Fetches, verifies and places the real art the city renders: tools/art-manifest.json is the single source of truth
// (source page, exact URL, licence, sha256 of the downloaded archive, and a sha256 for every file that lands in the
// project). Nothing is written until the archive hash matches, and every extracted file is hashed again, so a tampered
// or truncated download can never reach Unity.
//
// Usage:
//   node tools/fetch-art.mjs               restore every asset into Assets/Resources/OpenCity/
//   node tools/fetch-art.mjs --check       verify what is committed, download nothing (the CI-friendly mode)
//   node tools/fetch-art.mjs --only kenney-car-kit,ambientcg-bricks060
//   node tools/fetch-art.mjs --list        print the manifest
//   node tools/fetch-art.mjs --force       re-download even when the cache already matches
//
// Cache: $OPEN_CITY_ASSET_CACHE, else ~/work/oc-assets-cache (shared with tools/fetch-assets.mjs).
//
// HTTP goes through curl when it is installed: kenney.nl answers Node's TLS fingerprint with a bot wall, and a wall is
// not a hash mismatch. Node still does every hash.

import { createHash } from 'node:crypto';
import { createReadStream, existsSync, mkdirSync, readFileSync, rmSync, writeFileSync, statSync } from 'node:fs';
import { homedir } from 'node:os';
import { basename, dirname, join, resolve } from 'node:path';
import { execFileSync } from 'node:child_process';

const REPO = resolve(dirname(new URL(import.meta.url).pathname), '..');
const MANIFEST = join(REPO, 'tools', 'art-manifest.json');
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
  console.error('::error::tools/art-manifest.json pins no assets');
  process.exit(1);
}
const root = join(REPO, manifest.root ?? 'Assets/Resources/OpenCity');

if (has('--list')) {
  for (const a of manifest.assets) {
    console.log(`${a.id}\t${a.license}\t${a.bytes} B\t${a.archive}\t${a.outputs.length} file(s)\t${a.sha256}`);
    for (const o of a.outputs) console.log(`    ${o.path}  ${o.bytes} B`);
  }
  process.exit(0);
}

const selected = only.length ? manifest.assets.filter((a) => only.includes(a.id)) : manifest.assets;
if (only.length && selected.length !== only.length) {
  const known = manifest.assets.map((a) => a.id);
  console.error(`::error::unknown asset id(s): ${only.filter((id) => !known.includes(id)).join(', ')}`);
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
  writeFileSync(tmp, Buffer.from(await res.arrayBuffer()));
  return tmp;
}

function sha256Of(path) {
  return new Promise((res, rej) => {
    const hash = createHash('sha256');
    createReadStream(path)
      .on('data', (chunk) => hash.update(chunk))
      .on('end', () => res(hash.digest('hex')))
      .on('error', rej);
  });
}

// ---------------------------------------------------------------- archive

/** Kenney signs one link per request; a pinned URL expires. Re-mint only when the pinned one has died. */
async function resolveUrls(asset) {
  const urls = [asset.url];
  if (asset.resolve?.kind === 'kenney') {
    try {
      const body = await getJson(`https://kenney.nl/download-link/${asset.resolve.path}`, asset.sourcePage);
      if (body.url && body.url !== asset.url) urls.push(body.url);
    } catch (err) {
      console.error(`::warning::${asset.id}: could not re-mint the download link (${err.message})`);
    }
  }
  return urls;
}

/** Reads one member out of a zip. `unzip -p` keeps it to one process and no temp tree; python3 is the fallback. */
function readMember(archive, member) {
  try {
    return execFileSync('unzip', ['-p', archive, member], { maxBuffer: 64 * 1024 * 1024 });
  } catch (err) {
    if (err.code !== 'ENOENT') throw err;
    return execFileSync('python3', ['-c',
      'import sys,zipfile;sys.stdout.buffer.write(zipfile.ZipFile(sys.argv[1]).read(sys.argv[2]))',
      archive, member], { maxBuffer: 64 * 1024 * 1024 });
  }
}

// ---------------------------------------------------------------- main

let failures = 0;
let verified = 0;
let written = 0;

for (const asset of manifest.assets) {
  if (!selected.includes(asset)) continue;

  // Every committed file must already match its pinned hash: this is the whole --check contract.
  const missing = [];
  const bad = [];
  for (const out of asset.outputs) {
    const full = join(REPO, out.path);
    if (!existsSync(full)) {
      missing.push(out.path);
      continue;
    }
    if (await sha256Of(full) !== out.sha256) bad.push(out.path);
  }

  if (has('--check')) {
    if (missing.length || bad.length) {
      failures++;
      for (const p of missing) console.error(`::error::${asset.id}: missing ${p}`);
      for (const p of bad) console.error(`::error::${asset.id}: sha256 mismatch ${p}`);
    } else {
      verified++;
      console.log(`ok    ${asset.id}  ${asset.outputs.length} file(s)  ${asset.license}`);
    }
    continue;
  }

  if (asset.archive === 'none') {
    if (bad.length) {
      // A committed file that no longer matches is a refusal, not a "restore": say so and stop.
      failures++;
      for (const p of bad) console.error(`::error::${asset.id}: ${p} does not match the pinned sha256`);
      continue;
    }
    if (!missing.length && !has('--force')) {
      verified++;
      console.log(`ok    ${asset.id}  already in place`);
      continue;
    }
    const dest = join(REPO, asset.outputs[0].path);
    let tmp;
    try {
      tmp = await download(asset.url, dest, asset.sourcePage);
    } catch (err) {
      failures++;
      console.error(`::error::${asset.id}: download failed: ${err.message}`);
      continue;
    }
    const got = await sha256Of(tmp);
    if (got !== asset.sha256) {
      rmSync(tmp, { force: true });
      failures++;
      console.error(`::error::${asset.id}: sha256 mismatch, refusing.\n  expected ${asset.sha256}\n  got      ${got}`);
      continue;
    }
    rmSync(dest, { force: true });
    execFileSync('mv', [tmp, dest]);
    verified++;
    written++;
    console.log(`fetch ${asset.id}  ${asset.bytes} B  sha256 ${got}`);
    continue;
  }

  // zip asset: the cache is the identity, the network is only how it gets there.
  const archivePath = join(cacheDir, `${asset.id}.zip`);
  const cached = existsSync(archivePath) && (await sha256Of(archivePath)) === asset.sha256;

  if (cached && !missing.length && !bad.length && !has('--force')) {
    verified++;
    console.log(`ok    ${asset.id}  cached + ${asset.outputs.length} file(s) in place`);
    continue;
  }

  if (!cached) {
    const errors = [];
    let tmp = null;
    for (const url of await resolveUrls(asset)) {
      console.log(`fetch ${asset.id}\n      ${url}`);
      try {
        tmp = await download(url, archivePath, asset.sourcePage);
        break;
      } catch (err) {
        errors.push(`${url} -> ${err.message}`);
      }
    }
    if (!tmp) {
      failures++;
      console.error(`::error::${asset.id}: download failed: ${errors.join(' | ')}\n` +
        '  kenney.nl answers 403/404 to a client it has rate-limited; the pinned sha256 still identifies the file, ' +
        'so retry later or restore it from the cache.');
      continue;
    }
    const got = await sha256Of(tmp);
    if (got !== asset.sha256) {
      rmSync(tmp, { force: true });
      failures++;
      console.error(`::error::${asset.id}: sha256 mismatch, refusing.\n  expected ${asset.sha256}\n  got      ${got}`);
      continue;
    }
    rmSync(archivePath, { force: true });
    execFileSync('mv', [tmp, archivePath]);
  }

  // Extract exactly the pinned members, then hash what landed. A zip can be honest and still hold the wrong file.
  let extracted = 0;
  for (const out of asset.outputs) {
    const dest = join(REPO, out.path);
    mkdirSync(dirname(dest), { recursive: true });
    const bytes = readMember(archivePath, out.source);
    writeFileSync(dest, bytes);
    const got = await sha256Of(dest);
    if (got !== out.sha256) {
      failures++;
      console.error(`::error::${asset.id}: ${out.path} hashed ${got}, manifest says ${out.sha256}`);
      rmSync(dest, { force: true });
      continue;
    }
    extracted++;
    written++;
  }

  if (extracted === asset.outputs.length) {
    verified++;
    console.log(`ok    ${asset.id}  ${extracted} file(s)  ${asset.license}  -> ${manifest.root}`);
  } else {
    failures++;
  }
}

const total = manifest.assets.reduce((n, a) => n + a.outputs.reduce((m, o) => m + o.bytes, 0), 0);
console.log(`\n${verified}/${selected.length} asset(s) verified, ${written} file(s) written, ` +
  `${(total / 1e6).toFixed(2)} MB committed under ${manifest.root}`);

if (failures > 0) {
  console.error(`${failures} asset(s) failed. Nothing unverified was placed in the project.`);
  process.exit(1);
}
