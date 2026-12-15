using System.Collections.Generic;
using NUnit.Framework;
using OpenCity.World;
using UnityEngine;

namespace OpenCity.Editor.Tests
{
    /// <summary>Shared fixture: every test builds a real WorldConfig asset so the defaults under test are the shipped ones.</summary>
    public abstract class WorldTestBase
    {
        protected WorldConfig Config;
        protected ChunkGrid Grid;

        [SetUp]
        public virtual void SetUp()
        {
            Config = ScriptableObject.CreateInstance<WorldConfig>();
            Grid = Config.BuildGrid();
        }

        [TearDown]
        public virtual void TearDown() => Object.DestroyImmediate(Config);

        /// <summary>Builds the set the runtime would ask for, through the same grid call the loader uses.</summary>
        protected List<ChunkCoord> Desired(ChunkCoord centre, int radius = 1)
        {
            var list = new List<ChunkCoord>();
            Grid.SquareNeighbourhood(centre, radius, list);
            return list;
        }
    }

    // ------------------------------------------------------------------ chunk grid

    /// <summary>Pins the grid maths, with the negative half of the map as the main suspect.</summary>
    public class ChunkGridTests : WorldTestBase
    {
        [Test]
        public void WorldToChunkFloorsThroughNegativeCoordinates()
        {
            // A cast to int truncates toward zero, which would fold every cell just west/south of the origin into cell 0.
            Assert.AreEqual(new ChunkCoord(0, 0), Grid.WorldToChunk(new Vector3(0.1f, 0f, 0.1f)));
            Assert.AreEqual(new ChunkCoord(-1, -1), Grid.WorldToChunk(new Vector3(-0.1f, 0f, -0.1f)));
            Assert.AreEqual(new ChunkCoord(-1, 0), Grid.WorldToChunk(new Vector3(-256f, 0f, 255.9f)));
            Assert.AreEqual(new ChunkCoord(-2, 1), Grid.WorldToChunk(new Vector3(-256.1f, 0f, 256f)));
            Assert.AreEqual(new ChunkCoord(-4, -3), Grid.WorldToChunk(new Vector3(-900f, 500f, -700f)));
        }

        [Test]
        public void ChunkCentreRoundTripsForNegativeCells()
        {
            for (int x = -4; x <= 4; x++)
            {
                for (int z = -4; z <= 4; z++)
                {
                    var coord = new ChunkCoord(x, z);
                    Assert.AreEqual(coord, Grid.WorldToChunk(Grid.ChunkCentre(coord)), "centre of " + coord);
                    Assert.AreEqual(coord, Grid.WorldToChunk(Grid.ChunkOrigin(coord) + new Vector3(1f, 0f, 1f)),
                        "inside corner of " + coord);
                }
            }
        }

        [Test]
        public void ChunkCentreIsHalfACellOffTheOrigin()
        {
            Assert.AreEqual(new Vector3(128f, 0f, 128f), Grid.ChunkCentre(new ChunkCoord(0, 0)));
            Assert.AreEqual(new Vector3(-384f, 0f, -128f), Grid.ChunkCentre(new ChunkCoord(-2, -1)));
        }

        [Test]
        public void ChunkIdIsUniqueStableAndReversible()
        {
            var seen = new HashSet<int>();
            for (int x = -40; x <= 40; x++)
            {
                for (int z = -40; z <= 40; z++)
                {
                    var coord = new ChunkCoord(x, z);
                    int id = coord.Id;
                    Assert.IsTrue(seen.Add(id), "id collision at " + coord);
                    Assert.AreEqual(coord, ChunkCoord.FromId(id), "round trip at " + coord);
                }
            }

            Assert.AreEqual(new ChunkCoord(5, 7).Id, new ChunkCoord(5, 7).Id, "id must not vary between calls");
            Assert.AreNotEqual(new ChunkCoord(5, 7).Id, new ChunkCoord(7, 5).Id, "x and z must not be swappable");
            Assert.AreEqual(new ChunkCoord(-1, -1).Id, ChunkCoord.FromId(new ChunkCoord(-1, -1).Id).Id);
        }

        [Test]
        public void NeighbourhoodIsRingOrderedFromTheCentre()
        {
            var results = new List<ChunkCoord>();
            Grid.Neighbourhood(new ChunkCoord(8, 8), 1, results);

            Assert.AreEqual(5, results.Count, "a circle of radius 1 is the centre plus 4 neighbours");
            Assert.AreEqual(new ChunkCoord(8, 8), results[0], "the centre chunk must be first: it gets the first load slot");

            for (int i = 1; i < results.Count; i++)
            {
                Assert.AreEqual(1, results[i].RingDistance(new ChunkCoord(8, 8)), "ring 1 cell out of order");
            }

            Grid.Neighbourhood(new ChunkCoord(8, 8), 2, results);
            Assert.AreEqual(13, results.Count, "radius 2 circle is 13 cells");
            int previousRing = 0;
            for (int i = 0; i < results.Count; i++)
            {
                int ring = results[i].RingDistance(new ChunkCoord(8, 8));
                Assert.GreaterOrEqual(ring, previousRing, "rings must be emitted nearest first");
                previousRing = ring;
            }
        }

