using OpenCity.AI;
using OpenCity.Character;
using OpenCity.World;
using UnityEngine;

namespace OpenCity.Bootstrap
{
    /// <summary>
    /// Traffic visuals: the catalog's car models and animated character when they are committed, primitives when they
    /// are not, ping-ponging along the generated roads and pavements and reported to the TrafficDirector so its
    /// per-frame role ranking sees real positions. The primitive path stays as the fallback, so a checkout with no art
    /// still shows traffic.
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

        /// <summary>
        /// Optional art catalog. When it has a car prefab (sedan/van/hatch/truck) every vehicle is that model; when it
        /// has the animated character every pedestrian is that rig with the idle/run clips playing. Null, or a catalog
        /// with no vehicle/character art, keeps the primitive actors.
        /// </summary>
        public ArtCatalog Catalog { get; set; }

        /// <summary>Vehicles currently animated; the HUD reports this instead of guessing from the config.</summary>
        public int CarCount => m_Cars != null ? m_Cars.Length : 0;

        /// <summary>Pedestrians currently animated.</summary>
        public int PedestrianCount => m_Pedestrians != null ? m_Pedestrians.Length : 0;

        /// <summary>Vehicles drawn with a catalog model rather than a cube; 0 is the primitive fallback in use.</summary>
        public int ArtCarCount { get; private set; }

        /// <summary>Pedestrians drawn with the catalog character rather than a capsule.</summary>
        public int ArtPedestrianCount { get; private set; }

        /// <summary>Pedestrians with a <see cref="CharacterClipPlayer"/> playing the walk clip.</summary>
        public int AnimatedPedestrians { get; private set; }

        static readonly Color[] CarPaints =
        {
            new Color(0.72f, 0.26f, 0.20f), // red, the car the greybox already showed
            new Color(0.20f, 0.34f, 0.62f),
            new Color(0.85f, 0.83f, 0.78f),
            new Color(0.22f, 0.52f, 0.32f),
            new Color(0.12f, 0.12f, 0.14f)
        };

        static readonly Color[] PedestrianTints =
        {
            new Color(0.20f, 0.30f, 0.55f),
            new Color(0.62f, 0.55f, 0.48f),
            new Color(0.38f, 0.42f, 0.30f)
        };

