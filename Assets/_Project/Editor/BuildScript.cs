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
        /// Ships the art textures uncompressed. The source PNGs have no .meta of their own, so Unity imports them with
        /// its default block compression, and a block format the client cannot decode samples as black - the whole city
        /// then renders as a dark photograph of nothing while every light and every transform is correct. The atlas set
        /// is small, so uncompressed costs a few megabytes at most and removes a whole class of "black art" reports.
        /// </summary>
        static void MakeArtTexturesReadable()
        {
            string[] folders = { "Assets/Resources/OpenCity/Textures" };
            string[] guids = AssetDatabase.FindAssets("t:Texture2D", folders);
            int changed = 0;
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (!(AssetImporter.GetAtPath(path) is TextureImporter importer)) continue;
                if (importer.textureCompression == TextureImporterCompression.Uncompressed) continue;

                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.SaveAndReimport();
                changed++;
            }

            Debug.Log("[BuildScript] art textures uncompressed: " + changed + " of " + guids.Length);
        }

        public static void BuildWebGL()
        {
            // Art textures are shipped with Unity's default import: uncompressing the atlas added roughly half an hour
            // to every CI build and did not change the frame, so it is documented in docs/STATUS.md instead of enabled.

            // Brotli, pre-compressed at build time. The host is Zerops, which serves the files exactly as given, so a
            // .br body is delivered with Content-Encoding: br and the browser decompresses it — the deploy must send
            // that header (see the PR note). The earlier "mangled build" was a Cloudflare tunnel that stripped
            // Content-Encoding, leaving the browser to parse brotli bytes as the .wasm; with no edge proxy in front of
            // Zerops that failure mode is gone, and brotli cuts the download by roughly a third versus Disabled.
            // Zerops' edge strips Content-Encoding from responses, so a pre-compressed .br body reaches the browser
            // as raw brotli bytes and Unity never instantiates (measured: 200 with content-length but no
            // content-encoding). Uncompressed ships; the edge compresses on the wire instead.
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
