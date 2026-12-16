# Asset pipeline

The city ships as code, not as art. Third-party models are **pinned but not committed**: `tools/assets.json` records the
URL, licence and sha256 of every pack, and `tools/fetch-assets.mjs` restores them into `Assets/ThirdParty/` on demand.

## Committed art: `tools/art-manifest.json`

`feat/real-art` adds a second, stricter pipeline for the assets the game actually renders. These **are committed**,
because CI has no asset download step and Unity must import them:

```
tools/art-manifest.json   12 packs / 41 files: source page, exact URL, licence, sha256 of the download,
                          a sha256 + byte size + triangle count for every file that lands, and the importer settings
tools/fetch-art.mjs       downloads -> verifies the archive hash -> extracts the pinned members -> verifies each one
Assets/Resources/OpenCity/  the committed binaries (15.0 MB, all CC0 1.0)
  Buildings/band0..4/     facade_band<N>_<a|b|c>.fbx   — one folder per CityLayoutConfig band
  Vehicles/               car_sedan, car_van, car_hatchback, car_truck
  Characters/             character_medium (skinned), character_idle, character_run (motion takes)
  Props/                  prop_bench, prop_bin, prop_planter, prop_tree_large, prop_tree_small
  Textures/               {asphalt,concrete,brick,glass}_{color,normal,roughness}.jpg + both colormaps
  LICENSES/               the License.txt each pack ships, verbatim
```

`node tools/fetch-art.mjs --check` verifies every committed file against its pinned hash and downloads nothing — that is
the reviewable statement of what is in the repository. The full fetch only exists for restoring a checkout whose
`Assets/Resources/OpenCity` was deleted.

The repository commits the raw downloads and **no `.meta` files**; `Editor/ArtImportSettings.cs` is an
`AssetPostprocessor` that applies the manifest's importer settings to everything under `Assets/Resources/OpenCity` on
import — normal maps become `NormalMap` with sRGB off, roughness becomes linear colour data, colormaps stay 512 sRGB,
and every FBX imports with `materialImportMode: None`, no colliders, read/write off and (for the character pack) a
generic rig with its clips. That runs on CI's first import of a fresh clone, which is the only place it can run.

| Pack | Licence | Committed |
|---|---|---|
| Kenney City Kit (Commercial) 2.1 | CC0 1.0 | 15 façade models + colour atlas |
| Kenney City Kit (Suburban) 2.0 | CC0 1.0 | 2 trees + planter + colour atlas |
| Kenney Car Kit 3.1 | CC0 1.0 | sedan, van, hatchback, truck |
| Kenney Animated Characters 2.1 | CC0 1.0 | character + idle/run clips |
| Kenney Furniture Kit 2.0 | CC0 1.0 | bench, bin |
| ambientCG Asphalt015 / Concrete048 / Bricks060 / Facade001 | CC0 1.0 | 3 maps each (colour, normal GL, roughness) |

Every licence string was read on the pack page (`Download this package (N assets) for free, CC0 licensed!`) and in the
archive's own `License.txt`; ambientCG's licence page states "All ambientCG assets are provided under the Creative
Commons CC0 1.0 Universal License." The Kenney character/furniture files come from the public `ETdoFresh/kenney.nl`
mirror pinned to a commit, because kenney.nl answers 403 to this build box and its download endpoint returns an error
page; the bytes carry the pack's own CC0 License.txt.

## How the art reaches the scene

`World/ArtCatalog.cs` reads `Assets/Resources/OpenCity` **once** at bootstrap (`Resources.LoadAll`, one call per
folder) and exposes façades by band, a car, a character + clips, props and the four PBR sets. Nothing in `Update` calls
`Resources.Load`; `ArtCatalogTests.BuildingChunksIssuesNoFurtherResourceLoads` pins that with the load counter.

- `ModularFacadePalette.FromCatalog(template, catalog)` copies the shipped palette and fills its bands (**the asset is
  never written to**), so `CityBuilder` draws one model per building through the switch that already existed. A band
  with no models keeps its procedural box.
