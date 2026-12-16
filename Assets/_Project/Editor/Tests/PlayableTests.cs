using System.Text.RegularExpressions;
using NUnit.Framework;
using OpenCity.Core;
using OpenCity.UI;
using OpenCity.World;
using UnityEngine;
using UnityEngine.TestTools;

namespace OpenCity.Editor.Tests
{
    /// <summary>Pins the procedural layout: determinism, no overlapping footprints, everything inside its cell, and roads that touch every block.</summary>
    public class ProceduralCityTests
    {
        CityLayoutConfig m_Config;

        [SetUp]
        public void SetUp() => m_Config = ScriptableObject.CreateInstance<CityLayoutConfig>();

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(m_Config);

        [Test]
        public void SameSeedSameCellProducesIdenticalLayout()
        {
            CityLayout a = ProceduralCity.Generate(new ChunkCoord(3, -2), 4242, m_Config);
            CityLayout b = ProceduralCity.Generate(new ChunkCoord(3, -2), 4242, m_Config);
            Assert.AreEqual(a.Signature(), b.Signature());
            Assert.AreEqual(a.BuildingCount, b.BuildingCount);
        }

        [Test]
        public void DifferentSeedProducesDifferentLayout()
        {
            // Control for the determinism test: if the fingerprint ignored the seed, this would fail.
            CityLayout a = ProceduralCity.Generate(new ChunkCoord(3, -2), 4242, m_Config);
            CityLayout b = ProceduralCity.Generate(new ChunkCoord(3, -2), 4243, m_Config);
            Assert.AreNotEqual(a.Signature(), b.Signature());
        }

        [Test]
        public void NeighbouringCellsDifferButEachCellIsStable()
        {
            CityLayout left = ProceduralCity.Generate(new ChunkCoord(0, 0), 99, m_Config);
            CityLayout right = ProceduralCity.Generate(new ChunkCoord(1, 0), 99, m_Config);
            CityLayout leftAgain = ProceduralCity.Generate(new ChunkCoord(0, 0), 99, m_Config);
            Assert.AreEqual(left.Signature(), leftAgain.Signature());
            Assert.AreNotEqual(left.Signature(), right.Signature());
        }

        [Test]
        public void NoTwoBuildingsOverlap()
        {
            CityLayout layout = ProceduralCity.Generate(new ChunkCoord(-4, 7), 1337, m_Config);
            Assert.Greater(layout.BuildingCount, 0);

            for (int i = 0; i < layout.BuildingCount; i++)
            {
                for (int j = i + 1; j < layout.BuildingCount; j++)
                {
                    Assert.IsFalse(layout.Buildings[i].Footprint.Overlaps(layout.Buildings[j].Footprint),
                        "footprints overlap: " + layout.Buildings[i] + " vs " + layout.Buildings[j]);
                }
            }
        }

        [Test]
        public void EveryBuildingStaysInsideItsCell()
        {
            var cell = new CityRect(0f, 0f, m_Config.cellSize, m_Config.cellSize);
            CityLayout layout = ProceduralCity.Generate(new ChunkCoord(2, 5), 2024, m_Config);

            for (int i = 0; i < layout.BuildingCount; i++)
            {
                Assert.IsTrue(cell.Contains(layout.Buildings[i].Footprint),
                    "building outside cell: " + layout.Buildings[i]);
            }
        }

        [Test]
        public void EveryBlockTouchesARoad()
        {
            CityLayout layout = ProceduralCity.Generate(new ChunkCoord(0, 0), 7, m_Config);
            Assert.Greater(layout.RoadCount, 0);
            Assert.Greater(layout.BlockCount, 0);

            for (int i = 0; i < layout.BlockCount; i++)
            {
                float gap = layout.NearestRoadDistance(layout.Blocks[i].Bounds);
                Assert.LessOrEqual(gap, layout.SidewalkWidth + 0.01f,
                    "block " + i + " is " + gap + " m from the nearest road");
            }
        }

        [Test]
        public void BuildingsAreSetBackFromTheRoad()
        {
            CityLayout layout = ProceduralCity.Generate(new ChunkCoord(1, 1), 31337, m_Config);
            Assert.Greater(layout.BuildingCount, 0);

            for (int i = 0; i < layout.BuildingCount; i++)
            {
                float gap = layout.NearestRoadDistance(layout.Buildings[i].Footprint);
                Assert.GreaterOrEqual(gap, m_Config.setback - 0.01f, "building " + i + " fronts the road");
            }
        }

