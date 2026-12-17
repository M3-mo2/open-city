# Open City — status

Living document: read this first when resuming. Update it whenever the state changes.

Live build: <https://webgl-3dde-8080.prg1.zerops.app>

## Systems

| System | State | Evidence |
|---|---|---|
| Vehicle physics | works | 21 tests |
| Character controller + animation | works | 6 tests |
| Procedural city + streaming | works | probe: `chunks=9` resident around the player |
| Traffic | works | traffic director + view in telemetry |
| Asset kits (CC0) | load | probe: `rend=670` |
| Quality tiers | works | `?q=low`, F2 cycle, 24 tests |
| WebGL CI build | works | `unity-webgl`, ~12–15 min, artifact ~15 MB |
| Deploy (Zerops) | works | `zcli push`, permanent URL, 100 MB/s measured |
| Look | colour palette, textures opt-in | see below |

## The rendering story (2026-12-17)

The frame went flat and dark after the art pass landed. What the probe proved, on the live build:

```
chunks=9 rend=670 cam=(2176.0,3.0,2165.9) look=-0.35
sunI=1.90 sunE=66 sunc=1.00/0.95/0.89 ambl=0.69/0.75/0.85
sky=OpenCity/Sky zenith=0.22/0.40/0.74 hz=0.74/0.82/0.92 fog=0.00130
big=Ground(256x0.6x256) x3 near=0.0 within50=24 cams=1[WalkCamera:0on@2176,2166]
hit=Character@4.1(URP/Lit CharacterArtMaterial, bc=0.62/0.55/0.48)
```

Everything except the surface colour is correct: one camera, the sun up, the palette sane, geometry
four metres in front of the lens.

Measured, not guessed:

| Build | luminance | colour buckets |
|---|---|---|
| with the Kenney atlas multiplied into the façades | 24–30 / 255 | 20–27 |
| same build, `?noart=1` (grey boxes) | 59 / 255 | 38 |
| same build, `?plainmat=1` (flat materials) | 59 / 255 | 38 |

So the atlas path is what paints the street black; geometry, lights, fog and camera were never wrong.
Ruled out along the way: post-processing (`?nopost=1`), SSAO (`m_Active: 0`), prop scale, a second
camera, the URP asset (unchanged since the build that rendered), and shipping the textures uncompressed
(it cost half an hour per build and changed nothing).

**Decision:** the default look is colour-driven — façades take a per-band palette (stone, sand, slate,
brick), cars keep their paint, props keep their tint, surfaces use the caller's colour. The textured
path stays behind `?textures=1` (+ `?atlas=1`) until the atlas UV mapping is remapped properly.

## Debug switches (permanent)

| Query | Effect |
|---|---|
| `?debug=1` | `[probe]` line to the browser console once a second |
| `?q=low\|medium\|high` | quality tier |
| `?textures=1` | draw with the art textures (default off) |
| `?atlas=1` | bind the Kenney atlas to façades (needs `textures=1`) |
| `?plainmat=1` | force flat materials |
| `?nopost=1` | skip the volume (SSAO/bloom/tonemap) |
| `?noatm=1` | skip the atmosphere binding |
| `?noart=1` | skip the asset catalogue (grey boxes) |
| `?noquality=1` | skip the tier applier |
| `?bright=1` | re-assert a white sun, flat bright ambient, no fog every second |

## Traps worth remembering

- The headless browser on this box uses a software renderer: Medium and High crash the tab, Low
  survives. Never judge the game from a screenshot alone — read the probe line.
- `ProjectSettings.asset` belongs to Unity: write it through `BuildScript` with a `SerializedObject`.
- Brotli pre-compression stays disabled: the CDN drops `Content-Encoding` for `.br`.
- `quality` and `build` both run on every push; only `unity-webgl` publishes the artifact.
