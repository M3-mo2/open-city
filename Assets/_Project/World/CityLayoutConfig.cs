using UnityEngine;

namespace OpenCity.World
{
    /// <summary>
    /// Every knob the procedural city has — road widths, densities, heights, palette and LOD triangle targets — as one asset, so a
    /// different city is a data edit and the generator stays a pure function.
    /// </summary>
    [CreateAssetMenu(menuName = "OpenCity/City Layout Config", fileName = "CityLayoutConfig")]
    public sealed class CityLayoutConfig : ScriptableObject
    {
        [Header("Grid")]
        [Tooltip("Edge length of one cell, metres. Keep equal to WorldConfig.chunkSize or roads will not meet at the seams.")]
        [Min(64f)] public float cellSize = 256f;

        [Tooltip("Blocks along one axis of the cell; 2 gives four blocks with a cross road through the middle.")]
        [Range(1, 4)] public int blocksPerAxis = 2;

        [Tooltip("Paved band width between two blocks, metres; clamped to the 8-16 m lane range the brief allows.")]
        [Range(8f, 16f)] public float roadWidth = 14f;

        [Tooltip("Pavement on each side of a road, metres. This is the setback gap the buildings are held behind.")]
        [Range(1.5f, 6f)] public float sidewalkWidth = 4f;

        [Header("Lots")]
        [Tooltip("Lots smaller than this are not split again, metres.")]
        [Min(8f)] public float minLotSize = 16f;

        [Tooltip("Lots are split until both sides are at or below this, metres.")]
        [Min(12f)] public float maxLotSize = 34f;

        [Tooltip("Smallest footprint that still becomes a building, metres.")]
        [Min(4f)] public float minBuildingSize = 7f;

        [Tooltip("Distance from the pavement edge to a building face, metres. Never less than this.")]
        [Min(0f)] public float setback = 1.5f;

        [Tooltip("Extra random setback on top of the minimum, metres; keeps a street wall from looking like a ruler.")]
        [Range(0f, 3f)] public float setbackJitter = 1f;

        [Tooltip("Chance one block becomes an open lot with trees instead of buildings.")]
        [Range(0f, 0.6f)] public float openLotChance = 0.15f;

        [Header("Heights (m)")]
        [Min(3f)] public float minBuildingHeight = 7f;

        [Min(3f)] public float maxBuildingHeight = 64f;

        [Tooltip("1 = uniform heights, >1 favours low-rise, <1 favours towers.")]
        [Range(0.25f, 3f)] public float heightBias = 1.7f;

        [Header("Props")]
        [Tooltip("Hard cap on prop slots per cell; the generator stops placing once it is reached.")]
        [Min(0)] public int propBudget = 96;

        [Tooltip("Spacing of kerbside lamps along a block frontage, metres; 30 m keeps a cell near 60 lamps.")]
        [Min(6f)] public float propSpacing = 30f;

        [Header("Roads")]
        [Tooltip("Speed limit the AI lane graph should use on generated roads, m/s.")]
        [Min(4f)] public float laneSpeedLimit = 13.9f;

        [Tooltip("Speed limit for the arterial bands on block boundaries, m/s.")]
        [Min(4f)] public float arterialSpeedLimit = 19.4f;

        [Header("Street detail")]
        [Tooltip("Paint zebra crossings on every intersection approach. Off means the asphalt is bare at the junctions.")]
        public bool crosswalkEnabled = true;

        [Tooltip("Walking-corridor width of a crossing along the road, metres.")]
        [Range(1.5f, 6f)] public float crosswalkWidth = 3f;

        [Tooltip("Clearance between the junction square and the first crossing stripe, metres.")]
        [Range(0.4f, 4f)] public float crosswalkGap = 1.2f;

        [Tooltip("Width of one painted stripe, metres; stripes run with the traffic flow.")]
        [Range(0.2f, 1.2f)] public float crosswalkStripeWidth = 0.5f;

        [Tooltip("Gap between two stripes, metres. Pitch is stripe + gap, so 0.5/0.7 gives 11 stripes across a 14 m road.")]
        [Range(0.1f, 2f)] public float crosswalkStripeGap = 0.7f;

        [Tooltip("How far the kerb stands proud of the asphalt, metres.")]
        [Range(0.02f, 0.5f)] public float curbHeight = 0.16f;

        [Tooltip("Kerb width along the road edge, metres. It sits on the pavement, never on the asphalt.")]
        [Range(0.1f, 1.5f)] public float curbWidth = 0.35f;

        [Tooltip("Height of the shopfront band on a building's road-facing face, metres.")]
        [Range(2f, 5f)] public float storefrontHeight = 3.6f;

        [Tooltip("How far the shopfront band projects past the façade, metres.")]
        [Range(0.05f, 0.8f)] public float storefrontDepth = 0.25f;

        [Tooltip("Roofs lower than this get no furniture: from the street nobody can see it, metres.")]
        [Min(3f)] public float roofFurnitureMinHeight = 20f;

