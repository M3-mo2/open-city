using System.Collections.Generic;
using NUnit.Framework;
using OpenCity.World;
using UnityEngine;

namespace OpenCity.Editor.Tests
{
    /// <summary>
    /// Pins the art pipeline's contract without needing the downloaded files: an empty library must be indistinguishable
    /// from the greybox, a populated one must replace every building with one scaled façade, and the triangle budget must
    /// still hold once real models are in the chunk. The fake library is the same <see cref="ArtCatalog"/> the build uses,
    /// fed through the same loader seam, so these tests exercise the real code path rather than a stand-in.
    /// </summary>
    public class ArtCatalogTests
    {
        readonly List<GameObject> m_Fakes = new List<GameObject>(8);
        GameObject m_City;
        WorldConfig m_World;
        CityLayoutConfig m_Layout;
        ModularFacadePalette m_Palette;

        [SetUp]
        public void SetUp()
        {
            ArtCatalog.Reset();
            // These fixtures pin the textured contract; production ships colour-only by default (?textures=1 opts in).
            ArtCatalog.ForcePlainMaterials = false;
            ArtCatalog.ShaderResolver = Shader.Find;
            ArtCatalog.LoadAll = (path, type) => new UnityEngine.Object[0];

            m_World = ScriptableObject.CreateInstance<WorldConfig>();
            m_World.residencyRadius = 1;
            m_Layout = ScriptableObject.CreateInstance<CityLayoutConfig>();
            m_Layout.cellSize = m_World.chunkSize;

            m_Palette = ScriptableObject.CreateInstance<ModularFacadePalette>();
            m_Palette.bands = new FacadeBand[5];
            for (int i = 0; i < m_Palette.bands.Length; i++) m_Palette.bands[i] = new FacadeBand { name = "band" + i };

            m_City = new GameObject("City");
        }

        [TearDown]
        public void TearDown()
        {
            CityBuilder.ShaderResolver = Shader.Find;
            ArtCatalog.Reset();
            // These fixtures pin the textured contract; production ships colour-only by default (?textures=1 opts in).
            ArtCatalog.ForcePlainMaterials = false;
            ArtCatalog.LoadAll = ArtCatalog.DefaultLoad;
            ArtCatalog.ForcePlainMaterials = true;
            ArtCatalog.UseFacadeAtlas = false;
            ArtCatalog.ShaderResolver = Shader.Find;

            Object.DestroyImmediate(m_City);
            for (int i = 0; i < m_Fakes.Count; i++)
            {
                if (m_Fakes[i] != null) Object.DestroyImmediate(m_Fakes[i]);
            }

            m_Fakes.Clear();
            Object.DestroyImmediate(m_Palette);
            Object.DestroyImmediate(m_Layout);
            Object.DestroyImmediate(m_World);
        }

        // ---------------------------------------------------------------- helpers

        GameObject Fake(string name)
        {
            var go = new GameObject(name);
            m_Fakes.Add(go);
            return go;
        }

        /// <summary>A prefab-shaped fake: a root with one child carrying a mesh of <paramref name="triangles"/> tris.</summary>
        GameObject FakeModel(string name, int triangles)
        {
            GameObject root = Fake(name);
            var child = new GameObject(name + "_mesh");
            m_Fakes.Add(child);
            child.transform.SetParent(root.transform, false);

            var mesh = new Mesh { name = name + "Mesh" };
            var verts = new Vector3[3];
            mesh.SetVertices(verts);
            var indices = new int[Mathf.Max(3, triangles * 3)];
            mesh.SetTriangles(indices, 0);

            var filter = child.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;
            child.AddComponent<MeshRenderer>();
            return root;
        }

        ArtCatalog CatalogFrom(Dictionary<string, UnityEngine.Object[]> library)
        {
            ArtCatalog.LoadAll = (path, type) =>
            {
                if (library.TryGetValue(path + "|" + type.Name, out UnityEngine.Object[] found)) return found;
                if (library.TryGetValue(path, out UnityEngine.Object[] byPath)) return byPath;
                return new UnityEngine.Object[0];
            };
            return ArtCatalog.Build("OpenCity");
        }

