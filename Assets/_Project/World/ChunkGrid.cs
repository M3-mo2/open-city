using System;
using System.Collections.Generic;
using UnityEngine;

namespace OpenCity.World
{
    /// <summary>The integer cell address the streaming system passes around, so no caller has to redo the floor division.</summary>
    [Serializable]
    public readonly struct ChunkCoord : IEquatable<ChunkCoord>
    {
        public readonly int X;
        public readonly int Z;

        public ChunkCoord(int x, int z)
        {
            X = x;
            Z = z;
        }

        /// <summary>Chebyshev distance in cells: 1 for any of the 8 neighbours, which is what rings are made of.</summary>
        public int RingDistance(ChunkCoord other)
        {
            int dx = X - other.X;
            int dz = Z - other.Z;
            if (dx < 0) dx = -dx;
            if (dz < 0) dz = -dz;
            return dx > dz ? dx : dz;
        }

        /// <summary>Squared cell distance, used only to break ties inside one ring deterministically.</summary>
        public int SquaredDistance(ChunkCoord other)
        {
            int dx = X - other.X;
            int dz = Z - other.Z;
            return dx * dx + dz * dz;
        }

        /// <summary>
        /// Stable id: a pure function of the cell address, so two chunks never collide inside +-32767 cells and the
        /// id does not depend on the order chunks were visited in.
        /// </summary>
        public int Id => unchecked(((X & 0xFFFF) << 16) | (Z & 0xFFFF));

        /// <summary>Inverse of <see cref="Id"/>; round trips every coordinate inside +-32767.</summary>
        public static ChunkCoord FromId(int id) =>
            new ChunkCoord((short)((id >> 16) & 0xFFFF), (short)(id & 0xFFFF));

        public static ChunkCoord operator +(ChunkCoord a, ChunkCoord b) => new ChunkCoord(a.X + b.X, a.Z + b.Z);

        public static ChunkCoord operator -(ChunkCoord a, ChunkCoord b) => new ChunkCoord(a.X - b.X, a.Z - b.Z);

        public static bool operator ==(ChunkCoord a, ChunkCoord b) => a.X == b.X && a.Z == b.Z;

        public static bool operator !=(ChunkCoord a, ChunkCoord b) => !(a == b);

        public bool Equals(ChunkCoord other) => X == other.X && Z == other.Z;

        public override bool Equals(object obj) => obj is ChunkCoord other && Equals(other);

        public override int GetHashCode() => Id;

        public override string ToString() => "Chunk(" + X + ", " + Z + ")";
    }

