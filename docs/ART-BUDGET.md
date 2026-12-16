# Art budget

The hard numbers live in `WorldConfig` and `docs/PERF-BUDGET.md`; this file turns them into a budget a modeller can
work against, and says which ones the generator already spends. Everything below is derived from the shipped
defaults, with the building counts measured from `ProceduralCity.Generate` (seed 7, default `CityLayoutConfig`,
nine 256 m chunks → `64, 64, 64, 64, 32, 48, 64, 64, 64` buildings; max 64, mean 58.7).

## Per chunk

| Metric | Budget | Source |
|---|---|---|
| LOD0 triangles, whole chunk | **42,000** | `WorldConfig.lod0Triangles` |
| LOD1 triangles, whole chunk | **9,500** | `WorldConfig.lod1Triangles` |
| LOD2 triangles, whole chunk | **2,100** | `WorldConfig.lod2Triangles` |
| Impostor | **4** (two quads) | `WorldConfig.impostorTriangles` |
| Triangles for one object | 48,000 | `WorldConfig.triangleBudgetPerObject` |
| Texture set pulled in per chunk | 512 MB | `WorldConfig.textureSetBudgetMB` |
| Payload per chunk, brotli | ≤ 6 MB | `docs/PERF-BUDGET.md` |

What the greybox already spends per chunk (`64` buildings, 4 blocks, 76 props): buildings 768 tris, ground 12,
pavement 192, props ≈ 1,824. **≈ 2.8 k of the 42 k is in use**, so virtually the whole LOD0 budget belongs to art.

## Street detail (crosswalks, kerbs, shopfronts, roof furniture)

Measured on real built chunks, seed 7, default `CityLayoutConfig`, 4×4 cells (`StreetDetailBudgetTests`):

| Category | Per chunk | Derivation |
|---|---|---|
| Crosswalks | **336** | 2 tris per painted stripe, 168 stripes at `blocksPerAxis = 2` |
| Kerbs | **192** | 12 tris per segment, 16 segments per cell (two roads broken at their crossings) |
| Shopfronts | **768** | 12 tris per band, one band per building (64) |
| Roof furniture | **1,212 – 2,268** | 12 tris per box: parapets (4 per tall building) plus 1–2 AC units |
| **Detail total** | **2,748 – 3,564** | 7–8 % of the 42 k LOD0 budget |

Worst chunk in the sample: **6,360 triangles** of 42,000 (15 %), detail included; the largest cell's detail is 3,564.
The cost is bounded by construction, not by a cap: stripes are quads (not boxes), kerbs are cut at every junction, and
roof clutter only lands on buildings above `roofFurnitureMinHeight`. Densities are config values
(`crosswalkStripeWidth`/`Gap`, `curbWidth`, `storefrontDepth`, `roofFurnitureChance`), so a denser city is a data edit.
The detail lives in the LOD0 chunk mesh only; it is the first thing a chunk-level LOD should drop.

## Per building / per façade instance

With the default density, a chunk is 64 buildings worst case:

| Metric | Per building | Derivation |
|---|---|---|
| LOD0 triangles | **≤ 600** | (42,000 − 2,800 procedural) / 64 |
| LOD1 triangles | **≤ 140** | 9,500 / 64, rounded down for the ground/props share |
| LOD2 triangles | **≤ 30** | 2,100 / 64 |
| Impostor | 4 | fixed |
| Materials | **1 per band**, shared | one shared material is what lets SRP Batcher keep the state cost flat |
| Draw calls | **1 per instance** | a modular prefab is its own renderer; batching lowers cost, not call count |

A façade module that is 600 tris at LOD0, 140 at LOD1 and 30 at LOD2 is the shape the budget asks for: a 12-tri box
plus window/trim geometry. Kenney's `building-*.fbx` are 300–1,500 tris; most fit, the largest commercial pieces need
a decimated LOD1.

If a chunk is authored denser than 64 buildings, the allowance scales down, not up: the 42 k chunk ceiling is what
the WebGL frame is sized for.

## Draw calls

`docs/PERF-BUDGET.md` allows **1,200 SRP batches**. Measured plan at the shipped `maxResidentChunks = 12`:

| Contributor | Count |
|---|---|
| Fixed per chunk (ground, pavement, props, combined buildings, crosswalks, kerbs, shopfronts, roof furniture) | 8 × 12 = 96 |
| Façade instances, 64 per chunk | 64 × 12 = 768 |
| Sky, UI, player, traffic | ≈ 40 |
| **Total** | **≈ 904 of 1,200** |

