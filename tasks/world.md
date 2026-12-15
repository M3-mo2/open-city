# TASK: World module (chunk streaming, LOD/impostors, time of day)

Repo: `M3-mo2/open-city`, branch `feat/world`, base `main` (Vehicle and Character are already merged -
`Assets/_Project/Vehicle`, `Assets/_Project/Character` exist; do not touch them).

Target: `Assets/_Project/World/`, config in `Assets/_Project/World/Config/`, tests in
`Assets/_Project/Editor/Tests/WorldTests.cs`.

You cannot open Unity. Keep every decision in plain C# so EditMode tests cover it without a scene: the chunk grid
maths, the residency policy, the LOD selection and the per-frame budget scheduler must all be testable.

## Deliverables

1. `WorldConfig.cs` (`ScriptableObject`): chunk size (default 256 m), world chunks per axis (16), residency radius
   (1 = 3x3), impostor radius (2), load budget ms per frame (2.0), unload hysteresis, LOD distances (0/60/140 m),
   impostor distance (400 m), texture set budget MB, max resident chunks (12).
2. `ChunkGrid.cs` — pure C#: world <-> chunk coordinate conversion, chunk id (stable, order-independent), the
   neighbourhood for a position (ring order by distance), and world bounds clamping. Tests must cover negative
   coordinates (this is where naive code breaks).
3. `ChunkState.cs` + `StreamingDirector.cs` — the residency policy as a pure state machine per chunk:
   `Unloaded -> Queued -> Loading -> Resident -> Evicting -> Unloaded`, with hysteresis so a player on a chunk
   border cannot thrash. It takes (desired set, in-flight, budget) and returns the operations for this frame.
   Tests: border oscillation produces zero load/unload churn; the budget caps operations per frame; a failed load
   returns the chunk to `Unloaded` and is retried with backoff.
4. `LodSelector.cs` — pure C#: given distance, screen coverage and config, return `LOD0/1/2/Impostor/Culled`, with
   the triangle budget respected (sum of selected LOD triangle counts <= budget). Tests for the boundaries.
5. `ChunkLoader.cs` (`MonoBehaviour`) — executes the director's operations through `Addressables`
   (`AssetReference` per chunk), sliced by the per-frame budget, with `AddComponent`-free activation (activate the
   loaded prefab instance), and no allocation in `Update`.
6. `TimeOfDay.cs` — sun rotation, colour/INTENSITY ramp from an `AnimationCurve` pair, ambient tint, and
   `WorldClock` (`OpenCity.Core`) driven; exposes `NormalizedTime`. Tests for the ramp at 0, 0.25, 0.5, 0.75.
7. `SpawnPoint.cs` — a marker component with a type (traffic lane, pedestrian, parked car) and a facing, plus
   `SpawnRegistry` that returns points by type within a radius, sorted by distance — pure C# over a list of
   positions so it is testable.
8. `docs/STREAMING.md` — how a district is authored: chunk prefab naming, Addressables group layout, LOD group
   setup, impostor bake steps, lightmap/occlusion bake per chunk, and the numbers that must match `WorldConfig`.

## Rules

- Assembly `OpenCity.World` may reference only `OpenCity.Core` (add `Unity.Addressables` if `AssetReference` needs
  it, and say so in the PR).
- No `Resources.Load`, no `SceneManager.LoadScene` at runtime, no `Task.Run`, no threads: WebGL is single-threaded.
- Zero allocations in `Update` (cached lists, reused buffers).
- One-line `<summary>` per public type explaining WHY it exists.
- Finish with the exact line: `=== TASK world END ===`
