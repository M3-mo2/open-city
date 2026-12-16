using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace OpenCity.Presentation
{
    /// <summary>
    /// The post-processing stack as code, so the look of the frame does not depend on a hand-edited asset surviving a
    /// version migration. <see cref="Apply"/> fills a profile from scratch (used when no volume exists in the scene);
    /// <see cref="Ensure"/> only adds what is missing (used on the shipped StaticVolumeProfile.asset).
    /// </summary>
    public static class PostProcessingProfile
    {
        // ---- the look, in one place -------------------------------------------------------------------------
        public const float BloomThreshold = 0.9f;
        public const float BloomIntensity = 0.4f;
        public const float BloomScatter = 0.62f;
        public const float VignetteIntensity = 0.28f;
        public const float VignetteSmoothness = 0.45f;
        public const float Saturation = 8f;
        public const float Contrast = 12f;
        public const float PostExposure = 0.05f;

        /// <summary>Fills every override, adding the components first when the profile does not have them.</summary>
        public static void Apply(VolumeProfile profile) => Fill(profile, true);

        /// <summary>Adds any component the profile is missing and leaves the authored values of the rest alone.</summary>
        public static void Ensure(VolumeProfile profile) => Fill(profile, false);

        static void Fill(VolumeProfile profile, bool overwrite)
        {
            if (profile == null) return;

            // ACES: the reference filmic curve. Without it, HDR values above 1 hard-clip and the bloom reads as a
            // white hole instead of a glow.
            var tonemapping = EnsureComponent<Tonemapping>(profile, out bool addedTonemapping);
            if (overwrite || addedTonemapping) tonemapping.mode.Override(TonemappingMode.ACES);

            var bloom = EnsureComponent<Bloom>(profile, out bool addedBloom);
            if (overwrite || addedBloom)
            {
                bloom.threshold.Override(BloomThreshold);
                bloom.intensity.Override(BloomIntensity);
                bloom.scatter.Override(BloomScatter);
                // Quarter-resolution bloom with a clamp: on WebGL the mip chain is the expensive part, and a
                // coherent glow does not need 1080p in its first mip.
                bloom.downscale.Override(BloomDownscaleMode.Quarter);
                bloom.highQualityFiltering.Override(false);
                bloom.maxIterations.Override(4);
            }

            var vignette = EnsureComponent<Vignette>(profile, out bool addedVignette);
            if (overwrite || addedVignette)
            {
                vignette.intensity.Override(VignetteIntensity);
                vignette.smoothness.Override(VignetteSmoothness);
                vignette.rounded.Override(true);
                vignette.color.Override(new Color(0.02f, 0.03f, 0.05f, 1f));
            }

            var colour = EnsureComponent<ColorAdjustments>(profile, out bool addedColour);
            if (overwrite || addedColour)
            {
                colour.saturation.Override(Saturation);
                colour.contrast.Override(Contrast);
                colour.postExposure.Override(PostExposure);
            }
        }

        static T EnsureComponent<T>(VolumeProfile profile, out bool added) where T : VolumeComponent
        {
            if (profile.TryGet<T>(out T existing) && existing != null)
            {
                added = false;
                return existing;
            }

            added = true;
            return profile.Add<T>(true);
        }
    }
}
