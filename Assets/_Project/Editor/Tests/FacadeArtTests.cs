using System.Collections.Generic;
using NUnit.Framework;
using OpenCity.World;
using UnityEngine;

namespace OpenCity.Editor.Tests
{
    /// <summary>
    /// Pins the second measured defect: "the 15 committed façades still render as dark untextured boxes". The FBX
    /// import ships no materials (<c>ArtImportSettings</c> sets <c>materialImportMode = None</c>), so the atlas is
    /// bound at runtime; these tests assert the binding reaches every renderer and that the band tint cannot crush the
    /// atlas back into a dark box.
    /// </summary>
    public class FacadeMaterialTests
    {
        readonly List<Object> m_Created = new List<Object>(12);
        Texture2D m_Atlas;
        ArtCatalog m_Art;

        [SetUp]
        public void SetUp()
        {
            ArtCatalog.Reset();
            // These fixtures pin the textured contract; production ships colour-only by default (?textures=1 opts in).
            ArtCatalog.ForcePlainMaterials = false;
            ArtCatalog.ResetDiagnostics();
            ArtCatalog.ShaderResolver = Shader.Find;

            // The atlas is off by default because multiplying it into this kit's UVs turned the live street black
            // (24/255 with the atlas, 59/255 flat). These tests pin the binding contract that ?atlas=1 turns back on.
            ArtCatalog.UseFacadeAtlas = true;

            m_Atlas = new Texture2D(4, 4) { name = "citykit_colormap_commercial" };
            m_Created.Add(m_Atlas);

            var library = new Dictionary<string, UnityEngine.Object[]>
            {
                ["OpenCity/Textures"] = new UnityEngine.Object[] { m_Atlas },
                ["OpenCity/Buildings/band0"] = new UnityEngine.Object[] { BoxModel("facade_a", new Vector3(1.6f, 2.2f, 0.8f)) }
            };

            ArtCatalog.LoadAll = (path, type) =>
                library.TryGetValue(path, out UnityEngine.Object[] found) ? found : new UnityEngine.Object[0];

            m_Art = ArtCatalog.Build("OpenCity");
        }

        [TearDown]
        public void TearDown()
        {
            ArtCatalog.LoadAll = ArtCatalog.DefaultLoad;
            ArtCatalog.ForcePlainMaterials = true;
            ArtCatalog.UseFacadeAtlas = false;
            ArtCatalog.ShaderResolver = Shader.Find;
            ArtCatalog.UseFacadeAtlas = false;
            ArtCatalog.Reset();
            // These fixtures pin the textured contract; production ships colour-only by default (?textures=1 opts in).
            ArtCatalog.ForcePlainMaterials = false;
            ArtCatalog.ResetDiagnostics();

            for (int i = 0; i < m_Created.Count; i++)
            {
                if (m_Created[i] != null) Object.DestroyImmediate(m_Created[i]);
            }

            m_Created.Clear();
        }

        GameObject BoxModel(string name, Vector3 size)
        {
            var root = new GameObject(name);
            m_Created.Add(root);
            var child = new GameObject(name + "_mesh");
            m_Created.Add(child);
            child.transform.SetParent(root.transform, false);

            var mesh = new Mesh
            {
                name = name + "Mesh",
                bounds = new Bounds(new Vector3(0f, size.y * 0.5f, 0f), size)
            };
            m_Created.Add(mesh);
            child.AddComponent<MeshFilter>().sharedMesh = mesh;
            child.AddComponent<MeshRenderer>();
            return root;
        }

        GameObject InstanceWithRenderers(int count)
        {
            var root = new GameObject("facade_instance");
            m_Created.Add(root);
            for (int i = 0; i < count; i++)
            {
                var child = new GameObject("wall" + i);
                m_Created.Add(child);
                child.transform.SetParent(root.transform, false);
                child.AddComponent<MeshRenderer>();
            }

            return root;
        }

        [Test]
        public void TheBandMaterialBindsTheCommittedAtlas()
        {
            Material band = m_Art.CreateBandMaterial(0, ArtCatalog.FacadeAtlasTint);
            m_Created.Add(band);

            Assert.NotNull(band, "the band material must exist when a lit shader exists");
            Assert.AreSame(m_Atlas, band.GetTexture("_BaseMap"),
                "URP Lit must sample the Kenney colour atlas the façade UVs were authored into");
        }