So the ceiling for façade instances is **84 per chunk**: 84 × 12 = 1,008 + 96 fixed + 40 UI/sky/actors = 1,144, inside
1,200. Treat **64 per chunk** as the target (the measured maximum) and 84 as the hard stop; `CityBuilder` draws one
instance per building, so this is a density argument, not a code one.

## Texture memory

| Item | Budget |
|---|---|
| Total texture VRAM in a frame | ≤ 700 MB (`docs/PERF-BUDGET.md`) |
| Per chunk pull-in ceiling | 512 MB (`WorldConfig.textureSetBudgetMB`) |
| Façade atlas per band | 1024 × 1024, DXT1 + mips ≈ **0.7 MB** |
| Five band atlases, shared by every chunk | ≈ **3.4 MB** |
| HDRI skybox | 2048 cubemap DXT1 + mips ≈ **3 MB** |
| Vehicles (one 512 atlas) | ≈ 0.2 MB |

Façades are cheap **only if the atlases are shared**: the palette materials are shared assets, so 12 resident chunks
reference the same five atlases. A per-chunk atlas copy would multiply 3.4 MB by 12 and is the failure mode this
budget exists to prevent.

### What the committed art actually costs

`Assets/Resources/OpenCity/Textures` is loaded once, by `ArtCatalog`, at boot — there is no per-chunk texture cost and
no streaming (WebGL has none). At the import settings in `tools/art-manifest.json` (1024 max, DXT, mips on):

| Set | Colour (DXT1) | Normal (DXT5) | Roughness (DXT1) | VRAM |
|---|---|---|---|---|
| asphalt | 0.7 MB | 1.4 MB | 0.7 MB | 2.8 MB |
| concrete | 0.7 MB | 1.4 MB | 0.7 MB | 2.8 MB |
| brick | 0.7 MB | 1.4 MB | 0.7 MB | 2.8 MB |
| glass | 0.7 MB | 1.4 MB | 0.7 MB | 2.8 MB |
| two Kenney colour atlases (512² DXT1) | | | | 0.4 MB |
| **Total resident** | | | | **≈ 11.6 MB** |

11.6 MB of a 700 MB frame budget, flat, because every material in the city references these twelve textures: one
material per band, per surface slot and builder, never per chunk. The roughness maps are committed but only the
surface's constant smoothness is applied today (URP Lit reads smoothness from a packed mask channel, not from a
grayscale map); the day a packed albedo-alpha ships they are already here.

Download cost: the 41 committed files are 15.0 MB raw. JPEGs and FBX do not compress much further under brotli, so the
initial download grows by roughly the same 15 MB — inside the 40 MB initial-download budget, and it is the whole art
set for the whole city.


## LOD distances (already in `WorldConfig`)

| Level | From | To | Triangle target per building |
|---|---|---|---|
| LOD0 | 0 m | 60 m | ≤ 600 |
| LOD1 | 60 m | 140 m | ≤ 140 |
| LOD2 | 140 m | 400 m | ≤ 30 |
| Impostor | 400 m | 900 m | 4 (billboard) |
| Culled | 900 m | — | 0 |

`minScreenCoverage = 0.0004` culls a small object earlier than 900 m: a 10 m façade at 300 m covers 0.0009 of the
screen and survives; a 2 m lamp does not. `CityBuilder` writes no `LODGroup` itself — an imported `facade_*` prefab
must carry one with those three levels, otherwise it draws LOD0 at 900 m and blows the triangle budget.

## Download / build size

| Item | Budget |
|---|---|
| Initial download, brotli | ≤ 40 MB |
| Whole build | ≤ 250 MB raw, ≤ 90 MB brotli |
| Chunk payload, brotli | ≤ 6 MB |

For scale: all four pinned packs are **13.6 MB** compressed in total (Kenney zips 4.1 + 3.0 + 4.8 MB, 1k HDR 1.6 MB).
Importing only the façade FBXs and five atlases keeps the shipped art well inside the 40 MB initial download.

## What only Unity can measure

The triangle and texture figures above are budgets, not measurements: `.fbx` triangle counts are only known after
import, and the importer decides the final vertex layout, atlas size and compression. CI's headless scene-statistics
test and the editor profiler are the only places these numbers become facts. Nothing in this repo asserts them today.
