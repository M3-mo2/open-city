# open-city

An open-world city game that runs **in the browser**: drive, walk, explore. Built with **Unity 6 (URP)** and
compiled to **WebGL2** by GitHub Actions — nothing heavy is built on our own machines.

> **Why Unity and not Unreal 5:** Epic dropped HTML5/WASM; UE5 cannot ship a browser build. Unity 6's WebGL target is
> the only real-engine path that gives PBR lighting, shader graph, skinned animation, vehicle physics and streaming
> in a browser tab. If the browser requirement ever drops, the same project is one build target away from desktop.

## What "done" looks like

- A 4 km² city you can walk and drive through, third-person, GTA-like framing, at **60 fps / 1080p on a mid-range
  laptop GPU** and **>= 30 fps on integrated graphics**.
- A drivable car with real suspension, weight transfer, gearbox and tyre slip — not a box on a collider.
- A full-body character with animation layers (locomotion blend tree, aim, foot IK) and mixable clips.
- Loads in a browser tab: **playable in < 15 s on 20 Mbps**, never a black screen over ~2 s.
- PBR materials, real-time sun shadows, baked occlusion, LOD/impostors, streamed chunks.

## Hard constraints (they shape every decision)

| Constraint | Consequence |
|---|---|
| WebGL2, single thread, no compute | the CPU budget is the scarce resource; no GPU-driven culling |
| ~1 GB WASM heap, 512 MB-1 GB VRAM | chunked world, texture streaming, strict LODs |
| Cold download over mobile data | initial payload <= 40 MB brotli, the rest streams per chunk |
| No local builds | GitHub Actions builds, tests and publishes |

Budgets: [`docs/PERF-BUDGET.md`](docs/PERF-BUDGET.md). Architecture: [`docs/ARCHITECTURE.md`](docs/ARCHITECTURE.md).

## Layout

```
Assets/_Project/{Core,World,Vehicle,Character,AI,UI}
Assets/ThirdParty/        downloaded assets, gitignored, fetched by tools/fetch-assets.sh
docs/                     architecture, perf budget, assets, roadmap, CI
tools/                    asset fetcher, CI helpers
.github/workflows/        build + test + publish
```

## Builds

- `.github/workflows/unity-webgl.yml` — WebGL build + EditMode tests + artifact + Pages on `main`.
- `.github/workflows/ci.yml` — fast checks that need no Unity (manifests, YAML/JSON, asset hashes).

CI needs a free Unity Personal license: add `UNITY_LICENSE`, `UNITY_EMAIL`, `UNITY_PASSWORD` as repository secrets
(see `docs/CI.md`). Without them the build job prints "license missing" and exits green rather than red.

## Local authoring

Install Unity 6 (6000.0 LTS) with the WebGL module and open the project. You never build the browser player
locally — push and let CI do it.

## Status

Phase 0 — repository, architecture, CI skeleton. Roadmap: [`docs/ROADMAP.md`](docs/ROADMAP.md).
