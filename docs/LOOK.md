# The look

Every value on this page is procedural: no texture, no downloaded model, no Shader Graph asset. The city is still
grey boxes, but boxes with windows, shadows, haze and a sky, which is the difference between "untextured prototype"
and "city at dusk".

Two rules decided the design:

- **One global, many shaders.** Haze, sun direction and the street grid are published as *global* shader properties
  once per frame (`World/CityLook.cs`). A façade, the asphalt and the sky therefore cannot disagree about the hour or
  the road layout, and no material carries a private copy of the numbers.
- **World space, not UV.** The merged per-band building mesh has per-face metre UVs, so a texture or UV-driven
  pattern would restart on every box. The window lattice and the lane paint are computed from world position, so they
  line up across buildings and across chunk seams for free.

## What changed visually

| Before | After | Where |
|---|---|---|
| Flat grey slab, no markings | Dark asphalt with dashed centre lines and solid edge lines on a 128 m grid | `OpenCityAsphalt.shader`, `CityGround.mat` |
| Uniform dark boxes | Band-tinted façades with a window lattice, per-window glass tone, street-level grime, lit windows at night | `OpenCityFacade.shader`, `CityPaletteBand0..4.mat` |
| No shadows | 180 m soft shadows from 4 cascades, HDR, 2× MSAA | `Settings/OpenCityURP.asset` |
| No post-processing | ACES + bloom + vignette + saturation/contrast + SSAO | `World/Config/StaticVolumeProfile.asset` |
| No sky, no haze | Gradient skybox with sun disk, dusk band, stars; exponential height fog | `OpenCitySky.shader`, `AtmosphereController.cs` |

## 1. Pipeline (`Assets/_Project/Settings/OpenCityURP.asset`)

| Field | Value | Visual effect | WebGL cost |
|---|---|---|---|
| `m_SupportsHDR` | 1 | Emissive windows and the sun disk survive above 1.0, so bloom has something to bloom and ACES has range to compress. Without this, bloom is a grey smear. | +1 render target format switch; R11G11B10 is the same bandwidth as RGBA8, so ~0 |
| `m_HDRColorBufferPrecision` | 0 (`_32Bits` = R11G11B10) | Slight banding in deep gradients; invisible under ACES on an 8-bit display | ~1.3 MB at 1080p vs 2.6 MB for `_64Bits` |
| `m_MSAA` | 2 (2×) | Kills the stair-stepping on window grid lines and roof edges. URP resolves MSAA before post-processing. | 2× colour/depth writes while shading opaque; ≈0.5-1.0 ms at 1080p on integrated GPUs |
| `m_ShadowDistance` | 180 | A street canyon is fully shadowed out to 180 m, so the far city fades into haze instead of into unshadowed boxes | shadow map is fixed size, so distance itself is free; what it costs is the casters inside it |
| `m_ShadowCascadeCount` | 4 | Cascades: ~11 m / 34 m / 78 m / 180 m with the default splits. Sharp contact shadows at the player, cheap ones on the horizon | 4 cascades = 4 shadow passes over near geometry |
| `m_MainLightShadowmapResolution` | 2048 | Soft edges instead of a stair-stepped shadow at 180 m | ~16 MB depth texture, one pass per cascade |
| `m_SoftShadowsSupported` + `m_SoftShadowQuality` | 1 + 1 (`Low`, 4-tap PCF) | Shadows have a soft edge rather than a hard stair-step. `Medium` (5×5 tent) is prettier, `High` (7×7) is not worth it here | Low ≈ 1 fetch × 4 taps; Medium ≈ 1.6× that, High ≈ 3× |
| `m_RequireDepthTexture` | 1 | SSAO reads it; without it the AO pass silently draws nothing | one depth prepass (already implied by SSAO) |
| `m_RequireOpaqueTexture` | 1 | Available for refractive effects and for the depth-based fog fallback | one opaque copy ≈ 0.3-0.5 ms at 1080p |
| `m_AdditionalLightsRenderingMode` | 0 (disabled) | Street lamps are unlit geometry; the budget is one directional light | saves the whole additional-light loop |
| `m_PrefilterSoftShadowsQualityLow` | 0 (keep) | Compiles the soft-shadow variant actually used | 4 shadow keywords instead of 16 |
| `m_PrefilterSSAO*` | keep Interleaved + `SourceDepthLow` + `SampleCountLow`, strip the rest | Same: only the shipped SSAO variant makes it into the player | see §3 |

## 2. Post-processing (`World/Config/StaticVolumeProfile.asset` + `Presentation/`)