        /// <summary>The shipped band mix: three variants per band, sized like the committed models.</summary>
        ArtCatalog PopulatedCatalog()
        {
            var library = new Dictionary<string, UnityEngine.Object[]>();
            int[,] triangles =
            {
                { 188, 142, 1100 },
                { 96, 200, 1195 },
                { 378, 152, 188 },
                { 1252, 1276, 1512 },
                { 1292, 1156, 1892 }
            };

            for (int band = 0; band < ArtCatalog.BandCount; band++)
            {
                var models = new UnityEngine.Object[3];
                for (int variant = 0; variant < 3; variant++)
                {
                    models[variant] = FakeModel("facade_band" + band + "_" + (char)('a' + variant), triangles[band, variant]);
                }

                library["OpenCity/Buildings/band" + band] = models;
            }

            library["OpenCity/Vehicles"] = new UnityEngine.Object[] { FakeModel("car_sedan", 2032) };
            library["OpenCity/Characters"] = new UnityEngine.Object[] { FakeModel("character_medium", 1800) };
            library["OpenCity/Props"] = new UnityEngine.Object[] { FakeModel("prop_bench", 300), FakeModel("prop_bin", 200) };
            return CatalogFrom(library);
        }

        CityBuilder Builder(ArtCatalog art, ModularFacadePalette palette)
        {
            var builder = m_City.AddComponent<CityBuilder>();
            builder.Bind(m_World, m_Layout, palette, null, 7, art);
            return builder;
        }

        static Transform Child(GameObject root, string name)
        {
            for (int i = 0; i < root.transform.childCount; i++)
            {
                Transform child = root.transform.GetChild(i);
                if (child.name == name) return child;
            }

            return null;
        }

        static int TrianglesUnder(GameObject root)
        {
            int total = 0;
            MeshFilter[] filters = root.GetComponentsInChildren<MeshFilter>(true);
            for (int i = 0; i < filters.Length; i++)
            {
                Mesh mesh = filters[i].sharedMesh;
                if (mesh != null && mesh.triangles != null) total += mesh.triangles.Length / 3;
            }

            return total;
        }

        // ---------------------------------------------------------------- empty library

        [Test]
        public void EmptyLibraryExposesNoArtAndNeverThrows()
        {
            ArtCatalog empty = ArtCatalog.Build("OpenCity");

            Assert.IsFalse(empty.HasFacades, "an empty Resources folder is not art");
            Assert.IsFalse(empty.HasTextures);
            Assert.IsNull(empty.CarPrefab, "no car committed means no car prefab, not a missing reference");
            Assert.IsNull(empty.CharacterPrefab);
            Assert.IsNull(empty.IdleClip);
            Assert.IsNull(empty.PropFor(PropKind.Bench));
            Assert.IsNull(empty.PropNamed("prop_bin"));

            for (int band = 0; band < ArtCatalog.BandCount; band++)
            {
                Assert.NotNull(empty.FacadesForBand(band), "a missing band must be an empty array, never null");
                Assert.AreEqual(0, empty.FacadesForBand(band).Length);
            }

            Assert.AreEqual(0, empty.FacadesForBand(-1).Length);
            Assert.AreEqual(0, empty.FacadesForBand(99).Length);
            Assert.IsNull(empty.CreateSurfaceMaterial(SurfaceKind.Asphalt, Color.white, 4f),
                "no texture means no textured material");
        }

        [Test]
        public void AnEmptyCatalogKeepsTheGreyboxPath()
        {
            ArtCatalog empty = ArtCatalog.Build("OpenCity");
            CityBuilder builder = Builder(empty, ModularFacadePalette.FromCatalog(m_Palette, empty));

            Assert.IsFalse(builder.UsingModularFacades, "an empty catalog must not switch the palette on");

            GameObject root = builder.BuildChunk(new ChunkCoord(0, 0));
            Assert.NotNull(root);
            Assert.AreEqual(0, builder.LiveFacadeInstances, "no art means no façade instance");
            Assert.NotNull(Child(root, "Buildings"), "the combined box mesh must still be drawn");
            Assert.NotNull(Child(root, "Ground"));
            builder.ReleaseAll();
        }

