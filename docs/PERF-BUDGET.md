# Performance budget

These are hard numbers. A change that breaks one of them is a bug, not a trade-off. CI checks the ones it can
(build size, scene stats via a headless editor test) and the rest are measured in the editor profiler per milestone.

## Frame

| Metric | Target (mid laptop) | Floor (integrated GPU) |
|---|---|---|
| Frame time | 16.6 ms (60 fps) | 33 ms (30 fps) |
| CPU main thread | 8 ms | 16 ms |
| Render thread | 6 ms | 12 ms |
| Physics | 2 ms | 4 ms |
| GC allocation per frame | 0 B steady state | < 2 KB |

## Rendering

| Metric | Budget |
|---|---|
| Draw calls (SRP batches) | <= 1200 |
| Visible triangles | <= 2.5 M |
| Shadow casters | <= 400 |
| Materials in a frame | <= 120 |
| Texture VRAM | <= 700 MB |
| Real-time lights | 1 directional (+ 0 point) |

## World streaming

| Metric | Budget |
|---|---|
| Resident chunks | 3x3 (9) + 1 look-ahead ring as impostors |
| Chunk load budget | 2 ms/frame main thread, 250 ms wall clock |
| Chunk payload (brotli) | <= 6 MB |
| Streaming hitch | < 1 frame over 20 ms per 30 s |

## Network / download

| Metric | Budget |
|---|---|
| Initial download (brotli) | <= 40 MB |
| Time to interactive on 20 Mbps | <= 15 s |
| Black screen | <= 2 s |
| Total build | <= 250 MB raw, <= 90 MB brotli |

## Animation / characters

| Metric | Budget |
|---|---|
| Skinned meshes on screen | <= 12 |
| Bones per character | <= 90 |
| Animator evaluation | <= 0.6 ms per character |
| Simultaneous ragdolls | <= 4 |

## Vehicle

| Metric | Budget |
|---|---|
| Raycasts per vehicle per step | 4 suspension + 4 tyre + 2 ground = 10 |
| Vehicles simulated | <= 8 full, 24 kinematic |
| Physics step | fixed 1/60 s |
