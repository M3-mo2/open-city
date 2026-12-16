// OpenCity/Asphalt - darker than the old flat slab, with lane markings computed in world space.
//
// The city generates roads as the exposed ground between pavements, on a grid whose period and width come from
// CityLayoutConfig. Those two numbers are published as globals (_OpenCityRoadGrid), so the paint is drawn by the
// shader instead of by geometry: no extra mesh, no extra draw call, and the markings line up across chunk seams
// because they depend only on world position.
Shader "OpenCity/Asphalt"
{
    Properties
    {
        _BaseColor ("Asphalt Tint", Color) = (0.10, 0.105, 0.11, 1)
        _LaneColor ("Lane Paint", Color) = (0.72, 0.70, 0.62, 1)
        _MarkStrength ("Lane Markings", Range(0, 1)) = 1
        _Grain ("Grain", Range(0, 0.3)) = 0.07
        _PatchVariation ("Patch Variation", Range(0, 0.3)) = 0.10
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex AsphaltVertex
            #pragma fragment AsphaltFragment

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            // Same single keyword set URP's own Lit shader compiles: the soft-shadow quality keywords are one
            // dimension, so the player carries four variants instead of eight.
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "OpenCityCommon.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor;
                float4 _LaneColor;
                float _MarkStrength;
                float _Grain;
                float _PatchVariation;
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

            Varyings AsphaltVertex(Attributes input)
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

            half4 AsphaltFragment(Varyings input) : SV_Target
            {
                float3 normalWS = normalize(input.normalWS);
                float3 positionWS = input.positionWS;
                float2 p = positionWS.xz;

                float period = max(_OpenCityRoadGrid.x, 16.0);
                float halfWidth = max(_OpenCityRoadGrid.y, 1.0);
                float dash = max(_OpenCityRoadGrid.z, 0.5);
                float inset = max(_OpenCityRoadGrid.w, 0.0);

                // Metres from the nearest grid line on each axis; grid lines are road centre lines.
                float2 toLine = abs(p - round(p / period) * period);
                float northSouthRoad = 1.0 - step(halfWidth, toLine.x);
                float eastWestRoad = 1.0 - step(halfWidth, toLine.y);
                float intersection = northSouthRoad * eastWestRoad;

                // Centre line, dashed; edge lines, solid; nothing painted inside an intersection.
                float centreNS = step(frac(p.y / (2.0 * dash)), 0.5) * (1.0 - step(0.20, toLine.x));
                float centreEW = step(frac(p.x / (2.0 * dash)), 0.5) * (1.0 - step(0.20, toLine.y));
                float edgeNS = 1.0 - step(0.12, abs(toLine.x - (halfWidth - inset)));
                float edgeEW = 1.0 - step(0.12, abs(toLine.y - (halfWidth - inset)));

                float marks = max(centreNS * northSouthRoad, centreEW * eastWestRoad);
                marks = max(marks, max(edgeNS * northSouthRoad, edgeEW * eastWestRoad));
                marks *= (1.0 - intersection) * saturate(_MarkStrength);

                // Asphalt is never one value: coarse patches at ~35 m and fine grain at ~0.7 m.
                float patch = OpenCityNoise21(p * 0.03);
                float grain = OpenCityNoise21(p * 1.4);
                half3 tarmac = _BaseColor.rgb * (1.0 + _PatchVariation * (patch * 2.0 - 1.0));
                tarmac *= (1.0 + _Grain * (grain * 2.0 - 1.0));

                half3 albedo = lerp(tarmac, _LaneColor.rgb, marks);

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

                half3 colour = albedo * (direct + ambient);
                colour = OpenCityFog(colour, positionWS);
                return half4(colour, 1.0);
            }
            ENDHLSL
        }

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