        [Test]
        public void EveryRendererUnderAFacadeGetsAMaterial()
        {
            Material band = m_Art.CreateBandMaterial(0, ArtCatalog.FacadeAtlasTint);
            m_Created.Add(band);

            GameObject instance = InstanceWithRenderers(3);
            int missing = m_Art.BindFacadeMaterials(instance, band);

            Assert.AreEqual(0, missing, "a null-slot renderer is exactly the FBX-import case and must be repaired");
            MeshRenderer[] renderers = instance.GetComponentsInChildren<MeshRenderer>(true);
            Assert.AreEqual(3, renderers.Length);
            for (int i = 0; i < renderers.Length; i++)
            {
                Assert.AreSame(band, renderers[i].sharedMaterial, "renderer " + i + " has no atlas material");
                Assert.AreSame(m_Atlas, renderers[i].sharedMaterial.GetTexture("_BaseMap"));
            }
        }

        [Test]
        public void AnImportedMaterialWithoutATextureIsReplacedByTheAtlas()
        {
            Material band = m_Art.CreateBandMaterial(0, ArtCatalog.FacadeAtlasTint);
            m_Created.Add(band);

            GameObject instance = InstanceWithRenderers(1);
            var imported = new GameObject("imported_wall");
            m_Created.Add(imported);
            imported.transform.SetParent(instance.transform, false);
            MeshRenderer renderer = imported.AddComponent<MeshRenderer>();
            // What the FBX importer makes when material creation is on but the atlas is not in the model folder.
            renderer.sharedMaterial = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "imported" };
            m_Created.Add(renderer.sharedMaterial);

            int missing = m_Art.BindFacadeMaterials(instance, band);

            Assert.AreEqual(0, missing);
            Assert.AreSame(band, renderer.sharedMaterial, "a textureless imported material must be replaced, not kept");
        }

        [Test]
        public void AFacadeWithNoPossibleMaterialIsReportedOnce()
        {
            ArtCatalog.ResetDiagnostics();
            GameObject instance = InstanceWithRenderers(2);

            Assert.AreEqual(2, m_Art.BindFacadeMaterials(instance, null), "both renderers are still bare");
            Assert.AreEqual(1, ArtCatalog.MissingFacadeMaterialReports, "the log must be one line, not one per renderer");
            Assert.IsNull(instance.GetComponentsInChildren<MeshRenderer>(true)[0].sharedMaterial);
        }