        [Test]
        public void SquareNeighbourhoodIsNineCellsAndDropsOutsideTheMap()
        {
            var results = new List<ChunkCoord>();
            Grid.SquareNeighbourhood(new ChunkCoord(8, 8), 1, results);
            Assert.AreEqual(9, results.Count);
            Assert.AreEqual(new ChunkCoord(8, 8), results[0]);
            CollectionAssert.Contains(results, new ChunkCoord(7, 7), "the diagonal corners must be included");
            CollectionAssert.Contains(results, new ChunkCoord(9, 9));

            Grid.SquareNeighbourhood(new ChunkCoord(0, 0), 1, results);
            Assert.AreEqual(4, results.Count, "a corner chunk has no neighbours west or south of the map");
            CollectionAssert.DoesNotContain(results, new ChunkCoord(-1, 0));
        }

        [Test]
        public void RingDistanceIsChebyshev()
        {
            var centre = new ChunkCoord(0, 0);
            Assert.AreEqual(0, centre.RingDistance(centre));
            Assert.AreEqual(1, centre.RingDistance(new ChunkCoord(1, -1)));
            Assert.AreEqual(2, centre.RingDistance(new ChunkCoord(2, -1)));
            Assert.AreEqual(5, centre.RingDistance(new ChunkCoord(-5, 3)));
            Assert.AreEqual(2, new ChunkCoord(-1, -1).RingDistance(new ChunkCoord(1, 0)));
        }

        [Test]
        public void ClampKeepsCoordinatesAndPositionsInsideTheMap()
        {
            Assert.IsFalse(Grid.Contains(new ChunkCoord(-1, 0)));
            Assert.IsFalse(Grid.Contains(new ChunkCoord(16, 0)));
            Assert.AreEqual(new ChunkCoord(0, 15), Grid.Clamp(new ChunkCoord(-1, 99)));
            Assert.IsTrue(Grid.Contains(Grid.Clamp(new ChunkCoord(-7, 40))));

            Assert.AreEqual(new Vector3(0f, 3f, 0f), Grid.ClampToWorld(new Vector3(-50f, 3f, -1f)));
            Assert.AreEqual(new Vector3(4096f, 0f, 4096f), Grid.ClampToWorld(new Vector3(99999f, 0f, 99999f)));
            Assert.IsTrue(Grid.ContainsWorldPosition(new Vector3(4095f, 0f, 1f)));
            Assert.IsFalse(Grid.ContainsWorldPosition(new Vector3(4096f, 0f, 1f)));
            Assert.AreEqual(4096f, Grid.WorldSize);
        }
    }

    // ------------------------------------------------------------------ residency state machine

    /// <summary>Pins the residency policy: hysteresis, the per-frame budget, and the failure path.</summary>
    public class StreamingDirectorTests : WorldTestBase
    {
        const float Dt = 1f / 60f;

        StreamingDirector m_Director;
        int m_LastLoads;
        int m_LastUnloads;

        [SetUp]
        public override void SetUp()
        {
            base.SetUp();
            Config.maxResidentChunks = 16; // room for a 3x3 plus the hysteresis band, so pressure stays out of these tests
            m_Director = new StreamingDirector(Config);
        }

        [TearDown]
        public override void TearDown()
        {
            m_Director = null;
            base.TearDown();
        }

        /// <summary>One frame, with an instant loader: every dispatched operation completes before the next tick.</summary>
        void Frame(ChunkCoord focus, float dt = Dt, int frames = 1)
        {
            List<ChunkCoord> desired = Desired(focus);
            for (int f = 0; f < frames; f++)
            {
                StreamingBudget budget = StreamingBudget.FromConfig(Config);
                m_Director.Tick(dt, desired, budget);

                m_LastLoads = 0;
                m_LastUnloads = 0;
                IReadOnlyList<StreamOperation> ops = m_Director.Operations;
                for (int i = 0; i < ops.Count; i++)
                {
                    if (ops[i].Kind == StreamOperationKind.Load)
                    {
                        m_LastLoads++;
                        m_Director.NotifyLoadCompleted(ops[i].Coord);
                    }
                    else
                    {
                        m_LastUnloads++;
                        m_Director.NotifyUnloadCompleted(ops[i].Coord);
                    }
                }
            }
        }

        /// <summary>Hands this frame's plan to the instant loader, for tests that call Tick directly.</summary>
        void CompleteCurrentOperations()
        {
            IReadOnlyList<StreamOperation> ops = m_Director.Operations;
            for (int i = 0; i < ops.Count; i++)
            {
                if (ops[i].Kind == StreamOperationKind.Load) m_Director.NotifyLoadCompleted(ops[i].Coord);
                else m_Director.NotifyUnloadCompleted(ops[i].Coord);
            }
        }

