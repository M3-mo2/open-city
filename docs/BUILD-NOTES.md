# Build notes: the blank blue WebGL build

The CI WebGL player (≈8 MB) loads to 100%, then draws one dark-blue frame and nothing else. It is not a
loading bug and not a slow first frame: the player is running, the bootstrap has built the city, and every
draw call is dropped because there is no usable shader and no collider type in the player.

## What the console says

From the live page, verbatim:

```
error: Can't add component because class 'CapsuleCollider' doesn't exist!
error: ArgumentNullException: Value cannot be null.
Parameter name: shader
  at UnityEngine.Bindings.ThrowHelper.ThrowArgumentNullException ...
```

The second line repeats once per chunk (dozens per second while streaming), so the first, real error is
buried. The first line is the managed stripper telling us the physics module lost `CapsuleCollider`.

## Why it happens

1. **No render pipeline asset.** `ProjectSettings/GraphicsSettings.asset` did not exist, so
   `m_CustomRenderPipeline` had no value and URP was never the active pipeline. A project with no
   GraphicsSettings asset gets Unity's default (Built-in) pipeline and no guarantee that any URP shader is
   in the player.
2. **No shader in the player.** `CityBuilder.CreateMaterials` calls
   `Shader.Find("Universal Render Pipeline/Lit")`, then Unlit, then Standard. With URP unregistered and
   shader variants stripped, all three return `null`; `new Material(null)` throws
   `ArgumentNullException` per chunk. `TrafficView.MakeMaterial` had the same lookup.
3. **Managed stripping removed physics.** Medium stripping removes engine types that no script names.
   `CapsuleCollider` is only created by Unity (`GameObject.CreatePrimitive(PrimitiveType.Capsule)` →
   `Destroy(GetComponent<Collider>())` in `TrafficView`), so the stripper could not see it and dropped it.

A player in this state renders exactly what was reported: a cleared frame (URP/clear colour, dark blue)
with nothing drawn on top.

## The checklist this change implements

| # | Fix | File |
|---|-----|------|
| 1 | GraphicsSettings exists, with `m_CustomRenderPipeline` → the URP asset and only Unity's built-in skybox shader in `m_AlwaysIncludedShaders`; URP ships as material assets instead (see below) | `ProjectSettings/GraphicsSettings.asset`, `Assets/_Project/World/Config/Palette/` |
| 2 | A forward-rendering URP pipeline asset and renderer, no extra renderer features | `Assets/_Project/Settings/OpenCityURP.asset`, `Assets/_Project/Settings/OpenCityURP_Renderer.asset` |
| 3 | One quality level ("WebGL") that points at the URP asset, so a CI build uses it with no manual step | `ProjectSettings/QualitySettings.asset` |
| 4 | Physics, Animation and legacy Input engine modules preserved whole | `Assets/link.xml` |
| 5 | `productName` / `companyName` and the WebGL defaults (linear colour, 1 GB, Brotli) | `ProjectSettings/ProjectSettings.asset` |
| 6 | The shader lookup fails once, loudly, instead of throwing per chunk | `Assets/_Project/World/CityBuilder.cs`, `Assets/_Project/Bootstrap/TrafficView.cs` |

## Reading the fix

- **Shadows in a 4 km world.** The map is 16 × 256 m chunks (4 km); the player only ever sees the 3 × 3
  resident ring plus impostors out to 900 m. Shadow distance is 200 m with 4 cascades and a 2048 map:
  enough for the chunk under the player and its neighbours, and cheap enough for WebGL. Covering 4 km
  with real-time shadows is not affordable in a forward renderer at any resolution.
- **HDR, MSAA and additional lights are off** in `OpenCityURP.asset`; the city is lit by one directional
  sun plus ambient. Turn them back on per target if a desktop build needs them.
- **URP's keyword prefiltering** stays on (it is the quality/keyword block copied from a URP 17 asset),
  but `m_PrefilteringModeMainLightShadows` is `SelectAll` so both the cascaded and non-cascaded
  main-light-shadow keywords survive for runtime-generated geometry.
- **The skybox entry** in `m_AlwaysIncludedShaders` is Unity's built-in `Skybox/Procedural` shader
  (`guid: 0000000000000000f000000000000000`). Built-in shaders ship inside the editor binary, so that
  GUID is an engine constant with no `.meta` in any package; every other GUID in these assets was read
  from a real `.meta` in URP 17.0.3.
- **`UniversalRenderPipelineGlobalSettings.asset` is intentionally not committed.** URP creates it on
  import (`UniversalRenderPipelineGlobalSettings.Ensure`, also called by the build validator), and the
  renderer carries its own shader references, so rendering does not depend on it.

## Why URP is no longer always-included: 294,912 variants

Listing URP Lit / Unlit / Simple Lit in `m_AlwaysIncludedShaders` makes every variant of those shaders
survive stripping. The CI log of run 49757988704 measured the cost:

```
[1083s] 11920 / 294912 variants ready
[2529s] 27321 / 294912 variants ready      <- ~10 variants/second
```

That is roughly 8 hours of shader compilation for a player that needs a few hundred variants. The three
entries are gone; only Unity's built-in skybox shader (`Skybox/Procedural`, `fileID: 151`, engine
constant GUID) stays always-included.

The city's materials are now real assets in `Assets/_Project/World/Config/Palette/` (`CityPaletteBand0..4`,
`CityGround`, `CityPavement`, `CityProp`, `CityPropFoliage`, `CityPropBench`, all URP 17.0.3 Lit except
the three Unlit props). A material asset that is referenced by the build drags in exactly the variants it
uses, and `Shader.Find` still resolves because the shader is referenced by a serialized asset.
`CityBuilder` adopts `CityLayoutConfig.palette` / `groundMaterial` / `pavementMaterial` / `propMaterials`
when they are all assigned and only falls back to `Shader.Find` when they are not — that fallback is what
still reports the single "No lit shader in this player" error.

**Still to wire:** no `CityLayoutConfig.asset` exists in the repo yet, so the palette assets are not
referenced by any scene and a player built today falls back (and logs the error). Create the asset, assign
the eight material fields, and put it on `GameBootstrap.m_CityLayout` in `Dev.unity`; the materials then
enter the build and the fallback never runs.

## If it is still a blank screen

Check, in this order:

1. Console: does the Open City "No lit shader in this player" error appear once? Then the player still has
   no URP shader — confirm `m_CustomRenderPipeline` is set and the URP asset was built.
2. Console: is `Can't add component ... 'CapsuleCollider'` gone? If not, `Assets/link.xml` was not picked
   up by the build.
3. The build report line `WebGL build: Succeeded ... MB`: a jump in size after this change is the URP
   shader set finally being included, which is expected.
