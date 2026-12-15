# First playable — procedural city block

What this is: `Assets/_Project/Scenes/Dev.unity` opens, you press Play, and you stand on a generated street corner
inside a 256 m city block built from boxes, with a drivable car 15 m away, placeholder traffic and a HUD. No art is
downloaded; every building, pavement, lamp and tree comes out of `ProceduralCity` + `CityBuilder`.

## Open and play

1. Open the project with Unity **6000.0.32f1** (URP). Let the package manager finish importing.
2. Open `Assets/_Project/Scenes/Dev.unity`. It contains exactly two objects: `GameBootstrap` and `Directional Light`.
3. Press **Play**. `GameBootstrap` creates the rest: player, car, both cameras, city, traffic and HUD.
4. Click once inside the Game view so the mouse is captured for looking around (Esc releases it).

Expected view: you are on an asphalt cross road at the centre of chunk `(8, 8)`. Low-rise blocks of 7-64 m boxes with
five palette colours sit between 4 m pavements, with lamps on the kerb and trees at block corners. Nine chunks are
resident around you, so the street continues past the seams. A red box car sits 9 m ahead on the same road; eight red
boxes and 24 blue capsules ping-pong along the roads and pavements as placeholder traffic.

## Keys

| Key | On foot | In the car |
| --- | --- | --- |
| `W` `A` `S` `D` | walk (camera-relative) | throttle / steer left / brake + reverse / steer right |
| Mouse | look (yaw + pitch) | chase camera follows the car |
| `Left Shift` | sprint | — |
| `Space` | jump | handbrake |
| `E` | enter the car when within 8 m | get out (left of the car) |
| `F1` | toggle the HUD (legacy input backend only) | same |

Driving: hold `W`. The gearbox starts in 1st, upshifts at ~6300 rpm. Hold `S` at a standstill to engage reverse.
The HUD shows km/h, gear (`R`, `N`, `1..6`), rpm, fps, resident chunks, live generated meshes, traffic counts and
distance driven.

## How the city is generated

`ProceduralCity.Generate(cell, seed, config)` is pure: same cell + same seed + same config produces the identical
layout, and the tests pin that fingerprint. Per cell:

1. **Roads** on every block boundary: the cell border (half a band in this cell, half in the neighbour, so seams
   meet) and one cross road through the middle. Band width 14 m, clamped to the 8-16 m range.
2. **Pavements** 4 m on each side of every band; the remaining area is a block. Every block therefore touches a road
   on all four sides.
3. **Lots**: each block is split by seeded binary subdivision on the longer axis, cut between 35% and 65% and snapped
   to 0.5 m, down to 16-34 m lots.
4. **Buildings**: each lot is inset by the 1.5 m setback plus up to 1 m of jitter, skipped if the result is under 7 m,
   and gets a height from 7 to 64 m biased low-rise (`heightBias` 1.7) snapped to 0.5 m. Lots never overlap, so
   footprints never overlap.
5. **Prop slots**: one bench and two trees per block (four on open lots), then kerbside lamps every 30 m along the
   frontage, capped by `propBudget`.

15% of blocks are open lots (trees only). If a cell somehow rolls no buildings, the first block gets one, so a cell is
never empty.

`CityBuilder` turns that data into geometry at load time: one `Mesh.CombineMeshes` pass per cell for buildings (one
submesh per palette band), one for pavements, one for props; a shared unit cube for the road slab. Colliders are
`BoxCollider` only — one ground box plus one per building — never mesh colliders. Every generated mesh is owned by a
`ChunkMeshLedger` and destroyed with the chunk, so the live-mesh counter returns to its pre-load value.

## Tuning

Everything is a field on `CityLayoutConfig` (create via *Assets > Create > OpenCity > City Layout Config*): road width,
pavement width, lot sizes, setback, height range/bias, open-lot chance, prop budget/spacing, palette and LOD triangle
targets. Assign it, plus a `WorldConfig`, a `VehicleConfig`, a `LocomotionConfig` and an `AIConfig`, to the
`GameBootstrap` component to override the runtime defaults. Leave them empty to play the defaults.

World size is 16 x 16 chunks x 256 m = 4 km x 4 km; residency is 1 ring (3x3 = 9 chunks) with the stock
`WorldConfig` streaming budget of 2 ms / 4 operations per frame.

## Known ugly

- Buildings are plain boxes with flat colours: no windows, no facade detail, no textures.
- Pavements are painted flat at 5 cm, with no kerb geometry, so the character never trips on a curb.
- Props are boxes (lamp = post + head, tree = trunk + crown, bench = seat + back), not models.
- Traffic and pedestrians are boxes/capsules moving in straight ping-pong lines; the AI module's lane graph and
  `CarFollower` are not driving them yet, and `TrafficDirector` only ranks their roles.
- No wheels are rendered on the car (the suspension is simulated, the wheels are implicit).
- The HUD is `OnGUI` text: `com.unity.ugui` / TextMeshPro are not in `Packages/manifest.json`, so the shipped path is
  the fallback the brief allows.
- Only 3x3 chunks are resident; distant city is empty rather than impostored.

## Verified without Unity

The layout maths, the mesh bookkeeping and the HUD formatting are covered by
`Assets/_Project/Editor/Tests/PlayableTests.cs`, compiled against a `UnityEngine`/NUnit shim and run with `dotnet`
(22 tests, all passing, including a 600-frame zero-allocation check on `CityBuilder.Update`). What that does **not**
prove — and what needs one Unity pass — is listed in the PR: MonoBehaviour lifecycle, real mesh/serialization output,
the URP material look, physics/CharacterController behaviour, the runtime Input System asset, and the scene opening
without missing scripts.
