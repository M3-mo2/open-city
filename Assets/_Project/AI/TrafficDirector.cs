using OpenCity.World;
using UnityEngine;

namespace OpenCity.AI
{
    /// <summary>
    /// The Unity-side glue: reads the camera and the chunk spawn points, re-ranks the pool once per frame and exposes
    /// roles to the vehicle views, so the decision logic stays pure C# and this class only takes positions in and out.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class TrafficDirector : MonoBehaviour
    {
        [Tooltip("AI tunables; empty means the director does nothing.")]
        [SerializeField] AIConfig m_Config;

        [Tooltip("Camera the budget is measured from; usually the active camera.")]
        [SerializeField] Transform m_Camera;

        readonly SpawnRegistry m_Registry = new SpawnRegistry();

        // Everything below is sized once and reused: Update must not allocate.
        readonly Vector3[] m_LastKnown = new Vector3[512];
        readonly bool[] m_HasLastKnown = new bool[512];
        readonly Vector3[] m_CandidatePositions = new Vector3[512];
        readonly int[] m_CandidateIds = new int[512];
        int m_CandidateCount;

        TrafficSimulator m_Simulator;
        AiBudget m_Budget;

        /// <summary>Spawn points the world bootstrap registered; the director never scans a scene itself.</summary>
        public SpawnRegistry Registry => m_Registry;

        /// <summary>The pool, or null before <see cref="Configure"/>.</summary>
        public TrafficSimulator Simulator => m_Simulator;

        /// <summary>How many of the full-set vehicles the millisecond budget allows this frame.</summary>
        public int FullVehicleSteps { get; private set; }

        /// <summary>Wires the director up from code, which is how the world bootstrap does it after the chunk scan.</summary>
        public void Configure(AIConfig config, Transform camera)
        {
            m_Config = config;
            m_Camera = camera;
            m_Simulator = config != null ? new TrafficSimulator(config) : null;
            m_Budget = config != null ? new AiBudget(config) : null;
        }

        /// <summary>Reports a live vehicle's world position so the ranking follows the car, not the spawn point.</summary>
        public void SetVehiclePosition(int spawnPointIndex, Vector3 position)
        {
            if (spawnPointIndex < 0 || spawnPointIndex >= m_LastKnown.Length) return;
            m_LastKnown[spawnPointIndex] = position;
            m_HasLastKnown[spawnPointIndex] = true;
        }

        /// <summary>Role assigned to a spawn point this frame; the vehicle view shows or hides itself accordingly.</summary>
        public TrafficRole RoleOf(int spawnPointIndex) =>
            m_Simulator != null ? m_Simulator.RoleOf(spawnPointIndex) : TrafficRole.None;

        void Awake()
        {
            if (m_Config != null) Configure(m_Config, m_Camera);
        }

        void Update()
        {
            if (m_Simulator == null || m_Camera == null || m_Config == null) return;
            m_Budget.BeginFrame();
            Collect();
            m_Simulator.Reselect(m_Camera.position, m_CandidatePositions, m_CandidateIds, m_CandidateCount);
            FullVehicleSteps = m_Budget.Take(m_Simulator.FullCount, m_Config.costPerSimulatedVehicleMs, out _);
        }

        /// <summary>Copies the near traffic spawn points into flat arrays once per frame: one registry pass, no LINQ, no boxing.</summary>
        void Collect()
        {
            Vector3 eye = m_Camera.position;
            float outer = m_Config.KinematicLeaveRadius + 40f;
            float outer2 = outer * outer;
            m_CandidateCount = 0;

            for (int i = 0; i < m_Registry.Count && m_CandidateCount < m_CandidatePositions.Length; i++)
            {
                SpawnPointData point = m_Registry[i];
                if (point.Type != SpawnType.TrafficLane) continue;
                if (i >= m_LastKnown.Length) continue;
                Vector3 position = m_HasLastKnown[i] ? m_LastKnown[i] : point.Position;
                Vector3 delta = position - eye;
                delta.y = 0f;
                if (delta.sqrMagnitude > outer2) continue;

                m_CandidatePositions[m_CandidateCount] = position;
                m_CandidateIds[m_CandidateCount] = i;
                m_CandidateCount++;
            }
        }
    }
}
