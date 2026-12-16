using UnityEngine;

namespace OpenCity.World
{
    /// <summary>
    /// The one place that writes the global shader properties the procedural city shaders read. A global means the
    /// façade, the asphalt and the sky are handed the same numbers once per frame instead of each material carrying a
    /// copy, and the street paint stays continuous across chunk seams because it only depends on world position.
    /// </summary>
    public static class CityLook
    {
        /// <summary>Haze colour, rgb (Color).</summary>
        public const string FogColourProperty = "_OpenCityFogColor";

        /// <summary>Haze shape: x density, y height falloff, z base height, w max opacity.</summary>
        public const string FogParamsProperty = "_OpenCityFogParams";

        /// <summary>Direction towards the sun in xyz, sun brightness 0..1 in w.</summary>
        public const string SunDirectionProperty = "_OpenCitySunDir";

        /// <summary>Street grid: x period, y road half width, z dash length, w edge-line inset, all metres.</summary>
        public const string RoadGridProperty = "_OpenCityRoadGrid";

        /// <summary>Sky fade: x night 0..1, y dusk 0..1, z reserved, w reserved.</summary>
        public const string SkyParamsProperty = "_OpenCitySkyParams";

        /// <summary>Night factor 0..1, read by the façades to light their windows.</summary>
        public const string NightProperty = "_OpenCityNight";

        /// <summary>Sky material property: zenith colour.</summary>
        public const string ZenithColourProperty = "_ZenithColor";

        /// <summary>Sky material property: horizon colour.</summary>
        public const string HorizonColourProperty = "_HorizonColor";

        /// <summary>Road paint defaults: a 3 m dash with a 3 m gap, edge line 0.7 m inside the kerb.</summary>
        public const float DefaultDashLength = 3f;

        /// <summary>Distance from the road edge to the centre of the solid edge line, metres.</summary>
        public const float DefaultEdgeInset = 0.7f;

        /// <summary>
        /// The street grid the asphalt shader paints, derived from the layout config: roads sit on every multiple of
        /// <c>cellSize / blocksPerAxis</c>, which is exactly where the generator puts its road bands.
        /// </summary>
        public static Vector4 RoadGrid(float cellSize, int blocksPerAxis, float roadWidth,
            float dashLength = DefaultDashLength, float edgeInset = DefaultEdgeInset)
        {
            float period = Mathf.Max(4f, cellSize / Mathf.Max(1, blocksPerAxis));
            float halfWidth = Mathf.Max(0.5f, roadWidth * 0.5f);
            return new Vector4(period, halfWidth, Mathf.Max(0.5f, dashLength), Mathf.Max(0f, edgeInset));
        }

        /// <summary>Publishes the grid a <see cref="CityLayoutConfig"/> describes.</summary>
        public static void PublishRoadGrid(CityLayoutConfig config)
        {
            if (config == null) return;
            PublishRoadGrid(RoadGrid(config.cellSize, config.blocksPerAxis, config.roadWidth));
        }

        /// <summary>Publishes a grid vector as the global the asphalt shader reads.</summary>
        public static void PublishRoadGrid(Vector4 grid) => Shader.SetGlobalVector(RoadGridProperty, grid);

        /// <summary>Publishes one blended atmosphere sample plus the sun direction the sky disk is drawn at.</summary>
        public static void PublishAtmosphere(in AtmosphereSample sample, Vector3 sunDirection)
        {
            Vector3 sun = sunDirection.sqrMagnitude > 1e-6f ? sunDirection.normalized : Vector3.up;

            Shader.SetGlobalColor(FogColourProperty, sample.FogColour);
            Shader.SetGlobalVector(FogParamsProperty,
                new Vector4(sample.FogDensity, sample.FogHeightFalloff, sample.FogBaseHeight, 1f));
            Shader.SetGlobalVector(SunDirectionProperty, new Vector4(sun.x, sun.y, sun.z, sample.SunAmount));
            Shader.SetGlobalFloat(NightProperty, sample.Night);
            Shader.SetGlobalVector(SkyParamsProperty, new Vector4(sample.Night, sample.Dusk, 1f, 0f));
        }
    }
}
