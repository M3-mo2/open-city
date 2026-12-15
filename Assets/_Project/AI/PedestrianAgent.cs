using UnityEngine;

namespace OpenCity.AI
{
    /// <summary>What a pedestrian is doing; a walker only ever waits at a marked crossing, never in the road.</summary>
    public enum PedestrianState
    {
        Walking = 0,
        WaitingToCross = 1,
        Arrived = 2
    }

    /// <summary>
    /// A waypoint walker with a kerb pause, neighbour avoidance and a hard heading-rate cap, so a budget pedestrian reads
    /// as a person instead of a sprite that snaps its facing every waypoint and jitters at 60 Hz.
    /// </summary>
    public sealed class PedestrianAgent
    {
        Vector3[] m_Path = new Vector3[0];
        bool[] m_Crossing = new bool[0];
        int m_Count;

        /// <summary>World position on the ground plane.</summary>
        public Vector3 Position;

        /// <summary>Heading in degrees, 0 = world +Z.</summary>
        public float Yaw;

        /// <summary>Current speed, m/s.</summary>
        public float Speed;

        /// <summary>Speed this walker likes to keep, m/s (from the config range at spawn).</summary>
        public float DesiredSpeed = 1.3f;

        /// <summary>Index of the waypoint being walked towards.</summary>
        public int WaypointIndex;

        /// <summary>Current behaviour.</summary>
        public PedestrianState State;

        /// <summary>Seconds spent waiting at the kerb.</summary>
        public float WaitTime;

        /// <summary>True once the last waypoint is reached; the pool may recycle the agent.</summary>
        public bool IsFinished => State == PedestrianState.Arrived;

        /// <summary>Copies a path in; call once at spawn, never per frame.</summary>
        public void SetPath(Vector3[] path, bool[] crossingFlags)
        {
            m_Count = path?.Length ?? 0;
            m_Path = m_Count == 0 ? new Vector3[0] : (Vector3[])path.Clone();
            m_Crossing = new bool[m_Count];
            if (crossingFlags != null)
                for (int i = 0; i < m_Count && i < crossingFlags.Length; i++) m_Crossing[i] = crossingFlags[i];
        }

        /// <summary>Places the agent on its path facing the next waypoint.</summary>
        public void Reset(Vector3 position, int startWaypoint, float desiredSpeed)
        {
            Position = position;
            WaypointIndex = Mathf.Clamp(startWaypoint, 0, Mathf.Max(0, m_Count - 1));
            DesiredSpeed = Mathf.Max(0.1f, desiredSpeed);
            Speed = 0f;
            State = m_Count == 0 ? PedestrianState.Arrived : PedestrianState.Walking;
            WaitTime = 0f;
            m_KerbCleared = false;
            Yaw = FaceTowards(Target());
        }

        /// <summary>Waypoint the agent is walking to; the last point once finished, so callers can read it safely.</summary>
        public Vector3 Target() => m_Count == 0 ? Position : m_Path[WaypointIndex];

        /// <summary>
        /// One frame: kerb wait, waypoint advance, avoidance steering clamped to the config's turn rate, then motion.
        /// </summary>
        /// <param name="dt">Frame time, s.</param>
        /// <param name="crossingAllowed">True when the crossing signal is green for this walker.</param>
        /// <param name="others">Other agents, used only for separation; may be null.</param>
        /// <param name="otherCount">How many entries of <paramref name="others"/> are valid.</param>
        /// <param name="config">Tunables.</param>
        public void Step(float dt, bool crossingAllowed, PedestrianAgent[] others, int otherCount, AIConfig config)
        {
            if (dt <= 0f || State == PedestrianState.Arrived || m_Count == 0) return;

            if (State == PedestrianState.WaitingToCross)
            {
                WaitTime += dt;
                Speed = 0f;
                if (WaitTime >= config.crossingWaitSeconds && crossingAllowed)
                {
                    State = PedestrianState.Walking;
                    WaitTime = 0f;
                }

                return;
            }

            Vector3 toTarget = Target() - Position;
            toTarget.y = 0f;
            float distance = toTarget.magnitude;

            if (distance < 0.35f)
            {
                if (WaypointIndex + 1 >= m_Count)
                {
                    State = PedestrianState.Arrived;
                    Speed = 0f;
                    return;
                }

                // The kerb wait is attached to the waypoint just reached: you stand there, then step off.
                if (m_Crossing[WaypointIndex] && !m_KerbCleared)
                {
                    State = PedestrianState.WaitingToCross;
                    WaitTime = 0f;
                    Speed = 0f;
                    m_KerbCleared = true;
                    return;
                }

                WaypointIndex++;
                m_KerbCleared = false;
                toTarget = Target() - Position;
                toTarget.y = 0f;
                distance = toTarget.magnitude;
                if (distance < 0.0001f) distance = 0.0001f;
            }

            Vector3 direction = toTarget / distance;
            direction += Avoidance(others, otherCount, config);
            direction.y = 0f;
            if (direction.sqrMagnitude < 0.0001f) direction = toTarget / distance;
            direction = direction.normalized;

            float desiredYaw = Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg;
            float maxStep = Mathf.Max(0f, config.maxTurnRateDegreesPerSecond) * dt;
            float delta = Mathf.Clamp(Mathf.DeltaAngle(Yaw, desiredYaw), -maxStep, maxStep);
            Yaw = Mathf.Repeat(Yaw + delta + 180f, 360f) - 180f;

            Speed = Mathf.Min(DesiredSpeed, Mathf.Max(0f, config.pedestrianWalkSpeedMax));
            Vector3 heading = Quaternion.Euler(0f, Yaw, 0f) * Vector3.forward;
            Position += heading * (Speed * dt);
        }

        /// <summary>Repulsion from neighbours inside the avoid radius, already weighted by how close they are.</summary>
        Vector3 Avoidance(PedestrianAgent[] others, int otherCount, AIConfig config)
        {
            if (others == null || otherCount <= 0) return Vector3.zero;
            float radius = Mathf.Max(0.1f, config.pedestrianAvoidRadius);
            float r2 = radius * radius;
            Vector3 push = Vector3.zero;
            int limit = Mathf.Min(otherCount, others.Length);

            for (int i = 0; i < limit; i++)
            {
                PedestrianAgent other = others[i];
                if (other == null || ReferenceEquals(other, this)) continue;
                Vector3 away = Position - other.Position;
                away.y = 0f;
                float d2 = away.sqrMagnitude;
                if (d2 >= r2 || d2 < 0.000001f) continue;
                float d = Mathf.Sqrt(d2);
                push += away / d * ((1f - d / radius) * config.pedestrianAvoidStrength);
            }

            return push;
        }

        /// <summary>True once the current kerb has been waited at, so the walker does not wait twice at one crossing.</summary>
        bool m_KerbCleared;

        float FaceTowards(Vector3 point)
        {
            Vector3 delta = point - Position;
            delta.y = 0f;
            return delta.sqrMagnitude < 0.000001f ? Yaw : Mathf.Atan2(delta.x, delta.z) * Mathf.Rad2Deg;
        }
    }
}