        [Test]
        public void TheFacadeTintCannotCrushTheAtlasBackToADarkBox()
        {
            // Palette band 4 is (0.30, 0.34, 0.40) in the shipped CityLayoutConfig — the multiply that darkened every
            // façade before this fix.
            Color tint = ArtCatalog.FacadeTint(new Color(0.30f, 0.34f, 0.40f));

            Assert.GreaterOrEqual(tint.r, 0.75f, "the atlas colour must survive the band tint");
            Assert.GreaterOrEqual(tint.g, 0.75f);
            Assert.GreaterOrEqual(tint.b, 0.75f);
            Assert.Less(tint.r, 1f, "the band must still be a tint, not a no-op");
        }
    }

    /// <summary>
    /// The builder side: a real chunk, real palette wiring, and the atlas material every band is drawn with.
    /// </summary>
    public class CityBuilderAtlasTests
    {
        WorldConfig m_World;
        CityLayoutConfig m_Layout;
        ModularFacadePalette m_Palette;
        GameObject m_City;
        Texture2D m_Atlas;
        ArtCatalog m_Art;
        readonly List<Object> m_Models = new List<Object>(8);

        [SetUp]
        public void SetUp()
        {
            ArtCatalog.Reset();
            // These fixtures pin the textured contract; production ships colour-only by default (?textures=1 opts in).
            ArtCatalog.ForcePlainMaterials = false;
            ArtCatalog.ResetDiagnostics();
            ArtCatalog.ShaderResolver = Shader.Find;

            // The atlas is off by default because multiplying it into this kit's UVs turned the live street black
            // (24/255 with the atlas, 59/255 flat). These tests pin the binding contract that ?atlas=1 turns back on.
            ArtCatalog.UseFacadeAtlas = true;

            m_Atlas = new Texture2D(4, 4) { name = "citykit_colormap_commercial" };
            var library = new Dictionary<string, UnityEngine.Object[]>
            {
                ["OpenCity/Textures"] = new UnityEngine.Object[] { m_Atlas }
            };

            for (int band = 0; band < ArtCatalog.BandCount; band++)
            {
                var model = new GameObject("facade_band" + band + "_a");
                var child = new GameObject("mesh");
                child.transform.SetParent(model.transform, false);
                var mesh = new Mesh { bounds = new Bounds(new Vector3(0f, 0.5f, 0f), Vector3.one) };
                child.AddComponent<MeshFilter>().sharedMesh = mesh;
                child.AddComponent<MeshRenderer>();
                m_Models.Add(model);
                m_Models.Add(child);
                m_Models.Add(mesh);
                library["OpenCity/Buildings/band" + band] = new UnityEngine.Object[] { model };
            }

            ArtCatalog.LoadAll = (path, type) =>
                library.TryGetValue(path, out UnityEngine.Object[] found) ? found : new UnityEngine.Object[0];
            m_Art = ArtCatalog.Build("OpenCity");

            m_World = ScriptableObject.CreateInstance<WorldConfig>();
            m_World.residencyRadius = 1;
            m_Layout = ScriptableObject.CreateInstance<CityLayoutConfig>();
            m_Layout.cellSize = m_World.chunkSize;
            m_Palette = ScriptableObject.CreateInstance<ModularFacadePalette>();
            m_Palette.bands = new FacadeBand[ArtCatalog.BandCount];
            for (int i = 0; i < m_Palette.bands.Length; i++) m_Palette.bands[i] = new FacadeBand { name = "band" + i };
            m_City = new GameObject("City");
        }

        [TearDown]
        public void TearDown()
        {
            ArtCatalog.LoadAll = ArtCatalog.DefaultLoad;
            ArtCatalog.ForcePlainMaterials = true;
            ArtCatalog.UseFacadeAtlas = false;
            ArtCatalog.ShaderResolver = Shader.Find;
            ArtCatalog.UseFacadeAtlas = false;
            ArtCatalog.Reset();
            // These fixtures pin the textured contract; production ships colour-only by default (?textures=1 opts in).
            ArtCatalog.ForcePlainMaterials = false;
            ArtCatalog.ResetDiagnostics();

            Object.DestroyImmediate(m_City);
            for (int i = 0; i < m_Models.Count; i++)
            {
                if (m_Models[i] != null) Object.DestroyImmediate(m_Models[i]);
            }

            m_Models.Clear();
            Object.DestroyImmediate(m_Palette);
            Object.DestroyImmediate(m_Layout);
            Object.DestroyImmediate(m_World);
            if (m_Atlas != null) Object.DestroyImmediate(m_Atlas);
        }

        [Test]
        public void EveryFacadeBandIsDrawnWithTheAtlasAndNothingIsLeftBare()
        {
            ModularFacadePalette runtime = ModularFacadePalette.FromCatalog(m_Palette, m_Art);
            var builder = m_City.AddComponent<CityBuilder>();
            builder.Bind(m_World, m_Layout, runtime, null, 7, m_Art);

            Assert.IsTrue(builder.UsingModularFacades, "the catalog must switch the palette on");
            for (int band = 0; band < ArtCatalog.BandCount; band++)
            {
                Material material = builder.FacadeMaterialFor(band);
                Assert.NotNull(material, "band " + band + " has committed art but no façade material");
                Assert.AreSame(m_Atlas, material.GetTexture("_BaseMap"), "band " + band + " is not sampling the atlas");
            }

            GameObject root = builder.BuildChunk(new ChunkCoord(0, 0));
            Assert.NotNull(root);
            Assert.Greater(builder.LiveFacadeInstances, 0, "the scenario must actually draw façades");
            Assert.AreEqual(0, ArtCatalog.MissingFacadeMaterialReports, "no façade may be left without a material");
            builder.ReleaseAll();
        }
    }

    /// <summary>
    /// The scale/orientation contract: the catalog normalises a model into a 1x1x1 base-pivot root, and one module
    /// stretched to a building must match that footprint within 5% with its feet on the ground.
    /// </summary>
    public class FacadeScaleTests
    {
        readonly List<Object> m_Created = new List<Object>(8);
        Quaternion m_Saved;

        [SetUp]
        public void SetUp()
        {
            m_Saved = ArtCatalog.ModelCorrection;
            ArtCatalog.ModelCorrection = Quaternion.identity;
        }

        [TearDown]
        public void TearDown()
        {
            ArtCatalog.ModelCorrection = m_Saved;
            for (int i = 0; i < m_Created.Count; i++)
            {
                if (m_Created[i] != null) Object.DestroyImmediate(m_Created[i]);
            }

            m_Created.Clear();
        }

        GameObject Model(string name, Vector3 size)
        {
            var root = new GameObject(name);
            m_Created.Add(root);
            var child = new GameObject(name + "_mesh");
            m_Created.Add(child);
            child.transform.SetParent(root.transform, false);

            var mesh = new Mesh
            {
                name = name + "Mesh",
                bounds = new Bounds(new Vector3(0f, size.y * 0.5f, 0f), size)
            };
            m_Created.Add(mesh);
            child.AddComponent<MeshFilter>().sharedMesh = mesh;
            child.AddComponent<MeshRenderer>();
            return root;
        }

        static void AssertSizeWithin5Percent(Vector3 wanted, Vector3 actual, string what)
        {
            Assert.AreEqual(wanted.x, actual.x, wanted.x * 0.05f, what + " width");
            Assert.AreEqual(wanted.y, actual.y, wanted.y * 0.05f, what + " height");
            Assert.AreEqual(wanted.z, actual.z, wanted.z * 0.05f, what + " depth");
        }

        [Test]
        public void AWrappedModelFitsTheRequestedFootprintWithinFivePercent()
        {
            GameObject wrapped = ArtCatalog.WrapModel(Model("facade_a", new Vector3(1.6f, 2.2f, 0.8f)),
                "facade_a", new Vector3(12f, 20f, 9f), false);
            m_Created.Add(wrapped);

            Bounds bounds = ArtCatalog.MeasureBounds(wrapped);
            AssertSizeWithin5Percent(new Vector3(12f, 20f, 9f), bounds.size, "wrapped façade");
            Assert.AreEqual(0f, bounds.min.y, 0.05f, "the pivot must be at the base: feet on the ground, not half sunk");
            Assert.AreEqual(0f, bounds.center.x, 0.6f, "the model must be centred on its lot in X");
            Assert.AreEqual(0f, bounds.center.z, 0.45f, "and in Z");
        }

        [Test]
        public void AFacadeStretchedToABuildingMatchesItsFootprintWithinFivePercent()
        {
            var palette = ScriptableObject.CreateInstance<ModularFacadePalette>();
            m_Created.Add(palette);
            palette.moduleSize = 1f;

            var building = new CityBuilding(new CityRect(0f, 0f, 12f, 9f), 20f, 0);
            Vector3 scale = palette.ScaleFor(building);

            GameObject wrapped = ArtCatalog.WrapModel(Model("facade_b", new Vector3(1.6f, 2.2f, 0.8f)),
                "facade_b", Vector3.one, false);
            m_Created.Add(wrapped);

            // Exactly what TryBuildFacadeBand does with the prefab: instantiate, then scale to the building.
            var instance = Object.Instantiate(wrapped, null, false);
            m_Created.Add(instance);
            instance.transform.localScale = scale;

            Bounds placed = ArtCatalog.MeasureBounds(instance);
            AssertSizeWithin5Percent(new Vector3(12f, 20f, 9f), placed.size, "placed façade");
            Assert.AreEqual(20f, placed.size.y, 1f, "height must land on Y: a façade lying on its side is the bug this pins");
            Assert.AreEqual(0f, placed.min.y, 0.05f, "and its feet must sit on the lot, not float or sink");
        }

        [Test]
        public void TheImportCorrectionAxisIsIdentityForTheKenneyKits()
        {
            Assert.AreEqual(1f, ArtCatalog.ModelCorrection.w, 0.0001f,
                "the committed kits are Y-up: the correction must be the identity quaternion");
            Assert.AreEqual(0f, ArtCatalog.ModelCorrection.x, 0.0001f);

            // A Z-up model (height authored on +Z) is exactly what the seam exists for: -90 about X must put its up
            // axis on +Y, and the wrapper must then measure that height as Y.
            ArtCatalog.ModelCorrection = Quaternion.Euler(-90f, 0f, 0f);
            Vector3 up = ArtCatalog.ModelCorrection * Vector3.forward;
            Assert.AreEqual(1f, up.y, 0.001f, "the correction axis must turn the model's up axis onto +Y");
            Assert.AreEqual(0f, up.z, 0.001f);

            GameObject zUp = Model("facade_zup", new Vector3(1.6f, 0.8f, 2.2f));
            GameObject wrapped = ArtCatalog.WrapModel(zUp, "facade_zup", new Vector3(12f, 20f, 9f), false);
            m_Created.Add(wrapped);
            Bounds bounds = ArtCatalog.MeasureBounds(wrapped);
            AssertSizeWithin5Percent(new Vector3(12f, 20f, 9f), bounds.size, "corrected façade");
        }
    }
}
