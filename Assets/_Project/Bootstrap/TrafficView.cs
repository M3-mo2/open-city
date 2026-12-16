using OpenCity.AI;
using OpenCity.World;
using UnityEngine;

namespace OpenCity.Bootstrap
{
    /// <summary>
    /// Placeholder traffic visuals for the first playable: boxes ping-ponging along the generated roads and pavements, reported to the
    /// TrafficDirector so its per-frame role ranking sees real positions. Real vehicles arrive with the AI view layer.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class TrafficView : MonoBehaviour
    {
        [Tooltip("Vehicles shown and registered with the director; matches AIConfig.maxSimulatedVehicles.")]
        [SerializeField] int m_CarCount = 8;

        [Tooltip("Pedestrians shown on the pavements; matches AIConfig.maxPedestrians.")]
        [SerializeField] int m_PedestrianCount = 24;

        [Tooltip("Kinematic placeholder speed along a lane, m/s.")]
        [SerializeField] float m_CarSpeed = 8f;

        [Tooltip("Placeholder walking speed, m/s.")]
        [SerializeField] float m_PedestrianSpeed = 1.3f;

        TrafficDirector m_Director;
        Transform[] m_Cars;
        Transform[] m_Pedestrians;
        Vector3[] m_CarFrom;
        Vector3[] m_CarTo;
        float[] m_CarPhase;
        Vector3[] m_PedFrom;
        Vector3[] m_PedTo;
        float[] m_PedPhase;
        float m_CellSize;

        /// <summary>Material shipped in the build for cars; a runtime Shader.Find inside a WebGL player returns
        /// null once the shader is stripped, which is what turned every actor magenta.</summary>
        public Material CarMaterial;

        /// <summary>Material shipped in the build for pedestrians; see <see cref="CarMaterial"/>.</summary>
        public Material PedestrianMaterial;

        /// <summary>Vehicles currently animated; the HUD reports this instead of guessing from the config.</summary>
        public int CarCount => m_Cars != null ? m_Cars.Length : 0;

        /// <summary>Pedestrians currently animated.</summary>
        public int PedestrianCount => m_Pedestrians != null ? m_Pedestrians.Length : 0;

        /// <summary>Builds the placeholder actors along the layout's roads and registers their spawn points with the director.</summary>
        public void Configure(TrafficDirector director, CityLayout layout, float cellSize, Vector3 origin)
        {
            m_Director = director;
            m_CellSize = cellSize;
            if (layout == null || layout.RoadCount == 0) return;

            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");
            if (shader == null && (CarMaterial == null || PedestrianMaterial == null))
            {
                // Same stripped-shader build as CityBuilder: no material, so no actors and no per-actor throw.
                CityBuilder.ReportMissingShader();
                return;
            }

            Material carMaterial = CarMaterial != null
                ? CarMaterial
                : MakeMaterial(shader, "TrafficCar", new Color(0.72f, 0.26f, 0.20f));
            Material pedMaterial = PedestrianMaterial != null
                ? PedestrianMaterial
                : MakeMaterial(shader, "TrafficPedestrian", new Color(0.20f, 0.30f, 0.55f));

            m_Cars = new Transform[m_CarCount];
            m_CarFrom = new Vector3[m_CarCount];
            m_CarTo = new Vector3[m_CarCount];
            m_CarPhase = new float[m_CarCount];

            for (int i = 0; i < m_CarCount; i++)
            {
                CityRoad road = layout.Roads[i % layout.RoadCount];
                float lane = road.LaneOffset(3.2f) * ((i & 1) == 0 ? 1f : -1f);
                m_CarFrom[i] = road.AlongX
                    ? new Vector3(2f, 0.55f, road.Centre + lane)
                    : new Vector3(road.Centre + lane, 0.55f, 2f);
                m_CarTo[i] = road.AlongX
                    ? new Vector3(cellSize - 2f, 0.55f, road.Centre + lane)
                    : new Vector3(road.Centre + lane, 0.55f, cellSize - 2f);
                m_CarPhase[i] = (i * 0.137f) % 1f;

                GameObject car = GameObject.CreatePrimitive(PrimitiveType.Cube);
                car.name = "TrafficCar" + i;
                car.transform.SetParent(transform, false);
                car.transform.localScale = new Vector3(1.7f, 1.1f, 4.1f);
                Destroy(car.GetComponent<Collider>());
                ApplyMaterial(car, carMaterial);
                m_Cars[i] = car.transform;

                if (director != null)
                {
                    director.Registry.Add(new SpawnPointData(m_CarFrom[i] + origin, road.AlongX ? 90f : 0f, SpawnType.TrafficLane));
                }
            }

            m_Pedestrians = new Transform[m_PedestrianCount];
            m_PedFrom = new Vector3[m_PedestrianCount];
            m_PedTo = new Vector3[m_PedestrianCount];
            m_PedPhase = new float[m_PedestrianCount];

            for (int i = 0; i < m_PedestrianCount; i++)
            {
                CityRoad road = layout.Roads[i % layout.RoadCount];
                float pavement = road.Width * 0.5f + 2f;
                float side = (i & 2) == 0 ? 1f : -1f;
                m_PedFrom[i] = road.AlongX
                    ? new Vector3(3f, 0.05f, road.Centre + pavement * side)
                    : new Vector3(road.Centre + pavement * side, 0.05f, 3f);
                m_PedTo[i] = road.AlongX
                    ? new Vector3(cellSize - 3f, 0.05f, road.Centre + pavement * side)
                    : new Vector3(road.Centre + pavement * side, 0.05f, cellSize - 3f);
                m_PedPhase[i] = (i * 0.071f) % 1f;

                GameObject pedestrian = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                pedestrian.name = "Pedestrian" + i;
                pedestrian.transform.SetParent(transform, false);
                pedestrian.transform.localScale = new Vector3(0.4f, 0.9f, 0.4f);
                Destroy(pedestrian.GetComponent<Collider>());
                ApplyMaterial(pedestrian, pedMaterial);
                m_Pedestrians[i] = pedestrian.transform;

                if (director != null)
                {
                    director.Registry.Add(new SpawnPointData(m_PedFrom[i], 0f, SpawnType.Pedestrian));
                }
            }
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f || m_Cars == null) return;

            for (int i = 0; i < m_Cars.Length; i++)
            {
                Transform car = m_Cars[i];
                if (car == null) continue;

                m_CarPhase[i] += (m_CarSpeed / Mathf.Max(1f, m_CellSize)) * dt;
                float t = Mathf.PingPong(m_CarPhase[i] * 2f, 1f);
                car.localPosition = Vector3.Lerp(m_CarFrom[i], m_CarTo[i], t);
                car.localRotation = Quaternion.LookRotation(m_CarTo[i] - m_CarFrom[i], Vector3.up);

                if (m_Director != null) m_Director.SetVehiclePosition(i, car.position);
            }

            for (int i = 0; i < m_Pedestrians.Length; i++)
            {
                Transform pedestrian = m_Pedestrians[i];
                if (pedestrian == null) continue;

                m_PedPhase[i] += (m_PedestrianSpeed / Mathf.Max(1f, m_CellSize)) * dt;
                float t = Mathf.PingPong(m_PedPhase[i] * 2f, 1f);
                pedestrian.localPosition = Vector3.Lerp(m_PedFrom[i], m_PedTo[i], t);
            }
        }

        static Material MakeMaterial(Shader shader, string name, Color colour)
        {
            var material = new Material(shader) { name = name };
            material.color = colour;
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", colour);
            return material;
        }

        static void ApplyMaterial(GameObject target, Material material)
        {
            var renderer = target.GetComponent<MeshRenderer>();
            if (renderer != null) renderer.sharedMaterial = material;
        }
    }
}
