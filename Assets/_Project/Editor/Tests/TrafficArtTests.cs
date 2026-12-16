using System.Collections.Generic;
using NUnit.Framework;
using OpenCity.Bootstrap;
using OpenCity.Character;
using OpenCity.World;
using UnityEngine;

namespace OpenCity.Editor.Tests
{
    /// <summary>
    /// Pins the third measured defect: "a red car is visible in the lane, but traffic cars/pedestrians are barely or
    /// not visible" — the view was creating primitives even though 4 car models and an animated character are
    /// committed. The catalog path is replayed through the same <see cref="ArtCatalog"/> loader seam the player uses,
    /// with the primitive fallback kept as the control.
    /// </summary>
    public class TrafficArtTests
    {
        readonly List<Object> m_Created = new List<Object>(24);
        GameObject m_Traffic;
        CityLayoutConfig m_Layout;
        WorldConfig m_World;
        ArtCatalog m_Art;
        AnimationClip m_Idle;
        AnimationClip m_Run;

        [SetUp]
        public void SetUp()
        {
            ArtCatalog.Reset();
            ArtCatalog.ResetDiagnostics();
            ArtCatalog.ShaderResolver = Shader.Find;

            m_Traffic = new GameObject("Traffic");
            m_Traffic.SetActive(false);
            m_World = ScriptableObject.CreateInstance<WorldConfig>();
            m_Layout = ScriptableObject.CreateInstance<CityLayoutConfig>();
            m_Layout.cellSize = m_World.chunkSize;

            m_Art = BuildCatalog();
        }

        [TearDown]
        public void TearDown()
        {
            ArtCatalog.LoadAll = ArtCatalog.DefaultLoad;
            ArtCatalog.ShaderResolver = Shader.Find;
            ArtCatalog.Reset();
            ArtCatalog.ResetDiagnostics();

            foreach (Object created in m_Created)
            {
                if (created != null && created != m_Traffic) Object.DestroyImmediate(created);
            }

            m_Created.Clear();
            if (m_Traffic != null) Object.DestroyImmediate(m_Traffic);
            if (m_Layout != null) Object.DestroyImmediate(m_Layout);
            if (m_World != null) Object.DestroyImmediate(m_World);
        }

        T Track<T>(T created) where T : Object
        {
            m_Created.Add(created);
            return created;
        }

        GameObject FakeModel(string name)
        {
            var root = Track(new GameObject(name));
            var child = Track(new GameObject(name + "_mesh"));
            child.transform.SetParent(root.transform, false);

            var mesh = Track(new Mesh
            {
                name = name + "Mesh",
                bounds = new Bounds(new Vector3(0f, 0.6f, 0f), new Vector3(1.85f, 1.2f, 4.3f))
            });
            child.AddComponent<MeshFilter>().sharedMesh = mesh;
            child.AddComponent<MeshRenderer>();
            return root;
        }

        GameObject FakeCharacter(string name)
        {
            var root = Track(new GameObject(name));
            var child = Track(new GameObject(name + "_rig"));
            child.transform.SetParent(root.transform, false);

            var mesh = Track(new Mesh
            {
                name = name + "Mesh",
                bounds = new Bounds(new Vector3(0f, 0.9f, 0f), new Vector3(0.6f, 1.8f, 0.4f))
            });
            child.AddComponent<MeshFilter>().sharedMesh = mesh;
            child.AddComponent<MeshRenderer>();
            child.AddComponent<Animator>();
            return root;
        }

        ArtCatalog BuildCatalog()
        {
            m_Idle = Track(new AnimationClip { name = "character_idle" });
            m_Run = Track(new AnimationClip { name = "character_run" });

            var vehicles = new UnityEngine.Object[]
            {
                FakeModel("car_sedan"), FakeModel("car_van"), FakeModel("car_hatchback"), FakeModel("car_truck")
            };
            var character = new UnityEngine.Object[] { FakeCharacter("character_medium") };
            var clips = new UnityEngine.Object[] { m_Idle, m_Run };

            // The catalog asks by path and type; replay exactly those two reads.
            ArtCatalog.LoadAll = (path, type) =>
            {
                if (path == "OpenCity/Vehicles" && type == typeof(GameObject)) return vehicles;
                if (path == "OpenCity/Characters" && type == typeof(GameObject)) return character;
                if (path == "OpenCity/Characters" && type == typeof(AnimationClip)) return clips;
                return new UnityEngine.Object[0];
            };

            return ArtCatalog.Build("OpenCity");
        }

        TrafficView View(ArtCatalog catalog, int cars, int pedestrians)
        {
            var view = m_Traffic.AddComponent<TrafficView>();
            view.Catalog = catalog;
            view.CarMaterial = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "CarMat" };
            view.PedestrianMaterial = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "PedMat" };
            m_Created.Add(view.CarMaterial);
            m_Created.Add(view.PedestrianMaterial);