`Bootstrap/GameBootstrap.cs` calls `CameraLook.Wire(camera)` for both cameras and `CameraLook.EnsureVolume()` once.
`Wire` adds `UniversalAdditionalCameraData` and sets `renderPostProcessing = true`; a URP camera without that flag
ignores every volume in the scene, which is the classic "we added ACES and nothing changed" bug. If the scene has no
`Volume`, `EnsureVolume` creates one carrying a profile built in code by `PostProcessingProfile`, so the look survives
a scene that lost its `PostFX` object.

| Override | Value | Visual effect | WebGL cost |
|---|---|---|---|
| Tonemapping | ACES | Film response: highlights roll off instead of clipping white, shadows keep colour | ~20 ALU/pixel inside the existing grading pass, ≈0.1 ms |
| Bloom threshold | 0.9 | Only emissive windows, the sun disk and specular hits bloom | — |
| Bloom intensity | 0.4 | A glow, not a fog of light | quarter-res mip chain ≈ 0.5-0.8 ms at 1080p |
| Bloom scatter | 0.62 | Slightly tight falloff so lit windows stay window-shaped | — |
| Bloom downscale / iterations | Quarter / 4 | Half the mip work of the default half-res, 6-iteration setup | ≈40% cheaper than defaults |
| Bloom high quality filtering | off | Bilinear upsample; a quarter-res glow does not need the 13-tap filter | saves ~0.2 ms |
| Vignette intensity / smoothness / rounded | 0.28 / 0.45 / on | Darkens the frame corners; keeps the eye on the street | ~4 ALU/pixel |
| Colour adjustments: saturation | +8 | The palette bands (warm sand, cool slate) separate instead of averaging to grey | 0 extra |
| Colour adjustments: contrast | +12 | Cuts the flat "unlit greybox" haze out of the mid-tones | 0 extra |
| Colour adjustments: post exposure | +0.05 | Half a stop, to compensate ACES darkening | 0 extra |

The grading (tonemap + colour adjustments + bloom + vignette) is a single full-screen pass chain, ~1.2-1.8 ms at
1080p on integrated graphics.

## 3. Screen-space ambient occlusion (`Settings/OpenCityURP_Renderer.asset`)

In URP 17 SSAO is a **renderer feature**, not a volume override, so it is configured on the renderer asset:

| Setting | Value | Why |
|---|---|---|
| `AOMethod` | 1 (InterleavedGradient) | No blue-noise texture set in the build (7 × 256² would be ~1.8 MB) |
| `Source` | 0 (Depth) | No depth-normals prepass; the depth texture is already required |
| `NormalSamples` | 0 (Low) | Selects `_SOURCE_DEPTH_LOW`; the prefilter keeps exactly that variant |
| `Samples` | 2 (Low, 4 taps) | Cheapest AO that still grounds a box in its corner |
| `Downsample` | 1 (half res) | Quarter the AO shader invocations |
| `BlurQuality` | 2 (Low, Kawase) | Cheap, and a half-res buffer is soft anyway |
| `Radius` | 0.6 m | Contact occlusion at human scale: kerbs, benches, the base of a façade |
| `Intensity` / `DirectLightingStrength` | 1.2 / 0.25 | Visible without blackening the corners |

Cost: ≈1.5-2.5 ms at 1080p with these settings (half-res, 4 taps). That is the single most expensive item in this
change after shadow casting, which is why it is the first thing to drop.

The occlusion reaches the *custom* shaders because both read `_SCREEN_SPACE_OCCLUSION` and call
`GetScreenSpaceAmbientOcclusion` — URP applies AO in the opaque shader, not as a post pass, so a shader that ignores
the keyword pays for the AO pass and shows none of it.

## 3b. The sun ramp (`World/Config/WorldConfig.cs`)

`TimeOfDaySettings` is the source of the hourly look: `sunIntensity` peaks at 1.9 (`maxSunIntensity`) and holds a
0.30-0.50 shoulder, so 0.38 — the session start hour — gets 1.9 rather than the old 0.85. `sunColour` adds a
`(1.00,0.96,0.90)` key at 0.38 so mid-morning is neutral white instead of the amber handed over from sunrise, and
`ambientIntensity` rises to 0.92 at 0.38 with an ambient tint of `(0.70,0.76,0.86)`. The 0.0 keys are untouched
(0.02 sun / 0.12 ambient), and the sun sits below its 0.06 floor at midnight either way, so the 0.0 look is unchanged. The fog and sky values above move with
them: `dayZenith (0.22,0.40,0.74)`, `dayHorizon (0.74,0.82,0.92)`, `dayFog (0.68,0.75,0.84)`, `dayDensity 0.0013`.

## 4. Atmosphere (`World/AtmosphereController.cs`)

