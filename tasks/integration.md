# TASK: First playable — procedural city block, bootstrap scene, HUD

Repo: `M3-mo2/open-city`, branch `feat/first-playable`, base `main`. Vehicle, Character, World and AI are merged.
Read `World/ChunkLoader.cs`, `World/StreamingDirector.cs`, `World/Config/WorldConfig.cs`, `Vehicle/VehicleController.cs`,
`Character/CharacterMotor.cs`, `Character/InputReader.cs` and `AI/TrafficDirector.cs` before writing a line.

Goal: `Assets/_Project/Scenes/Dev.unity` opens, press Play, and you can **walk and drive through a generated city
block** with no downloaded art — geometry is procedural boxes with URP materials. Real art replaces it later
without touching the systems.

You cannot open Unity. Keep everything that can be pure C# pure (layout maths, block generation), and keep the
MonoBehaviours thin. Verify the pure parts with the dotnet shim (`unity-tests-without-unity`), and say explicitly
what needs a Unity pass.

## Deliverables

1. `World/ProceduralCity.cs` — pure C#: given a chunk coordinate, a seed and a `CityLayoutConfig`, produce a
   deterministic block layout: road grid (8-16 m lanes), sidewalks, building footprints (min/max size, no overlaps,
   setback from road), a few open lots, and prop slots (street lights, trees, benches). Same seed + same cell must
   always produce identical output; a different seed must differ. Tests: no footprint overlap, every building is
   inside the cell, road connectivity (every block touches a road), determinism.
2. `World/CityBuilder.cs` (`MonoBehaviour`) — instantiates the layout as meshes: one combined mesh per cell for
   buildings (vertex-coloured or a small material set, `Mesh.CombineMeshes` at build time, GPU instancing for
   repeated props), colliders as `BoxCollider`s (no mesh colliders on WebGL), and returns a `GameObject` the
   `ChunkLoader` can activate. Must not allocate per chunk beyond the mesh data itself, and must free meshes on
   unload (`Object.Destroy` of the mesh, not just the GameObject).
3. `World/CityLayoutConfig.cs` (`ScriptableObject`) — densities, road widths, building height ranges, prop budget,
   palette (4-6 URP Lit materials), and the LOD triangle targets that match `WorldConfig`.
4. `Core/GameBootstrap.cs` (`MonoBehaviour`, in the Editor-free runtime) — wires the scene: creates `Services`,
   registers `WorldClock`, starts `StreamingDirector` with `CityBuilder` as the chunk factory, spawns the player
   (Character) at the centre chunk, spawns one car 15 m away, attaches the chase camera, and starts
   `TrafficDirector` with 8 cars + 24 pedestrians. Fails loudly (one clear error) if a reference is missing.
5. `UI/Hud.cs` — speed (km/h), gear, fps, resident chunk count, and a fuel-less "distance driven" counter; reads
   through `Services`, never touches modules directly. Uses `TextMeshPro` if present, otherwise `OnGUI` fallback —
   no new packages.
6. `Assets/_Project/Scenes/Dev.unity` — a **minimal** scene: one `GameObject` with `GameBootstrap`, a
   `Directional Light`, and nothing else. Author it as YAML text (scene files are plain YAML: one root GameObject,
   one MonoBehaviour reference by GUID). Keep it small; the project must open without "missing script" errors.
7. `docs/FIRST-PLAYABLE.md` — the exact steps a human takes: open the scene, press Play, which keys do what, and
   what the expected view is. Include the known-ugly list (procedural boxes, no textures yet).

## Rules

- Assembly references: `Core` may not reference features; `UI` may reference `Core` only; the bootstrap lives in
  `Core` and is allowed to reference all feature modules **only** through its own asmdef (create
  `OpenCity.Bootstrap` if that is cleaner, and say why in the PR).
- No `Resources.Load`, no scene loading at runtime, no `Task.Run`.
- Generated meshes are destroyed with their chunk; a test must cover the bookkeeping (a counter that returns to 0).
- Finish with the exact line: `=== TASK first-playable END ===`
