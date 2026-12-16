# Asset pipeline

The city ships as code, not as art. Third-party models are **pinned but not committed**: `tools/assets.json` records the
URL, licence and sha256 of every pack, and `tools/fetch-assets.mjs` restores them into `Assets/ThirdParty/` on demand.

```
tools/assets.json          manifest: name, role, landing page, direct URL, licence, sha256, bytes
tools/fetch-assets.mjs     resolves -> downloads -> verifies sha256 -> unpacks -> writes SOURCES.md
tools/check-assets.mjs     CI gate: every entry is pinned and on the licence allow-list
tools/check-guids.mjs      Unity identity: no duplicate .meta GUIDs, no orphan metas
Assets/ThirdParty/         gitignored except SOURCES.md and *.meta
docs/ART-BUDGET.md         the numbers the art has to hit
```

## Packs and roles

| Role | Pack | What to import | Licence |
|---|---|---|---|
| Building façades | **Kenney City Kit (Commercial)** — `kenney-city-kit-commercial` | `Models/FBX format/building-*.fbx` | CC0 1.0 |
| Low-rise façades, kerbs, props | **Kenney City Kit (Suburban)** — `kenney-city-kit-suburban` | `Models/FBX format/building-type-*.fbx`, `fence*`, `path*` | CC0 1.0 |
| Vehicles | **Kenney Car Kit** — `kenney-car-kit` | `Models/FBX format/*.fbx` (sedan, van, truck, bus) | CC0 1.0 |
| Props (benches, lamps, trees) | both Kenney city kits | `Models/FBX format/*.fbx` non-building pieces | CC0 1.0 |
| Skybox / HDRI | **Poly Haven** — `kloofendal_48d_partly_cloudy` 1k HDR | `kloofendal_48d_partly_cloudy_1k.hdr` | CC0 1.0 |

All four are fetched and verified; sizes and hashes are in `Assets/ThirdParty/SOURCES.md` (generated).

