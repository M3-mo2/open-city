using System;
using System.Collections.Generic;
using NUnit.Framework;
using OpenCity.AI;
using UnityEngine;

namespace OpenCity.Editor.Tests
{
    /// <summary>Shared fixture: a real AIConfig asset, so the numbers under test are the shipped defaults.</summary>
    public abstract class AiTestBase
    {
        protected AIConfig Config;

        [SetUp]
        public virtual void SetUp()
        {
            Config = ScriptableObject.CreateInstance<AIConfig>();
        }

        [TearDown]
        public virtual void TearDown()
        {
            if (Config != null) UnityEngine.Object.DestroyImmediate(Config);
        }

        protected AIConfig CloneWith(float spawnHysteresis, float despawnHysteresis)
        {
            AIConfig copy = ScriptableObject.CreateInstance<AIConfig>();
            copy.maxSimulatedVehicles = Config.maxSimulatedVehicles;
            copy.maxKinematicVehicles = Config.maxKinematicVehicles;
            copy.maxPedestrians = Config.maxPedestrians;
            copy.spawnRadius = Config.spawnRadius;
            copy.despawnRadius = Config.despawnRadius;
            copy.spawnHysteresis = spawnHysteresis;
            copy.despawnHysteresis = despawnHysteresis;
            return copy;
        }
    }

    // ------------------------------------------------------------------ config

    /// <summary>Pins the shipped defaults; CreateInstance must not run OnValidate, exactly as in Unity.</summary>
    public class AiConfigTests : AiTestBase
    {
        [Test]
        public void DefaultsMatchTheBrief()
        {
            Assert.AreEqual(8, Config.maxSimulatedVehicles);
            Assert.AreEqual(24, Config.maxKinematicVehicles);
            Assert.AreEqual(24, Config.maxPedestrians);
            Assert.AreEqual(120f, Config.spawnRadius, 0.001f);
            Assert.AreEqual(180f, Config.despawnRadius, 0.001f);
            Assert.AreEqual(0.5f, Config.aiBudgetMsPerFrame, 0.0001f);
            Assert.AreEqual(1.4f, Config.safeHeadwaySeconds, 0.0001f);
        }

        [Test]
        public void HysteresisBandsSitEitherSideOfTheRadius()
        {
            Assert.AreEqual(112f, Config.FullEnterRadius, 0.001f);
            Assert.AreEqual(128f, Config.FullLeaveRadius, 0.001f);
            Assert.AreEqual(168f, Config.KinematicEnterRadius, 0.001f);
            Assert.AreEqual(192f, Config.KinematicLeaveRadius, 0.001f);
            Assert.IsTrue(Config.FullEnterRadius < Config.spawnRadius);
            Assert.IsTrue(Config.KinematicLeaveRadius > Config.despawnRadius);
        }

        [Test]
        public void CurveCapOnlyBitesBelowThePostedLimit()
        {
            Assert.AreEqual(19.4f, Config.CurveSpeedLimit(19.4f, 0f), 0.001f);
            float cap = Config.CurveSpeedLimit(19.4f, 0.02f);
            Assert.IsTrue(cap < 13.5f && cap > 13f, "expected ~13.2 m/s at 50 m radius, got " + cap);
        }
    }

    // ------------------------------------------------------------------ lane graph

    /// <summary>The router must walk a junction, a loop and a dead end without ever inventing a U-turn.</summary>
    public class LaneGraphTests : AiTestBase
    {
        static LaneGraph Cross(out int southApproach, out int north, out int east, out int west)
        {
            var graph = new LaneGraph();
            int centre = graph.AddNode(new Vector3(0f, 0f, 0f));
            int south = graph.AddNode(new Vector3(0f, 0f, -100f));
            int northNode = graph.AddNode(new Vector3(0f, 0f, 100f));
            int eastNode = graph.AddNode(new Vector3(100f, 0f, 0f));
            int westNode = graph.AddNode(new Vector3(-100f, 0f, 0f));

            southApproach = graph.AddSegment(south, centre, 0, 13.9f);
            north = graph.AddSegment(centre, northNode, 1, 13.9f);
            east = graph.AddSegment(centre, eastNode, 1, 13.9f);
            west = graph.AddSegment(centre, westNode, 1, 13.9f);
            graph.Link(southApproach, north, east, west);
            return graph;
        }