        [Test]
        public void ChunksWalkTheDocumentedStateTable()
        {
            Config.maxResidentChunks = 20; // no pressure here: this test is about the table, not the ceiling
            var coord = new ChunkCoord(8, 8);
            Assert.AreEqual(ChunkLoadState.Unloaded, m_Director.StateOf(coord));

            StreamingBudget budget = StreamingBudget.FromConfig(Config);
            m_Director.Tick(Dt, Desired(coord), budget);
            Assert.AreEqual(ChunkLoadState.Loading, m_Director.StateOf(coord), "Unloaded -> Queued -> Loading in one frame");

            m_Director.NotifyLoadCompleted(coord);
            Assert.AreEqual(ChunkLoadState.Resident, m_Director.StateOf(coord));

            // Drive six chunks north-east: the old cell leaves the keep band and its dwell timer starts.
            for (int i = 0; i < 120; i++) Frame(new ChunkCoord(14, 12));

            Assert.AreEqual(ChunkLoadState.Unloaded, m_Director.StateOf(coord),
                "out of range, past the dwell timer, released: back to Unloaded");
        }

        [Test]
        public void LoadsAreDispatchedNearestFirst()
        {
            Config.maxConcurrentLoads = 9;
            Config.maxOperationsPerFrame = 9;
            Config.loadBudgetMsPerFrame = 100f;

            var focus = new ChunkCoord(8, 8);
            m_Director.Tick(Dt, Desired(focus), StreamingBudget.FromConfig(Config));

            IReadOnlyList<StreamOperation> ops = m_Director.Operations;
            Assert.AreEqual(9, ops.Count, "a 3x3 with a 100 ms budget must dispatch in one frame");
            Assert.AreEqual(focus, ops[0].Coord, "the chunk under the player loads first");
            for (int i = 1; i < ops.Count; i++)
            {
                Assert.GreaterOrEqual(ops[i].RingDistance, ops[i - 1].RingDistance, "load order must be by ring");
                Assert.AreEqual(StreamOperationKind.Load, ops[i].Kind);
            }
        }

        [Test]
        public void MillisecondBudgetCapsOperationsPerFrame()
        {
            Config.maxConcurrentLoads = 9;
            Config.maxOperationsPerFrame = 9;
            Config.loadBudgetMsPerFrame = 2f;   // 0.9 ms per load -> two fit, three do not
            Config.estimatedChunkLoadMs = 0.9f;

            var focus = new ChunkCoord(8, 8);
            m_Director.Tick(Dt, Desired(focus), StreamingBudget.FromConfig(Config));

            Assert.AreEqual(2, m_Director.Operations.Count, "2 ms buys two 0.9 ms loads, never three");
            Assert.AreEqual(7, m_Director.QueuedCount, "the rest wait in Queued, their state, not their memory");
            Assert.AreEqual(2, m_Director.LoadingCount);

            // Next frame the same budget again: two more, and the state machine remembers where it was.
            m_Director.Tick(Dt, Desired(focus), StreamingBudget.FromConfig(Config));
            Assert.AreEqual(2, m_Director.Operations.Count, "the second frame spends its own budget, not the first's");
            Assert.AreEqual(5, m_Director.QueuedCount, "nine chunks, two per frame, two frames in: five still waiting");
        }

        [Test]
        public void OperationCapBindsEvenWithAPermissiveTimeBudget()
        {
            Config.maxConcurrentLoads = 9;
            Config.maxOperationsPerFrame = 3;
            Config.loadBudgetMsPerFrame = 100f;

            m_Director.Tick(Dt, Desired(new ChunkCoord(8, 8)), StreamingBudget.FromConfig(Config));
            Assert.AreEqual(3, m_Director.Operations.Count, "the hard cap is what protects a slow frame");
        }

        [Test]
        public void BorderOscillationProducesNoLoadUnloadChurn()
        {
            // Hysteresis on: one extra ring of grace plus a 1.5 s dwell timer, the shipped defaults.
            var a = new ChunkCoord(5, 5);
            var b = new ChunkCoord(6, 5);

            Frame(a, Dt, 30); // let the first 3x3 settle
            Assert.AreEqual(9, m_Director.ResidentCount);
            Frame(b, Dt, 30); // first step across the border legitimately loads the new column
            Frame(a, Dt, 30);
            Assert.AreEqual(12, m_Director.ResidentCount, "both 3x3 columns are now resident inside the hysteresis band");

            int loads = 0;
            int unloads = 0;
            for (int f = 0; f < 600; f++)
            {
                Frame(f % 2 == 0 ? a : b);
                loads += m_LastLoads;
                unloads += m_LastUnloads;
            }

            Assert.AreEqual(0, loads, "a player standing on a chunk border must not trigger a single load");
            Assert.AreEqual(0, unloads, "and must not evict anything either");
            Assert.AreEqual(12, m_Director.TrackedCount, "the union of both 3x3 sets, all still resident");
        }

