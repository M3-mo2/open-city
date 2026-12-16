using System;
using UnityEngine;

namespace OpenCity.World
{
    /// <summary>Tunables for every streaming, LOD and day/night decision, so a bigger city or a tighter budget stays an asset edit.</summary>
    [CreateAssetMenu(menuName = "OpenCity/World Config", fileName = "WorldConfig")]
    public sealed class WorldConfig : ScriptableObject
    {
        [Header("Chunk Grid")]
        [Tooltip("Edge length of one chunk, metres. 256 m is one city block cluster at our scale.")]
        [Min(16f)] public float chunkSize = 256f;

        [Tooltip("Chunks along one world axis; 16 gives the 4 km x 4 km map. World size = chunkSize * this.")]
        [Min(1)] public int chunksPerAxis = 16;

        [Tooltip("Rings of chunks kept fully resident around the player's chunk (1 = 3x3).")]
        [Min(0)] public int residencyRadius = 1;

        [Tooltip("Rings of chunks that still get an impostor billboard rather than being culled outright (2 = 5x5).")]
        [Min(0)] public int impostorRadius = 2;

        [Tooltip("Hard ceiling on simultaneously resident chunks; memory pressure evicts the farthest first.")]
        [Min(1)] public int maxResidentChunks = 12;

        [Tooltip("Size of the texture set a single chunk may pull in, MB. Used by the importer and the perf tests.")]
        [Min(1f)] public float textureSetBudgetMB = 512f;

        [Header("Streaming Budget")]
        [Tooltip("Milliseconds of main-thread work the chunk streaming may spend per frame. WebGL has no worker threads.")]
        [Min(0f)] public float loadBudgetMsPerFrame = 2f;

        [Tooltip("Hard cap on streaming operations dispatched in one frame regardless of the millisecond budget.")]
        [Min(1)] public int maxOperationsPerFrame = 4;

        [Tooltip("Cost model for one chunk load, ms. The budget divides by this, so the cap is deterministic in tests.")]
        [Min(0.01f)] public float estimatedChunkLoadMs = 0.9f;

        [Tooltip("Cost model for one chunk release, ms; releasing is never as expensive as loading.")]
        [Min(0.01f)] public float estimatedChunkUnloadMs = 0.15f;

        [Tooltip("Chunk loads allowed to be in flight at once; WebGL wants this small.")]
        [Min(1)] public int maxConcurrentLoads = 2;

        [Header("Hysteresis")]
        [Tooltip("Extra rings a resident chunk keeps before it may be evicted. This is what stops border thrash.")]
        [Min(0)] public int unloadHysteresisChunks = 1;

        [Tooltip("Seconds a chunk must stay outside the keep radius before eviction starts. Second line of defence.")]
        [Min(0f)] public float unloadHysteresisSeconds = 1.5f;

        [Tooltip("Delay before the first retry of a failed chunk load, seconds. Doubles per consecutive failure.")]
        [Min(0.01f)] public float retryBaseDelaySeconds = 0.5f;

        [Tooltip("Ceiling for the exponential retry backoff, seconds.")]
        [Min(0.01f)] public float retryMaxDelaySeconds = 8f;

        [Header("LOD Distances (m)")]
        [Tooltip("Below this distance a chunk renders LOD0. 0 means LOD0 starts at the camera.")]
        [Min(0f)] public float lod0Distance = 0f;

        [Tooltip("Distance at which LOD1 replaces LOD0, m.")]
        [Min(0f)] public float lod1Distance = 60f;

        [Tooltip("Distance at which LOD2 replaces LOD1, m.")]
        [Min(0f)] public float lod2Distance = 140f;

        [Tooltip("Distance at which the impostor billboard replaces LOD2, m.")]
        [Min(0f)] public float impostorDistance = 400f;

        [Tooltip("Beyond this distance the object is culled entirely, m.")]
        [Min(0f)] public float cullDistance = 900f;

        [Tooltip("Screen coverage below which a distant object is culled even inside the impostor range.")]
        [Range(0f, 0.1f)] public float minScreenCoverage = 0.0004f;

        [Header("LOD Triangles")]
        [Tooltip("Triangles in the LOD0 mesh of a standard chunk building block.")]
        [Min(0)] public int lod0Triangles = 42000;

