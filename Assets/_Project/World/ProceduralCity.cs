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

    /// <summary>One cell's generated content in cell-local metres: blocks, buildings, paved roads and prop slots, with a fingerprint used by the determinism tests.</summary>
    public sealed class CityLayout
    {
        readonly List<CityBuilding> m_Buildings = new List<CityBuilding>(64);
        readonly List<CityBlock> m_Blocks = new List<CityBlock>(16);
        readonly List<CityRoad> m_Roads = new List<CityRoad>(24);
        readonly List<PropSlot> m_Props = new List<PropSlot>(64);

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

        /// <summary>Number of placed buildings.</summary>
        public int BuildingCount => m_Buildings.Count;

        /// <summary>Number of blocks, including open lots with no buildings.</summary>
        public int BlockCount => m_Blocks.Count;

        /// <summary>Number of paved road bands.</summary>
        public int RoadCount => m_Roads.Count;

        /// <summary>Number of prop slots placed.</summary>
        public int PropCount => m_Props.Count;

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

            return layout;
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
