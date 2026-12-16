using System;
using OpenCity.Core;

namespace OpenCity.World
{
    /// <summary>One tier's rendering and streaming budget, already resolved from the table.</summary>
    public readonly struct QualityBudget
    {
        public QualityBudget(int shadowCascadeCount, float shadowDistanceMetres, int shadowmapResolution,
            int msaaSampleCount, bool ssaoEnabled, float bloomIntensity, float renderScale, int textureMipLimitPixels,
            int chunkRadiusRings, int maxResidentChunks)
        {
            ShadowCascadeCount = shadowCascadeCount;
            ShadowDistanceMetres = shadowDistanceMetres;
            ShadowmapResolution = shadowmapResolution;
            MsaaSampleCount = msaaSampleCount;
            SsaoEnabled = ssaoEnabled;
            BloomIntensity = bloomIntensity;
            RenderScale = renderScale;
            TextureMipLimitPixels = textureMipLimitPixels;
            ChunkRadiusRings = chunkRadiusRings;
            MaxResidentChunks = maxResidentChunks;
        }

        /// <summary>Main-light shadow cascades, 1-4.</summary>
        public int ShadowCascadeCount { get; }

        /// <summary>Distance shadows are drawn, metres.</summary>
        public float ShadowDistanceMetres { get; }

        /// <summary>Main-light shadow map edge, pixels.</summary>
        public int ShadowmapResolution { get; }

        /// <summary>MSAA samples; 0 means off (URP's "disabled" is 1 sample, which the target maps).</summary>
        public int MsaaSampleCount { get; }

        /// <summary>Screen-space ambient occlusion feature on/off.</summary>
        public bool SsaoEnabled { get; }

        /// <summary>Bloom intensity; 0 means the bloom volume component is switched off entirely.</summary>
        public float BloomIntensity { get; }

        /// <summary>URP render scale, 1.0 = native.</summary>
        public float RenderScale { get; }

        /// <summary>Largest texture edge the tier may sample, pixels; converted to skipped mips by <see cref="TextureMipSkip"/>.</summary>
        public int TextureMipLimitPixels { get; }

        /// <summary>Rings of chunks kept resident around the player (1 = a 3x3 block).</summary>
        public int ChunkRadiusRings { get; }

        /// <summary>Ceiling on simultaneously resident chunks.</summary>
        public int MaxResidentChunks { get; }

        /// <summary>Mip levels to drop so the 2048-texel PBR set shrinks to <see cref="TextureMipLimitPixels"/>.</summary>
        public int TextureMipSkip => QualityTable.MipSkipFor(TextureMipLimitPixels);
    }

    /// <summary>
    /// The whole quality ladder as one table: every knob is a row, the three tiers are the columns, so the cost of a tier
    /// is read at a glance instead of from three separate switch statements.
    /// </summary>
    public static class QualityTable
    {
        /// <summary>Edge of the PBR texture set the mip limit is measured against, pixels (the shipped 2048 set).</summary>
        public const int ReferenceTextureEdge = 2048;

        //                             Low    Medium   High
        static readonly int[] s_ShadowCascades = { 1, 2, 4 };
        static readonly float[] s_ShadowDistance = { 60f, 110f, 180f };
        static readonly int[] s_ShadowResolution = { 512, 1024, 2048 };
        static readonly int[] s_Msaa = { 0, 2, 4 };
        static readonly bool[] s_Ssao = { false, true, true };
        static readonly float[] s_Bloom = { 0f, 0.3f, 0.4f };
        static readonly float[] s_RenderScale = { 0.75f, 1f, 1f };
        static readonly int[] s_MipLimit = { 256, 512, 1024 };
        static readonly int[] s_ChunkRadius = { 1, 2, 3 };
        // 12 covers 3x3 (9), 28 covers 5x5 (25), 56 covers 7x7 (49): a ceiling under the ring thrashes the border.
        static readonly int[] s_MaxResident = { 12, 28, 56 };

        /// <summary>Column count; kept as a constant so a mistyped row cannot silently shorten the ladder.</summary>
        public const int TierCount = 3;

        /// <summary>The budget for a tier; an out-of-range enum value clamps to the nearest column.</summary>
        public static QualityBudget For(QualityTier tier)
        {
            int column = ColumnOf(tier);
            return new QualityBudget(
                s_ShadowCascades[column],
                s_ShadowDistance[column],
                s_ShadowResolution[column],
                s_Msaa[column],
                s_Ssao[column],
                s_Bloom[column],
                s_RenderScale[column],
                s_MipLimit[column],
                s_ChunkRadius[column],
                s_MaxResident[column]);
        }