**Quaternius is CC0 too** ([licence page](https://quaternius.com/license.html) — "a library of hundreds of free Low Poly
3D Models, using the CC0 License") but its packs are distributed through itch.io and Google Drive folders. `itch.io`
is unreachable from the build box (TCP timeouts on both address families) and a Drive *folder* is not a pinned file,
so there is no manifest entry for it. Adding one later means: download the pack, put the **file** URL in
`tools/assets.json` with its sha256, and re-run the fetcher. Until then the city is happy without it.

## Running the fetcher

```bash
node tools/fetch-assets.mjs                 # every pack
node tools/fetch-assets.mjs --only kenney-car-kit
node tools/fetch-assets.mjs --check         # verify cache + Assets/ThirdParty, download nothing
node tools/fetch-assets.mjs --list          # print the manifest
```

- Archives land in `$OPEN_CITY_ASSET_CACHE` (default `~/work/oc-assets-cache`), **never in the repo**, then unpack to
  `Assets/ThirdParty/<pack-id>/`.
- A sha256 mismatch deletes the partial file and exits non-zero before anything is unpacked. A URL that 404s is not a
  mismatch — the message says which layer failed.
- Kenney mints a signed link per request and rejects a request with no `referer`; the pinned URLs therefore expire
  (the `expires=` epoch is in each entry). The fetcher tries the pinned URL first and re-mints a fresh one from the
  public `/download-link/` endpoint when it has expired. kenney.nl also rate-limits: a burst of downloads starts
  answering 403/404 for a while. Wait, or use `--check` against the cache — the hash is the identity, not the URL.

## Import settings

### Façades (`building-*.fbx` → `Assets/_Project/World/Facades/`)

| Setting | Value | Why |
|---|---|---|
| Scale Factor / Convert Units | 1 / on | Kenney is authored at 1 unit = 1 m; any other factor breaks the module grid |
| Mesh Compression | Medium | WebGL download and memory, visually lossless at these poly counts |
| Read/Write Enabled | **off** | halves mesh memory; nothing here is edited at runtime |
| Optimize Mesh / Weld Vertices | on | fewer vertices, same silhouette |
| Generate Colliders | **off** | the builder owns collision: one `BoxCollider` per building, never a `MeshCollider` |
| Normals | Import, Tangents: none | URP Lit with no normal map does not need tangents; saves 8 B/vertex |
| Materials | Import via **Material Description → Use External Materials (Legacy)**, then assign the band material | keeps one material per band, so draw calls batch |
| Pivot | base centre (edit the FBX pivot once, save the prefab) | the builder scales a module cube from the ground up |
| LODs | `LOD0` full, `LOD1` ≈ 25 % tris, `LOD2` ≈ 5 %, cull by `WorldConfig` distances | see `docs/ART-BUDGET.md` |

Prefabs are saved under `Assets/_Project/World/Facades/facade_<variant>.prefab`.

### Vehicles (`car-kit` → `Assets/_Project/Vehicle/Models/`)

Scale 1, read/write **off**, generate colliders **off** (a `BoxCollider` per wheel/body is added by the vehicle rig),
forward axis **+Z**, origin at the contact patch, LOD group at 0–40–120 m.

### Props (`bench`, `lamp`, `tree` from the city kits)

Scale 1, pivot at the base, static batching on, no colliders (props are decorative; the pavement carries collision).

### HDRI skybox (`*.hdr` → `Assets/_Project/Settings/Sky/`)

- Texture Type **Default**, Shape **2D**, **sRGB on**, Max Size **2048**, Compression **Automatic**.
- In URP use the HDR as the skybox cubemap source (Lighting → Environment → Skybox Material → `Skybox/Cubemap`), and
  set the same texture as the reflection source at **128 px** — reflection res + sky res are separate budgets.
- WebGL: 2048 cubemap at DXT1 is ~3 MB with mips. 1k source is the shipping size; 4k/8k HDRIs exceed the texture
  budget on their own.

### Textures (all roles)

Unity's WebGL build target has no ASTC; the build uses **DXT (BC1/BC3)**, which every WebGL 2 browser decodes.

| Map | Compression | Max size |
|---|---|---|
| Albedo / emissive (opaque) | DXT1 (Compressed, quality Normal) | 1024 |
| Albedo with alpha, masks | DXT5 | 1024 |
| Normal | DXT5 (or none) | 1024 |
| Façade atlas (one per band) | DXT1, **one atlas per band** | 1024 |
| HDRI / skybox | DXT1 cubemap | 2048 |

Mipmaps on, aniso 1, "Read/Write" off, "Streaming" off (WebGL has no disk streaming).

## Naming convention the generator expects

`CityBuilder` does not look up meshes by name; it looks up **prefab references in the palette**. The names are the
contract between the art drop and the palette, and the palette is what the builder reads:

```
Assets/_Project/World/Facades/
  facade_a.prefab    band 0  (lowest, 7–16 m)
  facade_b.prefab    band 1
  facade_c.prefab    band 2
  facade_d.prefab    band 3
  facade_e.prefab    band 4  (towers)
```

- One prefab = one **module**: a cube of `moduleSize` metres (default 1 m), pivot at the base centre, front facing
  +Z. The builder scales it to `(width / moduleSize, height / moduleSize, depth / moduleSize)`.
- Variants per band are allowed (`facade_a`, `facade_a2`, …) and are picked deterministically:
  building *n* of a band gets `prefabs[n % count]`, so a replayed seed always draws the same street.
- Band index = `CityLayoutConfig.palette` index = `CityBuilding.MaterialIndex`. A band with no prefab keeps its box.
- Props/vehicles keep their own names (`prop_bench`, `vehicle_sedan`); nothing in `CityBuilder` reads them yet.

## Turning façades on

1. `node tools/fetch-assets.mjs` (art lands in `Assets/ThirdParty/`, gitignored).
2. Import the chosen FBXs with the settings above, make `facade_*` prefabs.
3. Drop them into `Assets/_Project/World/Config/FacadePalette.asset` → `bands[i].facades`.
4. `Scenes/Dev.unity` already points `GameBootstrap.m_FacadePalette` at that asset, and the bootstrap hands it to
   `CityBuilder.Bind(world, layout, palette, focus, seed)`.

`FacadePalette.asset` ships with `useModularFacades: 1` and **five empty bands**, which is the shipped state: the
switch is on but there is no art, so every band falls back to the box mesh and the greybox build is byte-identical to
before. `CityBuilder.UsingModularFacades` reports `false` until a band actually carries a prefab.

## What still needs a Unity pass

Nothing here can be confirmed without the editor: the import settings above are instructions to an importer that is
not present on the build box. In particular, **import scale/pivot, the generated prefab hierarchy, LOD group wiring,
material assignment and actual texture compression** are only verified when Unity imports the pack. The SHA-256
guarantees the *bytes* are the ones reviewed; it says nothing about what Unity makes of them.
