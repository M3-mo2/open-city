# Open City — status

Read this first when resuming. Update it whenever the state changes.

Live build: <https://webgl-3dde-8080.prg1.zerops.app> · repo: `M3-mo2/open-city`

## Systems

| System | State | Evidence |
|---|---|---|
| Vehicle physics | works | 21 tests |
| Character controller + animation | works | 6 tests |
| Procedural city + streaming | works | console probe: `chunks=9` resident around the player |
| Traffic | works | traffic director + view in telemetry |
| Asset kits (CC0) | load | probe: `rend=670`, cars, props, façades instantiated |
| Quality tiers | works | `?q=low`, F2 cycles, 24 tests |
| WebGL CI build | works | `unity-webgl`, ~12–15 min, artifact ~15 MB |
| Deploy (Zerops) | works | `zcli push`, permanent URL, ~100 MB/s measured |
| Visual confirmation | **blocked here** | see the frozen-frame finding below |

## What the console probe proves on the live build

```
chunks=9 rend=670 cam=(2176.0,3.0,2165.9) look=-0.35
sunI=1.90 sunE=66 sunc=1.00/0.95/0.89 ambl=0.69/0.75/0.85
sky=OpenCity/Sky zenith=0.22/0.40/0.74 hz=0.74/0.82/0.92 fog=0.00130
big=Ground(256x0.6x256) x3 near=0.0 within50=24 cams=1[WalkCamera:0on@2176,2166]
hit=Character@4.1(Universal Render Pipeline/Lit/CharacterArtMaterial, bc=0.62/0.55/0.48)
```

One camera, the sun up at 66° with a white-ish colour, a sane sky and fog, the city built around the
spawn, the ray from the lens hitting the character 4.1 m ahead. The world is there.

## The frozen-frame finding (2026-12-17)

The screenshot pipeline on this box cannot be trusted for the full-art scene: asking the camera to rise
to `?eye=55` and look down (probe confirms `cam=(2176.0,55.0,2165.9)` and a ray hitting the ground 89 m
away) produced a **byte-identical image** to the pavement view. The canvas is therefore frozen on its
first frame under the software renderer once the full catalogue is in the scene — which is also why
every "fix" produced the same 24–30 / 255, 20–27 colour bucket numbers.

`?noart=1` keeps the scene light enough to render continuously, and only that variant ever looked
right (59 / 255, 38 buckets). Dark-frame conclusions drawn from art builds earlier in this session are
therefore invalid and were reverted in commit `revert(look): keep the authored art`.

**Consequence:** the visual state must be confirmed on a real GPU. Open the link, and if it looks
wrong, send a screenshot — that is the only trustworthy frame available.

## Debug switches (permanent)

| Query | Effect |
|---|---|
| `?debug=1` | `[probe]` line to the browser console once a second |
| `?eye=<metres>` | lift the camera and tilt it down (aerial frame) |
| `?q=low\|medium\|high` | quality tier |
| `?plainmat=1` | flat materials, no textures |
| `?nopost=1` | skip the volume (SSAO/bloom/tonemap) |
| `?noatm=1` | skip the atmosphere binding |
| `?noart=1` | skip the asset catalogue (grey boxes) |
| `?noquality=1` | skip the tier applier |
| `?bright=1` | re-assert white sun, flat bright ambient, no fog every second |

Low is the only tier this box can run; Medium and High crash the tab.

## Traps worth remembering

- Screenshots from this machine prove nothing about the full-art frame: compare two frames or move the
  camera before drawing any conclusion.
- `ProjectSettings.asset` belongs to Unity: write it through `BuildScript` with a `SerializedObject`.
- Brotli pre-compression stays disabled: the CDN drops `Content-Encoding` for `.br`.
- Each push runs `ci` (fast) and `unity-webgl` (the one that publishes); a second push cancels the
  first `unity-webgl`, so dispatch manually when in doubt.
