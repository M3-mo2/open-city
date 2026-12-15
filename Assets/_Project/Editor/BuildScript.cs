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
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Brotli;
            PlayerSettings.WebGL.template = "PROJECT:OpenCity";
            PlayerSettings.WebGL.memorySize = 1024;
            PlayerSettings.WebGL.dataCaching = true;
            PlayerSettings.SetScriptingBackend(BuildTargetGroup.WebGL, ScriptingImplementation.IL2CPP);
            PlayerSettings.SetManagedStrippingLevel(BuildTargetGroup.WebGL, ManagedStrippingLevel.Medium);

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
