#!/usr/bin/env node
// Verifies the "look" layer as far as it can be verified without a Unity editor:
//
//   1. every `guid:` written in Assets/ or ProjectSettings/ resolves to a .meta that exists (local) or to a file
//      inside the URP/core package (which the allow-list tools/look-guids.json pins by path + package version);
//   2. every .shader / .hlsl file has balanced braces outside comments and strings;
//   3. every `#include` resolves - relative to the including file, in the repo, or in the extracted URP package;
//   4. every `#pragma vertex|fragment` names a function that the file or its includes actually define;
//   5. the renderer feature map hex matches the feature fileID it points at, and the volume profile's component
//      list points at blocks that exist;
//   6. the global shader properties the shaders read are the ones CityLook.cs publishes, and vice versa.
//
// Usage: node tools/check-look.mjs [--urp <dir containing com.unity.render-pipelines.*>] [--verbose]
import { readFileSync, readdirSync, statSync, existsSync } from 'node:fs';
import { join, dirname, resolve, relative, sep } from 'node:path';

const argv = process.argv.slice(2);
const urpRoot = argv.includes('--urp') ? argv[argv.indexOf('--urp') + 1] : null;
const verbose = argv.includes('--verbose');

const REPO = process.cwd();
const problems = [];
const fail = (msg) => problems.push(msg);

// ---------------------------------------------------------------- files
function walk(dir, out = []) {
  if (!existsSync(dir)) return out;
  for (const entry of readdirSync(dir, { withFileTypes: true })) {
    if (entry.name === '.git' || entry.name === 'Library' || entry.name === 'build') continue;
    const path = join(dir, entry.name);
    if (entry.isDirectory()) walk(path, out);
    else out.push(path);
  }
  return out;
}

const assetFiles = walk(join(REPO, 'Assets'));
const settingsFiles = walk(join(REPO, 'ProjectSettings'));
const allFiles = [...assetFiles, ...settingsFiles];

// ---------------------------------------------------------------- 1. guids
const guidToMeta = new Map();
for (const file of allFiles) {
  if (!file.endsWith('.meta')) continue;
  const match = /^guid:\s*([0-9a-f]{32})$/m.exec(readFileSync(file, 'utf8'));
  if (match) guidToMeta.set(match[1], relative(REPO, file));
}

const allowListPath = join(REPO, 'tools/look-guids.json');
const allowList = existsSync(allowListPath) ? JSON.parse(readFileSync(allowListPath, 'utf8')) : { packages: {} };
const packageGuids = new Map(Object.entries(allowList.packages ?? {}).filter(([g]) => /^[0-9a-f]{32}$/.test(g)));

// A guid written in a scene/asset/material is a reference; a guid inside a .meta is that file's own id.
const written = new Map(); // guid -> Set(files)
for (const file of allFiles) {
  if (file.endsWith('.meta')) continue;
  const text = readFileSync(file, 'utf8');
  for (const match of text.matchAll(/guid:\s*([0-9a-f]{32})/g)) {
    if (match[1] === '0000000000000000f000000000000000') continue; // Unity's built-in resources; no .meta exists
    if (!written.has(match[1])) written.set(match[1], new Set());
    written.get(match[1]).add(relative(REPO, file));
  }
}

let localCount = 0;
let packageCount = 0;
for (const [guid, files] of [...written].sort()) {
  if (guidToMeta.has(guid)) {
    localCount++;
    if (verbose) console.log(`  local   ${guid}  ${guidToMeta.get(guid)}`);
    continue;
  }
  if (packageGuids.has(guid)) {
    packageCount++;
    const packagePath = packageGuids.get(guid);
    if (urpRoot) {
      const onDisk = join(urpRoot, packagePath);
      if (!existsSync(onDisk)) fail(`package guid ${guid} (${[...files][0]}) -> ${packagePath} is missing from ${urpRoot}`);
      else {
        const meta = readFileSync(onDisk, 'utf8');
        if (!meta.includes(`guid: ${guid}`)) fail(`package guid ${guid} does not match ${packagePath}`);
      }
    }
    if (verbose) console.log(`  package ${guid}  ${packagePath}`);
    continue;
  }
  fail(`guid ${guid} written in ${[...files].join(', ')} exists in no .meta and in no allow-listed package`);
}

// ---------------------------------------------------------------- 2/3/4. shaders
const shaderFiles = allFiles.filter((f) => f.endsWith('.shader') || f.endsWith('.hlsl'));

