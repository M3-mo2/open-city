# Streaming a district

How a district gets from the art folder into a running city, and the numbers that must agree with
`Assets/_Project/World/Config/WorldConfig.asset`. The config is the source of truth: nothing below is a constant in
code, and every table here has a test that reads the same asset.

## The grid

The map is a finite rectangle of 256 m cells, 16 per axis, so 4096 m square. Cell `(x, z)` covers
`[x * 256, (x+1) * 256)` on both axes, **including the negative side**: `ChunkGrid.WorldToChunk` floors, so a point at
-0.1 m lands in cell -1, not 0. A cast to `int` is the bug this rule exists to prevent — it folds the west and south
edges of the map onto the centre and the EditMode tests fail immediately (`ChunkGridTests`).

Cell ids are `((x & 0xFFFF) << 16) | (z & 0xFFFF)`, a pure function of the coordinate: stable across runs, order
independent, and unique inside ±32767 cells. Everything the loader keys (handles, instances, records) uses that id, so
nothing has to recompute a division in the hot path.

| Value | Default | Where |
|---|---|---|
| Chunk size | 256 m | `chunkSize` |
| Chunks per axis | 16 | `chunksPerAxis` |
| World size | 4096 m | derived |
| Residency radius | 1 (3x3 = 9 chunks) | `residencyRadius` |
| Impostor radius | 2 (5x5) | `impostorRadius` |
| Max resident chunks | 12 | `maxResidentChunks` |

12 = the 3x3 that is always wanted plus three chunks of the previous column still inside the hysteresis band. The
director counts residents **plus** queued and loading chunks against that ceiling, so the cap holds on the frame the
player crosses a border, not two seconds later.

## Naming and Addressables layout

```
Assets/_Project/World/Chunks/
  Chunk_3_-2.prefab                      one prefab per cell, named Chunk_{x}_{z}
  Shared/                                materials, atlases, impostor atlas cells

Addressables groups:
  OC_Chunks_Core        Chunk_*.prefab (every cell that exists)
  OC_Chunks_Shared      materials, atlases, terrain layers
  OC_Chunks_Impostors   impostor atlas pages, one per 4x4 block of cells
```

- The prefab **address** is `chunk_{x}_{z}` (lower case, underscores). The loader never builds an address at runtime;
  `ChunkLoader` holds `ChunkAddress` rows (`x`, `z`, `AssetReferenceGameObject`) wired in the inspector or by the
  builder script, sorted by id at `Awake` and searched by binary search. A typo'd address is therefore a visible
  missing row, not a silent hole in the city.
- One prefab per cell, one root object, everything else a child. The root sits at the **chunk centre**
  (`ChunkGrid.ChunkCentre`), so the prefab's contents are authored around (0,0,0) and the loader places the instance.
- No `Resources.Load`, no `SceneManager.LoadScene` at runtime: a district is a prefab, addressed, instantiated and
  released. WebGL pays for every scene load in memory and load time.
- `AssetReferenceGameObject.InstantiateAsync(position, rotation, parent)` is the load; `Addressables.ReleaseInstance`
  is the unload. The prefab ships **inactive** — the loader calls `SetActive(true)` once the handle completes, which is
  what "loaded" means. No `AddComponent`, no runtime component wiring.

## The residency table

`StreamingDirector` is a pure state machine: it takes the wanted set, the budget and the in-flight count, and emits
`StreamOperation`s. `ChunkLoader` executes them. Nothing in the policy touches a Unity object.

| State | Meaning | Leaves on | Goes to |
|---|---|---|---|
| `Unloaded` | nothing in memory | wanted and retry timer expired | `Queued` |
| `Queued` | wanted, waiting for a slot or budget | a slot is free | `Loading` |
| `Queued` | | stops being wanted | `Unloaded` (free, no I/O) |
| `Loading` | Addressables handle in flight | handle succeeded | `Resident` |
| `Loading` | | handle failed | `Unloaded` + backoff |
| `Resident` | instance active | outside keep band past the dwell timer | `Evicting` |
| `Resident` | | ceiling threatened | `Evicting` (farthest first) |
| `Evicting` | release issued | release confirmed | `Unloaded` |
| `Evicting` | | re-wanted while releasing | `Unloaded`, then reloads |

**Hysteresis has two independent lines of defence**, and both are tested:

1. *Distance*: a resident chunk is kept until it is more than `residencyRadius + unloadHysteresisChunks` rings from
   the player (2 rings by default). A player oscillating on a border never leaves that band, so nothing is evicted.
2. *Time*: a chunk outside the band must stay outside for `unloadHysteresisSeconds` (1.5 s) before eviction starts.