        /// <summary>Builds the actors along the layout's roads and registers their spawn points with the director.</summary>
        public void Configure(TrafficDirector director, CityLayout layout, float cellSize, Vector3 origin)
        {
            m_Director = director;
            m_CellSize = cellSize;
            ArtCarCount = 0;
            ArtPedestrianCount = 0;
            AnimatedPedestrians = 0;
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
                : MakeMaterial(shader, "TrafficCar", CarPaints[0]);
            Material pedMaterial = PedestrianMaterial != null
                ? PedestrianMaterial
                : MakeMaterial(shader, "TrafficPedestrian", PedestrianTints[0]);

            // A catalog model has its pivot at the base of the body, so it sits on the tarmac; a primitive cube is
            // centred and has to be lifted half its height.
            float carY = 0.02f;
            float pedY = 0f;

            m_Cars = new Transform[m_CarCount];
            m_CarFrom = new Vector3[m_CarCount];
            m_CarTo = new Vector3[m_CarCount];
            m_CarPhase = new float[m_CarCount];

            for (int i = 0; i < m_CarCount; i++)
            {
                CityRoad road = layout.Roads[i % layout.RoadCount];
                float lane = road.LaneOffset(3.2f) * ((i & 1) == 0 ? 1f : -1f);
                float laneY = carY;
                GameObject car = Catalog != null
                    ? Catalog.CreateCar(transform, CarPaints[i % CarPaints.Length], i)
                    : null;
                if (car == null)
                {
                    laneY = 0.55f;
                    car = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    car.transform.SetParent(transform, false);
                    car.transform.localScale = new Vector3(1.7f, 1.1f, 4.1f);
                    DestroySafely(car.GetComponent<Collider>());
                    ApplyMaterial(car, carMaterial);
                }
                else
                {
                    ArtCarCount++;
                }

                car.name = "TrafficCar" + i;
                m_CarFrom[i] = road.AlongX
                    ? new Vector3(2f, laneY, road.Centre + lane)
                    : new Vector3(road.Centre + lane, laneY, 2f);
                m_CarTo[i] = road.AlongX
                    ? new Vector3(cellSize - 2f, laneY, road.Centre + lane)
                    : new Vector3(road.Centre + lane, laneY, cellSize - 2f);
                m_CarPhase[i] = (i * 0.137f) % 1f;
                // Place the actor on its lane now, so the first frame does not show the whole fleet stacked at origin.
                car.transform.localPosition = Vector3.Lerp(m_CarFrom[i], m_CarTo[i], Mathf.PingPong(m_CarPhase[i] * 2f, 1f));
                car.transform.localRotation = Quaternion.LookRotation(m_CarTo[i] - m_CarFrom[i], Vector3.up);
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

                GameObject pedestrian = Catalog != null
                    ? Catalog.CreateCharacter(transform, PedestrianTints[i % PedestrianTints.Length])
                    : null;
                if (pedestrian == null)
                {
                    pedestrian = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                    pedestrian.transform.SetParent(transform, false);
                    pedestrian.transform.localScale = new Vector3(0.4f, 0.9f, 0.4f);
                    DestroySafely(pedestrian.GetComponent<Collider>());
                    ApplyMaterial(pedestrian, pedMaterial);
                }
                else
                {
                    ArtPedestrianCount++;
                    AttachWalk(pedestrian);
                }

                pedestrian.name = "Pedestrian" + i;
                m_PedFrom[i] = road.AlongX
                    ? new Vector3(3f, pedY, road.Centre + pavement * side)
                    : new Vector3(road.Centre + pavement * side, pedY, 3f);
                m_PedTo[i] = road.AlongX
                    ? new Vector3(cellSize - 3f, pedY, road.Centre + pavement * side)
                    : new Vector3(road.Centre + pavement * side, pedY, cellSize - 3f);
                m_PedPhase[i] = (i * 0.071f) % 1f;
                pedestrian.transform.localPosition = Vector3.Lerp(m_PedFrom[i], m_PedTo[i], Mathf.PingPong(m_PedPhase[i] * 2f, 1f));
                pedestrian.transform.localRotation = Quaternion.LookRotation(m_PedTo[i] - m_PedFrom[i], Vector3.up);
                m_Pedestrians[i] = pedestrian.transform;

                if (director != null)
                {
                    director.Registry.Add(new SpawnPointData(m_PedFrom[i], 0f, SpawnType.Pedestrian));
                }
            }
        }

        /// <summary>
        /// Gives a spawned character the idle/run clips. This is what turns a bind-pose model standing on the pavement
        /// into a walking pedestrian: the player is driven at 85% of the run clip instead of reading a motor it does
        /// not have.
        /// </summary>
        void AttachWalk(GameObject pedestrian)
        {
            if (Catalog == null || pedestrian == null) return;
            if (Catalog.IdleClip == null && Catalog.RunClip == null) return;

            Animator animator = pedestrian.GetComponentInChildren<Animator>(true);
            if (animator == null) return;
            if (animator.GetComponent<CharacterClipPlayer>() != null) return; // a rebind must not stack players

            CharacterClipPlayer player = animator.gameObject.AddComponent<CharacterClipPlayer>();
            if (player == null) return;

            player.Configure(Catalog.IdleClip, Catalog.RunClip, null);
            player.DriveAt(0.85f);
            AnimatedPedestrians++;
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
                pedestrian.localRotation = Quaternion.LookRotation(m_PedTo[i] - m_PedFrom[i], Vector3.up);
            }
        }

        /// <summary>Destroy differs between play mode and edit mode; EditMode tests must not log "Destroy may not be called".</summary>
        static void DestroySafely(Object target)
        {
            if (target == null) return;
            if (Application.isPlaying) Destroy(target);
            else DestroyImmediate(target);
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
