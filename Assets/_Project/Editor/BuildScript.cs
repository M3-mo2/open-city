using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace OpenCity.Editor
{
    /// <summary>
    /// The only entry point CI uses. It must exist with this exact name: the workflow calls
    /// OpenCity.Editor.BuildScript.BuildWebGL.
    /// </summary>
    public static class BuildScript
    {
        const string ScenePath = "Assets/_Project/Scenes/Dev.unity";
        const string OutputDir = "build/WebGL/WebGL";

        /// <summary>
        /// Runs when the project loads, before any player is compiled. Doing this inside BuildWebGL made the
        /// player and the editor disagree on ENABLE_INPUT_SYSTEM, which fails with "script class layout is
        /// incompatible between the editor and the player" because PlayerRig has conditionally serialized fields.
        /// </summary>
        [InitializeOnLoadMethod]
        static void EnsureInputSystemOnLoad()
        {
            if (!UnityEditorInternal.InternalEditorUtility.inBatchMode) return;
            EnableInputSystem();
        }

        /// <summary>Sets Active Input Handling to "Both" through Unity's serialized object: a hand-written
        /// ProjectSettings.asset is rejected (activeInputHandler: -1) and a missing key leaves the Input System
        /// backend off, which silently kills the car's throttle in the browser.</summary>
        static void EnableInputSystem()
        {
            var assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset");
            if (assets == null || assets.Length == 0)
            {
                Debug.LogWarning("Could not open ProjectSettings.asset to enable the Input System backend.");
                return;
            }

            var settings = new SerializedObject(assets[0]);
            SerializedProperty handler = settings.FindProperty("activeInputHandler");
            if (handler == null)
            {
                Debug.LogWarning("activeInputHandler not found in ProjectSettings.asset.");
                return;
            }

            handler.intValue = 2; // 0 = legacy, 1 = new Input System, 2 = both
            settings.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssets();
            Debug.Log($"Active Input Handling set to {handler.intValue} (2 = Both).");
        }

        public static void BuildWebGL()
        {

            // Disabled on purpose: a pre-compressed .br body loses its Content-Encoding when it passes through
            // an edge/CDN, so the browser gets brotli bytes it never asked to decode and Unity dies before
            // instantiate (observed: 25 MB body delivered as identity through a Cloudflare tunnel). Left
            // uncompressed, every CDN and static host compresses it on the wire correctly.
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Disabled;
            PlayerSettings.WebGL.memorySize = 1024;
            PlayerSettings.WebGL.dataCaching = true;
            PlayerSettings.SetScriptingBackend(BuildTargetGroup.WebGL, ScriptingImplementation.IL2CPP);
            PlayerSettings.SetManagedStrippingLevel(BuildTargetGroup.WebGL, ManagedStrippingLevel.Medium);

            // Player identity is set here, not in a hand-written ProjectSettings.asset: a partial asset
            // written by hand made the Input System throw "Invalid value of 'activeInputHandler' setting: -1"
            // and every action binding died, so Unity keeps ownership of that file.
            PlayerSettings.companyName = "Open City";
            PlayerSettings.productName = "Open City";
            PlayerSettings.bundleVersion = "0.1.0";

            var scenes = File.Exists(ScenePath) ? new[] { ScenePath } : Array.Empty<string>();
            if (scenes.Length == 0)
            {
                Debug.LogWarning("Dev scene missing; building an empty player so CI still verifies the pipeline.");
            }

            var options = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = OutputDir,
                target = BuildTarget.WebGL,
                options = BuildOptions.None,
            };

            var report = BuildPipeline.BuildPlayer(options);
            var summary = report.summary;
            Debug.Log($"WebGL build: {summary.result} {summary.totalSize / (1024 * 1024)} MB in {summary.totalTime}");

            if (summary.result != BuildResult.Succeeded)
            {
                throw new Exception($"WebGL build failed: {summary.result}");
            }
        }
    }
}
