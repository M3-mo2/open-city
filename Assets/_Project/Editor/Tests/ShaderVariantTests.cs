using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using OpenCity.World;
using UnityEngine;
using UnityEngine.TestTools;

namespace OpenCity.Editor.Tests
{
    /// <summary>
    /// Pins the material-asset path that replaced the always-included URP shaders. URP Lit/Unlit/Simple Lit in
    /// GraphicsSettings.m_AlwaysIncludedShaders are exempt from variant stripping: that build compiled 294,912
    /// variants at ~10/s (27,321 ready after 2,529 s) instead of finishing in minutes. A material asset that ships
    /// in the build drags in only the variants it actually uses, so the city must take its materials from the
    /// config's assets and only fall back to <see cref="Shader.Find"/> when the config has none.
    /// </summary>
    public class ShaderVariantTests
    {
        WorldConfig m_World;
        CityLayoutConfig m_Layout;
        GameObject m_City;
        Material[] m_Palette;
        Material[] m_Props;
        Material m_Ground;
        Material m_Pavement;

        [SetUp]
        public void SetUp()
        {
            m_World = ScriptableObject.CreateInstance<WorldConfig>();
            m_World.chunksPerAxis = 16;
            m_World.residencyRadius = 1;

            m_Layout = ScriptableObject.CreateInstance<CityLayoutConfig>();
            m_Layout.cellSize = m_World.chunkSize;
            m_Layout.paletteColors = new[] { Color.gray, Color.gray, Color.gray };

            // Only has to be a shader that exists in the editor; nothing under test looks it up in the asset path.
            Shader standIn = StandInShader();
            m_Palette = new[] { MakeMaterial(standIn, "Band0"), MakeMaterial(standIn, "Band1"), MakeMaterial(standIn, "Band2") };
            m_Ground = MakeMaterial(standIn, "Ground");
            m_Pavement = MakeMaterial(standIn, "Pavement");
            m_Props = new[] { MakeMaterial(standIn, "Lamp"), MakeMaterial(standIn, "Foliage"), MakeMaterial(standIn, "Bench") };

            m_City = new GameObject("City");
        }

        [TearDown]
        public void TearDown()
        {
            CityBuilder.ShaderResolver = Shader.Find;
            Object.DestroyImmediate(m_City);
            Object.DestroyImmediate(m_World);
            Object.DestroyImmediate(m_Layout);
        }

        [Test]
        public void ConfigMaterialAssetsReplaceTheShaderLookupAndAreSharedByEveryChunk()
        {
            m_Layout.palette = m_Palette;
            m_Layout.groundMaterial = m_Ground;
            m_Layout.pavementMaterial = m_Pavement;
            m_Layout.propMaterials = m_Props;

            // This is the shipped player: the material assets carry the shader, so nothing has to be found by name.
            // Every lookup failing is the strongest form of "the assets were enough".
            CityBuilder.ShaderResolver = _ => null;
            int reportsBefore = CityBuilder.MissingShaderReports;

            var builder = m_City.AddComponent<CityBuilder>();
            builder.Bind(m_World, m_Layout, null, 7);

            Assert.IsTrue(builder.MaterialsReady, "the config's material assets must be enough without Shader.Find");

            GameObject first = builder.BuildChunk(new ChunkCoord(0, 0));
            GameObject second = builder.BuildChunk(new ChunkCoord(1, 1));
            Assert.NotNull(first);
            Assert.NotNull(second);

            AssertEveryRendererUsesOnlyConfigAssets(first);
            AssertEveryRendererUsesOnlyConfigAssets(second);

            Assert.AreSame(m_Ground, MaterialOf(first, "Ground"), "the ground must render the config's ground asset");
            Assert.AreSame(m_Pavement, MaterialOf(first, "Pavements"), "the pavements must render the config's pavement asset");
            Assert.AreSame(m_Ground, MaterialOf(second, "Ground"));
            Assert.AreSame(m_Pavement, MaterialOf(second, "Pavements"));

            // One instance, two chunks: the builder adopts the asset array instead of cloning a material per chunk.
            Assert.AreSame(MaterialOf(first, "Buildings"), MaterialOf(second, "Buildings"),
                "both chunks must share the same building material instance");
            Assert.AreSame(MaterialOf(first, "Props"), MaterialOf(second, "Props"));

            Assert.AreEqual(reportsBefore, CityBuilder.MissingShaderReports,
                "the material-asset path must not log the stripped-shader error");

            builder.ReleaseAll();
        }

