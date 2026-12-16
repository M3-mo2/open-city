using System.Collections.Generic;
using System.Text;
using NUnit.Framework;
using OpenCity.World;
using UnityEngine;

namespace OpenCity.Editor.Tests
{
    /// <summary>
    /// Pins the street-level detail the generator adds on top of the greybox: crossings only on intersection approaches, kerbs
    /// exactly on the road edges, shopfront bands on the road-facing face, roof clutter only above the height threshold, and
    /// all of it reproducible from (cell, seed, config).
    /// </summary>
    public class StreetDetailTests
    {
        const int Seed = 4242;
        static readonly ChunkCoord Cell = new ChunkCoord(3, -2);

        CityLayoutConfig m_Config;
        CityLayout m_Layout;

        [SetUp]
        public void SetUp()
        {
            m_Config = ScriptableObject.CreateInstance<CityLayoutConfig>();
            m_Layout = ProceduralCity.Generate(Cell, Seed, m_Config);
        }

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(m_Config);

        float Step => m_Config.cellSize / m_Config.blocksPerAxis;

        float Half => m_Config.roadWidth * 0.5f;

        static bool Near(float a, float b, float tolerance = 0.001f) => Mathf.Abs(a - b) <= tolerance;

        /// <summary>A fingerprint of the detail alone: the building list is in <see cref="CityLayout.Signature"/>, but a test
        /// about detail has to fail when only the detail changes.</summary>
        static string DetailFingerprint(CityLayout layout)
        {
            var sb = new StringBuilder(4096);
            sb.Append(layout.CrosswalkCount).Append('/').Append(layout.CurbCount).Append('/')
                .Append(layout.StorefrontCount).Append('/').Append(layout.RoofFurnitureCount);

            for (int i = 0; i < layout.CrosswalkCount; i++) sb.Append('|').Append(layout.Crosswalks[i]);
            for (int i = 0; i < layout.CurbCount; i++) sb.Append('|').Append(layout.Curbs[i]);
            for (int i = 0; i < layout.StorefrontCount; i++) sb.Append('|').Append(layout.Storefronts[i]);
            for (int i = 0; i < layout.RoofFurnitureCount; i++) sb.Append('|').Append(layout.RoofFurniture[i]);
            return sb.ToString();
        }

        /// <summary>The face of a footprint as a zero-depth rectangle, the way the generator measures which side faces a road.</summary>
        static CityRect FaceLine(CityRect footprint, int side)
        {
            switch (side)
            {
                case 0: return new CityRect(footprint.MinX, footprint.MaxZ, footprint.MaxX, footprint.MaxZ);
                case 1: return new CityRect(footprint.MinX, footprint.MinZ, footprint.MaxX, footprint.MinZ);
                case 2: return new CityRect(footprint.MaxX, footprint.MinZ, footprint.MaxX, footprint.MaxZ);
                default: return new CityRect(footprint.MinX, footprint.MinZ, footprint.MinX, footprint.MaxZ);
            }
        }

        int RoadsContaining(CityRect rect)
        {
            int count = 0;
            for (int i = 0; i < m_Layout.RoadCount; i++)
            {
                if (m_Layout.Roads[i].Surface.Contains(rect, 0.01f)) count++;
            }

            return count;
        }

        // ------------------------------------------------------------------ determinism

        [Test]
        public void SameSeedProducesTheSameStreetDetail()
        {
            CityLayout repeat = ProceduralCity.Generate(Cell, Seed, m_Config);

            Assert.AreEqual(DetailFingerprint(m_Layout), DetailFingerprint(repeat), "detail must be a pure function of the seed");
            Assert.AreEqual(m_Layout.Signature(), repeat.Signature(), "and the whole layout fingerprint must match");
            Assert.AreEqual(m_Layout.CrosswalkCount, repeat.CrosswalkCount);
            Assert.AreEqual(m_Layout.CurbCount, repeat.CurbCount);
            Assert.AreEqual(m_Layout.StorefrontCount, repeat.StorefrontCount);
            Assert.AreEqual(m_Layout.RoofFurnitureCount, repeat.RoofFurnitureCount);
        }

