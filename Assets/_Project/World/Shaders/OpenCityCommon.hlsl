#ifndef OPENCITY_COMMON_INCLUDED
#define OPENCITY_COMMON_INCLUDED

// Shared procedural helpers and the global parameters the hand-written OpenCity shaders read.
//
// Every value below is a *global* shader property, published once per frame from managed code
// (World/AtmosphereController.cs for the atmosphere, World/CityLook.cs for the street grid). Nothing is
// per-material, so the same numbers drive the façade, the asphalt and the sky and the three can never disagree.

float4 _OpenCityFogColor;    // rgb: haze colour, a: unused
float4 _OpenCityFogParams;   // x: extinction at base height (1/m), y: height falloff (1/m), z: base height (m), w: max opacity (0..1)
float4 _OpenCitySunDir;      // xyz: direction *towards* the sun (normalised), w: sun intensity 0..1
float4 _OpenCityRoadGrid;    // x: grid period (m), y: road half width (m), z: dash length (m), w: edge line inset (m)
float4 _OpenCitySkyParams;   // x: night factor 0..1, y: dusk factor 0..1, z: star amount 0..1, w: unused
float _OpenCityNight;        // x of _OpenCitySkyParams, kept as its own float for the façades

// Cheap sin-free 2D hash (Hoskins). Costs a handful of ALU ops, no texture fetch, no trig: WebGL safe.
float OpenCityHash21(float2 p)
{
    float3 p3 = frac(float3(p.x, p.y, p.x) * 0.1031);
    p3 += dot(p3, p3.yzx + 33.33);
    return frac((p3.x + p3.y) * p3.z);
}

// Value noise on a 1 m lattice, smooth-interpolated. Used at very low frequencies (1/40 m) so a façade
// reads as "a different building next door" instead of a flat colour, at a cost of four hashes per pixel.
float OpenCityNoise21(float2 p)
{
    float2 cell = floor(p);
    float2 f = frac(p);
    float2 u = f * f * (3.0 - 2.0 * f);
    float a = OpenCityHash21(cell);
    float b = OpenCityHash21(cell + float2(1.0, 0.0));
    float c = OpenCityHash21(cell + float2(0.0, 1.0));
    float d = OpenCityHash21(cell + float2(1.0, 1.0));
    return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
}

// Exponential height fog, analytic along the view ray.
//
// Density above the base height H is  d(h) = extinction * exp(-falloff * (h - H)),  so a street canyon fills
// with haze while tower tops stay clear. The integral along the ray is approximated with the trapezoid of the
// two end densities (camera and fragment), then Beer-Lambert gives the opacity. No depth texture, no extra
// render pass: two exps per shaded pixel.
float OpenCityFogFactor(float3 positionWS)
{
    float3 cameraWS = _WorldSpaceCameraPos.xyz;
    float viewDistance = distance(positionWS, cameraWS);

    float baseHeight = _OpenCityFogParams.z;
    float falloff = max(_OpenCityFogParams.y, 0.0001);
    float cameraDensity = exp(-falloff * max(cameraWS.y - baseHeight, 0.0));
    float fragmentDensity = exp(-falloff * max(positionWS.y - baseHeight, 0.0));

    float opticalDepth = _OpenCityFogParams.x * 0.5 * (cameraDensity + fragmentDensity) * viewDistance;
    float opacity = saturate(1.0 - exp(-opticalDepth));
    return opacity * saturate(_OpenCityFogParams.w);
}

float3 OpenCityFog(float3 colour, float3 positionWS)
{
    return lerp(colour, _OpenCityFogColor.rgb, OpenCityFogFactor(positionWS));
}

#endif // OPENCITY_COMMON_INCLUDED