        [Tooltip("Chance a tall building gets AC units on its roof.")]
        [Range(0f, 1f)] public float roofFurnitureChance = 0.55f;

        [Tooltip("Chance a tall building gets a parapet ring on its roof.")]
        [Range(0f, 1f)] public float parapetChance = 0.7f;

        [Header("Palette")]
        [Tooltip("One colour per height band, used when no material asset is assigned below.")]
        public Color[] paletteColors =
        {
            new Color(0.62f, 0.58f, 0.52f),
            new Color(0.48f, 0.50f, 0.54f),
            new Color(0.36f, 0.40f, 0.46f),
            new Color(0.55f, 0.45f, 0.38f),
            new Color(0.30f, 0.34f, 0.40f)
        };

        [Header("Materials")]
        [Tooltip("One URP material per palette colour, in band order (Assets/_Project/World/Config/Palette). " +
                 "A material in the build carries only the shader variants it needs, so a player that ships these " +
                 "needs nothing in GraphicsSettings.m_AlwaysIncludedShaders; empty falls back to Shader.Find.")]
        public Material[] palette;

        [Tooltip("Ground slab material; empty falls back to a runtime URP Lit material.")]
        public Material groundMaterial;

        [Tooltip("Pavement strip material; empty falls back to a runtime URP Lit material.")]
        public Material pavementMaterial;

        [Tooltip("Prop materials in PropKind order: street light, tree, bench. Shorter lists reuse the last entry; " +
                 "empty falls back to runtime URP Lit materials.")]
        public Material[] propMaterials;

        [Tooltip("Crosswalk paint material; empty falls back to the pavement material, so a config without detail art " +
                 "still builds a complete city.")]
        public Material crosswalkMaterial;

        [Tooltip("Kerb material; empty falls back to the pavement material.")]
        public Material curbMaterial;

        [Tooltip("Shopfront band material; empty falls back to the pavement material.")]
        public Material storefrontMaterial;

        [Tooltip("Roof furniture material; empty falls back to the pavement material.")]
        public Material roofMaterial;

        [Header("LOD Triangle Targets")]
        [Tooltip("Triangles in a full-detail cell; matches WorldConfig.lod0Triangles.")]
        [Min(0)] public int lod0Triangles = 42000;

        [Tooltip("Triangles in the LOD1 cell; matches WorldConfig.lod1Triangles.")]
        [Min(0)] public int lod1Triangles = 9500;

        [Tooltip("Triangles in the LOD2 cell; matches WorldConfig.lod2Triangles.")]
        [Min(0)] public int lod2Triangles = 2100;

        /// <summary>Number of palette entries the builder may create materials for.</summary>
        public int PaletteSize => paletteColors != null ? paletteColors.Length : 0;

        void OnValidate()
        {
            cellSize = Mathf.Max(64f, cellSize);
            blocksPerAxis = Mathf.Clamp(blocksPerAxis, 1, 4);
            roadWidth = Mathf.Clamp(roadWidth, 8f, 16f);
            sidewalkWidth = Mathf.Clamp(sidewalkWidth, 1.5f, 6f);
            minLotSize = Mathf.Max(8f, minLotSize);
            maxLotSize = Mathf.Max(minLotSize * 1.5f, maxLotSize);
            minBuildingSize = Mathf.Max(4f, minBuildingSize);
            minBuildingHeight = Mathf.Max(3f, minBuildingHeight);
            maxBuildingHeight = Mathf.Max(minBuildingHeight, maxBuildingHeight);
            propBudget = Mathf.Max(0, propBudget);
            propSpacing = Mathf.Max(6f, propSpacing);
            crosswalkWidth = Mathf.Clamp(crosswalkWidth, 1.5f, 6f);
            crosswalkGap = Mathf.Clamp(crosswalkGap, 0.4f, 4f);
            crosswalkStripeWidth = Mathf.Clamp(crosswalkStripeWidth, 0.2f, 1.2f);
            crosswalkStripeGap = Mathf.Clamp(crosswalkStripeGap, 0.1f, 2f);
            curbHeight = Mathf.Clamp(curbHeight, 0.02f, 0.5f);
            curbWidth = Mathf.Clamp(curbWidth, 0.1f, 1.5f);
            storefrontHeight = Mathf.Clamp(storefrontHeight, 2f, 5f);
            storefrontDepth = Mathf.Clamp(storefrontDepth, 0.05f, 0.8f);
            roofFurnitureMinHeight = Mathf.Max(3f, roofFurnitureMinHeight);
            roofFurnitureChance = Mathf.Clamp01(roofFurnitureChance);
            parapetChance = Mathf.Clamp01(parapetChance);
            lod1Triangles = Mathf.Max(lod2Triangles, lod1Triangles);
            lod0Triangles = Mathf.Max(lod1Triangles, lod0Triangles);
            if (paletteColors == null || paletteColors.Length == 0)
            {
                paletteColors = new[] { new Color(0.62f, 0.58f, 0.52f) };
            }
        }
    }
}