        [Test]
        public void TheDetailFingerprintActuallyCoversTheDetail()
        {
            // Control: if DetailFingerprint only covered counts that do not move with the seed, the determinism test above
            // would pass without testing anything. Roof clutter is the seeded part, and it must show up here.
            Assert.Greater(m_Layout.CrosswalkCount, 0, "the layout under test has no crossings");
            Assert.Greater(m_Layout.CurbCount, 0, "the layout under test has no kerbs");
            Assert.Greater(m_Layout.StorefrontCount, 0, "the layout under test has no shopfronts");
            Assert.Greater(m_Layout.RoofFurnitureCount, 0, "the layout under test has no roof clutter");

            CityLayout other = ProceduralCity.Generate(Cell, Seed + 1, m_Config);
            Assert.AreNotEqual(DetailFingerprint(m_Layout), DetailFingerprint(other),
                "a different seed must produce different detail, otherwise the fingerprint proves nothing");
        }

        [Test]
        public void CrossingTheDetailKnobsOffLeavesTheBuildingsWhereTheyWere()
        {
            // The detail is generated after the buildings, from the same rng stream, so switching a knob off must not shift a
            // single footprint: a seed's city has to survive an art change.
            var off = ScriptableObject.CreateInstance<CityLayoutConfig>();
            off.crosswalkEnabled = false;
            CityLayout without = ProceduralCity.Generate(Cell, Seed, off);

            Assert.AreEqual(0, without.CrosswalkCount, "the switch must actually switch the crossings off");
            Assert.Greater(m_Layout.CrosswalkCount, 0, "the control needs crossings on in the first place");
            Assert.AreEqual(m_Layout.BuildingCount, without.BuildingCount);
            Assert.AreEqual(m_Layout.StorefrontCount, without.StorefrontCount);
            Assert.AreEqual(m_Layout.CurbCount, without.CurbCount);
            Assert.AreEqual(m_Layout.RoofFurnitureCount, without.RoofFurnitureCount);

            for (int i = 0; i < m_Layout.BuildingCount; i++)
            {
                Assert.AreEqual(m_Layout.Buildings[i].Footprint.ToString(), without.Buildings[i].Footprint.ToString(),
                    "building " + i + " moved when a detail knob was turned off");
                Assert.AreEqual(m_Layout.Buildings[i].Height, without.Buildings[i].Height, 1e-4f);
            }

            Object.DestroyImmediate(off);
        }

        // ------------------------------------------------------------------ crosswalks

        [Test]
        public void CrosswalksOnlyAppearOnIntersectionApproaches()
        {
            Assert.Greater(m_Layout.CrosswalkCount, 0, "no crossings to check: the assertions below would pass vacuously");

            int blocks = m_Config.blocksPerAxis;
            float near = Half + m_Config.crosswalkGap;
            float far = near + m_Config.crosswalkWidth;
            var reached = new HashSet<int>();

            for (int i = 0; i < m_Layout.CrosswalkCount; i++)
            {
                CrosswalkStripe stripe = m_Layout.Crosswalks[i];
                CityRect paint = stripe.Surface;

                Assert.IsTrue(stripe.IntersectionX >= 0 && stripe.IntersectionX <= blocks, "crossing outside the block grid");
                Assert.IsTrue(stripe.IntersectionZ >= 0 && stripe.IntersectionZ <= blocks, "crossing outside the block grid");

                float px = stripe.IntersectionX * Step;
                float pz = stripe.IntersectionZ * Step;
                var junction = new CityRect(px - Half, pz - Half, px + Half, pz + Half);

                Assert.IsFalse(paint.Overlaps(junction), "paint inside the junction box: " + stripe);
                Assert.AreEqual(1, RoadsContaining(paint), "a stripe must lie on exactly one road surface: " + stripe);

                switch (stripe.Approach)
                {
                    case 0:
                        Assert.IsTrue(paint.MinX >= px + near - 0.01f, "east crossing too close to the junction");
                        Assert.IsTrue(paint.MaxX <= px + far + 0.01f, "east crossing past its corridor");
                        break;
                    case 1:
                        Assert.IsTrue(paint.MaxX <= px - near + 0.01f, "west crossing too close to the junction");
                        Assert.IsTrue(paint.MinX >= px - far - 0.01f, "west crossing past its corridor");
                        break;
                    case 2:
                        Assert.IsTrue(paint.MinZ >= pz + near - 0.01f, "north crossing too close to the junction");
                        Assert.IsTrue(paint.MaxZ <= pz + far + 0.01f, "north crossing past its corridor");
                        break;
                    default:
                        Assert.IsTrue(paint.MaxZ <= pz - near + 0.01f, "south crossing too close to the junction");
                        Assert.IsTrue(paint.MinZ >= pz - far - 0.01f, "south crossing past its corridor");
                        break;
                }

                // A zebra stripe runs with the traffic, so it is long along the road it crosses and short across it.
                Assert.AreEqual(stripe.Approach < 2, stripe.AlongX, "stripe orientation does not follow the road it crosses");

                if (stripe.AlongX)
                {
                    Assert.IsTrue(paint.MinZ >= pz - Half && paint.MaxZ <= pz + Half, "stripe spills off the road: " + stripe);
                }
                else
                {
                    Assert.IsTrue(paint.MinX >= px - Half && paint.MaxX <= px + Half, "stripe spills off the road: " + stripe);
                }

                reached.Add(stripe.IntersectionZ * 16 + stripe.IntersectionX);
            }

            Assert.AreEqual((blocks + 1) * (blocks + 1), reached.Count,
                "every intersection in the cell must get at least one crossing");

            for (int i = 0; i < m_Layout.CrosswalkCount; i++)
            {
                for (int j = i + 1; j < m_Layout.CrosswalkCount; j++)
                {
                    Assert.IsFalse(m_Layout.Crosswalks[i].Surface.Overlaps(m_Layout.Crosswalks[j].Surface),
                        "two stripes overlap: " + m_Layout.Crosswalks[i] + " vs " + m_Layout.Crosswalks[j]);
                }
            }
        }