function stripComments(text) {
  return text
    .replace(/\/\*[\s\S]*?\*\//g, (m) => m.replace(/[^\n]/g, ' '))
    .replace(/\/\/[^\n]*/g, '');
}

const includeCache = new Map();
function readInclude(from, spec) {
  const candidates = [];
  if (spec.startsWith('Packages/')) {
    if (urpRoot) {
      const pkg = spec.split('/')[1];
      candidates.push(join(urpRoot, pkg, spec.slice(('Packages/' + pkg).length + 1)));
    }
  } else if (spec.startsWith('Assets/')) {
    candidates.push(join(REPO, spec));
  } else {
    candidates.push(resolve(dirname(from), spec));
    candidates.push(join(REPO, 'Assets/_Project/World/Shaders', spec));
  }
  for (const candidate of candidates) if (existsSync(candidate)) return candidate;
  return null;
}

function includesOf(file) {
  if (includeCache.has(file)) return includeCache.get(file);
  const text = stripComments(readFileSync(file, 'utf8'));
  const result = [...text.matchAll(/#include\s+"([^"]+)"/g)].map((m) => m[1]);
  includeCache.set(file, result);
  return result;
}

// Includes inside a package file may point at platform-only or sibling packages that are not present in a
// source checkout (ps4/ps5/xbox/gamecore/vfx). They sit inside #if SHADER_API_* blocks that never compile for
// WebGL, so only an unresolvable include from *our* shaders is an error.
let optionalIncludes = 0;
let uncheckedIncludes = 0;

function resolveChain(file, seen = new Set()) {
  if (seen.has(file)) return [];
  seen.add(file);
  const out = [];
  for (const spec of includesOf(file)) {
    const hit = readInclude(file, spec);
    const ours = relative(REPO, file).startsWith('Assets' + sep);
    if (!hit) {
      // Without the package tree a `Packages/...` include cannot be resolved here; say so instead of guessing.
      if (!urpRoot && spec.startsWith('Packages/')) uncheckedIncludes++;
      else if (ours) fail(`${relative(REPO, file)}: #include "${spec}" does not resolve`);
      else optionalIncludes++;
      continue;
    }
    out.push(hit);
    out.push(...resolveChain(hit, seen));
  }
  return out;
}

// Any `Type Name(` at the start of a line is a definition as far as this check is concerned; control keywords
// (if/for/while/switch/return) are excluded.
const CONTROL = new Set(['if', 'for', 'while', 'switch', 'return', 'do', 'else', 'case']);

function definedFunctions(text) {
  const names = new Set();
  for (const match of stripComments(text).matchAll(/^\s*(?:static\s+)?[A-Za-z_][A-Za-z0-9_]*[234]?\s+([A-Za-z_][A-Za-z0-9_]*)\s*\(/gm)) {
    if (!CONTROL.has(match[1])) names.add(match[1]);
  }
  return names;
}

let passCount = 0;
let includeCount = 0;
for (const file of shaderFiles) {
  const raw = readFileSync(file, 'utf8');
  const text = stripComments(raw);
  const rel = relative(REPO, file);

  let depth = 0;
  for (const ch of text) {
    if (ch === '{') depth++;
    else if (ch === '}') depth--;
    if (depth < 0) break;
  }
  if (depth !== 0) fail(`${rel}: unbalanced braces (depth ${depth} at end of file)`);

  const passes = [...text.matchAll(/\bPass\b\s*\{/g)].length;
  passCount += passes;

  const included = resolveChain(file);
  includeCount += includesOf(file).length;
  const defined = definedFunctions(raw);
  for (const dep of included) for (const name of definedFunctions(readFileSync(dep, 'utf8'))) defined.add(name);

  // Only meaningful once the package include chain is readable: ShadowCaster/DepthOnly entry points live in URP.
  if (urpRoot) {
    for (const match of text.matchAll(/#pragma\s+(vertex|fragment|geometry|hull|domain)\s+([A-Za-z_][A-Za-z0-9_]*)/g)) {
      if (!defined.has(match[2])) fail(`${rel}: #pragma ${match[1]} ${match[2]} names no function in the file or its includes`);
    }
  }
}

// ---------------------------------------------------------------- 5. renderer + volume
const rendererPath = join(REPO, 'Assets/_Project/Settings/OpenCityURP_Renderer.asset');
const rendererText = readFileSync(rendererPath, 'utf8');
const featureIds = [...rendererText.matchAll(/m_RendererFeatures:\s*\n((?:\s*-\s*\{fileID:\s*-?\d+\}\n)+)/g)]
  .flatMap((m) => [...m[1].matchAll(/-?\d+/g)].map((n) => BigInt(n[0])));
const featureMap = /m_RendererFeatureMap:\s*([0-9a-f]*)/.exec(rendererText)?.[1] ?? '';
if (featureIds.length * 16 !== featureMap.length) {
  fail(`renderer: ${featureIds.length} renderer features but m_RendererFeatureMap holds ${featureMap.length / 16} ids`);
}
// Unity writes List<long> as the little-endian hex of each id: 0x1122334455667788 -> "8877665544332211".
function littleEndianHex(id) {
  let value = BigInt.asUintN(64, id);
  let hex = '';
  for (let i = 0; i < 8; i++) {
    hex += Number(value & 0xffn).toString(16).padStart(2, '0');
    value >>= 8n;
  }
  return hex;
}

for (const id of featureIds) {
  const le = littleEndianHex(id);
  if (!featureMap.includes(le)) fail(`renderer: feature ${id} has no matching entry in m_RendererFeatureMap (expected ${le})`);
  if (!rendererText.includes(`&${id}`)) fail(`renderer: feature ${id} is referenced but has no serialized block`);
}
const postProcessData = /postProcessData:\s*\{fileID:\s*(\d+)/.exec(rendererText)?.[1];
if (!postProcessData || postProcessData === '0') fail('renderer: postProcessData is null, so post-processing is silently disabled');

const profilePath = join(REPO, 'Assets/_Project/World/Config/StaticVolumeProfile.asset');
const profileText = readFileSync(profilePath, 'utf8');
const blocks = new Set([...profileText.matchAll(/^--- !u!114 &(-?\d+)$/gm)].map((m) => m[1]));
const profileComponents = [...(/components:\s*\n((?:\s*-\s*\{fileID:\s*-?\d+\}\n?)+)/.exec(profileText)?.[1] ?? '').matchAll(/-?\d+/g)]
  .map((m) => m[0]);
if (profileComponents.length === 0) fail('volume profile: no components');
for (const id of profileComponents) {
  if (!blocks.has(id)) fail(`volume profile: component ${id} has no serialized block`);
}

// ---------------------------------------------------------------- 6. shader <-> C# contract
const cityLookText = readFileSync(join(REPO, 'Assets/_Project/World/CityLook.cs'), 'utf8');
const published = new Set([...cityLookText.matchAll(/"(_[A-Za-z0-9]+)"/g)].map((m) => m[1]));
const shaderTexts = shaderFiles.map((f) => stripComments(readFileSync(f, 'utf8'))).join('\n');
const readByShader = new Set([...shaderTexts.matchAll(/_OpenCity[A-Za-z0-9]*/g)].map((m) => m[0]));
const materialProperties = new Set(['_ZenithColor', '_HorizonColor']);
for (const name of readByShader) {
  if (!published.has(name)) fail(`shader reads ${name} but CityLook.cs publishes no such global`);
}
for (const name of published) {
  if (name.startsWith('_OpenCity') && !readByShader.has(name)) fail(`CityLook.cs publishes ${name} but no shader reads it`);
  if (materialProperties.has(name) && !shaderTexts.includes(name)) fail(`CityLook.cs names ${name} but no shader declares it`);
}

// ---------------------------------------------------------------- report
console.log(`look check: Unity ${allowList.unity ?? '?'}, URP ${allowList.urp ?? '?'}${urpRoot ? ` (package tree ${urpRoot})` : ' (package tree not supplied)'}`);
console.log(`guids: ${written.size} written -> ${localCount} in repo .meta, ${packageCount} in the package allow-list`);
console.log(`shaders: ${shaderFiles.length} files, ${passCount} passes, ${includeCount} #include directives, ${new Set(shaderFiles.flatMap((f) => resolveChain(f))).size} distinct included files`);
console.log(`package includes skipped: ${optionalIncludes} optional (platform-only packages absent from the source tree)${uncheckedIncludes ? `, ${uncheckedIncludes} unchecked (no --urp)` : ''}`);

if (problems.length) {
  for (const p of problems) console.error('::error::' + p);
  console.error(`look check failed: ${problems.length} problem(s)`);
  process.exit(1);
}
console.log(`look check ok: ${problems.length} problems`);