    /// <summary>World-to-cell arithmetic and ring enumeration as a plain struct, because negative coordinates are where this breaks.</summary>
    public readonly struct ChunkGrid
    {
        /// <summary>Edge length of one chunk, metres.</summary>
        public readonly float ChunkSize;

        /// <summary>Chunks along one axis.</summary>
        public readonly int ChunksPerAxis;

        public ChunkGrid(float chunkSize, int chunksPerAxis)
        {
            ChunkSize = chunkSize > 0f ? chunkSize : 1f;
            ChunksPerAxis = chunksPerAxis > 0 ? chunksPerAxis : 1;
        }

        /// <summary>World edge length, metres.</summary>
        public float WorldSize => ChunkSize * ChunksPerAxis;

        /// <summary>Cells along one axis.</summary>
        public int CellCount => ChunksPerAxis * ChunksPerAxis;

        /// <summary>
        /// Cell containing a world position. Uses floor, not a cast: -0.5 m must land in cell -1, and a cast would put
        /// it in cell 0 and fold the west/south edge of the map onto the centre.
        /// </summary>
        public ChunkCoord WorldToChunk(Vector3 worldPosition)
        {
            return new ChunkCoord(
                Mathf.FloorToInt(worldPosition.x / ChunkSize),
                Mathf.FloorToInt(worldPosition.z / ChunkSize));
        }

        /// <summary>Chunk containing a world position on the XZ plane.</summary>
        public ChunkCoord WorldToChunk(float x, float z)
        {
            return new ChunkCoord(Mathf.FloorToInt(x / ChunkSize), Mathf.FloorToInt(z / ChunkSize));
        }

        /// <summary>Minimum corner of a cell on the ground plane.</summary>
        public Vector3 ChunkOrigin(ChunkCoord coord)
        {
            return new Vector3(coord.X * ChunkSize, 0f, coord.Z * ChunkSize);
        }

        /// <summary>Centre of a cell on the ground plane; where a chunk prefab is placed.</summary>
        public Vector3 ChunkCentre(ChunkCoord coord)
        {
            return new Vector3((coord.X + 0.5f) * ChunkSize, 0f, (coord.Z + 0.5f) * ChunkSize);
        }

        /// <summary>True when the cell exists in this grid; the map is a finite 0..N-1 rectangle.</summary>
        public bool Contains(ChunkCoord coord)
        {
            return coord.X >= 0 && coord.Z >= 0 && coord.X < ChunksPerAxis && coord.Z < ChunksPerAxis;
        }

        /// <summary>Pulls a cell address inside the grid — a player at the map edge must still get a full ring.</summary>
        public ChunkCoord Clamp(ChunkCoord coord)
        {
            return new ChunkCoord(
                coord.X < 0 ? 0 : (coord.X >= ChunksPerAxis ? ChunksPerAxis - 1 : coord.X),
                coord.Z < 0 ? 0 : (coord.Z >= ChunksPerAxis ? ChunksPerAxis - 1 : coord.Z));
        }

        /// <summary>Clamps a world position onto the playable rectangle, keeping a small skirt so nothing sits on the seam.</summary>
        public Vector3 ClampToWorld(Vector3 worldPosition)
        {
            float limit = WorldSize;
            return new Vector3(
                worldPosition.x < 0f ? 0f : (worldPosition.x > limit ? limit : worldPosition.x),
                worldPosition.y,
                worldPosition.z < 0f ? 0f : (worldPosition.z > limit ? limit : worldPosition.z));
        }

        /// <summary>True when a world position is inside the map.</summary>
        public bool ContainsWorldPosition(Vector3 worldPosition)
        {
            return worldPosition.x >= 0f && worldPosition.z >= 0f &&
                   worldPosition.x < WorldSize && worldPosition.z < WorldSize;
        }

        /// <summary>
        /// Fills <paramref name="results"/> with every cell within <paramref name="radius"/> rings of
        /// <paramref name="centre"/>, nearest ring first. Emitted by walking each square ring so the order is a pure
        /// function of the coordinates — no sort, no comparer allocation, no scene. Cells outside the grid are
        /// skipped, so an edge chunk yields a partial ring instead of wrapping around the map.
        /// </summary>
        public void Neighbourhood(ChunkCoord centre, int radius, List<ChunkCoord> results)
        {
            if (results == null) throw new ArgumentNullException(nameof(results));
            results.Clear();
            if (radius < 0) return;

            int r2 = radius * radius;
            AddIfInsideAndWithinCircle(centre, 0, 0, r2, results);

            for (int ring = 1; ring <= radius; ring++)
            {
                for (int dx = -ring; dx <= ring; dx++) // top edge, west to east
                {
                    AddIfInsideAndWithinCircle(centre, dx, ring, r2, results);
                }

                for (int dz = ring - 1; dz >= -ring; dz--) // right edge, north to south
                {
                    AddIfInsideAndWithinCircle(centre, ring, dz, r2, results);
                }

                for (int dx = ring - 1; dx >= -ring; dx--) // bottom edge, east to west (skip the corner already added)
                {
                    AddIfInsideAndWithinCircle(centre, dx, -ring, r2, results);
                }

                for (int dz = -ring + 1; dz < ring; dz++) // left edge, south to north
                {
                    AddIfInsideAndWithinCircle(centre, -ring, dz, r2, results);
                }
            }
        }

        /// <summary>
        /// Square neighbourhood in ring order: the residency set is a 3x3, so the corners must be included (a circle
        /// leaves visible holes at the diagonal).
        /// </summary>
        public void SquareNeighbourhood(ChunkCoord centre, int radius, List<ChunkCoord> results)
        {
            if (results == null) throw new ArgumentNullException(nameof(results));
            results.Clear();
            if (radius < 0) return;

            AddIfInside(centre, 0, 0, results);
            for (int ring = 1; ring <= radius; ring++)
            {
                for (int dx = -ring; dx <= ring; dx++) AddIfInside(centre, dx, ring, results);
                for (int dz = ring - 1; dz >= -ring; dz--) AddIfInside(centre, ring, dz, results);
                for (int dx = ring - 1; dx >= -ring; dx--) AddIfInside(centre, dx, -ring, results);
                for (int dz = -ring + 1; dz < ring; dz++) AddIfInside(centre, -ring, dz, results);
            }
        }

        /// <summary>Cells whose Chebyshev distance from the centre is exactly <paramref name="ring"/>.</summary>
        public int RingCount(ChunkCoord centre, int ring)
        {
            int count = 0;
            for (int dx = -ring; dx <= ring; dx++)
            {
                for (int dz = -ring; dz <= ring; dz++)
                {
                    if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dz)) != ring) continue;
                    if (Contains(new ChunkCoord(centre.X + dx, centre.Z + dz))) count++;
                }
            }

            return count;
        }

        void AddIfInsideAndWithinCircle(ChunkCoord centre, int dx, int dz, int radiusSquared, List<ChunkCoord> results)
        {
            if (dx * dx + dz * dz > radiusSquared) return;
            AddIfInside(centre, dx, dz, results);
        }

        void AddIfInside(ChunkCoord centre, int dx, int dz, List<ChunkCoord> results)
        {
            var c = new ChunkCoord(centre.X + dx, centre.Z + dz);
            if (Contains(c)) results.Add(c);
        }
    }
}