        [Test]
        public void FourWayJunctionPrefersTheStraightAheadExit()
        {
            LaneGraph graph = Cross(out int approach, out int north, out int east, out int west);
            Assert.AreEqual(north, graph.BestSuccessor(approach), "straight on must win the cross");
            Assert.AreEqual(east, graph.SuccessorForTurn(approach, LaneTurn.Right));
            Assert.AreEqual(west, graph.SuccessorForTurn(approach, LaneTurn.Left));
            Assert.AreEqual(4, graph.SegmentCount);
        }

        [Test]
        public void RouterWalksTheLoopAndReturnsToItsStart()
        {
            var graph = new LaneGraph();
            int a = graph.AddNode(new Vector3(0f, 0f, 0f));
            int b = graph.AddNode(new Vector3(50f, 0f, 0f));
            int c = graph.AddNode(new Vector3(50f, 0f, 50f));
            int d = graph.AddNode(new Vector3(0f, 0f, 50f));
            int ab = graph.AddSegment(a, b, 0, 13.9f);
            int bc = graph.AddSegment(b, c, 0, 13.9f);
            int cd = graph.AddSegment(c, d, 0, 13.9f);
            int da = graph.AddSegment(d, a, 0, 13.9f);
            graph.Link(ab, bc);
            graph.Link(bc, cd);
            graph.Link(cd, da);
            graph.Link(da, ab);

            var router = new LaneRouter(graph, ab);
            Assert.IsTrue(router.Advance(50f));
            Assert.AreEqual(bc, router.Segment);
            Assert.IsTrue(router.Advance(200f));
            Assert.AreEqual(bc, router.Segment, "four sides of 50 m from bc is one lap back to bc");
            Assert.AreEqual(0f, router.Along, 0.001f);
            Assert.IsFalse(router.Stopped);

            // And the reverse link is never offered as a successor, because that would be a U-turn.
            for (int i = 0; i < graph.SegmentCount; i++)
            {
                int next = graph.BestSuccessor(i);
                if (next < 0) continue;
                Assert.AreNotEqual(graph.Segment(i).From, graph.Segment(next).To, "segment " + i + " U-turned");
            }
        }

        [Test]
        public void DeadEndStopsInsteadOfUTurningOnAOneWayLane()
        {
            var graph = new LaneGraph();
            int a = graph.AddNode(new Vector3(0f, 0f, 0f));
            int b = graph.AddNode(new Vector3(0f, 0f, 50f));
            int forward = graph.AddSegment(a, b, 0, 13.9f);
            int reverse = graph.AddSegment(b, a, 1, 13.9f); // the other direction of the street
            graph.Link(forward, reverse);                   // the only way out is backwards

            Assert.AreEqual(-1, graph.BestSuccessor(forward), "a U-turn must not be a route");
            Assert.AreEqual(-1, graph.SuccessorForTurn(forward, LaneTurn.UTurn));

            var router = new LaneRouter(graph, forward);
            Assert.IsFalse(router.Advance(60f));
            Assert.IsTrue(router.Stopped);
            Assert.AreEqual(forward, router.Segment);
            Assert.AreEqual(50f, router.Along, 0.001f);
        }
    }

    // ------------------------------------------------------------------ car following

    /// <summary>IDM safety and smoothness, simulated at the physics rate with no scene.</summary>
    public class CarFollowerTests : AiTestBase
    {
        const float Dt = 1f / 60f;

        [Test]
        public void PlatoonOfEightDoesNotRearEndOverSixtySeconds()
        {
            const int count = 8;
            const float stopLine = 600f;
            const float laneLength = 2000f;
            var cars = new CarFollower[count];

            for (int i = 0; i < count; i++)
                cars[i].Reset(0, 400f - i * 12f, 13.9f); // car 0 leads, 12 m bumper gaps

            float minGap = float.MaxValue;
            float leaderSpeed = 13.9f;

            for (int frame = 0; frame < 60 * 60; frame++)
            {
                for (int i = 0; i < count; i++)
                {
                    float gap = float.MaxValue;
                    float aheadSpeed = 13.9f;
                    if (i > 0)
                    {
                        gap = cars[i - 1].Distance - cars[i].Distance - Config.vehicleLength;
                        aheadSpeed = cars[i - 1].Speed;
                    }

                    float stop = i == 0 ? Mathf.Max(0f, stopLine - cars[i].Distance) : float.MaxValue;
                    cars[i].Step(Dt, gap, aheadSpeed, stop, 13.9f, 0f, Config);
                    Assert.Less(cars[i].Distance, laneLength + 1f, "car left the lane");

                    if (i == 0) leaderSpeed = cars[0].Speed;
                }

                for (int i = 1; i < count; i++)
                {
                    float gap = cars[i - 1].Distance - cars[i].Distance - Config.vehicleLength;
                    if (gap < minGap) minGap = gap;
                    Assert.Greater(gap, 0.2f, "frame " + frame + ": car " + i + " overlapped its leader");
                }
            }

            Assert.Greater(minGap, 0.5f, "platoon compressed to " + minGap + " m");
            Assert.Less(leaderSpeed, 0.2f, "the leader never actually stopped, so the test is vacuous");
            Assert.Less(cars[count - 1].Speed, 0.5f, "the tail never caught up with the queue");
            Assert.Less(cars[0].Distance, stopLine + 1f, "leader ran the stop line");
        }

