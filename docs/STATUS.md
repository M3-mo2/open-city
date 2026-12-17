# Open City — status

Living document. Update it whenever the state changes; it is the file to read first when resuming after
a pause.

## What exists and works

| System | State | Evidence |
|---|---|---|
| Vehicle physics | works | 21 tests, `feat/vehicle` merged |
| Character controller + animation | works | 6 tests, `feat/character` merged |
| Procedural city (chunks, layout, streaming) | works | `?debug=1` probe reports `chunks=9` resident around the player |
| Traffic | works | traffic view spawned, cars in HUD telemetry |
| Asset pipeline (CC0 kits) | loads | 670 renderers, props/facades/cars instantiated |
| Quality tiers (low/medium/high) | works | `?q=low` resolves to Low, F2 cycles, 24 tests |
| WebGL build | works | GitHub Actions `unity-webgl`, ~10–14 min, artifact ~15 MB |
| Deploy | works | Zerops service `webgl`, `zcli push`, permanent URL |
| **Rendered look** | **broken** | frame reads as a flat dark colour with the catalogue on |

## The open bug (as of 2026-12-17)

Live build: <https://webgl-3dde-8080.prg1.zerops.app>

Symptom: with the asset catalogue enabled the frame is a near-flat dark image (luminance ~24–28/255,
20–30 colour buckets). With `?noart=1` the same build renders a properly lit street of grey boxes,
which proves the camera, the geometry, the sky and the lights are all in the right place.

Facts measured on the live build (console probe, `?debug=1`):

```
chunks=9  rend=670  cam=(2176.0,3.0,2165.9)  look=-0.35
sunI=1.90 sunE=66  sunc=1.00/0.95/0.89  ambl=0.69/0.75/0.85
sky=OpenCity/Sky  zenith=0.22/0.40/0.74  hz=0.74/0.82/0.92  fog=0.00130
big=Ground(256x0.6x256) x3  near=0.0  within50=19  cams=1[WalkCamera:0on@2176,2166]
```

So: the palette is sane, the sun is up and white-ish, the ambient is bright, the largest objects are
the ground chunks, one camera, the ray from the lens hits the character 4.1 m ahead.

Ruled out so far: post-processing (`?nopost=1`), SSAO (`m_Active: 0` in the renderer asset), prop
scale (rescaling never fires), a second camera (`cams=1`), the URP asset itself (unchanged since the
last build that rendered visibly).

## Debug switches (permanent, documented, cheap to keep)

| Query | Effect |
|---|---|
| `?debug=1` | prints a `[probe]` line to the browser console once a second |
| `?q=low\|medium\|high` | quality tier |
| `?nopost=1` | skip the volume (SSAO/bloom/tonemap) |
| `?noatm=1` | skip the atmosphere/day-cycle binding |
| `?noart=1` | skip the asset catalogue (grey boxes) |
| `?noquality=1` | skip the tier applier entirely |
| `?plainmat=1` | every art material becomes flat grey, no textures |
| `?bright=1` | re-asserts a white sun, flat bright ambient and no fog every second |

## Known traps

- The headless browser on this box runs a software renderer: Medium and High crash the tab, Low
  survives but is far from a real GPU. Never conclude "the game is broken" from a screenshot alone —
  read the probe line first.
- `ProjectSettings.asset` is owned by Unity: edit it through `BuildScript` with a `SerializedObject`,
  never by hand.
- Brotli pre-compression is disabled on purpose: the CDN drops `Content-Encoding` for `.br`.