`AtmosphereRamp` (pure, tested) blends three keyed palettes by sun elevation; `AtmosphereController` publishes the
result and drives `RenderSettings` fog and the skybox material.

| Parameter | Value | Visual effect |
|---|---|---|
| `dayFog` density | 0.0013 /m | 256 m (two blocks) at ~72% transmission: a mid-morning street reads deep, not hazy |
| `duskDensity` | 0.0046 /m | Sunset thickens and warms the air; the strongest "this is not a greybox" cue |
| `nightDensity` | 0.0028 /m | Enough to go blue at night without eating the lit windows |
| `heightFalloff` | 0.055 /m | Scale height ≈18 m: street canyons fill with haze, tower tops stay clear |
| `baseHeight` | 0 m | Ground plane of the density profile |
| `maxDensity` | 0.012 /m | Ceiling so a typo cannot turn the frame into fog soup |
| `duskSunWarmth` | 0.25 | How far the directional light is pulled towards `duskSunTint` while the sun is on the horizon; the sky is amber, so the façades are too. Applied in `LateUpdate`, after the day cycle has written the light, so it never compounds |
| `duskSunTint` | `(1.00,0.62,0.34)` | The colour the low sun warms towards |
| `sunIntensityFloor` | 0.06 | The directional light never drops below this, so night façades keep a direction (a faint moon) instead of collapsing to flat ambient |
| `NightFactor` | `clamp01(-elevation / 9°)` | 0 with the sun up, 1 once it is 9° below the horizon |
| `DuskFactor` | `clamp01(1 - abs(elevation) / 18°)` | The sunset window, ±18° around the horizon |
| Fog colour | day `(0.68,0.75,0.84)` → dusk `(0.70,0.47,0.36)` → night `(0.055,0.075,0.125)` | Cool daytime haze, amber sunset, near-black blue night |
| Zenith / horizon | per palette | Sky gradient; the horizon colour is blended *into* the fog colour near the horizon so fogged towers never end against a mismatched sky |
| Sun disk | radius `_SunSize` 0.045 of the sky, `_SunGlow` 0.9 | Drawn in the sky at the light's direction, faded by the day cycle's own sun intensity |
| Stars | `_Stars` 0.6, `_StarDensity` 140, gated by the night factor | Sparse; alias-prone at low resolution, set `_Stars` to 0 to remove |

The fog shader does the height integral analytically (trapezoid of camera and fragment density, then Beer-Lambert):
two `exp` per shaded pixel, no depth texture read, no extra pass. `RenderSettings.fog` is also driven (exponential
squared, same colour and density) so URP Lit props, pavements and traffic fade at the same rate — URP Lit only knows
linear/exponential fog, so its curve will never match the analytic one exactly; at these densities the difference is
invisible.

## 5. Shaders

| File | What it does | Where it is used | Cost per pixel |
|---|---|---|---|
| `World/Shaders/OpenCityFacade.shader` | Window lattice from world-space wall coordinates, per-window glass tone, per-neighbourhood tone noise, street-level grime, night emissive (55% of windows), main light + SH ambient + shadows + AO + height fog. Passes: `ForwardLit`, `ShadowCaster`, `DepthOnly`. | the five palette band materials | ~45 ALU + 2 hashes (~20 ALU) + 2 `exp` |
| `World/Shaders/OpenCityAsphalt.shader` | Dark asphalt with grain and patch noise; lane paint (dashed centre, solid edges, suppressed at intersections) computed from the world-space street grid. Same lighting/fog/AO path. Passes: `ForwardLit`, `ShadowCaster`, `DepthOnly`. | `CityGround.mat` (`_MarkStrength` 1), `CityPavement.mat` (`_MarkStrength` 0) | ~40 ALU + 2 hashes + 2 `exp` |
| `World/Shaders/OpenCitySky.shader` | Two-colour gradient + below-horizon colour, sun disk and glow, dusk band, stars, horizon blend to the fog colour | `CitySky.mat` → `RenderSettings.skybox` | ~60 ALU, only on pixels no geometry covers |
| `World/Shaders/OpenCityCommon.hlsl` | The global parameter declarations, hash/value noise, analytic height fog | included by all three | — |

No Shader Graph, no `.shadergraph` asset, therefore no `com.unity.shadergraph` build dependency for these files (the
package is still in the manifest because URP depends on it). Every pass is hand-written HLSL against URP 17.0.3's
`ShaderLibrary`, checked by `tools/check-look.mjs` for balanced braces, resolvable `#include`s and `#pragma`
entry points.

