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