            SerializedBinder.TrySet(view, "m_CarCount", cars);
            SerializedBinder.TrySet(view, "m_PedestrianCount", pedestrians);
            view.Configure(null, ProceduralCity.Generate(new ChunkCoord(0, 0), 7, m_Layout), m_World.chunkSize, Vector3.zero);
            return view;
        }

        [Test]
        public void CatalogCarsReplaceThePrimitiveVehicles()
        {
            TrafficView view = View(m_Art, 8, 4);

            Assert.AreEqual(8, view.CarCount);
            Assert.AreEqual(8, view.ArtCarCount, "every vehicle must be a catalog model when the car prefabs exist");
            Assert.NotNull(m_Art.CarPrefab);
            Assert.AreEqual(4, m_Art.CarPrefabs.Length, "all four committed car models must be in the catalog");

            var variants = new HashSet<string>();
            for (int i = 0; i < 4; i++)
            {
                Assert.NotNull(m_Art.CarPrefabFor(i));
                variants.Add(m_Art.CarPrefabFor(i).name);
            }

            Assert.AreEqual(4, variants.Count, "traffic must cycle the four models, not draw the sedan eight times");
            CollectionAssert.Contains(variants, "car_sedan");
            CollectionAssert.Contains(variants, "car_van");
            CollectionAssert.Contains(variants, "car_hatchback");
            CollectionAssert.Contains(variants, "car_truck");

            for (int i = 0; i < view.CarCount; i++)
            {
                Transform car = m_Traffic.transform.GetChild(i);
                Assert.AreEqual("TrafficCar" + i, car.name);
                var renderer = car.GetComponentInChildren<MeshRenderer>(true);
                Assert.NotNull(renderer, "a catalog car with no renderer would be invisible: " + car.name);
                Assert.NotNull(renderer.sharedMaterial, "and a renderer with no material draws magenta: " + car.name);
            }
        }

        [Test]
        public void CatalogCharacterDrivesThePedestriansAndPlaysTheWalkClip()
        {
            TrafficView view = View(m_Art, 2, 6);

            Assert.AreEqual(6, view.PedestrianCount);
            Assert.AreEqual(6, view.ArtPedestrianCount, "pedestrians must use the committed character, not capsules");
            Assert.AreEqual(6, view.AnimatedPedestrians, "and each one must actually play a clip");

            Assert.NotNull(m_Art.RunClip, "the run clip must be loaded from the character pack");
            for (int i = 0; i < view.PedestrianCount; i++)
            {
                Transform pedestrian = null;
                for (int c = 0; c < m_Traffic.transform.childCount; c++)
                {
                    Transform child = m_Traffic.transform.GetChild(c);
                    if (child.name == "Pedestrian" + i) { pedestrian = child; break; }
                }

                Assert.NotNull(pedestrian, "pedestrian " + i + " was never spawned");
                CharacterClipPlayer player = pedestrian.GetComponentInChildren<CharacterClipPlayer>(true);
                Assert.NotNull(player, "pedestrian " + i + " has no clip player");
                Assert.IsTrue(player.GraphIsValid, "the playable graph must exist and be playing");
                Assert.AreSame(m_Art.RunClip, player.ActiveClip, "the walking pedestrian must show the run clip");
                Assert.Greater(player.RunWeight, 0.5f, "walking must hold most of the blend");
            }
        }

        [Test]
        public void NoCatalogKeepsThePrimitiveFallback()
        {
            TrafficView view = View(null, 4, 3);

            Assert.AreEqual(4, view.CarCount);
            Assert.AreEqual(0, view.ArtCarCount, "with no catalog the cubes are the fallback");
            Assert.AreEqual(0, view.ArtPedestrianCount);
            Assert.AreEqual(0, view.AnimatedPedestrians);

            Transform car = m_Traffic.transform.GetChild(0);
            Assert.AreEqual("TrafficCar0", car.name);
            var renderer = car.GetComponent<MeshRenderer>();
            Assert.NotNull(renderer);
            Assert.AreSame(view.CarMaterial, renderer.sharedMaterial, "the placeholder keeps the shipped material");
        }

        [Test]
        public void AClipPlayerWithoutClipsIsInertInsteadOfThrowing()
        {
            var go = Track(new GameObject("rig"));
            go.AddComponent<Animator>();
            var player = go.AddComponent<CharacterClipPlayer>();
            player.Configure(null, null, null);

            Assert.IsFalse(player.GraphIsValid);
            Assert.IsNull(player.ActiveClip);
            Assert.AreEqual(0f, player.RunWeight, 0.0001f);
        }
    }
}