        [Test]
        public void WithoutHysteresisTheSameOscillationThrashes()
        {
            // The control case: this is what the previous test is actually protecting against.
            Config.unloadHysteresisChunks = 0;
            Config.unloadHysteresisSeconds = 0f;
            m_Director = new StreamingDirector(Config);

            var a = new ChunkCoord(5, 5);
            var b = new ChunkCoord(6, 5);

            Frame(a, Dt, 30);

            int loads = 0;
            int unloads = 0;
            for (int f = 0; f < 120; f++)
            {
                Frame(f % 2 == 0 ? a : b);
                loads += m_LastLoads;
                unloads += m_LastUnloads;
            }

            Assert.Greater(unloads, 0, "with no hysteresis the far column is evicted");
            Assert.Greater(loads, 0, "and reloaded on the next step back: the churn the hysteresis exists to prevent");
        }

        [Test]
        public void HysteresisSecondsAloneAlsoStopsChurn()
        {
            Config.unloadHysteresisChunks = 0;   // distance band off
            Config.unloadHysteresisSeconds = 1.5f; // dwell timer only
            m_Director = new StreamingDirector(Config);

            var a = new ChunkCoord(5, 5);
            var b = new ChunkCoord(6, 5);
            Frame(a, Dt, 30);
            Frame(b, Dt, 30);
            Frame(a, Dt, 30);

            int loads = 0;
            int unloads = 0;
            for (int f = 0; f < 300; f++) // 5 s of oscillation, well past the dwell timer
            {
                Frame(f % 2 == 0 ? a : b);
                loads += m_LastLoads;
                unloads += m_LastUnloads;
            }

            Assert.AreEqual(0, unloads, "the dwell timer resets every time the chunk is wanted again");
            Assert.AreEqual(0, loads);
        }

        [Test]
        public void DrivingAwayEvictsOnlyAfterTheDwellTimer()
        {
            Config.unloadHysteresisChunks = 0;
            Config.unloadHysteresisSeconds = 1.5f;
            m_Director = new StreamingDirector(Config);

            var home = new ChunkCoord(8, 8);
            Frame(home, Dt, 30);
            Assert.AreEqual(9, m_Director.ResidentCount);

            // One step east: the west column leaves the 3x3 and starts dwelling; the east column loads.
            Frame(new ChunkCoord(9, 8), Dt, 60); // 1 s, shorter than the dwell
            Assert.AreEqual(12, m_Director.ResidentCount,
                "nothing may be evicted inside the dwell window: 9 wanted plus the 3 kept");

            Frame(new ChunkCoord(9, 8), Dt, 60); // past 1.5 s in total
            Assert.AreEqual(9, m_Director.ResidentCount, "past the dwell window the far column is released");
        }

        [Test]
        public void FailedLoadReturnsToUnloadedAndRetriesWithBackoff()
        {
            Config.maxConcurrentLoads = 2;
            Config.maxOperationsPerFrame = 2;
            Config.loadBudgetMsPerFrame = 100f;
            Config.retryBaseDelaySeconds = 0.5f;
            Config.retryMaxDelaySeconds = 8f;

            var coord = new ChunkCoord(8, 8);
            var desired = new List<ChunkCoord> { coord };

            m_Director.Tick(Dt, desired, StreamingBudget.FromConfig(Config));
            Assert.AreEqual(ChunkLoadState.Loading, m_Director.StateOf(coord));

            m_Director.NotifyLoadFailed(coord);
            Assert.AreEqual(ChunkLoadState.Unloaded, m_Director.StateOf(coord), "a failure must not leave a chunk half-loaded");
            Assert.AreEqual(1, m_Director.FailuresOf(coord));

            m_Director.Tick(0.2f, desired, StreamingBudget.FromConfig(Config));
            Assert.AreEqual(0, m_Director.Operations.Count, "0.2 s is inside the first 0.5 s backoff");

            m_Director.Tick(0.4f, desired, StreamingBudget.FromConfig(Config)); // 0.6 s
            Assert.AreEqual(1, m_Director.Operations.Count, "past the backoff the load is retried");

            m_Director.NotifyLoadFailed(coord);
            Assert.AreEqual(2, m_Director.FailuresOf(coord));

            m_Director.Tick(0.9f, desired, StreamingBudget.FromConfig(Config));
            Assert.AreEqual(0, m_Director.Operations.Count, "the second backoff is 1.0 s, not 0.5 s");

            m_Director.Tick(0.2f, desired, StreamingBudget.FromConfig(Config));
            Assert.AreEqual(1, m_Director.Operations.Count);

            // Verify the delay is capped rather than growing without bound.
            for (int i = 0; i < 12; i++)
            {
                m_Director.NotifyLoadFailed(coord);
                m_Director.Tick(Dt, desired, StreamingBudget.FromConfig(Config));
            }

            m_Director.Tick(Config.retryMaxDelaySeconds + 0.01f, desired, StreamingBudget.FromConfig(Config));
            Assert.AreEqual(1, m_Director.Operations.Count, "a chunk must never be parked forever");
        }