        [Test]
        public void WithoutConfigMaterialsTheFallbackStillReportsOnceAndBuildsNothing()
        {
            // Control for the test above: no material assets in the config and no shader to find is still the
            // stripped-shader player, and it must still say so once instead of throwing per chunk.
            // The report is process-wide, so another test may already have spent it; expecting a log that will
            // not come fails the run, hence the guard.
            bool willLog = CityBuilder.MissingShaderReports == 0;
            if (willLog) LogAssert.Expect(LogType.Error, new Regex("No lit shader in this player"));

            CityBuilder.ShaderResolver = _ => null;
            int reportsBefore = CityBuilder.MissingShaderReports;

            var builder = m_City.AddComponent<CityBuilder>();
            builder.Bind(m_World, m_Layout, null, 7);

            Assert.IsFalse(builder.MaterialsReady, "no config materials and no shader leaves the builder without materials");
            Assert.IsNull(builder.BuildChunk(new ChunkCoord(0, 0)), "no material means no chunk");
            Assert.IsNull(builder.BuildChunk(new ChunkCoord(1, 1)), "the second chunk must fail the same way");
            Assert.AreEqual(0, builder.LiveMeshCount);
            Assert.AreEqual(0, builder.ResidentChunks);
            Assert.AreEqual(reportsBefore + (willLog ? 1 : 0), CityBuilder.MissingShaderReports,
                "the fallback reports once per process");
            Assert.LessOrEqual(CityBuilder.MissingShaderReports, 1, "one error, never one per chunk");
        }

        [Test]
        public void IncompleteConfigMaterialsFallBackToTheShaderPath()
        {
            // A half-filled config (palette but no ground) must not hand the renderer a null material.
            m_Layout.palette = m_Palette;
            m_Layout.groundMaterial = null;
            m_Layout.pavementMaterial = m_Pavement;
            m_Layout.propMaterials = m_Props;

            CityBuilder.ShaderResolver = _ => Shader.Find("Sprites/Default");
            var builder = m_City.AddComponent<CityBuilder>();
            builder.Bind(m_World, m_Layout, null, 7);

            Assert.IsTrue(builder.MaterialsReady);
            GameObject chunk = builder.BuildChunk(new ChunkCoord(0, 0));
            Assert.NotNull(chunk);

            Material ground = MaterialOf(chunk, "Ground");
            Assert.NotNull(ground, "the ground must never end up without a material");
            Assert.AreNotSame(m_Palette[0], MaterialOf(chunk, "Buildings"),
                "a half-filled config must fall back as a whole instead of adopting only the palette");
            AssertNoMissingMaterials(chunk);
            builder.ReleaseAll();
        }

        static Shader StandInShader()
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            return shader;
        }

        static Material MakeMaterial(Shader shader, string name) => new Material(shader) { name = name };

        static Material MaterialOf(GameObject chunkRoot, string childName)
        {
            MeshRenderer[] renderers = chunkRoot.GetComponentsInChildren<MeshRenderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i].gameObject.name != childName) continue;
                Material[] materials = renderers[i].sharedMaterials;
                return materials != null && materials.Length > 0 ? materials[0] : null;
            }

            return null;
        }

        void AssertEveryRendererUsesOnlyConfigAssets(GameObject chunkRoot)
        {
            var allowed = new List<Material>(m_Palette.Length + m_Props.Length + 2);
            allowed.AddRange(m_Palette);
            allowed.Add(m_Ground);
            allowed.Add(m_Pavement);
            allowed.AddRange(m_Props);

            MeshRenderer[] renderers = chunkRoot.GetComponentsInChildren<MeshRenderer>(true);
            Assert.Greater(renderers.Length, 0, "a built chunk must have renderers");

            for (int i = 0; i < renderers.Length; i++)
            {
                Material[] materials = renderers[i].sharedMaterials;
                Assert.NotNull(materials, renderers[i].gameObject.name + " has no materials");
                for (int m = 0; m < materials.Length; m++)
                {
                    Assert.NotNull(materials[m], renderers[i].gameObject.name + " slot " + m + " has no material");
                    Assert.IsTrue(Contains(allowed, materials[m]),
                        renderers[i].gameObject.name + " uses '" + materials[m].name + "', which no config field supplies");
                }
            }
        }

        static void AssertNoMissingMaterials(GameObject chunkRoot)
        {
            MeshRenderer[] renderers = chunkRoot.GetComponentsInChildren<MeshRenderer>(true);
            Assert.Greater(renderers.Length, 0, "a built chunk must have renderers");
            for (int i = 0; i < renderers.Length; i++)
            {
                Material[] materials = renderers[i].sharedMaterials;
                Assert.NotNull(materials, renderers[i].gameObject.name + " has no materials");
                for (int m = 0; m < materials.Length; m++)
                {
                    Assert.NotNull(materials[m], renderers[i].gameObject.name + " slot " + m + " has no material");
                }
            }
        }

        static bool Contains(List<Material> materials, Material needle)
        {
            for (int i = 0; i < materials.Count; i++)
            {
                if (ReferenceEquals(materials[i], needle)) return true;
            }

            return false;
        }
    }
}