- `GameBootstrap` hands the catalog to `CityBuilder.Bind(..., art)`, replaces the player capsule and the car cube with
  the downloaded models, and attaches `Character/CharacterClipPlayer` (a PlayableGraph blend of idle/run, no
  AnimatorController asset needed) when clips are present.
- `CityBuilder` builds URP Lit materials from the PBR sets and swaps them into the pavement, kerb, roof and storefront
  slots — the ground keeps `OpenCity/Asphalt` (it paints the lane markings) and the box buildings keep
  `OpenCity/Facade` (it paints their windows). With no catalog bound, every material is exactly what the config
  supplies, which is what keeps the existing look tests green.

## Band mix and triangles

Measured on real models (GLB twins of the committed FBX, see the manifest's `triangles`), with the centre chunk of
`seed 7` holding **26 / 16 / 15 / 7 / 0** buildings in bands 0-4:

| Band | Models (tris) | Chunk cost |
|---|---|---|
| 0 | low-detail a/c (188/142) + building-d (1100) | 11,770 |
| 1 | low-detail e/g (96/200) + building-c (1195) | 7,551 |
| 2 | low-detail h/i/j (378/152/188) | 3,590 |
| 3 | building a/b/h (1252/1276/1512) | 9,332 |
| 4 | skyscraper a/e/d (1292/1156/1892) | 0 here, ~1.4 k each |
| **Buildings** | | **32,243** |
| Detail + props + ground | | ≈ 4,600 |
| **Chunk total** | | **≈ 36,800 of 42,000** |

The dense bands carry the low-detail variants because 57 of 64 buildings live there: a chunk of all-detailed Kenney
buildings is ~77 k triangles, almost twice the ceiling. Bands 3-4 use the detailed models and skyscrapers, which is
where a chunk only holds a handful of buildings.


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
| Materials | Material Creation Mode **None**; assign the band material on the prefab | keeps one material per band, so draw calls batch |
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

## Turning façades on (the older, manual path)

The committed catalog above is the shipping path. This section still describes the by-hand flow for a pack that is
not in `tools/art-manifest.json`:

1. `node tools/fetch-assets.mjs` (art lands in `Assets/ThirdParty/`, gitignored).
2. Import the chosen FBXs with the settings above, make `facade_*` prefabs.
3. Drop them into `Assets/_Project/World/Config/FacadePalette.asset` → `bands[i].facades`.
4. `Scenes/Dev.unity` already points `GameBootstrap.m_FacadePalette` at that asset, and the bootstrap hands it to
   `CityBuilder.Bind(world, layout, palette, focus, seed)`; with a catalog present the bootstrap fills a **copy** of
   that asset instead, so hand-placed prefabs and downloaded models never fight over the same bands.

`FacadePalette.asset` ships with `useModularFacades: 1` and **five empty bands**, which is the shipped state: the
switch is on but there is no art, so every band falls back to the box mesh and the greybox build is byte-identical to
before. `CityBuilder.UsingModularFacades` reports `false` until a band actually carries a prefab.

## What still needs a Unity pass

Nothing here can be confirmed without the editor: the import settings above are instructions to an importer that is
not present on the build box. In particular, **import scale/pivot, the generated prefab hierarchy, LOD group wiring,
material assignment and actual texture compression** are only verified when Unity imports the pack. The SHA-256
guarantees the *bytes* are the ones reviewed; it says nothing about what Unity makes of them.

For the committed art the list is narrower, because the catalog normalises models by measured bounds and the
postprocessor applies the settings: CI must still confirm that the FBX import scale/rotation is sane, that the
postprocessor ran (a normal map whose importer is still `Default` shows as a blue tint on a wall), that the character's
clips are found by name, that `AnimationClipPlayable` drives the rig, and that a prefab instantiation per building does
not push the frame over the draw-call budget.
