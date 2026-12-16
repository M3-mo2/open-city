// OpenCity/Sky - a gradient skybox with a sun disk, a dusk glow band and a star field, driven by the clock.
//
// Hand-written HLSL instead of Shader Graph or the built-in Skybox/Procedural material: no package dependency, no
// cubemap asset, and every colour is a property World/AtmosphereController.cs can animate. The fog colour is
// blended into the horizon on purpose, so distant fogged towers never end against a mismatched sky.
Shader "OpenCity/Sky"
{
    Properties
    {
        _ZenithColor ("Zenith", Color) = (0.16, 0.30, 0.62, 1)
        _HorizonColor ("Horizon", Color) = (0.68, 0.75, 0.85, 1)
        _GroundColor ("Below Horizon", Color) = (0.20, 0.21, 0.23, 1)
        _SunColor ("Sun Colour", Color) = (1.0, 0.92, 0.78, 1)
        _SunSize ("Sun Disk Size", Range(0.0005, 0.25)) = 0.045
        _SunGlow ("Sun Glow", Range(0, 4)) = 0.9
        _Stars ("Star Amount", Range(0, 2)) = 0.6
        _StarDensity ("Star Density", Float) = 140
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Background"
            "RenderType" = "Background"
            "PreviewType" = "Skybox"
        }

        Cull Off
        ZWrite Off
        ZTest LEqual

        Pass
        {
            Name "Skybox"

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex SkyVertex
            #pragma fragment SkyFragment

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "OpenCityCommon.hlsl"

            // Deliberately no UnityPerMaterial CBUFFER: a skybox is drawn by ScriptableRenderContext.DrawSkybox,
            // which binds material properties through the legacy path. Nothing here is SRP-batched anyway (one draw).
            float4 _ZenithColor;
            float4 _HorizonColor;
            float4 _GroundColor;
            float4 _SunColor;
            float _SunSize;
            float _SunGlow;
            float _Stars;
            float _StarDensity;

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 direction  : TEXCOORD0;
            };

            Varyings SkyVertex(Attributes input)
            {
                Varyings output;
                // The skybox geometry is drawn full-screen with the camera's rotation only, so the object-space
                // vertex *is* the view direction. This is what the built-in skybox shaders rely on as well.
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.direction = input.positionOS.xyz;
                return output;
            }

            half4 SkyFragment(Varyings input) : SV_Target
            {
                float3 dir = normalize(input.direction);

                float3 above = lerp(_HorizonColor.rgb, _ZenithColor.rgb, pow(saturate(dir.y), 0.55));
                float3 below = lerp(_HorizonColor.rgb, _GroundColor.rgb, saturate(-dir.y * 6.0));
                float3 colour = lerp(below, above, step(0.0, dir.y));

                float3 sunDir = normalize(_OpenCitySunDir.xyz + float3(0.0, 0.0001, 0.0));
                float cosAngle = dot(dir, sunDir);
                float sunPower = saturate(_OpenCitySunDir.w);
                float disk = smoothstep(1.0 - _SunSize, 1.0 - _SunSize * 0.4, cosAngle) * sunPower;
                float glow = pow(saturate(cosAngle), 12.0) * _SunGlow * sunPower;
                float dusk = saturate(_OpenCitySkyParams.y);
                float duskBand = pow(saturate(1.0 - abs(dir.y)), 5.0) * dusk * saturate(cosAngle * 0.5 + 0.5);
                colour += _SunColor.rgb * (disk + glow + duskBand * 0.6);

                // Stars: sparse hash cells, faded in with the night factor and out near the horizon.
                float starCell = floor(dir.x * _StarDensity) * 13.0 + floor(dir.y * _StarDensity) * 71.0 + floor(dir.z * _StarDensity);
                float star = step(0.9975, OpenCityHash21(float2(starCell, starCell * 0.37)));
                colour += half3(0.90, 0.93, 1.0) * (star * saturate(_OpenCitySkyParams.x) * _Stars
                    * smoothstep(0.02, 0.30, dir.y));

                // Horizon haze: the fog and the sky have to agree where the city disappears into the distance.
                float horizonMix = pow(saturate(1.0 - abs(dir.y)), 10.0);
                colour = lerp(colour, _OpenCityFogColor.rgb, horizonMix * 0.85);

                return half4(colour, 1.0);
            }
            ENDHLSL
        }
    }

    FallBack Off
}