        [Test]
        public void FollowerBrakesSmoothlyWhenTheLeaderBrakes()
        {
            var leader = new CarFollower();
            var follower = new CarFollower();
            leader.Reset(0, 100f, 13.9f);
            follower.Reset(0, 75f, 13.9f);

            float minGap = float.MaxValue;
            float minAccel = 0f;
            float maxAccel = -float.MaxValue;
            float maxJerk = 0f;
            float previousAccel = 0f;
            bool braking = false;
            float steadyGap = CarFollower.RestGap(13.9f, Config) + Config.vehicleLength;

            for (int frame = 0; frame < 8 * 60; frame++)
            {
                float t = frame * Dt;
                float leaderAccel = t >= 1f ? -3f : 0f;
                leader.Speed = Mathf.Max(0f, leader.Speed + leaderAccel * Dt);
                leader.Distance += leader.Speed * Dt;

                float gap = leader.Distance - follower.Distance - Config.vehicleLength;
                float accel = follower.Step(Dt, gap, leader.Speed, float.MaxValue, 13.9f, 0f, Config);

                minGap = Mathf.Min(minGap, gap);
                minAccel = Mathf.Min(minAccel, accel);
                maxAccel = Mathf.Max(maxAccel, accel);
                if (frame > 0) maxJerk = Mathf.Max(maxJerk, Mathf.Abs(accel - previousAccel));
                previousAccel = accel;
                if (accel < -0.5f) braking = true;
            }

            Assert.IsTrue(braking, "the follower never braked, so the smoothness claim is vacuous");
            Assert.Greater(minGap, 1.5f, "gap collapsed to " + minGap);
            Assert.Greater(minAccel, -Config.brakingDeceleration * 1.5f - 0.01f);
            Assert.Less(maxAccel, 0.01f, "the follower accelerated towards a stopping leader");
            Assert.Less(maxJerk, 1.2f, "acceleration stepped by " + maxJerk + " m/s^2 in one frame");
            Assert.Greater(steadyGap, 0f);
        }

        [Test]
        public void RedLightStopsOnTheLineInsteadOfOvershootingIt()
        {
            var car = new CarFollower();
            car.Reset(0, 0f, 13.9f);
            float stopLine = 40f;
            float travelled = 0f;

            for (int frame = 0; frame < 20 * 60; frame++)
            {
                float stopDistance = Mathf.Max(0f, stopLine - car.Distance);
                car.Step(Dt, float.MaxValue, 0f, stopDistance, 13.9f, 0f, Config);
                travelled = car.Distance;
            }

            Assert.Less(travelled, stopLine + 0.5f, "overshot the line by " + (travelled - stopLine) + " m");
            Assert.Greater(travelled, stopLine - 2f, "stopped far short of the line");
            Assert.Less(car.Speed, 0.05f);
        }

        [Test]
        public void CurvatureCapsSpeedBelowThePostedLimit()
        {
            var car = new CarFollower();
            car.Reset(0, 0f, 5f);
            for (int frame = 0; frame < 40 * 60; frame++)
                car.Step(Dt, float.MaxValue, 0f, float.MaxValue, 19.4f, 0.02f, Config);

            float expected = Config.CurveSpeedLimit(19.4f, 0.02f);
            Assert.AreEqual(expected, car.Speed, 0.35f, "settled at " + car.Speed);
            Assert.Less(car.Speed, 15f, "took the 50 m curve at the straight-line limit");
        }
    }

    // ------------------------------------------------------------------ junction

    /// <summary>Junction deadlock: one box, entry only with a clear exit, four approaches competing.</summary>
    public class JunctionTests : AiTestBase
    {
        const float Dt = 1f / 60f;
        const float ApproachLength = 60f;
        const float ExitEnd = 132f;

        sealed class JunctionCar
        {
            public CarFollower Follower;
            public int Approach;
            public int Id;
            public bool HasToken;
            public bool CrossedLine;
            public bool Done;
            public float EnterTime = -1f;
            public float FinishTime = -1f;
        }

