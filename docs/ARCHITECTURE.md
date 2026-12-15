# Architecture

The project is a set of **modules with hard boundaries** (Unity assembly definitions). A module may only reference
Core, never another feature module — features talk through Core's interfaces and events. That is what keeps a city
game scalable while several people (or agents) work in parallel.

```
Core  <--  World, Vehicle, Character, AI, UI          (no feature-to-feature references)
```

| Module | Owns | Must not |
|---|---|---|
| `OpenCity.Core` | bootstrap, service registry, event bus, save/load, time source, pooling, addressable loading facade | contain gameplay rules |
| `OpenCity.World` | chunk grid + streaming, LOD groups, impostors, time of day, weather, spawn points | know about vehicles or the player |
| `OpenCity.Vehicle` | raycast vehicle physics, tyre model, gearbox, engine audio hooks, camera rig | reference Character or AI |
| `OpenCity.Character` | locomotion state machine, animation layers, foot/hand IK, input mapping | reference Vehicle |
| `OpenCity.AI` | traffic lanes, pedestrian paths, navmesh-lite, spawn/despawn budget | reference UI |
| `OpenCity.UI` | HUD, menus, map, settings | own gameplay state |

## Key decisions

- **One scene.** `Scenes/Dev.unity` holds the bootstrap; content arrives through Addressables per chunk. Additive
  scene loading per district was rejected: WebGL pays for every scene load in memory and load time.
- **Chunk grid**: 256 m cells, 4x4 km world = 16x16 cells. A cell streams its geometry, colliders, navmesh tile,
  and a texture set; the player keeps a 3x3 neighbourhood resident, the rest is impostors.
- **LODs**: LOD0 (near, full), LOD1 (mid), LOD2 (far, decimated), impostor billboard with baked normals/AO. No
  cross-fading on WebGL; use dithered transitions only where it is free.
- **Physics**: PhysX at a fixed 60 Hz step, collision matrix per layer, max 8 active vehicles + 24 pedestrians
  simulated at once; everything else is kinematic visual traffic.
- **Vehicle**: raycast suspension (4 rays) + Pacejka-lite slip curve, 6-speed gearbox with clutch, weight transfer,
  downforce; `WheelCollider` is rejected (CPU cost, unstable at low step counts on WebGL).
- **Animation**: Humanoid rigs, Mixamo/CC0 clips retargeted, one Animator per character with layers: Locomotion
  (1D blend tree), UpperBody (aim), Additive (breathing), IK pass on feet and hands. No per-frame allocations.
- **Rendering**: URP forward, one directional light with cascaded shadows (2 cascades, 60 m), baked lightmaps for
  static geometry, GPU instancing for props, SRP Batcher on, no realtime GI, no SSAO on integrated GPUs.
- **Data**: all tunables in ScriptableObjects under `Assets/_Project/*/Config`, never hardcoded, so designers (and
  CI tests) can assert budgets.

## Threading

WebGL is single-threaded. Anything "async" is a coroutine/Update-time budget: chunk load work is sliced with a
per-frame millisecond budget (default 2 ms) and measured; no `Task.Run`, no `ThreadPool`, no `Awaitable` on physics.
