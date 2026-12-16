using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace OpenCity.World
{
    /// <summary>
    /// The real <see cref="IQualityTarget"/>: writes the URP pipeline asset (cascades, shadow distance and map, MSAA,
    /// render scale), switches the SSAO renderer feature, drives the global volume's bloom, drops texture mips and sets
    /// the WorldConfig streaming radii. Every property used here is public URP 17 API, so the assembly compiles against
    /// the shipped package instead of reaching for internals. The pipeline and feature objects are the project's assets:
    /// a tier change edits them in memory only, which is what a player needs and what play mode discards on exit.
    /// </summary>
    public sealed class UrpQualityTarget : IQualityTarget
    {
        readonly UniversalRenderPipelineAsset m_Pipeline;
        readonly Volume m_Volume;
        readonly WorldConfig m_WorldConfig;

        public UrpQualityTarget(UniversalRenderPipelineAsset pipeline, Volume volume, WorldConfig worldConfig)
        {
            m_Pipeline = pipeline;
            m_Volume = volume;
            m_WorldConfig = worldConfig;
        }

        /// <summary>
        /// Builds the target from what the running player actually uses: the current render pipeline (GraphicsSettings,
        /// including any quality-level override) and the global volume the bootstrap just ensured.
        /// </summary>
        public static UrpQualityTarget Create(WorldConfig worldConfig, Volume volume)
        {
            var pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (pipeline == null)
            {
                // The built-in pipeline has none of these knobs. Say so once; the tier still trims the chunk radii,
                // which is the part that decides whether a weak device keeps its memory.
                Debug.LogWarning("[Quality] No UniversalRenderPipelineAsset is active; only the streaming budget can be applied.");
            }

            return new UrpQualityTarget(pipeline, volume, worldConfig);
        }

        public void ApplyShadows(int cascadeCount, float distanceMetres, int resolution)
        {
            if (m_Pipeline == null) return;

            // URP throws outside 1..4, so clamp rather than trust the caller (a future tier table edit).
            m_Pipeline.shadowCascadeCount = Mathf.Clamp(cascadeCount, 1, 4);
            m_Pipeline.shadowDistance = Mathf.Max(1f, distanceMetres);
            m_Pipeline.mainLightShadowmapResolution = Mathf.Max(256, resolution);
        }

        public void ApplyMsaa(int sampleCount)
        {
            if (m_Pipeline == null) return;

            // URP counts the disabled state as one sample; 0 is the table's readable "off".
            m_Pipeline.msaaSampleCount = sampleCount <= 1 ? 1 : sampleCount;
        }

        public void ApplyRenderScale(float scale)
        {
            if (m_Pipeline == null) return;
            m_Pipeline.renderScale = Mathf.Clamp(scale, 0.1f, 2f);
        }

        /// <summary>
        /// Switches the ScreenSpaceAmbientOcclusion renderer feature on every renderer of the active pipeline. The direct
        /// route is the public renderer data list; the Resources search is the fallback for a pipeline whose asset cannot
        /// be inspected (and does no harm when both find the same feature).
        /// </summary>
        public void ApplySsao(bool enabled)
        {
            if (m_Pipeline != null)
            {
                System.ReadOnlySpan<ScriptableRendererData> renderers = m_Pipeline.rendererDataList;
                for (int r = 0; r < renderers.Length; r++)
                {
                    ScriptableRendererData data = renderers[r];
                    if (data == null || data.rendererFeatures == null) continue;
                    for (int f = 0; f < data.rendererFeatures.Count; f++)
                    {
                        if (data.rendererFeatures[f] is ScreenSpaceAmbientOcclusion feature) feature.SetActive(enabled);
                    }
                }
            }

            ScreenSpaceAmbientOcclusion[] loaded = Resources.FindObjectsOfTypeAll<ScreenSpaceAmbientOcclusion>();
            for (int i = 0; i < loaded.Length; i++)
            {
                if (loaded[i] != null) loaded[i].SetActive(enabled);
            }
        }

        /// <summary>
        /// Sets bloom on the global volume. Intensity 0 also switches the component off, so the tier that asks for no
        /// bloom pays no blur passes at all instead of a full-resolution chain multiplied by zero.
        /// </summary>
        public void ApplyBloom(float intensity)
        {
            Bloom bloom = FindBloom();
            if (bloom == null) return;

            bloom.active = intensity > 0.0001f;
            bloom.intensity.Override(Mathf.Max(0f, intensity));
        }

        /// <summary>
        /// Drops mips globally, which is what actually shrinks the 15 MB PBR set. The table is expressed in pixels; the
        /// conversion lives in <see cref="QualityTable.MipSkipFor"/> so it is unit-tested.
        /// </summary>
        public void ApplyTextureMipLimit(int limitPixels)
        {
            QualitySettings.globalTextureMipmapLimit = QualityTable.MipSkipFor(limitPixels);
        }

        /// <summary>
        /// Applies the streaming half: the residency ring the chunk directors read every frame, and the ceiling that
        /// bounds resident memory. Both streamers re-read WorldConfig, so a tier change takes effect on the next frame
        /// without respawning the city.
        /// </summary>
        public void ApplyChunkBudget(int radiusRings, int maxResidentChunks)
        {
            if (m_WorldConfig == null) return;

            int radius = Mathf.Max(0, radiusRings);
            m_WorldConfig.residencyRadius = radius;
            m_WorldConfig.maxResidentChunks = Mathf.Max(1, maxResidentChunks);
            // An impostor ring narrower than the resident ring would evict billboards that chunk roots still need.
            if (m_WorldConfig.impostorRadius < radius + 1) m_WorldConfig.impostorRadius = radius + 1;
        }

        Bloom FindBloom()
        {
            Volume volume = m_Volume;
            if (volume == null) volume = Object.FindAnyObjectByType<Volume>();
            if (volume == null) return null;

            // The runtime profile first: it is the instance the volume stack reads, and writing it keeps the shipped
            // StaticVolumeProfile.asset untouched (in the editor a play-mode change must not dirty the authored look).
            if (volume.profile != null && volume.profile.TryGet(out Bloom instance) && instance != null) return instance;

            if (volume.sharedProfile != null && volume.sharedProfile.TryGet(out Bloom shared) && shared != null)
            {
                return shared;
            }

            return null;
        }
    }
}