        struct RunResult
        {
            public int MaxInside;
            public float[] EnterTimes;
            public float[] FinishTimes;
            public int[] Crossings;
        }

        RunResult Run(bool blockApproachZero, float pBlockUntil)
        {
            var light = new TrafficLight(2, Config);
            var junction = new Junction(light, 4);
            var blocked = new bool[4];
            var cars = new JunctionCar[4];

            for (int a = 0; a < 4; a++)
            {
                cars[a] = new JunctionCar
                {
                    Follower = default,
                    Approach = a,
                    Id = a + 1
                };
                cars[a].Follower.Reset(0, 20f, 0f);
                junction.SetApproach(a, a, a, a % 2); // stop-line segment id == approach id, for the test only
            }

            var result = new RunResult
            {
                EnterTimes = new float[4],
                FinishTimes = new float[4],
                Crossings = new int[4]
            };
            for (int a = 0; a < 4; a++)
            {
                result.EnterTimes[a] = -1f;
                result.FinishTimes[a] = -1f;
            }

            for (int frame = 0; frame < 60 * 60; frame++)
            {
                float t = frame * Dt;
                blocked[0] = blockApproachZero && t < pBlockUntil;

                // The controller holds the green when the group that would be released next cannot clear.
                int nextGroup = light.Phase == SignalPhase.Green && light.GreenGroup >= 0
                    ? (light.GreenGroup + 1) % light.GroupCount
                    : -1;
                bool nextBlocked = false;
                if (nextGroup >= 0)
                    for (int a = 0; a < 4; a++)
                        if (a % light.GroupCount == nextGroup && blocked[a]) nextBlocked = true;
                light.Tick(Dt, nextBlocked);

                if (junction.InsideVehicle != 0 && result.MaxInside < 1) result.MaxInside = 1;

                for (int a = 0; a < 4; a++)
                {
                    JunctionCar car = cars[a];
                    if (car.Done) continue;

                    float s = car.Follower.Distance;
                    if (s >= ExitEnd)
                    {
                        car.Done = true;
                        car.FinishTime = t;
                        result.FinishTimes[a] = t;
                        if (car.HasToken) junction.Release(car.Id);
                        continue;
                    }

                    if (!car.HasToken && s >= 52f && s < ApproachLength + 12f)
                    {
                        JunctionEntry entry = junction.TryEnter(car.Id, a, !blocked[a]);
                        if (entry == JunctionEntry.Entered)
                        {
                            car.HasToken = true;
                            car.EnterTime = t;
                            result.EnterTimes[a] = t;
                            result.Crossings[a]++;
                        }
                    }

                    if (car.HasToken && s >= ApproachLength + 12f) // past the box
                    {
                        junction.Release(car.Id);
                        car.HasToken = false;
                    }

                    float gap = float.MaxValue;
                    float leaderSpeed = 0f;
                    for (int b = 0; b < 4; b++)
                    {
                        if (b == a || cars[b].Approach != a) continue;
                        float ahead = cars[b].Follower.Distance;
                        if (ahead <= s) continue;
                        float g = ahead - s - Config.vehicleLength;
                        if (g < gap)
                        {
                            gap = g;
                            leaderSpeed = cars[b].Follower.Speed;
                        }
                    }

                    if (s >= ApproachLength + 2f) car.CrossedLine = true;

                    // Cleared only when the signal is green, the exit has room and the box is empty; otherwise the
                    // stop-line clamp is applied from far enough out that the follower can actually stop on it.
                    bool mayGo = junction.IsGreenFor(a) && !blocked[a] && junction.InsideVehicle == 0;
                    float stopDistance = car.HasToken || car.CrossedLine || mayGo
                        ? float.MaxValue
                        : Mathf.Max(0f, ApproachLength - s);

                    // Junction approaches are slow: 8 m/s leaves enough room to stop on the line when refused.
                    car.Follower.Step(Dt, gap, leaderSpeed, stopDistance, 8f, 0f, Config);
                    if (junction.InsideVehicle != 0) result.MaxInside = 1;
                }
            }

            return result;
        }

        [Test]
        public void FourApproachesClearWithoutDeadlock()
        {
            RunResult run = Run(false, 0f);
            Assert.AreEqual(1, run.MaxInside, "more than one vehicle occupied the box");
            for (int a = 0; a < 4; a++)
            {
                Assert.GreaterOrEqual(run.EnterTimes[a], 0f, "approach " + a + " never entered");
                Assert.GreaterOrEqual(run.FinishTimes[a], 0f, "approach " + a + " never left the junction");
                Assert.AreEqual(1, run.Crossings[a]);
                Assert.Less(run.FinishTimes[a], 55f, "approach " + a + " took " + run.FinishTimes[a] + " s");
            }
        }