        /// <summary>Ladder position of a tier, clamped to the table.</summary>
        public static int ColumnOf(QualityTier tier)
        {
            int column = (int)tier;
            if (column < 0) return 0;
            if (column >= TierCount) return TierCount - 1;
            return column;
        }

        /// <summary>The next tier in F2 order: Low -> Medium -> High -> Low.</summary>
        public static QualityTier Next(QualityTier tier)
        {
            int next = ColumnOf(tier) + 1;
            return next >= TierCount ? QualityTier.Low : (QualityTier)next;
        }

        /// <summary>
        /// Mips to skip so a texture of <see cref="ReferenceTextureEdge"/> texels is sampled at no more than
        /// <paramref name="limitPixels"/> texels. Rounds towards the smaller texture (floor), so a limit between two
        /// powers of two never exceeds the budget.
        /// </summary>
        public static int MipSkipFor(int limitPixels)
        {
            if (limitPixels <= 0) return 0;

            int skip = 0;
            int edge = ReferenceTextureEdge;
            while (edge > limitPixels && skip < 12)
            {
                edge >>= 1;
                skip++;
            }

            return skip;
        }
    }

    /// <summary>
    /// The engine side of a tier. Every method is one knob the applier sets; a fake implements this to prove the
    /// mapping in EditMode without a live URP pipeline, and <see cref="UrpQualityTarget"/> implements it against URP,
    /// the global volume and <see cref="WorldConfig"/>.
    /// </summary>
    public interface IQualityTarget
    {
        void ApplyShadows(int cascadeCount, float distanceMetres, int resolution);
        void ApplyMsaa(int sampleCount);
        void ApplySsao(bool enabled);
        void ApplyBloom(float intensity);
        void ApplyRenderScale(float scale);
        void ApplyTextureMipLimit(int limitPixels);
        void ApplyChunkBudget(int radiusRings, int maxResidentChunks);
    }

    /// <summary>
    /// Turns a tier into live settings through <see cref="IQualityTarget"/>, remembers the player's choice when it is
    /// cycled, and is the object the HUD drives. It touches no Unity API itself, so the mapping is tested against a
    /// recording target instead of a pipeline that only exists in play mode.
    /// </summary>
    public sealed class QualityApplier : IQualityControl
    {
        readonly IQualityTarget m_Target;
        readonly IQualityStore m_Store;

        public QualityApplier(IQualityTarget target, IQualityStore store = null)
        {
            m_Target = target ?? throw new ArgumentNullException(nameof(target));
            m_Store = store;
        }

        /// <summary>Tier currently applied.</summary>
        public QualityTier Tier { get; private set; } = QualityPreference.DefaultTier;

        /// <summary>Budget the current tier maps to.</summary>
        public QualityBudget Budget => QualityTable.For(Tier);

        /// <summary>Applies the tier the URL or the store asks for; returns the tier that ended up live.</summary>
        public QualityTier ApplyFromUrl(string url)
        {
            // Resolve owns the remembering: a valid query value is stored there, an unrecognised one is not, so a typo
            // in a link cannot overwrite the player's saved tier with Medium.
            QualityTier tier = QualityPreference.Resolve(url, m_Store, out QualitySource _);
            return Apply(tier);
        }

        /// <summary>
        /// Applies every knob of one tier. Deliberately does not touch the store: callers that represent a player choice
        /// (<see cref="Cycle"/>, a URL query) persist explicitly, so an unknown query can never erase the saved tier.
        /// </summary>
        public QualityTier Apply(QualityTier tier)
        {
            QualityBudget budget = QualityTable.For(tier);

            m_Target.ApplyShadows(budget.ShadowCascadeCount, budget.ShadowDistanceMetres, budget.ShadowmapResolution);
            m_Target.ApplyMsaa(budget.MsaaSampleCount);
            m_Target.ApplySsao(budget.SsaoEnabled);
            m_Target.ApplyBloom(budget.BloomIntensity);
            m_Target.ApplyRenderScale(budget.RenderScale);
            m_Target.ApplyTextureMipLimit(budget.TextureMipLimitPixels);
            m_Target.ApplyChunkBudget(budget.ChunkRadiusRings, budget.MaxResidentChunks);

            Tier = tier;
            return tier;
        }

        /// <summary>Advances to the next tier (F2), applies it live and remembers it, so a reload keeps the choice.</summary>
        public QualityTier Cycle()
        {
            QualityTier next = Apply(QualityTable.Next(Tier));
            m_Store?.Set(QualityPreference.PrefsKey, QualityPreference.StoredValue(next));
            return next;
        }
    }
}