        [Test]
        public void RoadBandsStayInsideTheLaneRange()
        {
            CityLayout layout = ProceduralCity.Generate(new ChunkCoord(0, 2), 5, m_Config);
            Assert.Greater(layout.RoadCount, 0);

            for (int i = 0; i < layout.RoadCount; i++)
            {
                CityRoad road = layout.Roads[i];
                // A seam band is half a road: the other half is in the neighbour cell, so FullWidth is the real span.
                Assert.GreaterOrEqual(road.FullWidth, 7.99f, "road " + i + " too narrow");
                Assert.LessOrEqual(road.FullWidth, 16.01f, "road " + i + " too wide");

                if (!road.IsBorder) Assert.GreaterOrEqual(road.Width, 7.99f);
                else Assert.AreEqual(road.Width * 2f, road.FullWidth);
            }
        }

        [Test]
        public void RoadsReachAllFourCellEdgesSoSeamsMatch()
        {
            CityLayout layout = ProceduralCity.Generate(new ChunkCoord(6, 6), 11, m_Config);
            float cell = m_Config.cellSize;

            bool west = false, east = false, south = false, north = false;
            for (int i = 0; i < layout.RoadCount; i++)
            {
                CityRect surface = layout.Roads[i].Surface;
                if (surface.MinX <= 0.01f) west = true;
                if (surface.MaxX >= cell - 0.01f) east = true;
                if (surface.MinZ <= 0.01f) south = true;
                if (surface.MaxZ >= cell - 0.01f) north = true;
            }

            Assert.IsTrue(west, "no road on the west seam");
            Assert.IsTrue(east, "no road on the east seam");
            Assert.IsTrue(south, "no road on the south seam");
            Assert.IsTrue(north, "no road on the north seam");
        }

        [Test]
        public void PropSlotsRespectTheBudgetAndStayInTheCell()
        {
            m_Config.propBudget = 12;
            CityLayout layout = ProceduralCity.Generate(new ChunkCoord(0, 0), 77, m_Config);

            Assert.LessOrEqual(layout.PropCount, 12);
            Assert.Greater(layout.PropCount, 0);
            for (int i = 0; i < layout.PropCount; i++)
            {
                PropSlot prop = layout.Props[i];
                Assert.GreaterOrEqual(prop.X, 0f);
                Assert.GreaterOrEqual(prop.Z, 0f);
                Assert.LessOrEqual(prop.X, m_Config.cellSize);
                Assert.LessOrEqual(prop.Z, m_Config.cellSize);
            }
        }

        [Test]
        public void EveryCellHasAtLeastOneBuilding()
        {
            for (int x = -1; x <= 2; x++)
            {
                for (int z = -1; z <= 2; z++)
                {
                    CityLayout layout = ProceduralCity.Generate(new ChunkCoord(x, z), 12345, m_Config);
                    Assert.Greater(layout.BuildingCount, 0, "empty cell at " + x + "," + z);
                }
            }
        }
    }

    /// <summary>Pins the mesh bookkeeping: the counter must climb on build and come back to its baseline on unload.</summary>
    public class ChunkMeshLedgerTests
    {
        ChunkMeshLedger m_Ledger;

        [TearDown]
        public void TearDown() => m_Ledger?.ReleaseAll();

        [Test]
        public void ReleaseDestroysEveryTrackedMesh()
        {
            int baseline = ChunkMeshLedger.TotalLiveMeshes;
            m_Ledger = new ChunkMeshLedger(4);
            for (int i = 0; i < 3; i++) m_Ledger.Track(new Mesh { name = "chunk mesh " + i });

            Assert.AreEqual(3, m_Ledger.Count);
            Assert.AreEqual(baseline + 3, ChunkMeshLedger.TotalLiveMeshes);

            m_Ledger.ReleaseAll();

            Assert.AreEqual(0, m_Ledger.Count);
            Assert.AreEqual(baseline, ChunkMeshLedger.TotalLiveMeshes);
        }

        [Test]
        public void TrackedMeshIsDestroyedNotJustForgotten()
        {
            m_Ledger = new ChunkMeshLedger(1);
            var mesh = new Mesh { name = "one" };
            m_Ledger.Track(mesh);
            Assert.IsFalse(mesh == null, "mesh should be alive after Track");

            m_Ledger.ReleaseAll();

            Assert.IsTrue(mesh == null, "ReleaseAll must Destroy the mesh, not only empty the list");
        }