        [Test]
        public void BuildingChunksIssuesNoFurtherResourceLoads()
        {
            ArtCatalog art = PopulatedCatalog();
            int afterBuild = ArtCatalog.LoadCalls;
            Assert.Greater(afterBuild, 0, "the catalog must have read the library once");

            CityBuilder builder = Builder(art, ModularFacadePalette.FromCatalog(m_Palette, art));
            for (int x = 0; x < 3; x++)
            {
                for (int z = 0; z < 3; z++)
                {
                    builder.BuildChunk(new ChunkCoord(x, z));
                }
            }

            Assert.AreEqual(afterBuild, ArtCatalog.LoadCalls,
                "nine chunks must not issue a single Resources.Load: loading belongs to the catalog's constructor");
            builder.ReleaseAll();
        }

        // ---------------------------------------------------------------- populated library

        [Test]
        public void AFilledCatalogGivesEveryBandItsModels()
        {
            ArtCatalog art = PopulatedCatalog();

            Assert.IsTrue(art.HasFacades);
            for (int band = 0; band < ArtCatalog.BandCount; band++)
            {
                Assert.AreEqual(3, art.FacadesForBand(band).Length, "band " + band + " must keep its three variants");
            }

            Assert.AreEqual("facade_band0_a", art.FacadesForBand(0)[0].name, "models are name-sorted, so the pick is deterministic");
            Assert.NotNull(art.CarPrefab);
            Assert.NotNull(art.CharacterPrefab);
            Assert.NotNull(art.PropNamed("prop_bench"));
            Assert.IsNull(art.PropFor(PropKind.StreetLight), "no low-poly lamp is committed; the box post stays");
        }

        [Test]
        public void PaletteFromCatalogIsACopySoTheAssetIsNeverWrittenTo()
        {
            ArtCatalog art = PopulatedCatalog();
            ModularFacadePalette runtime = ModularFacadePalette.FromCatalog(m_Palette, art);

            Assert.AreNotSame(m_Palette, runtime, "the shipped asset must be copied, not mutated");
            Assert.IsTrue(runtime.useModularFacades);
            Assert.AreEqual(3, runtime.PrefabCount(0), "three variants landed in band 0");
            Assert.AreEqual(0, m_Palette.PrefabCount(0), "the template keeps its empty bands");
            Assert.AreEqual("band0", runtime.bands[0].name, "filling keeps the band labels");
        }

        [Test]
        public void FillingKeepsAHandPlacedBandTheCatalogDoesNotCover()
        {
            var library = new Dictionary<string, UnityEngine.Object[]>
            {
                ["OpenCity/Buildings/band0"] = new UnityEngine.Object[] { FakeModel("facade_band0_a", 188) }
            };

            ArtCatalog art = CatalogFrom(library);
            GameObject handPlaced = Fake("facade_hand");
            m_Palette.bands[3].facades = new[] { handPlaced };

            ModularFacadePalette runtime = ModularFacadePalette.FromCatalog(m_Palette, art);

            Assert.AreEqual(1, runtime.PrefabCount(0), "the catalog's band is filled");
            Assert.AreEqual(1, runtime.PrefabCount(3), "a band the catalog does not cover keeps the template's prefab");
            Assert.AreSame(handPlaced, runtime.PrefabFor(3, 0));
        }

        [Test]
        public void FakeArtProducesOneScaledPrefabPerBuilding()
        {
            ArtCatalog art = PopulatedCatalog();
            ModularFacadePalette palette = ModularFacadePalette.FromCatalog(m_Palette, art);
            CityBuilder builder = Builder(art, palette);

            CityLayout layout = ProceduralCity.Generate(new ChunkCoord(0, 0), 7, m_Layout);
            GameObject root = builder.BuildChunk(new ChunkCoord(0, 0));

            Assert.IsTrue(builder.UsingModularFacades);
            Assert.AreEqual(layout.BuildingCount, builder.LiveFacadeInstances,
                "every building of every band got a model, and no band fell back to boxes");

            Transform facades = Child(root, "Facades");
            Assert.NotNull(facades);
            Assert.AreEqual(layout.BuildingCount, facades.childCount);

            // Each instance is scaled to its own footprint, exactly like the box path.
            Transform first = facades.GetChild(0);
            Assert.Greater(first.localScale.x, 0f);
            Assert.Greater(first.localScale.y, 0f);
            builder.ReleaseAll();
        }