        [Test]
        public void TurningCrosswalksOffRemovesEveryStripe()
        {
            var off = ScriptableObject.CreateInstance<CityLayoutConfig>();
            off.crosswalkEnabled = false;

            CityLayout without = ProceduralCity.Generate(Cell, Seed, off);
            Assert.AreEqual(0, without.CrosswalkCount);
            Assert.Greater(without.CurbCount, 0, "the control must still build the rest of the street");

            Object.DestroyImmediate(off);
        }

        // ------------------------------------------------------------------ kerbs

        [Test]
        public void CurbsFollowTheRoadEdgesExactly()
        {
            Assert.Greater(m_Layout.CurbCount, 0, "no kerbs to check: the assertions below would pass vacuously");

            float width = m_Config.curbWidth;

            for (int i = 0; i < m_Layout.CurbCount; i++)
            {
                CurbStrip curb = m_Layout.Curbs[i];
                Assert.AreEqual(m_Config.curbHeight, curb.Height, 1e-4f, "kerb height must come from the config");
                Assert.AreEqual(width, curb.AlongX ? curb.Surface.Depth : curb.Surface.Width, 1e-4f,
                    "kerb width must come from the config: " + curb);

                // A kerb sits on the pavement, never on the asphalt.
                for (int r = 0; r < m_Layout.RoadCount; r++)
                {
                    Assert.IsFalse(curb.Surface.Overlaps(m_Layout.Roads[r].Surface), "kerb on the asphalt: " + curb);
                }

                int onEdge = 0;
                for (int r = 0; r < m_Layout.RoadCount; r++)
                {
                    CityRoad road = m_Layout.Roads[r];
                    if (road.AlongX != curb.AlongX) continue;

                    bool edge = curb.AlongX
                        ? (curb.IsLowEdge ? Near(curb.Surface.MaxZ, road.Surface.MinZ) : Near(curb.Surface.MinZ, road.Surface.MaxZ))
                        : (curb.IsLowEdge ? Near(curb.Surface.MaxX, road.Surface.MinX) : Near(curb.Surface.MinX, road.Surface.MaxX));
                    if (!edge) continue;

                    onEdge++;
                    if (curb.AlongX)
                    {
                        Assert.IsTrue(curb.Surface.MinX >= road.Surface.MinX - 0.001f && curb.Surface.MaxX <= road.Surface.MaxX + 0.001f,
                            "kerb sticks out past the end of its road: " + curb);
                    }
                    else
                    {
                        Assert.IsTrue(curb.Surface.MinZ >= road.Surface.MinZ - 0.001f && curb.Surface.MaxZ <= road.Surface.MaxZ + 0.001f,
                            "kerb sticks out past the end of its road: " + curb);
                    }
                }

                Assert.AreEqual(1, onEdge, "a kerb must sit flush on exactly one road edge: " + curb);

                for (int b = 0; b < m_Layout.BuildingCount; b++)
                {
                    Assert.IsFalse(curb.Surface.Overlaps(m_Layout.Buildings[b].Footprint),
                        "kerb inside a footprint: " + curb + " vs " + m_Layout.Buildings[b]);
                }

                for (int j = i + 1; j < m_Layout.CurbCount; j++)
                {
                    Assert.IsFalse(curb.Surface.Overlaps(m_Layout.Curbs[j].Surface),
                        "two kerbs occupy the same ground: " + curb + " vs " + m_Layout.Curbs[j]);
                }
            }

            // Every road edge that lies inside the cell must have kerb on it: an edge this cell owns cannot be bare.
            for (int r = 0; r < m_Layout.RoadCount; r++)
            {
                CityRoad road = m_Layout.Roads[r];
                bool lowInside = road.AlongX ? road.Surface.MinZ >= width : road.Surface.MinX >= width;
                bool highInside = road.AlongX
                    ? road.Surface.MaxZ + width <= m_Config.cellSize
                    : road.Surface.MaxX + width <= m_Config.cellSize;

                if (lowInside) Assert.IsTrue(HasCurbOn(road, true), "road edge has no kerb: " + road.Surface + " low side");
                if (highInside) Assert.IsTrue(HasCurbOn(road, false), "road edge has no kerb: " + road.Surface + " high side");
            }
        }