        [Test]
        public void BlockedExitDoesNotWedgeTheJunction()
        {
            RunResult run = Run(true, 20f);
            Assert.AreEqual(1, run.MaxInside);
            Assert.GreaterOrEqual(run.EnterTimes[0], 20f, "entered the box with its exit blocked");
            for (int a = 0; a < 4; a++)
                Assert.GreaterOrEqual(run.FinishTimes[a], 0f, "approach " + a + " was still stuck after 60 s");
            Assert.Less(run.FinishTimes[0], 55f, "blocked approach cleared too late: " + run.FinishTimes[0]);
        }

        [Test]
        public void RefusesEntryWithNoRoomOnTheExit()
        {
            var light = new TrafficLight(2, Config);
            var junction = new Junction(light, 4);
            junction.SetApproach(0, 10, 11, 0);

            Assert.AreEqual(JunctionEntry.ExitBlocked, junction.TryEnter(1, 0, false));
            Assert.AreEqual(JunctionEntry.Entered, junction.TryEnter(1, 0, true));
            Assert.AreEqual(1, junction.InsideVehicle);
            Assert.AreEqual(JunctionEntry.BoxBusy, junction.TryEnter(2, 0, true));
            junction.Release(2); // not the holder: must be ignored
            Assert.AreEqual(1, junction.InsideVehicle);
            junction.Release(1);
            Assert.AreEqual(0, junction.InsideVehicle);
        }
    }

    // ------------------------------------------------------------------ signals

    /// <summary>Cycle structure: one green group, amber, and a full all-red clearance before the next group.</summary>
    public class TrafficLightTests : AiTestBase
    {
        const float Dt = 1f / 60f;

        [Test]
        public void CycleAlwaysPassesAmberAndAllRedBetweenGroups()
        {
            var light = new TrafficLight(2, Config);
            SignalPhase previous = light.Phase;
            int greenSwitches = 0;
            float allRedRun = 0f;
            float maxAllRedBeforeSwitch = 0f;
            float amberRun = 0f;
            float minAmber = float.MaxValue;
            int previousGreen = light.GreenGroup;
            int observedCycles = 0;

            for (int frame = 0; frame < 120 * 60; frame++)
            {
                light.Tick(Dt, false);

                int greens = 0;
                for (int g = 0; g < light.GroupCount; g++)
                    if (light.ColourOf(g) == SignalColour.Green) greens++;
                Assert.LessOrEqual(greens, 1, "two green groups at once at frame " + frame);

                if (light.IsAllRed)
                {
                    Assert.AreEqual(0, greens, "a green survived into all-red");
                    allRedRun += Dt;
                    if (allRedRun > maxAllRedBeforeSwitch) maxAllRedBeforeSwitch = allRedRun;
                }
                else
                {
                    allRedRun = 0f;
                }

                if (previous == SignalPhase.Green && light.Phase == SignalPhase.Amber) amberRun = 0f;
                if (light.Phase == SignalPhase.Amber) amberRun += Dt;
                if (previous == SignalPhase.Amber && light.Phase == SignalPhase.AllRed)
                {
                    minAmber = Mathf.Min(minAmber, amberRun);
                    Assert.GreaterOrEqual(amberRun, Config.amberSeconds - 2f * Dt);
                }

                if (light.GreenGroup >= 0 && previousGreen >= 0 && light.GreenGroup != previousGreen)
                {
                    Assert.GreaterOrEqual(maxAllRedBeforeSwitch, Config.allRedClearanceSeconds - 2f * Dt,
                        "no all-red clearance before switching to group " + light.GreenGroup);
                    greenSwitches++;
                    maxAllRedBeforeSwitch = 0f;
                    observedCycles++;
                }

                Assert.IsFalse(previous == SignalPhase.Green && light.Phase == SignalPhase.AllRed,
                    "green jumped straight to all-red at frame " + frame);
                Assert.IsFalse(previous == SignalPhase.AllRed && light.Phase == SignalPhase.Amber,
                    "all-red jumped back to amber at frame " + frame);

                if (light.GreenGroup >= 0) previousGreen = light.GreenGroup;
                previous = light.Phase;
            }

            Assert.GreaterOrEqual(greenSwitches, 3, "not enough cycles in 120 s");
            Assert.AreEqual(observedCycles, greenSwitches);
            Assert.Less(minAmber, float.MaxValue);
            Assert.GreaterOrEqual(minAmber, Config.amberSeconds - 2f * Dt);
        }