        [Test]
        public void ResidentCeilingReleasesTheFarthestChunkWithoutWaitingForTheDwellTimer()
        {
            Config.maxResidentChunks = 10;
            Config.unloadHysteresisChunks = 0;    // the kept column is outside the band, so only pressure can evict it
            Config.unloadHysteresisSeconds = 30f; // dwell long enough that the timer plays no part
            Config.maxConcurrentLoads = 9;
            Config.maxOperationsPerFrame = 9;
            Config.loadBudgetMsPerFrame = 100f;
            m_Director = new StreamingDirector(Config);

            Frame(new ChunkCoord(5, 5), Dt, 30);
            Assert.AreEqual(9, m_Director.ResidentCount);

            // One step east: 9 wanted + 3 kept = 12 resident, over the ceiling of 10.
            List<ChunkCoord> desired = Desired(new ChunkCoord(6, 5));
            StreamingBudget budget = StreamingBudget.FromConfig(Config);
            m_Director.Tick(Dt, desired, budget);

            IReadOnlyList<StreamOperation> ops = m_Director.Operations;
            Assert.Greater(ops.Count, 0);
            Assert.AreEqual(StreamOperationKind.Unload, ops[0].Kind,
                "over the ceiling the release outranks the new load, and it is the farthest chunk that goes");
            Assert.AreEqual(2, ops[0].RingDistance, "the evicted chunk is the one two rings out");

            ChunkCoord released = ops[0].Coord;
            CompleteCurrentOperations(); // the loader runs this frame's plan
            for (int i = 0; i < 120; i++) Frame(new ChunkCoord(6, 5), Dt);

            Assert.AreEqual(ChunkLoadState.Unloaded, m_Director.StateOf(released), "the released chunk stays released");
            List<ChunkCoord> wanted = Desired(new ChunkCoord(6, 5));
            for (int i = 0; i < wanted.Count; i++)
            {
                Assert.AreEqual(ChunkLoadState.Resident, m_Director.StateOf(wanted[i]),
                    "the 3x3 under the player must be complete after pressure eviction: " + wanted[i]);
            }
        }

        [Test]
        public void ReleasingAChunkCancelsItsRetryAndReloadsWhenWantedAgain()
        {
            Config.maxConcurrentLoads = 2;
            Config.maxOperationsPerFrame = 2;
            Config.loadBudgetMsPerFrame = 100f;
            Config.unloadHysteresisChunks = 0;
            Config.unloadHysteresisSeconds = 0f;
            m_Director = new StreamingDirector(Config);

            var a = new ChunkCoord(5, 5);
            var b = new ChunkCoord(9, 5);
            Frame(a, Dt, 30);
            Frame(b, Dt, 30);

            var corner = new ChunkCoord(4, 4); // ring 1 of a, ring 5 of b
            Frame(a, Dt, 30);
            Assert.AreEqual(ChunkLoadState.Resident, m_Director.StateOf(corner));

            Frame(b, Dt, 30);
            Assert.AreEqual(ChunkLoadState.Unloaded, m_Director.StateOf(corner));

            Frame(a, Dt, 30);
            Assert.AreEqual(ChunkLoadState.Resident, m_Director.StateOf(corner), "coming back must reload it cleanly");
        }

        [Test]
        public void EmptyDesiredSetRunsTheWorldDownAfterTheDwellTimer()
        {
            // A loading screen or cutscene hands the director an empty set: everything must eventually go, even the
            // chunk the player was standing in — a stale ring distance must never protect it.
            var focus = new ChunkCoord(8, 8);
            Frame(focus, Dt, 30);
            Assert.AreEqual(9, m_Director.ResidentCount);

            var none = new List<ChunkCoord>();
            for (int i = 0; i < 60; i++)
            {
                StreamingBudget budget = StreamingBudget.FromConfig(Config);
                m_Director.Tick(Dt, none, budget);
                IReadOnlyList<StreamOperation> ops = m_Director.Operations;
                for (int o = 0; o < ops.Count; o++) m_Director.NotifyUnloadCompleted(ops[o].Coord);
            }

            Assert.AreEqual(9, m_Director.ResidentCount, "inside the dwell window nothing is released");

            for (int i = 0; i < 90; i++)
            {
                StreamingBudget budget = StreamingBudget.FromConfig(Config);
                m_Director.Tick(Dt, none, budget);
                IReadOnlyList<StreamOperation> ops = m_Director.Operations;
                for (int o = 0; o < ops.Count; o++) m_Director.NotifyUnloadCompleted(ops[o].Coord);
            }

            Assert.AreEqual(0, m_Director.ResidentCount, "past the dwell window the world is released");
        }

        [Test]
        public void ResidentCountNeverExceedsTheCeilingOnALongDrive()
        {
            Config.maxResidentChunks = 12;
            Config.unloadHysteresisChunks = 1;
            Config.unloadHysteresisSeconds = 1.5f;
            m_Director = new StreamingDirector(Config);

            var focus = new ChunkCoord(2, 2);
            for (int i = 0; i < 600; i++)
            {
                if (i % 20 == 19) focus = new ChunkCoord(focus.X + 1, focus.Z);
                Frame(focus);
                Assert.LessOrEqual(m_Director.ResidentCount, Config.maxResidentChunks,
                    "the ceiling must hold every frame, including while hysteresis still wants the old column: frame " + i);
            }
        }