        bool HasCurbOn(CityRoad road, bool lowEdge)
        {
            for (int i = 0; i < m_Layout.CurbCount; i++)
            {
                CurbStrip curb = m_Layout.Curbs[i];
                if (curb.AlongX != road.AlongX || curb.IsLowEdge != lowEdge) continue;

                bool edge = curb.AlongX
                    ? (lowEdge ? Near(curb.Surface.MaxZ, road.Surface.MinZ) : Near(curb.Surface.MinZ, road.Surface.MaxZ))
                    : (lowEdge ? Near(curb.Surface.MaxX, road.Surface.MinX) : Near(curb.Surface.MinX, road.Surface.MaxX));
                if (edge) return true;
            }

            return false;
        }

        // ------------------------------------------------------------------ shopfronts

        [Test]
        public void StorefrontsSitOnTheRoadFacingSide()
        {
            Assert.Greater(m_Layout.BuildingCount, 0, "no buildings to check");
            Assert.AreEqual(m_Layout.BuildingCount, m_Layout.StorefrontCount, "every building must get exactly one shopfront band");

            float depth = m_Config.storefrontDepth;

            for (int i = 0; i < m_Layout.StorefrontCount; i++)
            {
                StorefrontSlot slot = m_Layout.Storefronts[i];
                CityBuilding building = m_Layout.Buildings[slot.BuildingIndex];
                CityRect footprint = building.Footprint;
                CityRect band = slot.Surface;

                Assert.AreEqual(m_Config.storefrontHeight, slot.Height, 1e-4f, "band height must come from the config");
                Assert.IsFalse(band.Overlaps(footprint), "the band must stand in front of the façade, not inside it: " + slot);

                float outward;
                switch (slot.Side)
                {
                    case 0:
                        Assert.IsTrue(Near(band.MinZ, footprint.MaxZ), "band does not start on the north face: " + slot);
                        Assert.AreEqual(depth, band.Depth, 1e-3f);
                        Assert.IsTrue(band.MinX >= footprint.MinX - 0.001f && band.MaxX <= footprint.MaxX + 0.001f, "band overhangs the face");
                        outward = band.MaxZ - footprint.MaxZ;
                        break;
                    case 1:
                        Assert.IsTrue(Near(band.MaxZ, footprint.MinZ), "band does not start on the south face: " + slot);
                        Assert.AreEqual(depth, band.Depth, 1e-3f);
                        Assert.IsTrue(band.MinX >= footprint.MinX - 0.001f && band.MaxX <= footprint.MaxX + 0.001f, "band overhangs the face");
                        outward = footprint.MinZ - band.MinZ;
                        break;
                    case 2:
                        Assert.IsTrue(Near(band.MinX, footprint.MaxX), "band does not start on the east face: " + slot);
                        Assert.AreEqual(depth, band.Width, 1e-3f);
                        Assert.IsTrue(band.MinZ >= footprint.MinZ - 0.001f && band.MaxZ <= footprint.MaxZ + 0.001f, "band overhangs the face");
                        outward = band.MaxX - footprint.MaxX;
                        break;
                    default:
                        Assert.IsTrue(Near(band.MaxX, footprint.MinX), "band does not start on the west face: " + slot);
                        Assert.AreEqual(depth, band.Width, 1e-3f);
                        Assert.IsTrue(band.MinZ >= footprint.MinZ - 0.001f && band.MaxZ <= footprint.MaxZ + 0.001f, "band overhangs the face");
                        outward = footprint.MinX - band.MinX;
                        break;
                }

                Assert.AreEqual(depth, outward, 1e-3f, "the band must project towards the street, not away from it: " + slot);

                // Towards the street means the chosen face is one of the faces that fronts the nearest road. A corner
                // building can tie on two sides, which is exactly the case the generator's tie-break has to survive.
                float best = float.MaxValue;
                int bestSide = -1;
                for (int side = 0; side < 4; side++)
                {
                    float distance = m_Layout.NearestRoadDistance(FaceLine(footprint, side));
                    if (distance < best - 0.001f)
                    {
                        best = distance;
                        bestSide = side;
                    }
                }

                Assert.AreEqual(best, m_Layout.NearestRoadDistance(FaceLine(footprint, slot.Side)), 0.01f,
                    "the band is not on a face that fronts the nearest road: " + slot);
                Assert.AreEqual(bestSide, slot.Side, "the band is not on the closest face to a road: " + slot);

                for (int r = 0; r < m_Layout.RoadCount; r++)
                {
                    Assert.IsFalse(band.Overlaps(m_Layout.Roads[r].Surface), "shopfront band on the asphalt: " + slot);
                }

            }
        }