        [Test]
        public void TheChunkTriangleBudgetStillHoldsWithArtOnEveryBand()
        {
            ArtCatalog art = PopulatedCatalog();
            ModularFacadePalette palette = ModularFacadePalette.FromCatalog(m_Palette, art);
            CityBuilder builder = Builder(art, palette);

            // Worst measured cell in docs/ART-BUDGET.md terms: the budget is per chunk, art included.
            GameObject root = builder.BuildChunk(new ChunkCoord(0, 0));
            Assert.NotNull(root);
            Assert.Greater(builder.LiveFacadeInstances, 0, "the scenario must actually draw models, or the budget is vacuous");

            int triangles = TrianglesUnder(root);
            Assert.LessOrEqual(triangles, m_Layout.lod0Triangles,
                "the chunk's LOD0 triangle budget must survive the façade models: " + triangles +
                " tris of " + m_Layout.lod0Triangles);
            builder.ReleaseAll();
        }

        [Test]
        public void APartlyFilledCatalogLeavesTheOtherBandsAsBoxes()
        {
            var library = new Dictionary<string, UnityEngine.Object[]>
            {
                ["OpenCity/Buildings/band2"] = new UnityEngine.Object[] { FakeModel("facade_band2_a", 378) }
            };

            ArtCatalog art = CatalogFrom(library);
            Assert.IsTrue(art.HasFacades);
            Assert.AreEqual(0, art.FacadesForBand(0).Length);
            Assert.AreEqual(1, art.FacadesForBand(2).Length);

            CityBuilder builder = Builder(art, ModularFacadePalette.FromCatalog(m_Palette, art));
            CityLayout layout = ProceduralCity.Generate(new ChunkCoord(0, 0), 7, m_Layout);
            GameObject root = builder.BuildChunk(new ChunkCoord(0, 0));

            int inBand = 0;
            for (int i = 0; i < layout.BuildingCount; i++)
            {
                if (layout.Buildings[i].MaterialIndex == 2) inBand++;
            }

            Assert.Greater(inBand, 0, "the scenario must place a band-2 building, or the assertion is vacuous");
            Assert.AreEqual(inBand, builder.LiveFacadeInstances, "only the band with art is replaced");
            Assert.NotNull(Child(root, "Buildings"), "the other bands still need their combined box mesh");
            builder.ReleaseAll();
        }

        [Test]
        public void SurfaceMaterialsComeFromTheCommittedTextureNames()
        {
            var library = new Dictionary<string, UnityEngine.Object[]>();
            var textures = new List<UnityEngine.Object>(12);
            string[] keys = { "asphalt", "concrete", "brick", "glass" };
            for (int i = 0; i < keys.Length; i++)
            {
                textures.Add(new Texture2D(4, 4) { name = keys[i] + "_color" });
                textures.Add(new Texture2D(4, 4) { name = keys[i] + "_normal" });
                textures.Add(new Texture2D(4, 4) { name = keys[i] + "_roughness" });
            }

            library["OpenCity/Textures"] = textures.ToArray();
            ArtCatalog art = CatalogFrom(library);

            Assert.IsTrue(art.HasTextures);
            Assert.NotNull(art.Albedo(SurfaceKind.Concrete));
            Assert.NotNull(art.NormalMap(SurfaceKind.Brick));
            Assert.NotNull(art.Roughness(SurfaceKind.Glass));

            Material material = art.CreateSurfaceMaterial(SurfaceKind.Concrete, Color.grey, 4f);
            Assert.NotNull(material, "a surface with an albedo must produce a material");
            Assert.NotNull(material.shader, "and it must carry a shader the player has");

            // The ground stays procedural in the shipped scene, so a missing asphalt set must not be fatal.
            ArtCatalog.LoadAll = (path, type) => new UnityEngine.Object[0];
            ArtCatalog noTextures = ArtCatalog.Build("OpenCity");
            Assert.IsNull(noTextures.CreateSurfaceMaterial(SurfaceKind.Asphalt, Color.grey, 8f));
        }

        [Test]
        public void ATornDownCatalogCanBeRebuilt()
        {
            ArtCatalog first = PopulatedCatalog();
            Assert.IsTrue(first.HasFacades);

            ArtCatalog.Reset();
            // These fixtures pin the textured contract; production ships colour-only by default (?textures=1 opts in).
            ArtCatalog.ForcePlainMaterials = false;
            ArtCatalog.LoadAll = (path, type) => new UnityEngine.Object[0];
            ArtCatalog rebuilt = ArtCatalog.Current;

            Assert.IsFalse(rebuilt.HasFacades, "Reset must drop the cached catalog, not keep the old art alive");
        }
    }
}