Variants per shader: `_MAIN_LIGHT_SHADOWS`/`_CASCADE` (2) × soft-shadow set (4) × `_SCREEN_SPACE_OCCLUSION` (2) = 16
for the two forward passes, plus a shadow caster and a depth-only pass with no keywords. That is ~40 compiled
variants for the whole look, which is well inside the build-time budget that the 294,912-variant regression blew.

## 6. Street grid

| Global | Source | Meaning |
|---|---|---|
| `_OpenCityRoadGrid.x` | `cellSize / blocksPerAxis` (256/2 = 128 m) | Road centre-line period |
| `.y` | `roadWidth / 2` (7 m) | Half width of the asphalt |
| `.z` | 3 m | Painted dash length (gap = same) |
| `.w` | 0.7 m | Edge line inset from the kerb |
| `_OpenCityFogColor` | atmosphere | Haze colour |
| `_OpenCityFogParams` | atmosphere | density, height falloff, base height, max opacity |
| `_OpenCitySunDir` | sun light | xyz towards the sun, w = sun amount |
| `_OpenCityNight` | atmosphere | 0..1, drives emissive windows |
| `_OpenCitySkyParams` | atmosphere | x night, y dusk |

Published by `CityLook.PublishRoadGrid(CityLayoutConfig)` (called from `CityBuilder.Initialise`) and
`CityLook.PublishAtmosphere(...)` (called from `AtmosphereController.Apply`, every frame).

## 7. cheap / normal / high

A future quality toggle can implement exactly these three columns. `normal` is what ships today.

| Item | cheap | **normal (shipped)** | high | Main cost driver |
|---|---|---|---|---|
| MSAA | off | **2×** | 4× | colour/depth bandwidth |
| Shadow distance | 90 m | **180 m** | 220 m | casters inside the range |
| Cascades | 2 | **4** | 4 | passes over near geometry |
| Shadow map | 1024 | **2048** | 2048 | 16 MB vs 4 MB depth |
| Soft shadows | off (hard PCF) | **Low (4-tap)** | Medium (5×5) | shadow taps |
| SSAO | off | **on, half-res, 4 taps** | on, full-res, 8 taps | AO invocations |
| Bloom | off | **quarter-res, 4 iterations** | half-res, 6 iterations + HQ filter | mip chain |
| HDR | off | **on (R11G11B10)** | on (R16G16B16A16) | render target precision |
| Opaque texture | off | **on** | on | one full-screen copy |
| Sky | flat clear colour | **gradient + sun + stars** | + clouds (not implemented) | per-pixel ALU |
| Height fog | exp2, no height term | **analytic height fog** | + 2 extra octaves of noise | 2 `exp` |
| Estimated frame cost, 1080p integrated | ~5-6 ms | **~9-12 ms** | ~16-20 ms | — |

The estimates are a cost model from the settings above, not a measurement: nobody has run this build on a GPU yet
(see §8). The city itself is ~50-80 draw calls per resident cell with the palette materials, so the look is
fill-rate bound, not draw-call bound — which is exactly what the cheap column buys back.

## 8. What only a Unity build can confirm

Everything in this document was authored and verified without a Unity editor. `node tools/check-look.mjs` proves the
guid graph, brace balance, include resolution and the shader↔C# property contract; the EditMode shim proves the
atmosphere ramp and the grid arithmetic. **Neither compiles HLSL.** So CI must confirm:

1. The three `.shader` files compile for WebGL2 (ES 3.0): `#pragma target 3.0` is deliberate, and the riskiest calls
   are `SampleSHPixel`, `GetShadowCoord` under `_MAIN_LIGHT_SHADOWS_CASCADE`, and `GetNormalizedScreenSpaceUV`.
2. That the SSAO renderer feature survives asset load (`m_RendererFeatureMap` ↔ `m_RendererFeatures`), that
   `postProcessData` resolves (it was null, which silently disabled post-processing), and that the SSAO keywords kept
   by the prefilter are the ones the pass asks for (`_SOURCE_DEPTH_LOW`, `_INTERLEAVED_GRADIENT`, `_SAMPLE_COUNT_LOW`).
3. That the hand-authored `StaticVolumeProfile.asset` deserializes with all four components — the runtime
   `EnsureProfile` path adds anything missing, but only a real import proves the authored values were read.
4. That the skybox material set from the scene YAML draws (a skybox shader with `RenderQueue` tags but no
   `RenderPipeline` tag is drawn by `ScriptableRenderContext.DrawSkybox`, which the browser build will show or not).
5. The visual result: whether 180 m of shadow, 0.0022/m haze and a 0.9 bloom threshold read as a city at 720p.

If any of 1-4 fails, it fails as a compile/build error or a blank-scene log line, not as a subtle look problem — the
check script plus a green WebGL build is the gate, and a screenshot of the deployed page is the acceptance test.
