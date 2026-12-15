using System.Collections.Generic;
using UnityEngine;

namespace OpenCity.AI
{
    /// <summary>Which pool a vehicle is in: full IDM simulation, kinematic replay, or not resident at all.</summary>
    public enum TrafficRole
    {
        None = 0,
        Kinematic = 1,
        Full = 2
    }

    /// <summary>
    /// Distance-ranked vehicle pool: the nearest eight get the full controller, the next twenty-four replay motion, and
    /// hysteresis bands at both radii stop a camera parked on the boundary from spawning and despawning every frame.
    /// </summary>
    public sealed class TrafficSimulator
    {
        readonly AIConfig m_Config;
        readonly Dictionary<int, TrafficRole> m_Roles;

        int[] m_Ids = new int[64];
        float[] m_Dist2 = new float[64];
        TrafficRole[] m_Previous = new TrafficRole[64];
        TrafficRole[] m_Next = new TrafficRole[64];
        int[] m_Order = new int[64];
        int m_Count;

        /// <summary>Creates a pool for one config, sized so a normal street never grows its arrays.</summary>
        public TrafficSimulator(AIConfig config, int capacity = 256)
        {
            m_Config = config ?? throw new System.ArgumentNullException(nameof(config));
            m_Roles = new Dictionary<int, TrafficRole>(Mathf.Max(8, capacity));
        }

        /// <summary>Number of candidates handed to the last <see cref="Reselect"/>.</summary>
        public int CandidateCount => m_Count;

        /// <summary>Vehicles stepped with the full controller last frame.</summary>
        public int FullCount { get; private set; }

        /// <summary>Vehicles replayed kinematically last frame.</summary>
        public int KinematicCount { get; private set; }

        /// <summary>Candidates that are not resident (too far, or over budget).</summary>
        public int DespawnCount { get; private set; }

        /// <summary>Role changes produced by the last <see cref="Reselect"/>; the hysteresis tests assert this is zero.</summary>
        public int ChangesThisFrame { get; private set; }

        /// <summary>
        /// Re-ranks every candidate against the camera and assigns roles. Arrays are grown here, never per frame, so a
        /// steady-state frame allocates nothing.
        /// </summary>
        public void Reselect(Vector3 camera, Vector3[] positions, int[] ids, int count)
        {
            if (positions == null || ids == null) return;
            count = Mathf.Min(count, Mathf.Min(positions.Length, ids.Length));
            EnsureCapacity(count);

            m_Count = count;
            ChangesThisFrame = 0;
            FullCount = 0;
            KinematicCount = 0;
            DespawnCount = 0;

            for (int i = 0; i < count; i++)
            {
                m_Ids[i] = ids[i];
                Vector3 delta = positions[i] - camera;
                delta.y = 0f;
                m_Dist2[i] = delta.sqrMagnitude;
                m_Previous[i] = RoleOf(ids[i]);
                m_Order[i] = i;
            }

            SortByDistance(count);

            int fullLeft = m_Config.maxSimulatedVehicles;
            int kinematicLeft = m_Config.maxKinematicVehicles;

            // Pass 1: full simulation, nearest first. A vehicle already full keeps its slot out to the leave radius.
            for (int k = 0; k < count; k++)
            {
                int i = m_Order[k];
                float d = Mathf.Sqrt(m_Dist2[i]);
                bool wasFull = m_Previous[i] == TrafficRole.Full;
                float limit = wasFull ? m_Config.FullLeaveRadius : m_Config.FullEnterRadius;
                if (fullLeft > 0 && d <= limit)
                {
                    m_Next[i] = TrafficRole.Full;
                    fullLeft--;
                    FullCount++;
                }
                else
                {
                    m_Next[i] = TrafficRole.None;
                }
            }

            // Pass 2: kinematic replay for the residents that did not make the full set.
            for (int k = 0; k < count; k++)
            {
                int i = m_Order[k];
                if (m_Next[i] == TrafficRole.Full) continue;
                float d = Mathf.Sqrt(m_Dist2[i]);
                bool wasResident = m_Previous[i] != TrafficRole.None;
                float limit = wasResident ? m_Config.KinematicLeaveRadius : m_Config.KinematicEnterRadius;
                if (kinematicLeft > 0 && d <= limit)
                {
                    m_Next[i] = TrafficRole.Kinematic;
                    kinematicLeft--;
                    KinematicCount++;
                }
                else
                {
                    m_Next[i] = TrafficRole.None;
                }
            }

            for (int i = 0; i < count; i++)
            {
                if (m_Next[i] != m_Previous[i]) ChangesThisFrame++;
                if (m_Next[i] == TrafficRole.None) DespawnCount++;
                m_Roles[m_Ids[i]] = m_Next[i];
            }
        }