        [Test]
        public void GreenHoldsWhileTheNextExitIsBlocked()
        {
            var light = new TrafficLight(2, Config);
            for (int frame = 0; frame < 5 * 60; frame++) light.Tick(Dt, false);
            Assert.AreEqual(SignalPhase.Green, light.Phase);
            int group = light.GreenGroup;
            Assert.GreaterOrEqual(group, 0);

            float blockedFor = 0f;
            for (int frame = 0; frame < 30 * 60; frame++)
            {
                light.Tick(Dt, true);
                blockedFor += Dt;
                Assert.AreEqual(SignalPhase.Green, light.Phase, "switched while the exit was blocked");
                Assert.AreEqual(group, light.GreenGroup, "released another group into a blocked exit");
            }

            Assert.Greater(blockedFor, 20f);
            bool switched = false;
            for (int frame = 0; frame < 30 * 60; frame++)
            {
                light.Tick(Dt, false);
                if (light.GreenGroup != group) switched = true;
            }

            Assert.IsTrue(switched, "never resumed the cycle after the exit cleared");
        }

        [Test]
        public void GreenExtendsUnderDemandButNotPastMaxGreen()
        {
            var light = new TrafficLight(2, Config);
            float green = 0f;
            for (int frame = 0; frame < 60 * 60 && light.Phase == SignalPhase.Green; frame++)
            {
                light.Tick(Dt, false, true);
                green += Dt;
            }

            Assert.AreEqual(SignalPhase.Amber, light.Phase);
            Assert.GreaterOrEqual(green, Config.maxGreenSeconds - 2f * Dt, "green ended at " + green + " s");
            Assert.Less(green, Config.maxGreenSeconds + 0.1f);
        }
    }

    // ------------------------------------------------------------------ spawning

    /// <summary>Pool selection: the nearest eight drive, the next twenty-four pose, and the boundary does not churn.</summary>
    public class TrafficSimulatorTests : AiTestBase
    {
        static Vector3[] Line(float[] distances)
        {
            var positions = new Vector3[distances.Length];
            for (int i = 0; i < distances.Length; i++) positions[i] = new Vector3(0f, 0f, distances[i]);
            return positions;
        }

        static int[] Ids(int count)
        {
            var ids = new int[count];
            for (int i = 0; i < count; i++) ids[i] = i;
            return ids;
        }

        [Test]
        public void NearestCarsAreFullAndTheRestKinematic()
        {
            var distances = new[] { 5f, 15f, 25f, 35f, 45f, 55f, 65f, 75f, 90f, 110f, 130f, 160f, 200f, 260f };
            var simulator = new TrafficSimulator(Config);
            simulator.Reselect(Vector3.zero, Line(distances), Ids(distances.Length), distances.Length);

            Assert.AreEqual(8, simulator.FullCount);
            Assert.AreEqual(TrafficRole.Full, simulator.RoleOf(0));
            Assert.AreEqual(TrafficRole.Full, simulator.RoleOf(7));
            Assert.AreEqual(TrafficRole.Kinematic, simulator.RoleOf(9));
            Assert.AreEqual(TrafficRole.Kinematic, simulator.RoleOf(11));
            Assert.AreEqual(TrafficRole.None, simulator.RoleOf(12), "200 m is past the leave radius");
            Assert.AreEqual(TrafficRole.None, simulator.RoleOf(13));
            Assert.LessOrEqual(simulator.KinematicCount, Config.maxKinematicVehicles);
            Assert.AreEqual(distances.Length - 8 - simulator.KinematicCount, simulator.DespawnCount);
        }

        [Test]
        public void PoolsAreCappedAtEightAndTwentyFour()
        {
            var distances = new float[60];
            for (int i = 0; i < distances.Length; i++) distances[i] = 5f + i * 4f;
            var simulator = new TrafficSimulator(Config);
            simulator.Reselect(Vector3.zero, Line(distances), Ids(distances.Length), distances.Length);

            Assert.AreEqual(8, simulator.FullCount);
            Assert.AreEqual(24, simulator.KinematicCount);
            Assert.AreEqual(60 - 32, simulator.DespawnCount);
        }

