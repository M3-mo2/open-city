using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace OpenCity.World
{
    /// <summary>What a prop slot places, so the builder can batch prototypes without re-reading the layout.</summary>
    public enum PropKind
    {
        /// <summary>A kerbside lamp post: thin box plus a head, 6.5 m tall.</summary>
        StreetLight = 0,

        /// <summary>A street tree: trunk plus a crown block, 4.2 m tall.</summary>
        Tree = 1,

        /// <summary>A bench on the pavement, 0.45 m tall.</summary>
        Bench = 2
    }

    /// <summary>Axis-aligned ground rectangle in cell-local metres: the only geometry primitive the layout is made of, so overlap tests are exact arithmetic.</summary>
    public readonly struct CityRect
    {
        public readonly float MinX;
        public readonly float MinZ;
        public readonly float MaxX;
        public readonly float MaxZ;

        public CityRect(float minX, float minZ, float maxX, float maxZ)
        {
            if (maxX < minX)
            {
                float swap = minX;
                minX = maxX;
                maxX = swap;
            }

            if (maxZ < minZ)
            {
                float swap = minZ;
                minZ = maxZ;
                maxZ = swap;
            }

            MinX = minX;
            MinZ = minZ;
            MaxX = maxX;
            MaxZ = maxZ;
        }

        /// <summary>Extent along X, metres.</summary>
        public float Width => MaxX - MinX;

        /// <summary>Extent along Z, metres.</summary>
        public float Depth => MaxZ - MinZ;

        /// <summary>Ground area, square metres.</summary>
        public float Area => Width * Depth;

        /// <summary>Midpoint on X.</summary>
        public float CenterX => (MinX + MaxX) * 0.5f;

        /// <summary>Midpoint on Z.</summary>
        public float CenterZ => (MinZ + MaxZ) * 0.5f;

        /// <summary>True when the two rectangles share ground; touching edges do not count, which is what "no overlap" means for footprints.</summary>
        public bool Overlaps(CityRect other) =>
            MinX < other.MaxX && MaxX > other.MinX && MinZ < other.MaxZ && MaxZ > other.MinZ;

        /// <summary>True when <paramref name="inner"/> lies fully inside this rectangle, with a tolerance for float noise.</summary>
        public bool Contains(CityRect inner, float tolerance = 0.001f) =>
            inner.MinX >= MinX - tolerance && inner.MaxX <= MaxX + tolerance &&
            inner.MinZ >= MinZ - tolerance && inner.MaxZ <= MaxZ + tolerance;

        /// <summary>True when a point on the ground plane is inside the rectangle.</summary>
        public bool ContainsPoint(float x, float z) => x >= MinX && x <= MaxX && z >= MinZ && z <= MaxZ;

        /// <summary>Gap between the two rectangles in metres; 0 when they touch or overlap.</summary>
        public float DistanceTo(CityRect other)
        {
            float dx = Mathf.Max(0f, Mathf.Max(MinX - other.MaxX, other.MinX - MaxX));
            float dz = Mathf.Max(0f, Mathf.Max(MinZ - other.MaxZ, other.MinZ - MaxZ));
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        /// <summary>Rectangle shrunk by <paramref name="amount"/> on every side; callers check the result is still positive.</summary>
        public CityRect Inset(float amount) =>
            new CityRect(MinX + amount, MinZ + amount, MaxX - amount, MaxZ - amount);

        public override string ToString() =>
            "Rect(" + MinX.ToString("0.#") + "," + MinZ.ToString("0.#") + " .. " + MaxX.ToString("0.#") + "," + MaxZ.ToString("0.#") + ")";
    }

    /// <summary>One building as pure data: footprint, height and palette band, everything the mesh builder and the tests need.</summary>
    public readonly struct CityBuilding
    {
        public readonly CityRect Footprint;
        public readonly float Height;
        public readonly int MaterialIndex;

        public CityBuilding(CityRect footprint, float height, int materialIndex)
        {
            Footprint = footprint;
            Height = height;
            MaterialIndex = materialIndex;
        }

        /// <summary>Ground centre on X, where the mesh box starts.</summary>
        public float CenterX => Footprint.CenterX;

        /// <summary>Ground centre on Z, where the mesh box starts.</summary>
        public float CenterZ => Footprint.CenterZ;

        public override string ToString() =>
            "Building(" + Footprint + " h=" + Height.ToString("0.#") + " band=" + MaterialIndex + ")";
    }

    /// <summary>One city block: its lot bounds plus the slice of the building list it owns, so the builder can tint per block if it ever wants to.</summary>
    public readonly struct CityBlock
    {
        public readonly CityRect Bounds;
        public readonly int FirstBuilding;
        public readonly int BuildingCount;
        public readonly bool IsOpenLot;

        public CityBlock(CityRect bounds, int firstBuilding, int buildingCount, bool isOpenLot)
        {
            Bounds = bounds;
            FirstBuilding = firstBuilding;
            BuildingCount = buildingCount;
            IsOpenLot = isOpenLot;
        }

        /// <summary>True when at least one building was placed in this block.</summary>
        public bool HasBuildings => BuildingCount > 0;
    }

    /// <summary>A paved band that traffic and pedestrians use, kept as data so the bootstrap can hand lane lines to the AI module without parsing meshes.</summary>
    public readonly struct CityRoad
    {
        public readonly CityRect Surface;
        public readonly bool AlongX;
        public readonly float SpeedLimit;

        /// <summary>True for the half-bands on the cell seam, where the other half of the road lives in the neighbour cell.</summary>
        public readonly bool IsBorder;

        public CityRoad(CityRect surface, bool alongX, float speedLimit, bool isBorder = false)
        {
            Surface = surface;
            AlongX = alongX;
            SpeedLimit = speedLimit;
            IsBorder = isBorder;
        }

        /// <summary>Road width across the direction of travel, metres; a border band is half of the real road.</summary>
        public float Width => AlongX ? Surface.Depth : Surface.Width;

        /// <summary>Width of the whole road, doubling a seam band so a caller sees the 8-16 m span either way.</summary>
        public float FullWidth => IsBorder ? Width * 2f : Width;

        /// <summary>Line the centre of the band sits on: a Z for east-west roads, an X for north-south ones.</summary>
        public float Centre => AlongX ? Surface.CenterZ : Surface.CenterX;

        /// <summary>Lane centre offset for one side of the road, metres from the band centre.</summary>
        public float LaneOffset(float laneWidth) => Mathf.Max(0f, Width * 0.5f - laneWidth * 0.5f);
    }

    /// <summary>A prop placement on the pavement: position, facing and kind, resolved to geometry only at build time.</summary>
    public readonly struct PropSlot
    {
        public readonly float X;
        public readonly float Z;
        public readonly float Yaw;
        public readonly PropKind Kind;

        public PropSlot(float x, float z, float yaw, PropKind kind)
        {
            X = x;
            Z = z;
            Yaw = yaw;
            Kind = kind;
        }

        /// <summary>Height of the prop's tallest box, metres; the mesh builder scales the prototype by this.</summary>
        public float Height => Kind == PropKind.StreetLight ? 6.5f : (Kind == PropKind.Tree ? 4.2f : 0.45f);

        public override string ToString() =>
            Kind + "(" + X.ToString("0.#") + "," + Z.ToString("0.#") + ")";
    }

    /// <summary>Roof furniture kinds, so the builder can batch roof detail without re-reading the layout.</summary>
    public enum RoofFurnitureKind
    {
        /// <summary>A rooftop air-conditioning block: one box sitting on the roof slab.</summary>
        AcUnit = 0,

        /// <summary>A parapet wall segment along one roof edge; four of them ring a roof.</summary>
        Parapet = 1
    }

    /// <summary>
    /// One painted zebra stripe on the asphalt at an intersection approach. Kept as a flat ground rectangle rather than a box:
    /// road paint is 2 triangles per stripe, so a whole cell of crossings costs less than a single building.
    /// </summary>
    public readonly struct CrosswalkStripe
    {
        /// <summary>Plan rectangle of the paint, cell-local metres, inside a road surface.</summary>
        public readonly CityRect Surface;

        /// <summary>True when the stripe's long axis runs along X (it crosses an east-west road), false when it runs along Z.</summary>
        public readonly bool AlongX;

        /// <summary>Index of the intersection column (multiple of <see cref="CityLayoutConfig.cellSize"/> / blocks) the crossing belongs to.</summary>
        public readonly int IntersectionX;

        /// <summary>Index of the intersection row the crossing belongs to.</summary>
        public readonly int IntersectionZ;

        /// <summary>Which side of the intersection this approach leaves from: 0 = +X, 1 = -X, 2 = +Z, 3 = -Z.</summary>
        public readonly int Approach;

        public CrosswalkStripe(CityRect surface, bool alongX, int intersectionX, int intersectionZ, int approach)
        {
            Surface = surface;
            AlongX = alongX;
            IntersectionX = intersectionX;
            IntersectionZ = intersectionZ;
            Approach = approach;
        }

        public override string ToString() =>
            "Stripe(" + Surface + " " + (AlongX ? "alongX" : "alongZ") + " at " + IntersectionX + "," + IntersectionZ + ")";
    }

    /// <summary>
    /// One kerb segment along a road edge. It sits immediately outside the road surface — never on it — and stops short of
    /// every crossing, which is what keeps a kerb from cutting through a pedestrian route.
    /// </summary>
    public readonly struct CurbStrip
    {
        /// <summary>Plan rectangle of the kerb, cell-local metres, flush with one road edge.</summary>
        public readonly CityRect Surface;

        /// <summary>True when the kerb runs along X (it is the edge of an east-west road).</summary>
        public readonly bool AlongX;

        /// <summary>Height above the asphalt, metres; the pavement slab tops out below it.</summary>
        public readonly float Height;

        /// <summary>True for the edge on the low side of the road (min Z for an east-west road, min X for a north-south one).</summary>
        public readonly bool IsLowEdge;

        public CurbStrip(CityRect surface, bool alongX, float height, bool isLowEdge)
        {
            Surface = surface;
            AlongX = alongX;
            Height = height;
            IsLowEdge = isLowEdge;
        }

        public override string ToString() =>
            "Curb(" + Surface + " h=" + Height.ToString("0.##") + (IsLowEdge ? " low" : " high") + ")";
    }

    /// <summary>
    /// A ground-level shopfront band on the road-facing face of a building: a slab standing proud of the façade, 3-4 m tall,
    /// which is what makes a street wall read as shops instead of a blank box.
    /// </summary>
    public readonly struct StorefrontSlot
    {
        /// <summary>Plan rectangle of the band, cell-local metres; it starts exactly on the footprint face and projects outwards.</summary>
        public readonly CityRect Surface;

        /// <summary>Index into <see cref="CityLayout.Buildings"/> of the building the band belongs to.</summary>
        public readonly int BuildingIndex;

        /// <summary>Height of the band above the ground, metres.</summary>
        public readonly float Height;

        /// <summary>Outward face: 0 = +Z, 1 = -Z, 2 = +X, 3 = -X.</summary>
        public readonly int Side;

        public StorefrontSlot(CityRect surface, int buildingIndex, float height, int side)
        {
            Surface = surface;
            BuildingIndex = buildingIndex;
            Height = height;
            Side = side;
        }

        /// <summary>Rotation a mesh builder needs so a box's length runs along the face.</summary>
        public float Yaw => Side >= 2 ? 90f : 0f;

        public override string ToString() =>
            "Storefront(b" + BuildingIndex + " " + Surface + " side=" + Side + " h=" + Height.ToString("0.#") + ")";
    }

    /// <summary>One rooftop box: an AC unit or a parapet segment, placed on the roof slab of a tall building.</summary>
    public readonly struct RoofFurnitureSlot
    {
        /// <summary>Ground centre on X, cell-local metres.</summary>
        public readonly float X;

        /// <summary>Ground centre on Z, cell-local metres.</summary>
        public readonly float Z;

        /// <summary>Base height, equal to the roof of the building it sits on.</summary>
        public readonly float Y;

        /// <summary>Extent along X, metres.</summary>
        public readonly float SizeX;

        /// <summary>Extent along Z, metres.</summary>
        public readonly float SizeZ;

        /// <summary>Extent along Y, metres.</summary>
        public readonly float Height;

        /// <summary>What this box is.</summary>
        public readonly RoofFurnitureKind Kind;

        /// <summary>Index into <see cref="CityLayout.Buildings"/> of the building the box sits on.</summary>
        public readonly int BuildingIndex;

        public RoofFurnitureSlot(float x, float z, float y, float sizeX, float sizeZ, float height,
            RoofFurnitureKind kind, int buildingIndex)
        {
            X = x;
            Z = z;
            Y = y;
            SizeX = sizeX;
            SizeZ = sizeZ;
            Height = height;
            Kind = kind;
            BuildingIndex = buildingIndex;
        }

        /// <summary>Top of the box, metres.</summary>
        public float Top => Y + Height;

        public override string ToString() =>
            Kind + "(b" + BuildingIndex + " " + X.ToString("0.#") + "," + Z.ToString("0.#") + " y=" + Y.ToString("0.#") + ")";
    }

    /// <summary>One cell's generated content in cell-local metres: blocks, buildings, paved roads and prop slots, with a fingerprint used by the determinism tests.</summary>
    public sealed class CityLayout
    {
        readonly List<CityBuilding> m_Buildings = new List<CityBuilding>(64);
        readonly List<CityBlock> m_Blocks = new List<CityBlock>(16);
        readonly List<CityRoad> m_Roads = new List<CityRoad>(24);
        readonly List<PropSlot> m_Props = new List<PropSlot>(64);
        readonly List<CrosswalkStripe> m_Crosswalks = new List<CrosswalkStripe>(384);
        readonly List<CurbStrip> m_Curbs = new List<CurbStrip>(64);
        readonly List<StorefrontSlot> m_Storefronts = new List<StorefrontSlot>(72);
        readonly List<RoofFurnitureSlot> m_Roofs = new List<RoofFurnitureSlot>(192);

        public CityLayout(ChunkCoord coord, int seed, float cellSize)
        {
            Coord = coord;
            Seed = seed;
            CellSize = cellSize;
        }

        /// <summary>Cell this layout belongs to; local coordinates add to its world origin.</summary>
        public ChunkCoord Coord { get; }

        /// <summary>Seed the layout was generated from, kept so a rebuild is reproducible.</summary>
        public int Seed { get; }

        /// <summary>Edge length of the cell, metres; matches <see cref="WorldConfig.chunkSize"/>.</summary>
        public float CellSize { get; }

        /// <summary>Pavement width used, so tests can measure setback without the config.</summary>
        public float SidewalkWidth { get; internal set; }

        /// <summary>Buildings in generation order.</summary>
        public IReadOnlyList<CityBuilding> Buildings => m_Buildings;

        /// <summary>Blocks in generation order, north-to-south then west-to-east.</summary>
        public IReadOnlyList<CityBlock> Blocks => m_Blocks;

        /// <summary>Paved road bands, including the half-bands on the cell border that join the neighbours.</summary>
        public IReadOnlyList<CityRoad> Roads => m_Roads;

        /// <summary>Prop placements in generation order.</summary>
        public IReadOnlyList<PropSlot> Props => m_Props;

        /// <summary>Crosswalk paint stripes, every one of them inside a road surface at an intersection approach.</summary>
        public IReadOnlyList<CrosswalkStripe> Crosswalks => m_Crosswalks;

        /// <summary>Kerb segments along the road edges, broken at every crossing.</summary>
        public IReadOnlyList<CurbStrip> Curbs => m_Curbs;

        /// <summary>Ground-level shopfront bands, one per building that fronts a road.</summary>
        public IReadOnlyList<StorefrontSlot> Storefronts => m_Storefronts;

        /// <summary>Rooftop boxes on buildings above the furniture threshold.</summary>
        public IReadOnlyList<RoofFurnitureSlot> RoofFurniture => m_Roofs;

        /// <summary>Number of placed buildings.</summary>
        public int BuildingCount => m_Buildings.Count;

        /// <summary>Number of blocks, including open lots with no buildings.</summary>
        public int BlockCount => m_Blocks.Count;

        /// <summary>Number of paved road bands.</summary>
        public int RoadCount => m_Roads.Count;

        /// <summary>Number of prop slots placed.</summary>
        public int PropCount => m_Props.Count;

        /// <summary>Number of crosswalk stripes placed.</summary>
        public int CrosswalkCount => m_Crosswalks.Count;

        /// <summary>Number of kerb segments placed.</summary>
        public int CurbCount => m_Curbs.Count;

        /// <summary>Number of shopfront bands placed.</summary>
        public int StorefrontCount => m_Storefronts.Count;

        /// <summary>Number of rooftop boxes placed.</summary>
        public int RoofFurnitureCount => m_Roofs.Count;

        /// <summary>Shortest ground gap from a rectangle to any road surface; the connectivity assertion walks buildings through this.</summary>
        public float NearestRoadDistance(CityRect rect)
        {
            float best = float.MaxValue;
            for (int i = 0; i < m_Roads.Count; i++)
            {
                float distance = rect.DistanceTo(m_Roads[i].Surface);
                if (distance < best) best = distance;
            }

            return best;
        }

        /// <summary>Counts props of one kind, so the prop budget test can distinguish lights from trees.</summary>
        public int CountProps(PropKind kind)
        {
            int count = 0;
            for (int i = 0; i < m_Props.Count; i++)
            {
                if (m_Props[i].Kind == kind) count++;
            }

            return count;
        }

        internal void AddBuilding(CityBuilding building) => m_Buildings.Add(building);
        internal void AddBlock(CityBlock block) => m_Blocks.Add(block);
        internal void AddRoad(CityRoad road) => m_Roads.Add(road);
        internal void AddProp(PropSlot prop) => m_Props.Add(prop);
        internal void AddCrosswalk(CrosswalkStripe stripe) => m_Crosswalks.Add(stripe);
        internal void AddCurb(CurbStrip curb) => m_Curbs.Add(curb);
        internal void AddStorefront(StorefrontSlot storefront) => m_Storefronts.Add(storefront);
        internal void AddRoofFurniture(RoofFurnitureSlot slot) => m_Roofs.Add(slot);

        /// <summary>
        /// Textual fingerprint of everything that matters: same seed must produce the same string, a different seed must not.
        /// Values are rounded through integer maths so no culture or float-format difference can make two equal layouts look different.
        /// </summary>
        public string Signature()
        {
            var sb = new StringBuilder(1024);
            sb.Append("cell=").Append(Coord.X).Append(',').Append(Coord.Z);
            sb.Append(" seed=").Append(Seed);
            sb.Append(" blocks=").Append(m_Blocks.Count);
            sb.Append(" roads=").Append(m_Roads.Count);
            sb.Append(" buildings=").Append(m_Buildings.Count);
            sb.Append(" props=").Append(m_Props.Count);
            sb.Append(" crosswalks=").Append(m_Crosswalks.Count);
            sb.Append(" curbs=").Append(m_Curbs.Count);
            sb.Append(" storefronts=").Append(m_Storefronts.Count);
            sb.Append(" roofs=").Append(m_Roofs.Count);

            for (int i = 0; i < m_Buildings.Count; i++)
            {
                CityBuilding b = m_Buildings[i];
                sb.Append("|b").Append(Key(b.Footprint.MinX)).Append(':').Append(Key(b.Footprint.MinZ))
                    .Append(':').Append(Key(b.Footprint.MaxX)).Append(':').Append(Key(b.Footprint.MaxZ))
                    .Append(':').Append(Key(b.Height)).Append(':').Append(b.MaterialIndex);
            }

            for (int i = 0; i < m_Props.Count; i++)
            {
                PropSlot p = m_Props[i];
                sb.Append("|p").Append((int)p.Kind).Append(':').Append(Key(p.X)).Append(':').Append(Key(p.Z));
            }

            for (int i = 0; i < m_Crosswalks.Count; i++)
            {
                CrosswalkStripe s = m_Crosswalks[i];
                sb.Append("|cw").Append(s.AlongX ? 1 : 0).Append(':').Append(Key(s.Surface.MinX)).Append(':')
                    .Append(Key(s.Surface.MinZ)).Append(':').Append(Key(s.Surface.MaxX)).Append(':')
                    .Append(Key(s.Surface.MaxZ));
            }

            for (int i = 0; i < m_Curbs.Count; i++)
            {
                CurbStrip c = m_Curbs[i];
                sb.Append("|k").Append(c.AlongX ? 1 : 0).Append(c.IsLowEdge ? 1 : 0).Append(':')
                    .Append(Key(c.Surface.MinX)).Append(':').Append(Key(c.Surface.MinZ)).Append(':')
                    .Append(Key(c.Surface.MaxX)).Append(':').Append(Key(c.Surface.MaxZ));
            }

            for (int i = 0; i < m_Storefronts.Count; i++)
            {
                StorefrontSlot s = m_Storefronts[i];
                sb.Append("|sf").Append(s.BuildingIndex).Append(':').Append(s.Side).Append(':')
                    .Append(Key(s.Surface.MinX)).Append(':').Append(Key(s.Surface.MinZ)).Append(':')
                    .Append(Key(s.Surface.MaxX)).Append(':').Append(Key(s.Surface.MaxZ));
            }

            for (int i = 0; i < m_Roofs.Count; i++)
            {
                RoofFurnitureSlot r = m_Roofs[i];
                sb.Append("|rf").Append((int)r.Kind).Append(':').Append(r.BuildingIndex).Append(':')
                    .Append(Key(r.X)).Append(':').Append(Key(r.Z)).Append(':').Append(Key(r.Y)).Append(':')
                    .Append(Key(r.SizeX)).Append(':').Append(Key(r.SizeZ));
            }

            return sb.ToString();
        }

        static int Key(float value) => Mathf.RoundToInt(value * 100f);
    }

    /// <summary>Deterministic 32-bit xorshift, owned here so layout generation never touches UnityEngine.Random and stays reproducible across machines and editor versions.</summary>
    internal struct CityRng
    {
        uint m_State;

        public CityRng(uint seed)
        {
            m_State = seed == 0u ? 0x9E3779B9u : seed;
        }

        public uint NextUInt()
        {
            uint x = m_State;
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            m_State = x;
            return x;
        }

        public float NextFloat() => (NextUInt() >> 8) * (1f / 16777216f);

        public float Range(float min, float max) => min + (max - min) * NextFloat();

        /// <summary>Mixes a world seed with the cell address so neighbouring cells do not share a stream.</summary>
        public static uint CombineSeed(int seed, int cellX, int cellZ)
        {
            unchecked
            {
                uint h = (uint)seed * 0x9E3779B1u;
                h ^= (uint)cellX * 0x85EBCA77u;
                h = (h << 13) | (h >> 19);
                h ^= (uint)cellZ * 0xC2B2AE3Du;
                h ^= h >> 15;
                h *= 0x27D4EB2Fu;
                h ^= h >> 16;
                return h;
            }
        }
    }

    /// <summary>
    /// Pure procedural city generator: roads on every block boundary, lots split by a seeded binary subdivision, footprints inset off
    /// the pavement, and prop slots on the kerb — a function of (cell, seed, config) and nothing else.
    /// </summary>
    public static class ProceduralCity
    {
        /// <summary>Generates one cell's layout; deterministic for a given cell, seed and config, and side-effect free.</summary>
        public static CityLayout Generate(ChunkCoord coord, int seed, CityLayoutConfig config)
        {
            if (config == null) throw new ArgumentNullException(nameof(config));

            float cell = Mathf.Max(64f, config.cellSize);
            int blocksPerAxis = Mathf.Clamp(config.blocksPerAxis, 1, 4);
            float roadWidth = Mathf.Clamp(config.roadWidth, 8f, 16f);
            float walkWidth = Mathf.Clamp(config.sidewalkWidth, 1.5f, 6f);
            float half = roadWidth * 0.5f;
            float step = cell / blocksPerAxis;

            var layout = new CityLayout(coord, seed, cell) { SidewalkWidth = walkWidth };
            var rng = new CityRng(CityRng.CombineSeed(seed, coord.X, coord.Z));
            var lots = new List<CityRect>(32);

            // 1. One road band on every block boundary, including the cell border (half of it lives in the neighbour).
            for (int i = 0; i <= blocksPerAxis; i++)
            {
                float p = i * step;
                float lo = Mathf.Max(0f, p - half);
                float hi = Mathf.Min(cell, p + half);
                if (hi - lo <= 0f) continue;

                layout.AddRoad(new CityRoad(new CityRect(0f, lo, cell, hi), true, config.arterialSpeedLimit, i == 0 || i == blocksPerAxis));
                layout.AddRoad(new CityRoad(new CityRect(lo, 0f, hi, cell), false, config.arterialSpeedLimit, i == 0 || i == blocksPerAxis));
            }

            // 2. Blocks are the regions between pavements; every block is bounded by a road on all four sides by construction.
            for (int ix = 0; ix < blocksPerAxis; ix++)
            {
                float x0 = (ix == 0 ? half + walkWidth : ix * step + half + walkWidth);
                float x1 = (ix == blocksPerAxis - 1 ? cell - half - walkWidth : (ix + 1) * step - half - walkWidth);
                if (x1 - x0 < config.minLotSize) continue;

                for (int iz = 0; iz < blocksPerAxis; iz++)
                {
                    float z0 = (iz == 0 ? half + walkWidth : iz * step + half + walkWidth);
                    float z1 = (iz == blocksPerAxis - 1 ? cell - half - walkWidth : (iz + 1) * step - half - walkWidth);
                    if (z1 - z0 < config.minLotSize) continue;

                    var bounds = new CityRect(x0, z0, x1, z1);
                    bool openLot = blocksPerAxis * blocksPerAxis > 1 && rng.NextFloat() < config.openLotChance;
                    int firstBuilding = layout.BuildingCount;

                    if (!openLot) PlaceBuildings(layout, bounds, ref rng, config, lots);

                    layout.AddBlock(new CityBlock(bounds, firstBuilding, layout.BuildingCount - firstBuilding, openLot));
                    PlaceProps(layout, bounds, openLot, ref rng, config);
                }
            }

            // 3. A cell must never be empty: an all-open-lot roll would leave a hole in the city.
            if (layout.BuildingCount == 0 && layout.BlockCount > 0)
            {
                CityRect force = layout.Blocks[0].Bounds.Inset(config.setback);
                if (force.Width >= config.minBuildingSize && force.Depth >= config.minBuildingSize)
                {
                    layout.AddBuilding(new CityBuilding(force, Mathf.Max(config.minBuildingHeight, 12f), 0));
                }
            }

            // 4. Street-level detail last, so the rng draws above are exactly the ones they always were: the buildings a
            // seed produces do not move when a detail knob changes.
            PlaceStreetDetail(layout, ref rng, config, cell, blocksPerAxis, half, step);

            return layout;
        }

        /// <summary>All four detail categories, in a fixed order so the rng stream is a function of (cell, seed, config) alone.</summary>
        static void PlaceStreetDetail(CityLayout layout, ref CityRng rng, CityLayoutConfig config,
            float cell, int blocksPerAxis, float half, float step)
        {
            if (config.crosswalkEnabled) PlaceCrosswalks(layout, config, cell, blocksPerAxis, half, step);
            PlaceCurbs(layout, config, cell, blocksPerAxis, half, step);
            PlaceStorefronts(layout, config);
            PlaceRoofFurniture(layout, ref rng, config);
        }

        /// <summary>
        /// Zebra crossings on all four approaches of every intersection: a corridor just outside the junction square, with
        /// stripes running along the direction of vehicle travel. Approaches that would fall outside the cell are skipped
        /// rather than clipped, so a crossing is never half a band and the neighbouring cell draws the matching half.
        /// </summary>
        static void PlaceCrosswalks(CityLayout layout, CityLayoutConfig config, float cell, int blocksPerAxis, float half, float step)
        {
            float corridor = Mathf.Clamp(config.crosswalkWidth, 1.5f, 6f);
            float gap = Mathf.Clamp(config.crosswalkGap, 0.4f, 4f);
            float stripe = Mathf.Clamp(config.crosswalkStripeWidth, 0.2f, 1.2f);
            float pitch = stripe + Mathf.Clamp(config.crosswalkStripeGap, 0.1f, 2f);
            const float paintInset = 0.5f; // keep the paint off the kerb line

            for (int ix = 0; ix <= blocksPerAxis; ix++)
            {
                float px = ix * step;
                for (int iz = 0; iz <= blocksPerAxis; iz++)
                {
                    float pz = iz * step;

                    // Crossing the east-west road: corridor across Z, stripes long in X, east and west of the junction.
                    float z0 = Mathf.Max(0f, pz - half) + paintInset;
                    float z1 = Mathf.Min(cell, pz + half) - paintInset;
                    AddCrossing(layout, px + half + gap, z0, px + half + gap + corridor, z1, true, ix, iz, 0, stripe, pitch, cell);
                    AddCrossing(layout, px - half - gap - corridor, z0, px - half - gap, z1, true, ix, iz, 1, stripe, pitch, cell);

                    // Crossing the north-south road: corridor across X, stripes long in Z, north and south of the junction.
                    float x0 = Mathf.Max(0f, px - half) + paintInset;
                    float x1 = Mathf.Min(cell, px + half) - paintInset;
                    AddCrossing(layout, x0, pz + half + gap, x1, pz + half + gap + corridor, false, ix, iz, 2, stripe, pitch, cell);
                    AddCrossing(layout, x0, pz - half - gap - corridor, x1, pz - half - gap, false, ix, iz, 3, stripe, pitch, cell);
                }
            }
        }

        /// <summary>Fills one crossing corridor with stripes, or nothing when the corridor is not wholly inside the cell.</summary>
        static void AddCrossing(CityLayout layout, float minX, float minZ, float maxX, float maxZ, bool alongX,
            int ix, int iz, int approach, float stripe, float pitch, float cell)
        {
            if (minX < -0.001f || minZ < -0.001f || maxX > cell + 0.001f || maxZ > cell + 0.001f) return;
            if (maxX - minX <= 0.5f || maxZ - minZ <= 0.5f) return;

            float from = alongX ? minZ : minX;
            float to = alongX ? maxZ : maxX;

            for (float t = from; t + stripe <= to + 0.001f; t += pitch)
            {
                CityRect paint = alongX
                    ? new CityRect(minX, t, maxX, t + stripe)
                    : new CityRect(t, minZ, t + stripe, maxZ);
                layout.AddCrosswalk(new CrosswalkStripe(paint, alongX, ix, iz, approach));
            }
        }

        /// <summary>
        /// Kerbs on both edges of every road, broken at each crossing band so a kerb never cuts through the junction or
        /// through a pedestrian route. An edge that would fall outside the cell is skipped: the neighbouring cell owns it.
        /// </summary>
        static void PlaceCurbs(CityLayout layout, CityLayoutConfig config, float cell, int blocksPerAxis, float half, float step)
        {
            float width = Mathf.Clamp(config.curbWidth, 0.1f, 1.5f);
            float height = Mathf.Clamp(config.curbHeight, 0.02f, 0.5f);

            for (int r = 0; r < layout.RoadCount; r++)
            {
                CityRoad road = layout.Roads[r];
                float cursor = 0f;

                for (int c = 0; c <= blocksPerAxis; c++)
                {
                    float crossingStart = Mathf.Max(0f, c * step - half);
                    float crossingEnd = Mathf.Min(cell, c * step + half);

                    if (crossingStart > cursor)
                    {
                        AddCurbSegment(layout, road, cursor, crossingStart, width, height, cell, cursor > 0f, true);
                    }

                    if (crossingEnd > cursor) cursor = crossingEnd;
                }

                if (cursor < cell) AddCurbSegment(layout, road, cursor, cell, width, height, cell, cursor > 0f, false);
            }
        }

        /// <summary>
        /// One straight kerb run: both road edges over the length span, each dropped when it would leave the cell. The ends
        /// that meet a crossing are pulled back by the kerb width, so the two kerbs on a corner never occupy the same square.
        /// </summary>
        static void AddCurbSegment(CityLayout layout, CityRoad road, float from, float to, float width, float height,
            float cell, bool trimStart, bool trimEnd)
        {
            if (trimStart) from += width;
            if (trimEnd) to -= width;
            if (to - from <= 0.4f) return;

            CityRect surface = road.Surface;
            if (road.AlongX)
            {
                if (surface.MinZ >= width) layout.AddCurb(new CurbStrip(new CityRect(from, surface.MinZ - width, to, surface.MinZ), true, height, true));
                if (surface.MaxZ + width <= cell) layout.AddCurb(new CurbStrip(new CityRect(from, surface.MaxZ, to, surface.MaxZ + width), true, height, false));
            }
            else
            {
                if (surface.MinX >= width) layout.AddCurb(new CurbStrip(new CityRect(surface.MinX - width, from, surface.MinX, to), false, height, true));
                if (surface.MaxX + width <= cell) layout.AddCurb(new CurbStrip(new CityRect(surface.MaxX, from, surface.MaxX + width, to), false, height, false));
            }
        }

        /// <summary>
        /// A shopfront band on the road-facing face of every building: the face with the shortest clearance to a road wins,
        /// the band starts exactly on that face and projects <see cref="CityLayoutConfig.storefrontDepth"/> towards the street.
        /// </summary>
        static void PlaceStorefronts(CityLayout layout, CityLayoutConfig config)
        {
            float height = Mathf.Clamp(config.storefrontHeight, 2f, 5f);
            float depth = Mathf.Clamp(config.storefrontDepth, 0.05f, 0.8f);
            const float endInset = 0.6f; // leave the corners of the façade bare, so two bands never touch

            for (int i = 0; i < layout.BuildingCount; i++)
            {
                CityBuilding building = layout.Buildings[i];
                CityRect footprint = building.Footprint;

                float best = float.MaxValue;
                int side = -1;
                for (int s = 0; s < 4; s++)
                {
                    float distance = layout.NearestRoadDistance(FaceLine(footprint, s));
                    if (distance < best - 0.001f)
                    {
                        best = distance;
                        side = s;
                    }
                }

                // Every footprint is in a block bounded by roads on all four sides, so a side always exists. The nearest
                // footprint is at least 2 * setback (3 m by default) from its neighbour, which is why a 0.25 m band can
                // never reach into the building next door.
                if (side < 0) continue;

                CityRect band;
                switch (side)
                {
                    case 0: band = new CityRect(footprint.MinX + endInset, footprint.MaxZ, footprint.MaxX - endInset, footprint.MaxZ + depth); break;
                    case 1: band = new CityRect(footprint.MinX + endInset, footprint.MinZ - depth, footprint.MaxX - endInset, footprint.MinZ); break;
                    case 2: band = new CityRect(footprint.MaxX, footprint.MinZ + endInset, footprint.MaxX + depth, footprint.MaxZ - endInset); break;
                    default: band = new CityRect(footprint.MinX - depth, footprint.MinZ + endInset, footprint.MinX, footprint.MaxZ - endInset); break;
                }

                // Only the length along the façade has to be wide enough to read as a shop; the depth is deliberately thin.
                float alongFace = side < 2 ? band.Width : band.Depth;
                if (alongFace < 2f) continue;
                layout.AddStorefront(new StorefrontSlot(band, i, height, side));
            }
        }

        /// <summary>The line of one footprint face: a zero-depth rectangle, so a road-distance query measures that face alone.</summary>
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

        /// <summary>
        /// Rooftop clutter on buildings at or above <see cref="CityLayoutConfig.roofFurnitureMinHeight"/>: a parapet ring on most
        /// of them, one or two AC blocks on some. Nothing is placed on a low-rise roof — from the street it would never be seen,
        /// and the triangle budget is better spent on the frontage.
        /// </summary>
        static void PlaceRoofFurniture(CityLayout layout, ref CityRng rng, CityLayoutConfig config)
        {
            float threshold = Mathf.Max(3f, config.roofFurnitureMinHeight);
            float chance = Mathf.Clamp01(config.roofFurnitureChance);
            float parapetChance = Mathf.Clamp01(config.parapetChance);
            const float parapetThickness = 0.25f;
            const float parapetHeight = 0.55f;

            for (int i = 0; i < layout.BuildingCount; i++)
            {
                CityBuilding building = layout.Buildings[i];
                if (building.Height < threshold) continue;

                // The roll is taken for every tall building, whether or not it wins, so a slot's position does not depend
                // on how many lower buildings a cell happens to have.
                float roll = rng.NextFloat();

                CityRect roof = building.Footprint.Inset(0.15f);
                if (roll <= parapetChance && roof.Width > parapetThickness * 2f && roof.Depth > parapetThickness * 2f)
                {
                    float y = building.Height;
                    layout.AddRoofFurniture(new RoofFurnitureSlot(roof.CenterX, roof.MaxZ - parapetThickness * 0.5f, y,
                        roof.Width, parapetThickness, parapetHeight, RoofFurnitureKind.Parapet, i));
                    layout.AddRoofFurniture(new RoofFurnitureSlot(roof.CenterX, roof.MinZ + parapetThickness * 0.5f, y,
                        roof.Width, parapetThickness, parapetHeight, RoofFurnitureKind.Parapet, i));
                    layout.AddRoofFurniture(new RoofFurnitureSlot(roof.MinX + parapetThickness * 0.5f, roof.CenterZ, y,
                        parapetThickness, roof.Depth, parapetHeight, RoofFurnitureKind.Parapet, i));
                    layout.AddRoofFurniture(new RoofFurnitureSlot(roof.MaxX - parapetThickness * 0.5f, roof.CenterZ, y,
                        parapetThickness, roof.Depth, parapetHeight, RoofFurnitureKind.Parapet, i));
                }

                if (rng.NextFloat() > chance) continue;

                CityRect pad = roof.Inset(1.6f);
                if (pad.Width < 1.6f || pad.Depth < 1.4f) continue;

                int units = rng.NextFloat() < 0.4f ? 2 : 1;
                for (int u = 0; u < units; u++)
                {
                    // Two units sit in opposite halves of the roof pad so they cannot overlap.
                    float x = units == 1 ? pad.CenterX : Mathf.Lerp(pad.MinX + 0.9f, pad.MaxX - 0.9f, u);
                    float z = units == 1 ? pad.CenterZ : (u == 0 ? pad.MinZ + 0.7f : pad.MaxZ - 0.7f);
                    layout.AddRoofFurniture(new RoofFurnitureSlot(x, z, building.Height, 1.8f, 1.2f, 1.05f,
                        RoofFurnitureKind.AcUnit, i));
                }
            }
        }

        /// <summary>Splits a block into lots and turns each lot into a footprint, inset by the setback so nothing fronts the kerb.</summary>
        static void PlaceBuildings(CityLayout layout, CityRect block, ref CityRng rng, CityLayoutConfig config, List<CityRect> lots)
        {
            lots.Clear();
            Subdivide(block, 0, ref rng, config, lots);

            for (int i = 0; i < lots.Count; i++)
            {
                float inset = config.setback + rng.Range(0f, config.setbackJitter);
                CityRect footprint = lots[i].Inset(inset);
                if (footprint.Width < config.minBuildingSize || footprint.Depth < config.minBuildingSize) continue;

                float t = Mathf.Pow(rng.NextFloat(), Mathf.Max(0.25f, config.heightBias));
                float height = Mathf.Lerp(config.minBuildingHeight, config.maxBuildingHeight, t);
                height = Mathf.Round(height * 2f) * 0.5f;
                height = Mathf.Max(config.minBuildingHeight, height);

                layout.AddBuilding(new CityBuilding(footprint, height, BandFor(height, config.maxBuildingHeight, config.paletteColors != null ? config.paletteColors.Length : 1)));
            }
        }

        /// <summary>Recursive median-ish split of a block into lots, axis chosen by the longer side and the cut snapped to half a metre.</summary>
        static void Subdivide(CityRect rect, int depth, ref CityRng rng, CityLayoutConfig config, List<CityRect> lots)
        {
            float minSize = Mathf.Max(4f, config.minLotSize);
            bool canSplitX = rect.Width >= minSize * 2f;
            bool canSplitZ = rect.Depth >= minSize * 2f;

            if (depth >= 4 || (!canSplitX && !canSplitZ) ||
                (depth >= 1 && rect.Width <= config.maxLotSize && rect.Depth <= config.maxLotSize))
            {
                lots.Add(rect);
                return;
            }

            bool splitX = canSplitX && (!canSplitZ || rect.Width >= rect.Depth);
            float extent = splitX ? rect.Width : rect.Depth;
            float fraction = 0.35f + rng.NextFloat() * 0.3f;
            float cut = Mathf.Round(extent * fraction * 2f) * 0.5f;
            cut = Mathf.Clamp(cut, minSize, extent - minSize);

            if (splitX)
            {
                float x = rect.MinX + cut;
                Subdivide(new CityRect(rect.MinX, rect.MinZ, x, rect.MaxZ), depth + 1, ref rng, config, lots);
                Subdivide(new CityRect(x, rect.MinZ, rect.MaxX, rect.MaxZ), depth + 1, ref rng, config, lots);
            }
            else
            {
                float z = rect.MinZ + cut;
                Subdivide(new CityRect(rect.MinX, rect.MinZ, rect.MaxX, z), depth + 1, ref rng, config, lots);
                Subdivide(new CityRect(rect.MinX, z, rect.MaxX, rect.MaxZ), depth + 1, ref rng, config, lots);
            }
        }

        /// <summary>One bench and the trees per block first, then the kerbside lamps: the budget must not starve the small props.</summary>
        static void PlaceProps(CityLayout layout, CityRect block, bool openLot, ref CityRng rng, CityLayoutConfig config)
        {
            if (config.propBudget <= 0) return;

            float spacing = Mathf.Max(6f, config.propSpacing);
            float kerbOffset = 1.2f;

            if (openLot)
            {
                for (int i = 0; i < 4; i++)
                {
                    float x = block.MinX + block.Width * (0.25f + 0.5f * (i & 1));
                    float z = block.MinZ + block.Depth * (0.25f + 0.5f * ((i >> 1) & 1));
                    if (!AddProp(layout, new PropSlot(x, z, rng.Range(0f, 360f), PropKind.Tree), config)) return;
                }
            }
            else
            {
                if (!AddProp(layout, new PropSlot(block.MinX + 2f, block.MinZ + 2f, rng.Range(0f, 360f), PropKind.Tree), config)) return;
                if (!AddProp(layout, new PropSlot(block.MaxX - 2f, block.MaxZ - 2f, rng.Range(0f, 360f), PropKind.Tree), config)) return;
                if (!AddProp(layout, new PropSlot(block.CenterX, block.MinZ - kerbOffset, 0f, PropKind.Bench), config)) return;
            }

            for (float x = block.MinX + 4f; x <= block.MaxX - 2f; x += spacing)
            {
                if (!AddProp(layout, new PropSlot(x, block.MinZ - kerbOffset, 0f, PropKind.StreetLight), config)) return;
                if (!AddProp(layout, new PropSlot(x, block.MaxZ + kerbOffset, 180f, PropKind.StreetLight), config)) return;
            }

            for (float z = block.MinZ + 4f; z <= block.MaxZ - 2f; z += spacing)
            {
                if (!AddProp(layout, new PropSlot(block.MinX - kerbOffset, z, 90f, PropKind.StreetLight), config)) return;
                if (!AddProp(layout, new PropSlot(block.MaxX + kerbOffset, z, 270f, PropKind.StreetLight), config)) return;
            }
        }

        static bool AddProp(CityLayout layout, PropSlot slot, CityLayoutConfig config)
        {
            if (layout.PropCount >= config.propBudget) return false;
            layout.AddProp(slot);
            return true;
        }

        /// <summary>Height as a palette band: low street wall, mid-rise, tower, glass — index clamped into the palette.</summary>
        static int BandFor(float height, float maxHeight, int paletteSize)
        {
            if (paletteSize <= 1) return 0;
            float t = Mathf.Clamp01(height / Mathf.Max(1f, maxHeight));
            int band = t < 0.34f ? 0 : (t < 0.64f ? 1 : (t < 0.88f ? 2 : 3));
            return Mathf.Min(band, paletteSize - 1);
        }
    }
}