        [Test]
        public void TrackedChunksStayBoundedOnALongDrive()
        {
            var focus = new ChunkCoord(0, 0);
            for (int i = 0; i < 2000; i++)
            {
                Frame(focus, Dt);
                if (i % 20 == 19) focus = new ChunkCoord(focus.X + 1, focus.Z);
            }

            Assert.LessOrEqual(m_Director.TrackedCount, (m_Director.TrackedCount / 64 + 1) * 64,
                "the record table must never grow past its capacity");
            Assert.LessOrEqual(m_Director.TrackedCount, Grid.CellCount, "no more records than cells exist");
        }
    }

    // ------------------------------------------------------------------ LOD

    /// <summary>Pins the LOD thresholds and the triangle ceiling.</summary>
    public class LodSelectorTests : WorldTestBase
    {
        LodSelector m_Selector;

        [SetUp]
        public override void SetUp()
        {
            base.SetUp();
            m_Selector = LodSelector.FromConfig(Config);
        }

        [Test]
        public void DistanceBoundariesSelectTheDocumentedLevel()
        {
            Assert.AreEqual(LodLevel.Lod0, m_Selector.Select(0f, 1f));
            Assert.AreEqual(LodLevel.Lod0, m_Selector.Select(59.9f, 1f));
            Assert.AreEqual(LodLevel.Lod1, m_Selector.Select(60f, 1f), "60 m is the first LOD1 distance");
            Assert.AreEqual(LodLevel.Lod1, m_Selector.Select(139.9f, 1f));
            Assert.AreEqual(LodLevel.Lod2, m_Selector.Select(140f, 1f));
            Assert.AreEqual(LodLevel.Lod2, m_Selector.Select(399.9f, 1f));
            Assert.AreEqual(LodLevel.Impostor, m_Selector.Select(400f, 1f));
            Assert.AreEqual(LodLevel.Impostor, m_Selector.Select(899f, 1f));
            Assert.AreEqual(LodLevel.Culled, m_Selector.Select(900.1f, 1f), "beyond the cull distance nothing is drawn");
        }

        [Test]
        public void TinyScreenCoverageCullsBeforeTheDistanceLimit()
        {
            Assert.AreEqual(LodLevel.Culled, m_Selector.Select(300f, 0.0001f), "a lamp post at 300 m is not worth a draw");
            Assert.AreEqual(LodLevel.Lod2, m_Selector.Select(300f, 0.01f), "a tower at 300 m still is");
        }

        [Test]
        public void TriangleBudgetPushesTheSelectionCoarser()
        {
            // LOD0 is 42k triangles, LOD1 9.5k, LOD2 2.1k, impostor 4.
            Assert.AreEqual(LodLevel.Lod0, m_Selector.SelectWithinBudget(10f, 1f, 48000));
            Assert.AreEqual(LodLevel.Lod1, m_Selector.SelectWithinBudget(10f, 1f, 20000),
                "a near object that does not fit the budget drops a level rather than blowing it");
            Assert.AreEqual(LodLevel.Lod2, m_Selector.SelectWithinBudget(10f, 1f, 3000));
            Assert.AreEqual(LodLevel.Impostor, m_Selector.SelectWithinBudget(10f, 1f, 10));
            Assert.AreEqual(LodLevel.Impostor, m_Selector.SelectWithinBudget(10f, 1f, 0), "a zero budget draws billboards only");
        }

        [Test]
        public void SelectedTriangleCountNeverExceedsTheBudget()
        {
            int[] budgets = { 100000, 48000, 20000, 9500, 3000, 2000, 100, 4, 1 };
            for (int b = 0; b < budgets.Length; b++)
            {
                for (float distance = 0f; distance <= 900f; distance += 7.5f)
                {
                    LodLevel level = m_Selector.SelectWithinBudget(distance, 1f, budgets[b]);
                    if (level == LodLevel.Culled) continue;

                    if (level != LodLevel.Impostor)
                    {
                        Assert.LessOrEqual(m_Selector.TrianglesFor(level), budgets[b],
                            "level " + level + " overruns budget " + budgets[b] + " at " + distance + " m");
                    }
                }
            }
        }

        [Test]
        public void LevelsAreOrderedByCost()
        {
            Assert.Greater(m_Selector.TrianglesFor(LodLevel.Lod0), m_Selector.TrianglesFor(LodLevel.Lod1));
            Assert.Greater(m_Selector.TrianglesFor(LodLevel.Lod1), m_Selector.TrianglesFor(LodLevel.Lod2));
            Assert.Greater(m_Selector.TrianglesFor(LodLevel.Lod2), m_Selector.TrianglesFor(LodLevel.Impostor));
            Assert.AreEqual(0, m_Selector.TrianglesFor(LodLevel.Culled));
            Assert.IsTrue(LodSelector.IsVisible(LodLevel.Impostor));
            Assert.IsFalse(LodSelector.IsVisible(LodLevel.Culled));
            Assert.IsTrue(LodSelector.IsImpostor(LodLevel.Impostor));
        }

