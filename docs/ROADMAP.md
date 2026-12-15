# Roadmap

Each phase ends with something playable in the browser, published by CI.

## Phase 0 - skeleton (this commit)

- Public repo, Unity 6 project, module assembly definitions, CI build pipeline, budgets written down.

## Phase 1 - a street you can walk

- Bootstrap scene, service registry, input (Input System), third-person character with a Mixamo locomotion set,
  camera rig (Cinemachine), one authored 256 m block of city, baked lighting, HUD stub.
- Exit: walk around one block at 60 fps in a WebGL build.

## Phase 2 - a car you can drive

- Raycast vehicle, gearbox, tyre model, engine sound, enter/exit, chase camera.
- Exit: drive the same block, hit kerbs, no physics explosions, <= 2 ms physics.

## Phase 3 - the city

- 16x16 chunk grid, streaming, LOD/impostor pipeline, 4 km^2 of authored blocks, occlusion bake, traffic lanes.
- Exit: drive across the whole map with no hitch over 20 ms and resident memory under budget.

## Phase 4 - life

- Pedestrians, traffic AI, day/night cycle, weather, audio mix, missions stub.
- Exit: 8 cars + 24 pedestrians alive around the player at budget.

## Phase 5 - polish and scale

- Photo mode, graphics settings (low/med/high per budget table), save/load, telemetry, accessibility.
- Exit: published demo link, 60 fps on mid hardware, 30 fps floor on integrated.
