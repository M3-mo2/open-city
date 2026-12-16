using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace OpenCity.Presentation
{
    /// <summary>
    /// Turns a runtime-created Camera into a URP camera with post-processing, and makes sure exactly one global
    /// <see cref="Volume"/> exists. The bootstrap never names a URP type: it calls these two methods, so keeping the
    /// render-pipeline dependency out of the gameplay assemblies is a compile-time guarantee rather than a habit.
    /// </summary>
    public static class CameraLook
    {
        /// <summary>Name of the volume object created when the scene has none.</summary>
        public const string VolumeObjectName = "PostFX";

        /// <summary>
        /// Enables post-processing on a camera. A URP camera without <c>renderPostProcessing</c> ignores every volume in
        /// the scene, which is the "we added ACES and nothing changed" trap.
        /// </summary>
        public static UniversalAdditionalCameraData Wire(Camera camera)
        {
            if (camera == null) return null;

            UniversalAdditionalCameraData data = camera.GetUniversalAdditionalCameraData();
            if (data == null) return null;

            data.renderPostProcessing = true;
            data.renderShadows = true;
            // MSAA comes from the pipeline asset (2x); FXAA on top would only blur the window grid.
            data.antialiasing = AntialiasingMode.None;
            return data;
        }

        /// <summary>
        /// Returns the global volume the scene ships, or creates one carrying a profile built in code. The shipped
        /// profile wins when it is complete: <see cref="PostProcessingProfile.Ensure"/> only fills in what is missing.
        /// </summary>
        public static Volume EnsureVolume()
        {
            Volume volume = Object.FindAnyObjectByType<Volume>();

            if (volume == null)
            {
                var go = new GameObject(VolumeObjectName);
                volume = go.AddComponent<Volume>();
                volume.isGlobal = true;
                volume.priority = 10f;
                volume.weight = 1f;
            }

            if (volume.sharedProfile == null)
            {
                var profile = ScriptableObject.CreateInstance<VolumeProfile>();
                profile.name = "StaticVolumeProfile (runtime)";
                profile.hideFlags = HideFlags.DontSave;
                PostProcessingProfile.Apply(profile);
                volume.sharedProfile = profile;
            }
            else
            {
                PostProcessingProfile.Ensure(volume.sharedProfile);
            }

            return volume;
        }
    }
}