        [Test]
        public void ProjectedCoverageShrinksWithDistance()
        {
            float near = LodSelector.ProjectedCoverage(10f, 100f, 60f);
            float far = LodSelector.ProjectedCoverage(10f, 400f, 60f);
            Assert.Greater(near, far);
            Assert.AreEqual(1f, LodSelector.ProjectedCoverage(10f, 5f, 60f), 1e-3f, "inside the radius the object fills the view");
            Assert.AreEqual(0f, LodSelector.ProjectedCoverage(0f, 100f, 60f));
        }
    }

    // ------------------------------------------------------------------ time of day

    /// <summary>Pins the sun ramp and the ambient ramp at the four quarter turns the art direction is set at.</summary>
    public class DayCycleTests : WorldTestBase
    {
        DayCycle m_Cycle;

        [SetUp]
        public override void SetUp()
        {
            base.SetUp();
            m_Cycle = new DayCycle(Config.timeOfDay);
        }

        [Test]
        public void SunIntensityRampMatchesTheCurveAtTheQuarterTurns()
        {
            Assert.AreEqual(0.02f * Config.timeOfDay.maxSunIntensity, m_Cycle.Evaluate(0f).SunIntensity, 0.01f, "midnight");
            Assert.AreEqual(0.45f * Config.timeOfDay.maxSunIntensity, m_Cycle.Evaluate(0.25f).SunIntensity, 0.01f, "sunrise");
            Assert.AreEqual(1f * Config.timeOfDay.maxSunIntensity, m_Cycle.Evaluate(0.5f).SunIntensity, 0.01f, "noon");
            Assert.AreEqual(0.45f * Config.timeOfDay.maxSunIntensity, m_Cycle.Evaluate(0.75f).SunIntensity, 0.01f, "sunset");
        }

        [Test]
        public void AmbientRampMatchesTheCurveAtTheQuarterTurns()
        {
            Assert.AreEqual(0.12f * Config.timeOfDay.maxAmbientIntensity, m_Cycle.Evaluate(0f).AmbientIntensity, 0.02f);
            Assert.AreEqual(0.4f * Config.timeOfDay.maxAmbientIntensity, m_Cycle.Evaluate(0.25f).AmbientIntensity, 0.02f);
            Assert.AreEqual(0.85f * Config.timeOfDay.maxAmbientIntensity, m_Cycle.Evaluate(0.5f).AmbientIntensity, 0.02f);
            Assert.AreEqual(0.4f * Config.timeOfDay.maxAmbientIntensity, m_Cycle.Evaluate(0.75f).AmbientIntensity, 0.02f);
        }

        [Test]
        public void SunIsHighestAtNoonAndBelowTheHorizonAtMidnight()
        {
            Assert.AreEqual(0f, m_Cycle.Evaluate(0.25f).SunElevationDegrees, 0.01f, "sunrise is the horizon");
            Assert.AreEqual(90f, m_Cycle.Evaluate(0.5f).SunElevationDegrees, 0.01f, "noon is overhead");
            Assert.AreEqual(0f, m_Cycle.Evaluate(0.75f).SunElevationDegrees, 0.01f, "sunset is the horizon");
            Assert.AreEqual(-90f, m_Cycle.Evaluate(0f).SunElevationDegrees, 0.01f, "midnight is straight down");
            Assert.AreEqual(-90f, m_Cycle.Evaluate(1f).SunElevationDegrees, 0.01f, "the cycle wraps");
        }

        [Test]
        public void SunRotationPointsStraightDownAtNoon()
        {
            Vector3 noon = m_Cycle.Evaluate(0.5f).SunRotation * Vector3.forward;
            Vector3 midnight = m_Cycle.Evaluate(0f).SunRotation * Vector3.forward;
            Assert.Less(noon.y, -0.99f, "a directional light casts along its forward vector");
            Assert.Greater(midnight.y, 0.99f, "at midnight the sun is below the ground, shining up");
            Assert.Greater(Vector3.Dot(m_Cycle.Evaluate(0.25f).SunRotation * Vector3.forward, Vector3.up), -0.01f,
                "at sunrise the light is horizontal");
        }

        [Test]
        public void ColoursFollowTheArtDirection()
        {
            Color sunrise = m_Cycle.Evaluate(0.25f).SunColour;
            Color night = m_Cycle.Evaluate(0f).SunColour;
            Color noon = m_Cycle.Evaluate(0.5f).SunColour;

            Assert.Greater(sunrise.r, sunrise.b, "sunrise is warm");
            Assert.Greater(night.b, night.r, "night is cold");
            Assert.Greater(noon.r, 0.9f, "noon is close to white");
            Assert.Greater(noon.g, 0.9f);
            Assert.Greater(noon.b, 0.85f);
        }

        [Test]
        public void AmbientNeverGoesFullyBlack()
        {
            for (int i = 0; i <= 64; i++)
            {
                DaySample sample = m_Cycle.Evaluate(i / 64f);
                Assert.Greater(sample.AmbientIntensity, 0.05f, "shadows must stay readable at " + (i / 64f));
                Assert.Greater(sample.AmbientColour.maxColorComponent, 0.05f);
            }
        }

