using System;
using System.Collections.Generic;
using UnityEngine;

namespace OpenCity.World
{
    /// <summary>What may be spawned at a point; traffic and pedestrians are budgeted separately by the AI module.</summary>
    public enum SpawnType
    {
        /// <summary>A road cell where a vehicle may be placed on the network.</summary>
        TrafficLane = 0,

        /// <summary>A pavement cell where a pedestrian may walk.</summary>
        Pedestrian = 1,

        /// <summary>A kerbside cell for a static or parked vehicle.</summary>
        ParkedCar = 2
    }

    /// <summary>A spawn point as plain data: position, facing and type only.</summary>
    [Serializable]
    public struct SpawnPointData
    {
        public Vector3 Position;
        public float FacingYaw;
        public SpawnType Type;

        public SpawnPointData(Vector3 position, float facingYaw, SpawnType type)
        {
            Position = position;
            FacingYaw = facingYaw;
            Type = type;
        }

        /// <summary>Facing as a ground-plane direction, from the yaw in degrees.</summary>
        public Vector3 Forward => Quaternion.Euler(0f, FacingYaw, 0f) * Vector3.forward;
    }

    /// <summary>A scene marker inside a chunk prefab, so chunks stay self-contained and the AI module never parses them.</summary>
    [DisallowMultipleComponent]
    public sealed class SpawnPoint : MonoBehaviour
    {
        [Tooltip("What may be spawned here.")]
        [SerializeField] SpawnType m_Type = SpawnType.TrafficLane;

        [Tooltip("Yaw in degrees, 0 = world +Z; the spawned actor starts facing this way.")]
        [SerializeField] float m_FacingYaw;

        /// <summary>Type of actor this point accepts.</summary>
        public SpawnType Type
        {
            get => m_Type;
            set => m_Type = value;
        }

        /// <summary>Facing yaw in degrees.</summary>
        public float FacingYaw
        {
            get => m_FacingYaw;
            set => m_FacingYaw = value;
        }

        /// <summary>The point as registry data, taken from this transform.</summary>
        public SpawnPointData ToData() => new SpawnPointData(transform.position, m_FacingYaw, m_Type);

        void OnDrawGizmos()
        {
            Gizmos.color = m_Type == SpawnType.Pedestrian
                ? new Color(0.2f, 0.9f, 0.4f)
                : (m_Type == SpawnType.ParkedCar ? new Color(0.95f, 0.75f, 0.2f) : new Color(0.3f, 0.6f, 1f));
            Vector3 origin = transform.position + Vector3.up * 0.05f;
            Gizmos.DrawWireSphere(origin, 0.4f);
            Gizmos.DrawLine(origin, origin + Quaternion.Euler(0f, m_FacingYaw, 0f) * Vector3.forward * 1.5f);
        }
    }

    /// <summary>The queryable spawn-point set as a flat sortable list, so "nearest three kerbs" is one pass, not a scene walk.</summary>
    public sealed class SpawnRegistry
    {
        readonly List<SpawnPointData> m_Points = new List<SpawnPointData>(256);
        readonly List<Scored> m_Scored = new List<Scored>(64);
        static readonly Comparison<Scored> s_ByDistance = CompareByDistance;

        struct Scored
        {
            public int Index;
            public float SqrDistance;
        }

        /// <summary>Number of registered points.</summary>
        public int Count => m_Points.Count;

        /// <summary>Registers one point; duplicates are allowed (two lanes can share a cell corner).</summary>
        public void Add(SpawnPointData point) => m_Points.Add(point);

        /// <summary>Registers every point, for the world bootstrap after the chunks have been scanned.</summary>
        public void AddRange(IEnumerable<SpawnPointData> points)
        {
            if (points == null) return;
            foreach (SpawnPointData p in points) m_Points.Add(p);
        }

        /// <summary>Registers every <see cref="SpawnPoint"/> under a parent; a scene call, not a per-frame one.</summary>
        public void Scan(Transform root)
        {
            if (root == null) return;
            SpawnPoint[] points = root.GetComponentsInChildren<SpawnPoint>(true);
            for (int i = 0; i < points.Length; i++) m_Points.Add(points[i].ToData());
        }

        /// <summary>Point at an index, for iteration without copying the list.</summary>
        public SpawnPointData this[int index] => m_Points[index];

        /// <summary>Drops everything, e.g. when a chunk unloads.</summary>
        public void Clear() => m_Points.Clear();

        /// <summary>Removes the points that came from a chunk: everything within <paramref name="radius"/> of its centre.</summary>
        public int RemoveWithin(Vector3 centre, float radius)
        {
            float r2 = radius * radius;
            int removed = 0;
            for (int i = m_Points.Count - 1; i >= 0; i--)
            {
                if ((m_Points[i].Position - centre).sqrMagnitude > r2) continue;
                m_Points.RemoveAt(i);
                removed++;
            }

            return removed;
        }

        /// <summary>
        /// Fills <paramref name="results"/> with the points of one type inside the radius, nearest first, then empties
        /// it for reuse. Reuses its internal buffer and sorts an index array of structs, so a query allocates nothing
        /// once <paramref name="results"/> has grown to the working size.
        /// </summary>
        public void Query(SpawnType type, Vector3 origin, float radius, List<SpawnPointData> results)
        {
            if (results == null) throw new ArgumentNullException(nameof(results));
            results.Clear();

            float r2 = radius * radius;
            m_Scored.Clear();

            for (int i = 0; i < m_Points.Count; i++)
            {
                if (m_Points[i].Type != type) continue;
                float d2 = (m_Points[i].Position - origin).sqrMagnitude;
                if (d2 > r2) continue;
                m_Scored.Add(new Scored { Index = i, SqrDistance = d2 });
            }

            m_Scored.Sort(s_ByDistance);

            for (int i = 0; i < m_Scored.Count; i++) results.Add(m_Points[m_Scored[i].Index]);
        }

        /// <summary>Nearest point of a type inside the radius; false when there is none. Allocation-free.</summary>
        public bool TryNearest(SpawnType type, Vector3 origin, float radius, out SpawnPointData point)
        {
            float r2 = radius * radius;
            float best = float.MaxValue;
            int bestIndex = -1;

            for (int i = 0; i < m_Points.Count; i++)
            {
                if (m_Points[i].Type != type) continue;
                float d2 = (m_Points[i].Position - origin).sqrMagnitude;
                if (d2 > r2 || d2 >= best) continue;
                best = d2;
                bestIndex = i;
            }

            if (bestIndex < 0)
            {
                point = default;
                return false;
            }

            point = m_Points[bestIndex];
            return true;
        }

        static int CompareByDistance(Scored a, Scored b)
        {
            if (a.SqrDistance != b.SqrDistance) return a.SqrDistance < b.SqrDistance ? -1 : 1;
            return a.Index.CompareTo(b.Index);
        }
    }
}