        /// <summary>Role of a vehicle id, or <see cref="TrafficRole.None"/> when it is not resident.</summary>
        public TrafficRole RoleOf(int id) => m_Roles.TryGetValue(id, out TrafficRole role) ? role : TrafficRole.None;

        /// <summary>Drops a vehicle from the pool, e.g. when its chunk unloads.</summary>
        public void Forget(int id) => m_Roles.Remove(id);

        /// <summary>Clears the pool without dropping the dictionary's capacity, so a chunk swap does not reallocate.</summary>
        public void Clear()
        {
            m_Roles.Clear();
            m_Count = 0;
            FullCount = KinematicCount = DespawnCount = 0;
            ChangesThisFrame = 0;
        }

        void EnsureCapacity(int count)
        {
            if (count <= m_Ids.Length) return;
            int size = Mathf.NextPowerOfTwo(count);
            m_Ids = new int[size];
            m_Dist2 = new float[size];
            m_Previous = new TrafficRole[size];
            m_Next = new TrafficRole[size];
            m_Order = new int[size];
        }

        /// <summary>Insertion sort on the small candidate set: no keys array, no comparer delegate, no allocation.</summary>
        void SortByDistance(int count)
        {
            for (int i = 1; i < count; i++)
            {
                int key = m_Order[i];
                float keyDistance = m_Dist2[key];
                int j = i - 1;
                while (j >= 0 && (m_Dist2[m_Order[j]] > keyDistance ||
                                  (m_Dist2[m_Order[j]] == keyDistance && m_Ids[m_Order[j]] > m_Ids[key])))
                {
                    m_Order[j + 1] = m_Order[j];
                    j--;
                }

                m_Order[j + 1] = key;
            }
        }
    }

    /// <summary>
    /// The per-frame millisecond budget as a small object: it decides how many vehicles or pedestrians may be stepped
    /// this frame and hands the rest to the next, so a dense street degrades in detail instead of dropping frames.
    /// </summary>
    public sealed class AiBudget
    {
        readonly AIConfig m_Config;
        float m_SpentMs;

        /// <summary>Round-robin cursor, so the work skipped this frame is the work done first next frame.</summary>
        public int Cursor;

        /// <summary>Creates a budget that reads its ceiling from the config.</summary>
        public AiBudget(AIConfig config) => m_Config = config ?? throw new System.ArgumentNullException(nameof(config));

        /// <summary>Budget ceiling, ms.</summary>
        public float BudgetMs => m_Config.aiBudgetMsPerFrame;

        /// <summary>Milliseconds already committed this frame.</summary>
        public float SpentMs => m_SpentMs;

        /// <summary>Milliseconds still available.</summary>
        public float RemainingMs => Mathf.Max(0f, BudgetMs - m_SpentMs);

        /// <summary>Resets the frame counter; call once at the top of Update.</summary>
        public void BeginFrame() => m_SpentMs = 0f;

        /// <summary>How many items of <paramref name="costPerItem"/> ms fit in the budget right now.</summary>
        public int Plan(float costPerItem, int wanted)
        {
            if (wanted <= 0) return 0;
            if (costPerItem <= 0f) return wanted;
            int fits = Mathf.FloorToInt(RemainingMs / costPerItem + 0.0001f);
            return Mathf.Clamp(fits, 0, wanted);
        }

        /// <summary>Commits a cost; false when it would blow the frame budget, so the caller defers the work.</summary>
        public bool TrySpend(float ms)
        {
            if (ms <= 0f) return true;
            if (m_SpentMs + ms > BudgetMs + 0.0001f) return false;
            m_SpentMs += ms;
            return true;
        }

        /// <summary>
        /// Takes a round-robin slice of <paramref name="total"/> items: returns how many to step and where to start, so
        /// nothing starves when a frame can only afford part of the population.
        /// </summary>
        public int Take(int total, float costPerItem, out int firstIndex)
        {
            firstIndex = 0;
            if (total <= 0) return 0;
            int fits = Plan(costPerItem, total);
            if (fits <= 0) return 0;
            firstIndex = Cursor % total;
            m_SpentMs += fits * Mathf.Max(0f, costPerItem);
            Cursor = (firstIndex + fits) % total;
            return fits;
        }
    }
}