`StreamingDirectorTests.BorderOscillationProducesNoLoadUnloadChurn` runs 600 frames of a player stepping back and
forth across a border and asserts **zero** load and unload operations. `WithoutHysteresisTheSameOscillationThrashes`
turns both mechanisms off and asserts the churn appears, so the first test cannot pass vacuously.

Memory pressure overrides both: when residents + in-flight + queued exceed `maxResidentChunks`, the farthest unwanted
chunk is released immediately, band or not. No hysteresis is worth running out of memory.

## Budget

`loadBudgetMsPerFrame` (2 ms) plus `maxOperationsPerFrame` (4) with `maxConcurrentLoads` (2). Cost is modelled, not
measured: a load is `estimatedChunkLoadMs` (0.9 ms), a release `estimatedChunkUnloadMs` (0.15 ms). The model is what
makes the budget testable in EditMode — a wall clock cannot be asserted — and the dispatcher measures real wall time
only as a diagnostic. A 2 ms frame therefore dispatches two loads, never three.

Loads are dispatched nearest ring first; evictions farthest first. `ChunkLoader` polls completed handles *before*
ticking the director, so a slot freed this frame is reused this frame.

Failures: a failed handle returns the chunk to `Unloaded` and doubles the retry delay from `retryBaseDelaySeconds`
(0.5 s) up to `retryMaxDelaySeconds` (8 s). A chunk is never dropped for good because of one bad frame.

## LOD groups

Inside a chunk prefab, each building block is a `LODGroup` with four levels and no cross-fade (WebGL cannot afford it):

| Level | Screen | Distance | Triangles |
|---|---|---|---|
| LOD0 | full mesh | < 60 m | 42 000 |
| LOD1 | mid mesh | 60–140 m | 9 500 |
| LOD2 | decimated | 140–400 m | 2 100 |
| Impostor | billboard, 2 quads | 400–900 m | 4 |
| Culled | not drawn | > 900 m or coverage < 0.0004 | 0 |

`LodSelector.Select(distance, coverage)` is the same decision in code, and `SelectWithinBudget` is the ceiling: a level
whose triangle count exceeds `triangleBudgetPerObject` is stepped coarser until it fits. The thresholds are half-open
(`< 60` is LOD0, `60` is LOD1) and the tests pin every boundary plus the invariant that the selected level never
overshoots its budget.

LOD0 casts shadows; LOD1 casts into the first cascade only; LOD2 and impostors do not cast. Colliders live on LOD0's
renderer only and are disabled when the chunk drops below LOD1.

## Impostor bake

1. Place the chunk prefab in `Assets/_Project/World/Chunks/Bake/` and run the impostor bake (an editor tool that
   ships with the first district) against the chunk's grid coordinate.
2. Bake 8 views on a hemisphere (22.5° apart, plus one top view), 512² per cell, into the atlas page for that 4x4 block.
3. Normals and AO are baked into the same page (RGB = albedo, A = AO); lighting is applied at runtime from the sun
   colour ramp, or the skyline goes flat at dusk.
4. Store the page reference on the chunk prefab's impostor LOD so releasing the chunk releases the page with it.
5. `ChunkLoader.ImpostorRing` lists the cells the current position needs atlas coverage for (5x5 by default); the bake
   job asserts every cell in that ring has a page before a build is allowed to pass.

## Lightmaps and occlusion per chunk

- One lightmap per chunk, 1024² for a full cell, 512² for a partial one; baked in the chunk scene, shipped inside the
  prefab's `LightingData` asset. Never one lightmap for the whole city: 16x16 cells at 1024² would blow the 700 MB
  VRAM budget on its own.
- Baked GI only. No realtime GI, no SSAO on integrated GPUs, one directional light.
- Occlusion: bake per chunk with the four neighbour cells visible, then crop to the cell. Baking with only the cell
  visible produces holes at the seams when the neighbours stream in.
- Reflection probes: one per cell, box-projected, resolution 128, blended. Static reflection probe on the district
  boundary only if the seam is visible.

## Checklist before a district goes in

- [ ] Every cell in the district has `Chunk_{x}_{z}.prefab` and a `ChunkAddress` row; ids round-trip through
      `ChunkCoord.FromId`.
- [ ] Cells at x=0 or z=0 tested: the west and south edges are where negative-coordinate bugs show.
- [ ] Prefab ships inactive, root at origin, no scripts beyond `SpawnPoint` markers.
- [ ] LODGroup thresholds match the table above; triangle counts measured, not estimated.
- [ ] Lightmap and occlusion baked with neighbours visible.
- [ ] Impostor atlas page baked and referenced.
- [ ] Chunk payload <= 6 MB brotli, texture set <= 512 MB per chunk (`textureSetBudgetMB`).
- [ ] `OpenCity.Editor.Tests.WorldTests` green.