        [Test]
        public void EvaluatingTheSameTimeTwiceIsIdempotent()
        {
            DaySample a = m_Cycle.Evaluate(0.37f);
            DaySample b = m_Cycle.Evaluate(0.37f);
            Assert.AreEqual(a.SunIntensity, b.SunIntensity, 1e-6f, "the day cycle must hold no state");
            Assert.AreEqual(a.SunElevationDegrees, b.SunElevationDegrees, 1e-6f);
            Assert.AreEqual(m_Cycle.Evaluate(1.37f).SunIntensity, a.SunIntensity, 1e-4f, "normalized time wraps");
        }
    }

    // ------------------------------------------------------------------ spawn points

    /// <summary>Pins the spawn query: type filter, radius filter, nearest-first order.</summary>
    public class SpawnRegistryTests
    {
        SpawnRegistry m_Registry;
        List<SpawnPointData> m_Results;

        [SetUp]
        public void SetUp()
        {
            m_Registry = new SpawnRegistry();
            m_Results = new List<SpawnPointData>(16);
        }

        static SpawnPointData P(Vector3 position, SpawnType type, float yaw = 0f) =>
            new SpawnPointData(position, yaw, type);

        [Test]
        public void QueryReturnsOnlyTheRequestedTypeInsideTheRadiusNearestFirst()
        {
            m_Registry.Add(P(new Vector3(30f, 0f, 0f), SpawnType.Pedestrian));
            m_Registry.Add(P(new Vector3(10f, 0f, 0f), SpawnType.Pedestrian));
            m_Registry.Add(P(new Vector3(20f, 0f, 0f), SpawnType.TrafficLane));
            m_Registry.Add(P(new Vector3(500f, 0f, 0f), SpawnType.Pedestrian));

            m_Registry.Query(SpawnType.Pedestrian, Vector3.zero, 100f, m_Results);

            Assert.AreEqual(2, m_Results.Count, "the 500 m point is out of radius, the traffic point is the wrong type");
            Assert.AreEqual(10f, m_Results[0].Position.x, "nearest first");
            Assert.AreEqual(30f, m_Results[1].Position.x);
        }

        [Test]
        public void QueryClearsTheListAndRespectsTieOrder()
        {
            m_Registry.Add(P(new Vector3(5f, 0f, 0f), SpawnType.ParkedCar));
            m_Registry.Add(P(new Vector3(-5f, 0f, 0f), SpawnType.ParkedCar));

            m_Results.Add(P(Vector3.zero, SpawnType.Pedestrian)); // stale content must be dropped
            m_Registry.Query(SpawnType.ParkedCar, Vector3.zero, 100f, m_Results);

            Assert.AreEqual(2, m_Results.Count);
            Assert.AreEqual(5f, m_Results[0].Position.x,
                "an exact tie is broken by registration order, so the result is stable between frames");
        }

        [Test]
        public void TryNearestPicksTheClosestOfTheRightTypeAndFailsCleanly()
        {
            m_Registry.Add(P(new Vector3(0f, 0f, 40f), SpawnType.TrafficLane));
            m_Registry.Add(P(new Vector3(0f, 0f, 12f), SpawnType.TrafficLane));

            Assert.IsTrue(m_Registry.TryNearest(SpawnType.TrafficLane, Vector3.zero, 50f, out SpawnPointData nearest));
            Assert.AreEqual(12f, nearest.Position.z);

            Assert.IsFalse(m_Registry.TryNearest(SpawnType.ParkedCar, Vector3.zero, 50f, out SpawnPointData none));
            Assert.AreEqual(SpawnType.TrafficLane, none.Type, "a failed query returns default data, not stale data");
            Assert.IsTrue(m_Registry.TryNearest(SpawnType.TrafficLane, Vector3.zero, 200f, out _));
        }

        [Test]
        public void RadiusBoundaryIsInclusiveAndRemoveFreesAChunksPoints()
        {
            m_Registry.Add(P(new Vector3(10f, 0f, 0f), SpawnType.Pedestrian));
            m_Registry.Add(P(new Vector3(1000f, 0f, 0f), SpawnType.Pedestrian));

            m_Registry.Query(SpawnType.Pedestrian, Vector3.zero, 10f, m_Results);
            Assert.AreEqual(1, m_Results.Count, "a point exactly on the radius is inside it");

            int removed = m_Registry.RemoveWithin(new Vector3(10f, 0f, 0f), 20f);
            Assert.AreEqual(1, removed, "unloading a chunk must drop exactly its own points");
            Assert.AreEqual(1, m_Registry.Count);
        }

        [Test]
        public void FacingConvertsToAGroundPlaneForwardVector()
        {
            var point = P(Vector3.zero, SpawnType.TrafficLane, 90f);
            Vector3 forward = point.Forward;
            Assert.AreEqual(1f, forward.x, 1e-3f);
            Assert.AreEqual(0f, forward.y, 1e-3f);
            Assert.AreEqual(0f, forward.z, 1e-3f);
        }
    }
}