        [Test]
        public void OscillatingCameraOnTheBoundaryProducesNoChurn()
        {
            var distances = new[] { 60f, 120f, 180f, 260f };
            var positions = Line(distances);
            var ids = Ids(distances.Length);
            var simulator = new TrafficSimulator(Config);
            var camera = Vector3.zero;
            int churn = 0;

            for (int frame = 0; frame < 240; frame++)
            {
                camera = new Vector3(0f, 0f, Mathf.Sin(frame * Dt * 2f * Mathf.PI * 1.5f)); // +-1 m at 0.5 Hz
                simulator.Reselect(camera, positions, ids, distances.Length);
                if (frame > 3) churn += simulator.ChangesThisFrame;
                if (frame == 200)
                {
                    Assert.Greater(simulator.FullCount, 0, "nothing was simulated, so the test is vacuous");
                    Assert.Greater(simulator.KinematicCount, 0, "nothing was resident, so the test is vacuous");
                }
            }

            Assert.AreEqual(0, churn, "hysteresis let " + churn + " role changes through");
        }

        [Test]
        public void ControlWithoutHysteresisChurnsAtTheSameBoundary()
        {
            AIConfig noHysteresis = CloneWith(0f, 0f);
            var distances = new[] { 60f, 120f, 180f, 260f };
            var positions = Line(distances);
            var ids = Ids(distances.Length);
            var simulator = new TrafficSimulator(noHysteresis);
            var camera = Vector3.zero;
            int churn = 0;

            for (int frame = 0; frame < 240; frame++)
            {
                camera = new Vector3(0f, 0f, Mathf.Sin(frame * Dt * 2f * Mathf.PI)); // +-1 m at 1 Hz
                simulator.Reselect(camera, positions, ids, distances.Length);
                if (frame > 3) churn += simulator.ChangesThisFrame;
            }

            Assert.Greater(churn, 5, "the control did not churn, so the hysteresis test proves nothing");
            UnityEngine.Object.DestroyImmediate(noHysteresis);
        }

        [Test]
        public void BudgetSlicesThePopulationWithoutStarvingAnyone()
        {
            var budget = new AiBudget(Config); // 0.5 ms, modelled 0.2 ms per car
            var stepped = new bool[8];
            int frames = 0;
            int perFrame = 0;

            while (frames < 12 && Array.IndexOf(stepped, false) >= 0)
            {
                budget.BeginFrame();
                int count = budget.Take(8, 0.2f, out int first);
                Assert.LessOrEqual(budget.SpentMs, budget.BudgetMs + 0.0001f);
                perFrame = Mathf.Max(perFrame, count);
                for (int i = 0; i < count; i++) stepped[(first + i) % 8] = true;
                frames++;
            }

            Assert.AreEqual(2, perFrame, "0.5 ms at 0.2 ms per car is two cars per frame");
            Assert.AreEqual(4, frames, "eight cars at two per frame is four frames");
            Assert.IsTrue(Array.IndexOf(stepped, false) < 0, "a car was never stepped");

            budget.BeginFrame();
            Assert.AreEqual(8, budget.Plan(0.06f, 8), "the default cost model fits the whole full set in 0.5 ms");
            Assert.IsTrue(budget.TrySpend(0.4f));
            Assert.IsFalse(budget.TrySpend(0.2f), "budget was allowed to overspend");
        }

        const float Dt = 1f / 60f;