        [Test]
        public void ControlWithoutReleaseTheCounterStaysUp()
        {
            // Control for the test above: with the release turned off the counter must NOT return to zero.
            int baseline = ChunkMeshLedger.TotalLiveMeshes;
            m_Ledger = new ChunkMeshLedger(2);
            m_Ledger.Track(new Mesh { name = "leaked" });
            m_Ledger.Track(new Mesh { name = "leaked too" });

            Assert.AreEqual(baseline + 2, ChunkMeshLedger.TotalLiveMeshes);
            Assert.AreEqual(2, m_Ledger.Count);
        }
    }

    /// <summary>Pins that a built chunk owns its meshes and gives every one of them back when it is released.</summary>
    public class CityBuilderTests
    {
        WorldConfig m_World;
        CityLayoutConfig m_Layout;
        GameObject m_GameObject;

        [SetUp]
        public void SetUp()
        {
            m_World = ScriptableObject.CreateInstance<WorldConfig>();
            m_World.chunksPerAxis = 16;
            m_World.residencyRadius = 1;
            m_Layout = ScriptableObject.CreateInstance<CityLayoutConfig>();
            m_Layout.cellSize = m_World.chunkSize;
            m_GameObject = new GameObject("City");
        }

        [TearDown]
        public void TearDown()
        {
            CityBuilder.ShaderResolver = Shader.Find;
            Object.DestroyImmediate(m_GameObject);
            Object.DestroyImmediate(m_World);
            Object.DestroyImmediate(m_Layout);
        }

        [Test]
        public void BuildTracksMeshesAndReleaseReturnsTheCounterToZero()
        {
            int baseline = CityBuilder.TotalLiveMeshes;
            var builder = m_GameObject.AddComponent<CityBuilder>();
            builder.Bind(m_World, m_Layout, null, 7);

            var coord = new ChunkCoord(0, 0);
            GameObject root = builder.BuildChunk(coord);

            Assert.NotNull(root);
            Assert.Greater(builder.ResidentChunks, 0);
            Assert.Greater(builder.LiveMeshCount, 0);
            Assert.AreEqual(baseline + builder.LiveMeshCount, CityBuilder.TotalLiveMeshes);

            int built = builder.LiveMeshCount;
            Assert.IsTrue(builder.ReleaseChunk(coord));
            Assert.Greater(built, 0);
            Assert.AreEqual(0, builder.LiveMeshCount);
            Assert.AreEqual(0, builder.ResidentChunks);
            Assert.AreEqual(baseline, CityBuilder.TotalLiveMeshes);
            Assert.IsTrue(root == null, "the chunk root must be destroyed with its meshes");
        }

        [Test]
        public void BuildingTheSameCellTwiceDoesNotDoubleCountMeshes()
        {
            int baseline = CityBuilder.TotalLiveMeshes;
            var builder = m_GameObject.AddComponent<CityBuilder>();
            builder.Bind(m_World, m_Layout, null, 7);

            var coord = new ChunkCoord(1, 1);
            GameObject first = builder.BuildChunk(coord);
            int count = builder.LiveMeshCount;

            GameObject second = builder.BuildChunk(coord);

            Assert.AreSame(first, second);
            Assert.AreEqual(count, builder.LiveMeshCount);
            Assert.AreEqual(baseline + count, CityBuilder.TotalLiveMeshes);
            builder.ReleaseAll();
        }

        [Test]
        public void StrippedShadersReportOnceAndBuildNoChunks()
        {
            // Replays the shipped WebGL failure: the player has URP stripped, so every lookup returns null.
            CityBuilder.ShaderResolver = _ => null;
            // The guard logs one clear error; without declaring it here the runner fails the test on the
            // "unhandled log message" rule even though the behaviour under test is exactly that error.
            LogAssert.Expect(LogType.Error, new Regex("No lit shader in this player"));
            int reportsBefore = CityBuilder.MissingShaderReports;
            int baseline = CityBuilder.TotalLiveMeshes;

            var builder = m_GameObject.AddComponent<CityBuilder>();
            builder.Bind(m_World, m_Layout, null, 7);

            Assert.IsFalse(builder.MaterialsReady, "a null shader lookup must leave the builder without materials");
            Assert.IsNull(builder.BuildChunk(new ChunkCoord(0, 0)), "no material means no chunk");
            Assert.IsNull(builder.BuildChunk(new ChunkCoord(1, 1)), "the second chunk must fail the same way");
            Assert.AreEqual(0, builder.LiveMeshCount);
            Assert.AreEqual(0, builder.ResidentChunks);
            Assert.AreEqual(baseline, CityBuilder.TotalLiveMeshes);
            Assert.AreEqual(reportsBefore + 1, CityBuilder.MissingShaderReports,
                "the stripped-shader path must log once, not once per chunk");
        }