        [Tooltip("Triangles in the LOD1 mesh of a standard chunk building block.")]
        [Min(0)] public int lod1Triangles = 9500;

        [Tooltip("Triangles in the LOD2 mesh of a standard chunk building block.")]
        [Min(0)] public int lod2Triangles = 2100;

        [Tooltip("Triangles in an impostor billboard (two quads).")]
        [Min(0)] public int impostorTriangles = 4;

        [Tooltip("Triangles one object may draw; the LOD selector steps down until it fits.")]
        [Min(0)] public int triangleBudgetPerObject = 48000;

        [Header("Time Of Day")]
        public TimeOfDaySettings timeOfDay = new TimeOfDaySettings();

        /// <summary>World edge length in metres, derived so no second copy of the number can drift.</summary>
        public float WorldSize => chunkSize * chunksPerAxis;

        /// <summary>Radius that still counts as resident, rings of chunks.</summary>
        public int KeepRadius => residencyRadius + unloadHysteresisChunks;

        /// <summary>Grid built from this config; callers hold one instead of rebuilding per query.</summary>
        public ChunkGrid BuildGrid() => new ChunkGrid(chunkSize, chunksPerAxis);

        void OnValidate()
        {
            chunkSize = Mathf.Max(16f, chunkSize);
            chunksPerAxis = Mathf.Max(1, chunksPerAxis);
            residencyRadius = Mathf.Max(0, residencyRadius);
            impostorRadius = Mathf.Max(residencyRadius + 1, impostorRadius);
            maxResidentChunks = Mathf.Max(1, maxResidentChunks);
            maxOperationsPerFrame = Mathf.Max(1, maxOperationsPerFrame);
            maxConcurrentLoads = Mathf.Max(1, maxConcurrentLoads);
            retryMaxDelaySeconds = Mathf.Max(retryBaseDelaySeconds, retryMaxDelaySeconds);
            lod1Distance = Mathf.Max(lod0Distance, lod1Distance);
            lod2Distance = Mathf.Max(lod1Distance + 1f, lod2Distance);
            impostorDistance = Mathf.Max(lod2Distance + 1f, impostorDistance);
            cullDistance = Mathf.Max(impostorDistance, cullDistance);
            lod0Triangles = Mathf.Max(lod1Triangles, lod0Triangles);
            lod1Triangles = Mathf.Max(lod2Triangles, lod1Triangles);
            lod2Triangles = Mathf.Max(impostorTriangles, lod2Triangles);
            if (timeOfDay == null) timeOfDay = new TimeOfDaySettings();
        }
    }

    /// <summary>The day/night ramp as data — curves for brightness, gradients for tint — so the look of 16:00 is a design decision.</summary>
    [Serializable]
    public sealed class TimeOfDaySettings
    {
        [Tooltip("Sun elevation offset in degrees; the sun rises at normalized 0.25 and sets at 0.75.")]
        [Range(-180f, 180f)] public float sunElevationOffset;

        [Tooltip("Sun compass direction, degrees. Fixed for the whole day at our latitude.")]
        [Range(0f, 360f)] public float sunAzimuth = 200f;

        [Tooltip("Directional light intensity over the day; x = normalized time, y = 0..1 of maxIntensity. " +
                 "The 0.30-0.50 plateau is what makes 0.38 (the start hour) read as full morning light rather " +
                 "than a dim dawn: the old curve reached only 0.63 of its peak (0.85 intensity) at that hour.")]
        public AnimationCurve sunIntensity = new AnimationCurve(
            new Keyframe(0f, 0.02f), new Keyframe(0.22f, 0.35f), new Keyframe(0.25f, 0.45f),
            new Keyframe(0.30f, 0.95f), new Keyframe(0.38f, 1f), new Keyframe(0.5f, 1f),
            new Keyframe(0.70f, 0.95f), new Keyframe(0.75f, 0.45f), new Keyframe(0.78f, 0.45f), new Keyframe(1f, 0.02f));

