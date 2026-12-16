using System;
using UnityEngine;

namespace OpenCity.World
{
    /// <summary>Everything the atmosphere hands to the renderer for one instant: haze colour and thickness, sky colours, how present the sun is.</summary>
    public readonly struct AtmosphereSample
    {
        public readonly Color FogColour;
        public readonly float FogDensity;
        public readonly float FogHeightFalloff;
        public readonly float FogBaseHeight;
        public readonly Color ZenithColour;
        public readonly Color HorizonColour;
        public readonly float SunAmount;
        public readonly float Night;
        public readonly float Dusk;

        public AtmosphereSample(Color fogColour, float fogDensity, float fogHeightFalloff, float fogBaseHeight,
            Color zenithColour, Color horizonColour, float sunAmount, float night, float dusk)
        {
            FogColour = fogColour;
            FogDensity = fogDensity;
            FogHeightFalloff = fogHeightFalloff;
            FogBaseHeight = fogBaseHeight;
            ZenithColour = zenithColour;
            HorizonColour = horizonColour;
            SunAmount = sunAmount;
            Night = night;
            Dusk = dusk;
        }
    }

    /// <summary>
    /// The look of a given hour as data: three keyed palettes (day, dusk, night) blended by sun elevation. It is a pure
    /// function so "is the haze thicker at 18:30 than at noon" is a test assertion instead of a screenshot review.
    /// </summary>
    [Serializable]
    public sealed class AtmospherePalette
    {
        [Header("Haze Colour")]
        [Tooltip("Daytime haze: a cool, slightly desaturated blue-grey, the colour distant towers wash out to.")]
        public Color dayFog = new Color(0.68f, 0.75f, 0.84f);

        [Tooltip("Dusk haze: warm amber, the reason a sunset skyline reads as a skyline.")]
        public Color duskFog = new Color(0.70f, 0.47f, 0.36f);

        [Tooltip("Night haze: near-black blue so unlit streets go blue instead of grey.")]
        public Color nightFog = new Color(0.055f, 0.075f, 0.125f);

        [Header("Haze Thickness (1/m at ground level)")]
        [Tooltip("Extinction per metre at the base height. 0.0013 keeps a 256 m leg (two blocks) at ~72% " +
                 "transmission under the shader's linear-in-distance fog; 0.006+ is fog soup.")]
        [Min(0f)] public float dayDensity = 0.0013f;

        [Tooltip("Dusk is hazier: the sun is low, the air is thick with warm scattering.")]
        [Min(0f)] public float duskDensity = 0.0046f;

        [Tooltip("Night haze. Lower than dusk: you want the emissive windows to punch through it.")]
        [Min(0f)] public float nightDensity = 0.0028f;

        [Tooltip("Height falloff, 1/m. 0.055 puts the haze scale height at about 18 m, so tower tops stay clear.")]
        [Min(0.0001f)] public float heightFalloff = 0.055f;

        [Tooltip("Height at which the fog density equals the value above, metres. 0 = the street surface.")]
        public float baseHeight;

        [Header("Sky")]
        public Color dayZenith = new Color(0.22f, 0.40f, 0.74f);
        public Color dayHorizon = new Color(0.74f, 0.82f, 0.92f);
        public Color duskZenith = new Color(0.20f, 0.22f, 0.42f);
        public Color duskHorizon = new Color(0.86f, 0.52f, 0.34f);
        public Color nightZenith = new Color(0.012f, 0.020f, 0.055f);
        public Color nightHorizon = new Color(0.055f, 0.070f, 0.115f);

        /// <summary>Highest fog density any hour may reach, 1/m; keeps the ramp from whitening the whole frame.</summary>
        [Min(0f)] public float maxDensity = 0.012f;
    }

    /// <summary>The directional light after the atmosphere has graded it: a dusk warmth shift and a night floor.</summary>
    public readonly struct SunGrade
    {
        public readonly Color Colour;
        public readonly float Intensity;

        public SunGrade(Color colour, float intensity)
        {
            Colour = colour;
            Intensity = intensity;
        }
    }

    /// <summary>Blends the three palettes by sun elevation. Pure: no engine state, no time, no allocation.</summary>
    public static class AtmosphereRamp
    {
        const float NightOnsetDegrees = 9f;
        const float DuskSpreadDegrees = 18f;

        /// <summary>0 while the sun is up, 1 once it is 9 degrees below the horizon.</summary>
        public static float NightFactor(float sunElevationDegrees) =>
            Mathf.Clamp01(-sunElevationDegrees / NightOnsetDegrees);

        /// <summary>1 with the sun on the horizon, 0 more than 18 degrees above or below it; the sunset window.</summary>
        public static float DuskFactor(float sunElevationDegrees) =>
            Mathf.Clamp01(1f - Mathf.Abs(sunElevationDegrees) / DuskSpreadDegrees);

        /// <summary>
        /// The atmosphere at one instant. <paramref name="sunAmount"/> is the day cycle's normalised sun intensity: it
        /// drives the sky's sun disk, so the disk fades out exactly when the light does.
        /// </summary>
        public static AtmosphereSample Evaluate(float sunElevationDegrees, float sunAmount, AtmospherePalette palette)
        {
            palette ??= new AtmospherePalette();

            float night = NightFactor(sunElevationDegrees);
            float dusk = DuskFactor(sunElevationDegrees) * (1f - night);

            Color fog = Blend(palette.dayFog, palette.duskFog, palette.nightFog, dusk, night);
            float density = Blend(palette.dayDensity, palette.duskDensity, palette.nightDensity, dusk, night);
            density = Mathf.Clamp(density, 0f, Mathf.Max(0f, palette.maxDensity));

            Color zenith = Blend(palette.dayZenith, palette.duskZenith, palette.nightZenith, dusk, night);
            Color horizon = Blend(palette.dayHorizon, palette.duskHorizon, palette.nightHorizon, dusk, night);

            return new AtmosphereSample(fog, density, Mathf.Max(0.0001f, palette.heightFalloff), palette.baseHeight,
                zenith, horizon, Mathf.Clamp01(sunAmount), night, dusk);
        }

        /// <summary>
        /// Grades the day cycle's sun for the atmosphere: a warmth shift while the sun is low (the sky is amber, the
        /// light on the façades should be too) and a floor so a night scene keeps a directional term instead of
        /// collapsing to flat ambient. Identity at noon, and it never dims a light the day cycle already lit.
        /// </summary>
        public static SunGrade GradeSun(Color colour, float intensity, Color duskTint, float dusk, float warmth, float floor)
        {
            float w = Mathf.Clamp01(dusk) * Mathf.Clamp01(warmth);
            Color graded = Color.Lerp(colour, duskTint, w);
            float gradedIntensity = Mathf.Max(intensity, Mathf.Max(floor, 0f));
            return new SunGrade(graded, gradedIntensity);
        }

        /// <summary>Day to dusk, then dusk to night, so both keys keep their weight at the handover.</summary>
        static Color Blend(Color day, Color dusk, Color night, float duskWeight, float nightWeight)
        {
            Color warm = Color.Lerp(day, dusk, Mathf.Clamp01(duskWeight));
            return Color.Lerp(warm, night, Mathf.Clamp01(nightWeight));
        }

        static float Blend(float day, float dusk, float night, float duskWeight, float nightWeight)
        {
            float warm = Mathf.Lerp(day, dusk, Mathf.Clamp01(duskWeight));
            return Mathf.Lerp(warm, night, Mathf.Clamp01(nightWeight));
        }
    }
}