        [Test]
        public void SteadyStateFrameDoesNotAllocate()
        {
            var simulator = new TrafficSimulator(Config);
            var budget = new AiBudget(Config);
            var light = new TrafficLight(2, Config);
            var junction = new Junction(light, 4);
            for (int i = 0; i < 4; i++) junction.SetApproach(i, i, i, i % 2);

            var positions = new Vector3[40];
            var ids = new int[40];
            for (int i = 0; i < 40; i++)
            {
                positions[i] = new Vector3(0f, 0f, 5f + i * 6f);
                ids[i] = i;
            }

            var cars = new CarFollower[8];
            for (int i = 0; i < 8; i++) cars[i].Reset(i, 10f + i * 10f, 8f);

            var walker = new PedestrianAgent();
            walker.SetPath(new[] { new Vector3(0f, 0f, 0f), new Vector3(0f, 0f, 20f) }, null);
            walker.Reset(Vector3.zero, 1, 1.3f);

            var camera = Vector3.zero;
            const float frameTime = 1f / 60f;

            void Frame()
            {
                budget.BeginFrame();
                simulator.Reselect(camera, positions, ids, positions.Length);
                int count = budget.Take(cars.Length, Config.costPerSimulatedVehicleMs, out int first);
                for (int k = 0; k < count; k++)
                {
                    int car = (first + k) % cars.Length;
                    cars[car].Step(frameTime, float.MaxValue, 0f, float.MaxValue, 8f, 0f, Config);
                }

                junction.TryEnter(1, 0, true);
                junction.Release(1);
                light.Tick(frameTime, false);
                walker.Step(frameTime, true, null, 0, Config);
                if (walker.IsFinished) walker.Reset(Vector3.zero, 1, 1.3f);
            }

            for (int i = 0; i < 20; i++) Frame(); // warm every pool and dictionary so the measurement is steady state

#if UNITY_2021_2_OR_NEWER || !UNITY_5_3_OR_NEWER
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 600; i++) Frame();
            long delta = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Less((float)delta, 1f, "a steady-state AI frame allocated " + delta + " bytes");
#endif
        }
    }

    // ------------------------------------------------------------------ pedestrians

    /// <summary>Pedestrian paths: kerb pause, bounded heading rate, neighbour separation, arrival.</summary>
    public class PedestrianTests : AiTestBase
    {
        const float Dt = 1f / 60f;

        static Vector3[] Straight() => new[] { new Vector3(0f, 0f, 0f), new Vector3(0f, 0f, 5f), new Vector3(0f, 0f, 10f) };

        [Test]
        public void WalkerWaitsAtTheKerbForTheCrossingSignal()
        {
            var walker = new PedestrianAgent();
            walker.SetPath(Straight(), new[] { false, true, false });
            walker.Reset(new Vector3(0f, 0f, 0f), 1, 1.3f); // already walking to the kerb waypoint

            for (int frame = 0; frame < 10 * 60; frame++) walker.Step(Dt, false, null, 0, Config);

            Assert.AreEqual(PedestrianState.WaitingToCross, walker.State);
            Assert.LessOrEqual(walker.Position.z, 5.1f, "stepped into the road on a red man");
            Assert.Greater(walker.WaitTime, Config.crossingWaitSeconds);

            for (int frame = 0; frame < 6 * 60; frame++) walker.Step(Dt, true, null, 0, Config);

            Assert.Greater(walker.Position.z, 6f, "never crossed after the signal turned green");
        }

        [Test]
        public void HeadingChangeIsCappedEveryFrame()
        {
            var walker = new PedestrianAgent();
            walker.SetPath(new[] { new Vector3(0f, 0f, 0f), new Vector3(0f, 0f, 6f), new Vector3(6f, 0f, 6f) }, null);
            walker.Reset(new Vector3(0f, 0f, 0f), 0, 1.4f);

            float maxStep = Config.maxTurnRateDegreesPerSecond * Dt + 0.01f;
            float previousYaw = walker.Yaw;
            for (int frame = 0; frame < 12 * 60; frame++)
            {
                walker.Step(Dt, true, null, 0, Config);
                float delta = Mathf.Abs(Mathf.DeltaAngle(previousYaw, walker.Yaw));
                Assert.LessOrEqual(delta, maxStep, "frame " + frame + " turned " + delta + " degrees");
                previousYaw = walker.Yaw;
            }

            Assert.Less(walker.Position.x, 6.5f);
            Assert.AreEqual(PedestrianState.Arrived, walker.State, "the L-shaped path was never finished");
        }

        [Test]
        public void WalkerSteersAroundANeighbourInItsPath()
        {
            var walker = new PedestrianAgent();
            walker.SetPath(new[] { new Vector3(0f, 0f, 0f), new Vector3(0f, 0f, 10f) }, null);
            walker.Reset(new Vector3(0f, 0f, 0f), 1, 1.3f);

            var obstacle = new PedestrianAgent();
            obstacle.SetPath(new[] { new Vector3(0.6f, 0f, 1f) }, null);
            obstacle.Reset(new Vector3(0.6f, 0f, 1f), 0, 0f);
            var others = new[] { walker, obstacle };

            for (int frame = 0; frame < 60; frame++) walker.Step(Dt, true, others, 2, Config);

            Assert.Less(walker.Position.x, -0.02f, "walked straight through the neighbour");
        }

        [Test]
        public void WalkerArrivesAndStops()
        {
            var walker = new PedestrianAgent();
            walker.SetPath(Straight(), null);
            walker.Reset(new Vector3(0f, 0f, 0f), 0, 1.5f);
            for (int frame = 0; frame < 20 * 60; frame++) walker.Step(Dt, true, null, 0, Config);

            Assert.AreEqual(PedestrianState.Arrived, walker.State);
            Assert.AreEqual(0f, walker.Speed, 0.001f);
            Assert.AreEqual(10f, walker.Position.z, 0.6f);
        }
    }
}