        [Test]
        public void ControlWithAResolvedShaderTheChunkIsBuilt()
        {
            // Control for the test above: the guard must not stop a build that does have a shader.
            CityBuilder.ShaderResolver = _ => Shader.Find("Sprites/Default");
            var builder = m_GameObject.AddComponent<CityBuilder>();
            builder.Bind(m_World, m_Layout, null, 7);

            Assert.IsTrue(builder.MaterialsReady);
            Assert.NotNull(builder.BuildChunk(new ChunkCoord(0, 0)));
            Assert.Greater(builder.LiveMeshCount, 0);

            builder.ReleaseAll();
            Assert.AreEqual(0, builder.LiveMeshCount);
        }

        [Test]
        public void ControlUnbuiltChunkHasNothingToRelease()
        {
            int baseline = CityBuilder.TotalLiveMeshes;
            var builder = m_GameObject.AddComponent<CityBuilder>();
            builder.Bind(m_World, m_Layout, null, 3);

            // Control: no build, so the counter must not move and release must report false.
            Assert.IsFalse(builder.ReleaseChunk(new ChunkCoord(2, 2)));
            Assert.AreEqual(0, builder.LiveMeshCount);
            Assert.AreEqual(baseline, CityBuilder.TotalLiveMeshes);
        }
    }

    /// <summary>Pins the exact HUD strings, so the readout cannot silently change speed units or gear letters.</summary>
    public class HudModelTests
    {
        readonly HudModel m_Model = new HudModel();

        [Test]
        public void FormatsDrivingReadout()
        {
            var telemetry = default(PlayerTelemetry);
            telemetry.SpeedMetersPerSecond = 12.5f;
            telemetry.Gear = 3;
            telemetry.Rpm = 3200f;
            telemetry.ResidentChunks = 9;
            telemetry.LiveChunkMeshes = 27;
            telemetry.DistanceMetres = 1240f;
            telemetry.Driving = true;
            telemetry.TrafficVehicles = 8;
            telemetry.Pedestrians = 24;

            var lines = new string[HudModel.LineCount];
            m_Model.Format(telemetry, 59.6f, lines);

            Assert.AreEqual("45 km/h   gear 3   3200 rpm", lines[0]);
            Assert.AreEqual("FPS 60   chunks 9   meshes 27", lines[1]);
            Assert.AreEqual("traffic 8   peds 24", lines[2]);
            Assert.AreEqual("distance 1.24 km", lines[3]);
            Assert.AreEqual("DRIVING  [E] get out", lines[4]);
        }

        [Test]
        public void FormatsOnFootReadout()
        {
            var telemetry = default(PlayerTelemetry);
            telemetry.SpeedMetersPerSecond = 0f;
            telemetry.Gear = 0;
            telemetry.DistanceMetres = 850f;
            telemetry.ResidentChunks = 4;
            telemetry.LiveChunkMeshes = 12;

            var lines = new string[HudModel.LineCount];
            m_Model.Format(telemetry, 30.4f, lines);

            Assert.AreEqual("0 km/h   gear N   0 rpm", lines[0]);
            Assert.AreEqual("FPS 30   chunks 4   meshes 12", lines[1]);
            Assert.AreEqual("distance 850 m", lines[3]);
            Assert.AreEqual("ON FOOT  [E] enter car", lines[4]);
        }

        [Test]
        public void GearLabelsCoverReverseNeutralAndForward()
        {
            Assert.AreEqual("R", HudModel.GearLabel(-1));
            Assert.AreEqual("N", HudModel.GearLabel(0));
            Assert.AreEqual("6", HudModel.GearLabel(6));
        }

        [Test]
        public void DistanceSwitchesUnitAtAKilometre()
        {
            Assert.AreEqual("distance 999 m", HudModel.DistanceLabel(999f));
            Assert.AreEqual("distance 1.00 km", HudModel.DistanceLabel(1000f));
            Assert.AreEqual("distance 12.05 km", HudModel.DistanceLabel(12050f));
        }

        [Test]
        public void FormatIgnoresShortOrNullBuffers()
        {
            var telemetry = default(PlayerTelemetry);
            m_Model.Format(telemetry, 60f, null);
            m_Model.Format(telemetry, 60f, new string[2]);
        }
    }
}
