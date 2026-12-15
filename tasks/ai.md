# TASK: AI module (traffic + pedestrians on a budget)

Repo: `M3-mo2/open-city`, branch `feat/ai`, base `main`. `World`, `Vehicle` and `Character` are merged: read
`World/SpawnPoint.cs`, `World/Config/WorldConfig.cs` and `Vehicle/VehicleConfig.cs` so the AI consumes their APIs
instead of inventing new ones. Do not modify those modules.

Target: `Assets/_Project/AI/`, config in `Assets/_Project/AI/Config/`, tests in
`Assets/_Project/Editor/Tests/AITests.cs`.

You cannot open Unity. Keep the decisions in plain C#: lane graph maths, spacing/car-following, pedestrian paths,
and the simulation budget must all be testable without a scene.

## Deliverables

1. `AIConfig.cs` (`ScriptableObject`): max simulated vehicles (8), max kinematic vehicles (24), max pedestrians
   (24), spawn radius (120 m), despawn radius (180 m), spawn/despawn hysteresis, lane speed limits, safe headway
   (seconds), braking deceleration, look-ahead distance, pedestrian walk speed range, crossing wait time, and the
   per-frame AI budget in ms (0.5).
2. `LaneGraph.cs` — nodes, directed lane segments (with length, curvature estimate, speed limit, lane id), and a
   router that walks the graph forward. Pure C#; tests cover a 4-way junction, a one-way loop, and a dead end
   (must return "stop", not a U-turn on a one-way lane).
3. `CarFollower.cs` — pure C# per-vehicle longitudinal controller: desired speed from the lane + curvature,
   IDM-style (Intelligent Driver Model) gap control against the leader, hard stop at the segment end if the next
   segment cannot be entered. Tests: no rear-end collision in a 60 s platoon simulation; smooth deceleration when
   the leader brakes; deadlock-free at a junction with a stop rule.
4. `TrafficSimulator.cs` — owns the pool: full-simulation set (<=8) chosen by distance to the camera, kinematic
   "visual" set (<=24) that only plays a pre-baked motion, spawn/despawn with hysteresis against `SpawnRegistry`.
   The selection logic is pure C# and testable (given distances, which ids are full/kinematic/despawned).
5. `PedestrianAgent.cs` — pure C# path walker with pause-at-crossing, avoid-others radius, and a hard cap on
   steering change per second (so it never jitters).
6. `TrafficLight.cs` + `Junction.cs` — a group-based signal cycle with per-approach phases, all-red clearance,
   and a queue-aware extension (a junction does not switch if the exit is blocked). Pure state machine, testable.
7. `docs/TRAFFIC.md` — how a designer authors lanes on a chunk: node placement rules, lane width vs `VehicleConfig`
   track width, junction authoring, and the numbers that must match `AIConfig`/`WorldConfig`.
8. `EditMode tests` — platoon safety, junction deadlock, signal cycle with clearance, spawn/despawn hysteresis
   (camera oscillating on the radius boundary must produce zero churn, with a control test that shows churn when
   hysteresis is off), budget slicing, one-way routing.

## Rules

- Assembly `OpenCity.AI` may reference `OpenCity.Core` and `OpenCity.World` only.
- No `NavMeshAgent` (no baked navmesh on WebGL chunks for pedestrians in this milestone): pure C# paths.
- Zero allocations in `Update`; pooled arrays, cached comparisons.
- One-line `<summary>` per public type explaining WHY.
- Finish with the exact line: `=== TASK ai END ===`
