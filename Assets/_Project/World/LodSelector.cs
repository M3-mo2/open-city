using UnityEngine;

namespace OpenCity.World
{
    /// <summary>What a chunk object should draw at a given distance: three meshes, one billboard, or nothing.</summary>
    public enum LodLevel
    {
        /// <summary>Full mesh; the only level with real silhouettes and collision-grade detail.</summary>
        Lod0 = 0,

        /// <summary>Mid mesh, still a mesh; keeps the roofline readable on the next block.</summary>
        Lod1 = 1,

        /// <summary>Decimated far mesh; no interior detail.</summary>
        Lod2 = 2,

        /// <summary>Two-quad billboard with baked normals and AO; fills the skyline without a mesh.</summary>
        Impostor = 3,

        /// <summary>Nothing drawn; also the result for an object too small to matter at its distance.</summary>
        Culled = 4
    }

    /// <summary>Distance first, triangle budget second: the LOD a building needs is maths, so a threshold regression fails a test.</summary>
    public readonly struct LodSelector
    {
        public readonly float Lod1Distance;
        public readonly float Lod2Distance;
        public readonly float ImpostorDistance;
        public readonly float CullDistance;
        public readonly float MinScreenCoverage;
        public readonly int Lod0Triangles;
        public readonly int Lod1Triangles;
        public readonly int Lod2Triangles;
        public readonly int ImpostorTriangles;
        public readonly int TriangleBudget;

        public LodSelector(float lod1Distance, float lod2Distance, float impostorDistance, float cullDistance,
            float minScreenCoverage, int lod0Triangles, int lod1Triangles, int lod2Triangles, int impostorTriangles,
            int triangleBudget)
        {
            Lod1Distance = lod1Distance;
            Lod2Distance = lod2Distance;
            ImpostorDistance = impostorDistance;
            CullDistance = cullDistance;
            MinScreenCoverage = minScreenCoverage;
            Lod0Triangles = lod0Triangles;
            Lod1Triangles = lod1Triangles;
            Lod2Triangles = lod2Triangles;
            ImpostorTriangles = impostorTriangles;
            TriangleBudget = triangleBudget;
        }

        /// <summary>Selector built from the project's single world config.</summary>
        public static LodSelector FromConfig(WorldConfig config)
        {
            return new LodSelector(config.lod1Distance, config.lod2Distance, config.impostorDistance,
                config.cullDistance, config.minScreenCoverage, config.lod0Triangles, config.lod1Triangles,
                config.lod2Triangles, config.impostorTriangles, config.triangleBudgetPerObject);
        }

        /// <summary>Pick the level for one object using the config's triangle budget.</summary>
        public LodLevel Select(float distance, float screenCoverage) =>
            SelectWithinBudget(distance, screenCoverage, TriangleBudget);

        /// <summary>
        /// Pick the level for one object against an explicit triangle budget. Distance decides first; the budget is a
        /// ceiling that only ever pushes the choice coarser (never finer), because an over-budget mesh costs more than
        /// an under-detailed one.
        /// </summary>
        public LodLevel SelectWithinBudget(float distance, float screenCoverage, int triangleBudget)
        {
            if (distance > CullDistance) return LodLevel.Culled;
            if (screenCoverage < MinScreenCoverage) return LodLevel.Culled;

            LodLevel level;
            if (distance < Lod1Distance) level = LodLevel.Lod0;
            else if (distance < Lod2Distance) level = LodLevel.Lod1;
            else if (distance < ImpostorDistance) level = LodLevel.Lod2;
            else level = LodLevel.Impostor;

            return ClampToBudget(level, triangleBudget);
        }

        /// <summary>Steps the level coarser until its triangle count fits; the impostor is the floor.</summary>
        public LodLevel ClampToBudget(LodLevel level, int triangleBudget)
        {
            if (level == LodLevel.Culled) return LodLevel.Culled;
            if (triangleBudget <= 0) return LodLevel.Impostor;

            while (level < LodLevel.Impostor && TrianglesFor(level) > triangleBudget)
            {
                level = (LodLevel)((int)level + 1);
            }

            return level;
        }

        /// <summary>Triangle count of one level; Culled is free.</summary>
        public int TrianglesFor(LodLevel level)
        {
            switch (level)
            {
                case LodLevel.Lod0: return Lod0Triangles;
                case LodLevel.Lod1: return Lod1Triangles;
                case LodLevel.Lod2: return Lod2Triangles;
                case LodLevel.Impostor: return ImpostorTriangles;
                default: return 0;
            }
        }

        /// <summary>True when the level draws anything at all.</summary>
        public static bool IsVisible(LodLevel level) => level != LodLevel.Culled;

        /// <summary>True when the level is a billboard, i.e. shadow casting and colliders are off.</summary>
        public static bool IsImpostor(LodLevel level) => level == LodLevel.Impostor;

        /// <summary>
        /// Fraction of the viewport an object of the given world radius covers at the given distance; the culling test
        /// uses it so a lamp post 500 m out disappears while a tower at the same distance keeps its impostor.
        /// </summary>
        public static float ProjectedCoverage(float worldRadius, float distance, float verticalFovDegrees)
        {
            if (worldRadius <= 0f) return 0f;
            if (distance <= worldRadius) return 1f;
            float halfFov = verticalFovDegrees * 0.5f * Mathf.Deg2Rad;
            float halfHeightAtDistance = Mathf.Tan(halfFov) * distance;
            if (halfHeightAtDistance <= 0f) return 1f;
            float fraction = worldRadius / halfHeightAtDistance;
            return fraction >= 1f ? 1f : fraction;
        }
    }
}