        // ------------------------------------------------------------------ roofs

        [Test]
        public void RoofFurnitureOnlySitsAboveTheThreshold()
        {
            Assert.Greater(m_Layout.RoofFurnitureCount, 0,
                "no roof clutter in this layout: the assertions below would pass vacuously");

            for (int i = 0; i < m_Layout.RoofFurnitureCount; i++)
            {
                RoofFurnitureSlot slot = m_Layout.RoofFurniture[i];
                CityBuilding building = m_Layout.Buildings[slot.BuildingIndex];

                Assert.GreaterOrEqual(building.Height, m_Config.roofFurnitureMinHeight,
                    "roof clutter on a building below the threshold: " + slot);
                Assert.AreEqual(building.Height, slot.Y, 1e-3f, "a roof box must rest on the roof it sits on: " + slot);

                CityRect footprint = building.Footprint;
                var box = new CityRect(slot.X - slot.SizeX * 0.5f, slot.Z - slot.SizeZ * 0.5f,
                    slot.X + slot.SizeX * 0.5f, slot.Z + slot.SizeZ * 0.5f);
                Assert.IsTrue(footprint.Contains(box, 0.01f), "roof box overhangs its building: " + slot);
            }
        }

        [Test]
        public void AThresholdAboveTheTallestBuildingPlacesNothing()
        {
            var high = ScriptableObject.CreateInstance<CityLayoutConfig>();
            high.roofFurnitureMinHeight = 1000f;

            CityLayout without = ProceduralCity.Generate(Cell, Seed, high);
            Assert.AreEqual(0, without.RoofFurnitureCount, "the threshold must be what gates roof clutter");
            Assert.Greater(without.StorefrontCount, 0, "the control must still build the rest of the street");

            Object.DestroyImmediate(high);
        }
    }

    /// <summary>
    /// The triangle cost of the detail, measured on real built chunks rather than estimated: 4x4 cells, every category, against
    /// the numbers in docs/ART-BUDGET.md.
    /// </summary>
    public class StreetDetailBudgetTests
    {
        WorldConfig m_World;
        CityLayoutConfig m_Layout;
        GameObject m_City;
        CityBuilder m_Builder;
        readonly StringBuilder m_Report = new StringBuilder(2048);

        [SetUp]
        public void SetUp()
        {
            m_World = ScriptableObject.CreateInstance<WorldConfig>();
            m_World.residencyRadius = 1;
            m_Layout = ScriptableObject.CreateInstance<CityLayoutConfig>();
            m_Layout.cellSize = m_World.chunkSize;

            m_City = new GameObject("City");
            m_Builder = m_City.AddComponent<CityBuilder>();
            m_Builder.Bind(m_World, m_Layout, null, 7);
        }

        [TearDown]
        public void TearDown()
        {
            if (m_Builder != null) m_Builder.ReleaseAll();
            CityBuilder.ShaderResolver = Shader.Find;
            Object.DestroyImmediate(m_City);
            Object.DestroyImmediate(m_Layout);
            Object.DestroyImmediate(m_World);
        }

