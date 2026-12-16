// OpenCity/Facade - one draw for every building band in a cell, but each wall reads as a block of windows.
//
// Hand-written URP HLSL on purpose: no Shader Graph package dependency, no texture assets, and the whole cost is
// a few ALU ops per pixel. World-space coordinates drive the window lattice, so the pattern is continuous across
// the merged per-band mesh (a box's UVs are per-face metres, which would restart the grid on every building) and a
// 64 m tall tower gets 16 floors instead of one stretched texture.
Shader "OpenCity/Facade"
{
    Properties
    {
        _BaseColor ("Band Tint", Color) = (0.62, 0.58, 0.52, 1)
        _WindowColor ("Window Glass", Color) = (0.09, 0.11, 0.14, 1)
        _WindowLightColor ("Lit Window", Color) = (1.0, 0.83, 0.55, 1)
        _WindowCellX ("Window Pitch X (m)", Float) = 3.2
        _WindowCellY ("Floor Height (m)", Float) = 3.4
        _WindowFill ("Window Fill", Range(0.1, 0.95)) = 0.62
        _Grime ("Grime At Street Level", Range(0, 1)) = 0.35
        _GrimeHeight ("Grime Height (m)", Float) = 14
        _ToneVariation ("Neighbour Tone Variation", Range(0, 0.5)) = 0.14
        _NightGlow ("Night Window Glow", Range(0, 4)) = 1.8
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        // ------------------------------------------------------------------ forward
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex FacadeVertex
            #pragma fragment FacadeFragment

            // Main-light shadows: the three forms URP can compile. Without these keywords the city would be lit
            // but shadowless, which is exactly the flat greybox this replaces.
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            // Same single keyword set URP's own Lit shader compiles: the soft-shadow quality keywords are one
            // dimension, so the player carries four variants instead of eight.
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            // Screen-space ambient occlusion is applied by the opaque shader in URP, not as a post pass.
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "OpenCityCommon.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor;
                float4 _WindowColor;
                float4 _WindowLightColor;
                float _WindowCellX;
                float _WindowCellY;
                float _WindowFill;
                float _Grime;
                float _GrimeHeight;
                float _ToneVariation;
                float _NightGlow;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS  : SV_POSITION;
                float3 positionWS  : TEXCOORD0;
                float3 normalWS    : TEXCOORD1;
                float4 shadowCoord : TEXCOORD2;
                // SH ambient carried from the vertex; a half3 here, a lightmap UV pair if LIGHTMAP_ON were ever on.
                DECLARE_LIGHTMAP_OR_SH(staticLightmapUV, vertexSH, 3);
            };

            Varyings FacadeVertex(Attributes input)
            {
                Varyings output;
                VertexPositionInputs positions = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = positions.positionCS;
                output.positionWS = positions.positionWS;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.shadowCoord = GetShadowCoord(positions);
                OUTPUT_SH(output.normalWS, output.vertexSH);
                return output;
            }

            half4 FacadeFragment(Varyings input) : SV_Target
            {
                float3 normalWS = normalize(input.normalWS);
                float3 positionWS = input.positionWS;

                // A wall is vertical; anything facing up is a roof and must not grow windows.
                float isWall = 1.0 - step(0.5, abs(normalWS.y));

                // Wall coordinates, in metres: distance along the wall on the horizontal axis it faces, and height.
                // World space (not the mesh UV) is what keeps the lattice continuous across a merged band mesh.
                float2 wall = (abs(normalWS.x) > abs(normalWS.z))
                    ? float2(positionWS.z, positionWS.y)
                    : float2(positionWS.x, positionWS.y);

                float2 cellSize = float2(max(_WindowCellX, 0.25), max(_WindowCellY, 0.25));
                float2 cell = wall / cellSize;
                float2 f = frac(cell);
                float2 id = floor(cell);

                // Aperture: window fills _WindowFill of the cell horizontally, a little less vertically.
                float fill = saturate(_WindowFill);
                float2 aperture = float2(fill * 0.5, fill * 0.42);
                float2 d = abs(f - 0.5);
                float window = (1.0 - step(aperture.x, d.x)) * (1.0 - step(aperture.y, d.y));

                // No glazing on the ground floor (shopfronts read as solid at this scale) and none on roofs.
                window *= isWall * step(1.6, wall.y);

                // Neighbouring blocks differ in tone, and walls get dirtier towards the street.
                float neighbour = OpenCityNoise21(positionWS.xz * 0.025);
                float tone = 1.0 + _ToneVariation * (neighbour * 2.0 - 1.0);
                float grime = saturate(1.0 - wall.y / max(_GrimeHeight, 1.0));

                half3 wallColour = _BaseColor.rgb * tone * (1.0 - _Grime * grime);
                half3 roofColour = _BaseColor.rgb * (0.72 * tone);
                half3 albedo = lerp(roofColour, wallColour, isWall);

                // Glass is tinted per window so a façade never looks like one repeated decal.
                half glassTone = 0.85 + 0.30 * OpenCityHash21(id);
                half3 glass = _WindowColor.rgb * glassTone;
                albedo = lerp(albedo, glass, window);

                // About 55% of the windows are lit at night; the rest stay dark, which is what makes a block read
                // as inhabited instead of as a light box.
                float lit = step(0.45, OpenCityHash21(id + 17.0));
                half3 emissive = _WindowLightColor.rgb * (window * lit * saturate(_OpenCityNight) * _NightGlow);

                Light mainLight = GetMainLight(input.shadowCoord);
                half ndotl = saturate(dot(normalWS, mainLight.direction));
                half3 direct = mainLight.color * (ndotl * mainLight.shadowAttenuation * mainLight.distanceAttenuation);
                // SampleSHPixel with a zero argument would return black whenever the pipeline evaluates SH per
                // vertex (URP's Auto mode is free to), so the L0/L1 term comes from the vertex stage instead.
                half3 ambient = SAMPLE_GI(input.staticLightmapUV, input.vertexSH, normalWS);

                #if defined(_SCREEN_SPACE_OCCLUSION)
                    AmbientOcclusionFactor ao = GetScreenSpaceAmbientOcclusion(GetNormalizedScreenSpaceUV(input.positionCS));
                    direct *= ao.directAmbientOcclusion;
                    ambient *= ao.indirectAmbientOcclusion;
                #endif

                half3 colour = albedo * (direct + ambient) + emissive;
                colour = OpenCityFog(colour, positionWS);
                return half4(colour, 1.0);
            }
            ENDHLSL
        }

        // ------------------------------------------------------------------ shadows written by the city
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex ShadowPassVertex
            #pragma fragment ShadowPassFragment
            #include "Packages/com.unity.render-pipelines.universal/Shaders/ShadowCasterPass.hlsl"
            ENDHLSL
        }

        // ------------------------------------------------------------------ depth for SSAO and soft particles
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            ZWrite On
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex DepthOnlyVertex
            #pragma fragment DepthOnlyFragment
            #include "Packages/com.unity.render-pipelines.universal/Shaders/DepthOnlyPass.hlsl"
            ENDHLSL
        }
    }

    FallBack Off
}