        [Tooltip("Ambient intensity over the day, same x axis as the sun curve. The 0.0 and 0.25 keys are the " +
                 "shipped night values; the 0.30-0.38 shoulder is what lifts a wall the sun does not hit.")]
        public AnimationCurve ambientIntensity = new AnimationCurve(
            new Keyframe(0f, 0.12f), new Keyframe(0.22f, 0.36f), new Keyframe(0.25f, 0.40f),
            new Keyframe(0.30f, 0.95f), new Keyframe(0.38f, 0.92f), new Keyframe(0.5f, 0.85f),
            new Keyframe(0.70f, 0.85f), new Keyframe(0.75f, 0.40f), new Keyframe(0.78f, 0.32f), new Keyframe(1f, 0.12f));

        [Tooltip("Sun tint over the day: night blue, sunrise amber, noon white.")]
        public Gradient sunColour = DefaultSunColour();

        [Tooltip("Ambient/sky tint over the day, kept flatter than the sun so shadows never go black.")]
        public Gradient ambientColour = DefaultAmbientColour();

        [Tooltip("Peak directional light intensity the sun curve multiplies, in Unity units. 1.9 puts mid-morning " +
                 "at 1.9 after the 0.38 key, so a URP Lit façade at 0.5 albedo lands near 0.9 linear before ACES.")]
        [Min(0f)] public float maxSunIntensity = 1.9f;

        [Tooltip("Peak ambient intensity, in Unity units. Unchanged, so midnight stays at 0.12; the morning lift " +
                 "comes from the curve, not from a new ceiling.")]
        [Min(0f)] public float maxAmbientIntensity = 1f;

        /// <summary>Sun intensity at a normalized day time, already scaled by the peak.</summary>
        public float SunIntensityAt(float normalized) =>
            sunIntensity != null ? Mathf.Max(0f, sunIntensity.Evaluate(normalized)) * maxSunIntensity : 0f;

        /// <summary>Ambient intensity at a normalized day time, already scaled by the peak.</summary>
        public float AmbientIntensityAt(float normalized) =>
            ambientIntensity != null ? Mathf.Max(0f, ambientIntensity.Evaluate(normalized)) * maxAmbientIntensity : 0f;

        /// <summary>Sun tint at a normalized day time.</summary>
        public Color SunColourAt(float normalized) =>
            sunColour != null ? sunColour.Evaluate(Mathf.Clamp01(normalized)) : Color.white;

        /// <summary>Ambient tint at a normalized day time.</summary>
        public Color AmbientColourAt(float normalized) =>
            ambientColour != null ? ambientColour.Evaluate(Mathf.Clamp01(normalized)) : Color.white;

        static Gradient DefaultSunColour()
        {
            var g = new Gradient { mode = GradientMode.Blend };
            g.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(0.16f, 0.22f, 0.42f), 0f),
                    new GradientColorKey(new Color(0.72f, 0.46f, 0.30f), 0.22f),
                    new GradientColorKey(new Color(0.92f, 0.62f, 0.40f), 0.25f),
                    // Mid-morning is already neutral white: without this key 0.38 sits between the amber sunrise
                    // and noon white and hands the whole city an orange cast.
                    new GradientColorKey(new Color(1f, 0.96f, 0.90f), 0.38f),
                    new GradientColorKey(new Color(1f, 0.97f, 0.92f), 0.5f),
                    new GradientColorKey(new Color(0.90f, 0.58f, 0.34f), 0.75f),
                    new GradientColorKey(new Color(0.16f, 0.22f, 0.42f), 1f)
                },
                new[]
                {
                    new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.5f), new GradientAlphaKey(1f, 1f)
                });
            return g;
        }

        static Gradient DefaultAmbientColour()
        {
            var g = new Gradient { mode = GradientMode.Blend };
            g.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(0.10f, 0.13f, 0.22f), 0f),
                    new GradientColorKey(new Color(0.50f, 0.52f, 0.58f), 0.25f),
                    // Sky bounce at 0.38: bright enough that a wall in shadow still shows its material.
                    new GradientColorKey(new Color(0.70f, 0.76f, 0.86f), 0.38f),
                    new GradientColorKey(new Color(0.68f, 0.75f, 0.85f), 0.5f),
                    new GradientColorKey(new Color(0.45f, 0.38f, 0.38f), 0.75f),
                    new GradientColorKey(new Color(0.10f, 0.13f, 0.22f), 1f)
                },
                new[]
                {
                    new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.5f), new GradientAlphaKey(1f, 1f)
                });
            return g;
        }
    }
}