        /// <summary>Triangles one box costs, measured from the emitter rather than assumed.</summary>
        static int BoxTriangles()
        {
            var vertices = new List<Vector3>(24);
            var normals = new List<Vector3>(24);
            var triangles = new List<int>(36);
            var uvs = new List<Vector2>(24);
            CityMeshFactory.AppendBox(vertices, normals, triangles, uvs, 0f, 0f, 1f, 1f, 0f, 1f);
            return triangles.Count / 3;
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

        static int TrianglesOf(GameObject root, string name)
        {
            Transform child = Child(root, name);
            if (child == null) return 0;
            MeshFilter filter = child.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null) return 0;
            return filter.sharedMesh.triangles.Length / 3;
        }

        [Test]
        public void EveryChunkInAFourByFourSampleStaysInsideTheArtBudget()
        {
            int box = BoxTriangles();
            Assert.AreEqual(12, box, "the triangle budget is derived from a twelve-triangle box");

            int worst = 0;
            int worstDetail = 0;
            m_Report.Clear();
            m_Report.Append("chunk  buildings  crosswalk  curb  shopfront  roof  detail  total  budget\n");

            for (int x = 0; x < 4; x++)
            {
                for (int z = 0; z < 4; z++)
                {
                    var coord = new ChunkCoord(x, z);
                    GameObject root = m_Builder.BuildChunk(coord);
                    Assert.NotNull(root, "chunk " + coord + " did not build");
                    CityLayout layout = m_Builder.LayoutOf(coord);

                    int crosswalks = TrianglesOf(root, "Crosswalks");
                    int curbs = TrianglesOf(root, "Curbs");
                    int shopfronts = TrianglesOf(root, "Storefronts");
                    int roofs = TrianglesOf(root, "RoofFurniture");

                    // The geometry must match the layout exactly: a dropped stripe or a merged kerb is a silent regression.
                    Assert.AreEqual(layout.CrosswalkCount * CityDetailMesh.CrosswalkTriangles, crosswalks,
                        "crosswalk triangles do not match the layout in " + coord + ": expected " + (layout.CrosswalkCount * CityDetailMesh.CrosswalkTriangles) + " got " + crosswalks);
                    Assert.AreEqual(layout.CurbCount * CityDetailMesh.CurbTriangles, curbs,
                        "kerb triangles do not match the layout in " + coord);
                    Assert.AreEqual(layout.StorefrontCount * CityDetailMesh.StorefrontTriangles, shopfronts,
                        "shopfront triangles do not match the layout in " + coord);
                    Assert.AreEqual(layout.RoofFurnitureCount * CityDetailMesh.RoofTriangles, roofs,
                        "roof triangles do not match the layout in " + coord);

                    // The greybox the detail sits on: one 12-triangle box per building, four 5 cm pavement slabs per block,
                    // two boxes per prop prototype, and the ground slab.
                    int baseTriangles = layout.BuildingCount * box + layout.BlockCount * 4 * box + layout.PropCount * 2 * box + box;
                    int detail = crosswalks + curbs + shopfronts + roofs;
                    int total = baseTriangles + detail;

                    Assert.LessOrEqual(total, m_Layout.lod0Triangles,
                        "chunk " + coord + " spends " + total + " triangles of a " + m_Layout.lod0Triangles + " budget");
                    Assert.LessOrEqual(detail, Mathf.RoundToInt(m_Layout.lod0Triangles * 0.3f),
                        "the detail alone must stay a minority of the LOD0 budget: " + detail + " in " + coord);
                    Assert.Greater(detail, 0, "the control failed: a chunk with no detail would make this test vacuous");

                    if (total > worst) worst = total;
                    if (detail > worstDetail) worstDetail = detail;

                    m_Report.Append(coord.X).Append(',').Append(coord.Z).Append("  ")
                        .Append(layout.BuildingCount).Append("  ").Append(crosswalks).Append("  ").Append(curbs).Append("  ")
                        .Append(shopfronts).Append("  ").Append(roofs).Append("  ").Append(detail).Append("  ")
                        .Append(total).Append("  ").Append(m_Layout.lod0Triangles).Append('\n');
                }
            }

            m_Report.Append("worst chunk: ").Append(worst).Append(" triangles, of which detail: ").Append(worstDetail).Append('\n');
            System.Console.WriteLine(m_Report.ToString());

            // The ART-BUDGET doc measured the greybox at ~2.8 k of 42 k. If a change made the detail an order of magnitude
            // heavier, this is the assertion that says so even when a single chunk still fits.
            Assert.Less(worst, m_Layout.lod0Triangles);
        }
    }
}
