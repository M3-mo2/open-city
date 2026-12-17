using OpenCity.AI;
using OpenCity.Character;
using OpenCity.Core;
using OpenCity.Presentation;
using OpenCity.UI;
using OpenCity.Vehicle;
using OpenCity.World;
using UnityEngine;
using UnityEngine.Rendering;

namespace OpenCity.Bootstrap
{
    /// <summary>
    /// Boots the first playable from one empty GameObject: configs, procedural city streaming, the walking player, one drivable car, both
    /// cameras, placeholder traffic and the HUD — and fails with one clear error instead of half a scene.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class GameBootstrap : MonoBehaviour
    {
        [Header("Configs (empty = runtime defaults)")]
        [SerializeField] WorldConfig m_WorldConfig;
        [SerializeField] CityLayoutConfig m_CityLayout;
        [SerializeField] ModularFacadePalette m_FacadePalette;
        [SerializeField] VehicleConfig m_VehicleConfig;
        [SerializeField] LocomotionConfig m_LocomotionConfig;
        [SerializeField] AIConfig m_AIConfig;

        [Header("Scene")]
        [Tooltip("Directional light the day cycle drives; found at Awake when empty.")]
        [SerializeField] Light m_Sun;

        [Tooltip("Gradient skybox material the atmosphere animates; empty means RenderSettings.skybox.")]
        [SerializeField] Material m_SkyMaterial;

        [Tooltip("World seed shared by every cell; the same seed always produces the same city.")]
        [SerializeField] int m_Seed = 1337;

        [Tooltip("Spawn the placeholder cars and pedestrians so the AI director has something to rank.")]
        [SerializeField] bool m_SpawnTraffic = true;

        [Tooltip("Vehicles shown and handed to the AI director.")]
        [SerializeField] int m_CarCount = 8;

        [Tooltip("Pedestrians shown on the pavements.")]
        [SerializeField] int m_PedestrianCount = 24;

        static readonly Vector3 PlayerSpawnOffset = new Vector3(0f, 1.2f, -6f);
        static readonly Vector3 CarSpawnOffset = new Vector3(0f, 0.9f, 9f);
        static readonly Color CharacterTint = new Color(0.62f, 0.55f, 0.48f);
        static readonly Color CarTint = new Color(0.72f, 0.16f, 0.14f);

        /// <summary>Bottom of the car's placeholder box; the downloaded body is put on the same line, so the collider matches.</summary>
        const float CarVisualBaseY = 0.175f;

        WorldClock m_Clock;
        bool m_Probe;
        bool m_NoPost;
        bool m_NoAtmosphere;
        bool m_NoArt;
        bool m_NoQuality;
        bool m_Bright;
        float m_Eye;
        bool m_NoShadow;
        float m_ProbeTimer;

        CityBuilder m_City;
        PlayerRig m_Rig;
        TrafficDirector m_Traffic;
        BootstrapTelemetry m_Telemetry;
        QualityApplier m_Quality;

        /// <summary>City builder the bootstrap created; null when boot failed.</summary>
        public CityBuilder City => m_City;

        /// <summary>Live quality controller (URL query, prefs, F2); null when boot failed.</summary>
        public QualityApplier Quality => m_Quality;

        /// <summary>True once the whole scene was wired and the player is live.</summary>
        public bool Booted { get; private set; }

        void Awake()
        {
            if (TryBoot(out string reason)) return;
            Debug.LogError("[GameBootstrap] " + reason, this);
            enabled = false;
        }

        void Update()
        {
            if (!Booted) return;
            GameEvents.Tick(Time.deltaTime);
            TickProbe();
        }

        /// <summary>
        /// With ?debug=1 the scene writes its state to the browser console once a second. The WebGL player cannot be
        /// inspected from a screenshot alone, and a headless browser here loses the context on heavy frames, so the
        /// numbers (resident chunks, camera height, tier, boot reason) are the only reliable signal.
        /// </summary>
        void TickProbe()
        {
            if (m_Bright) EnforceBrightLighting();
            if (m_Eye > 0f) ApplyEye();
            if (m_NoShadow)
            {
                QualitySettings.shadows = ShadowQuality.Disable;
                if (m_Sun != null) m_Sun.shadows = LightShadows.None;
            }
            if (!m_Probe) return;
            m_ProbeTimer -= Time.deltaTime;
            if (m_ProbeTimer > 0f) return;
            m_ProbeTimer = 1f;

            Camera cam = Camera.main;
            Vector3 p = cam != null ? cam.transform.position : Vector3.zero;
            Debug.Log(string.Concat(
                "[probe] t=", Time.timeSinceLevelLoad.ToString("F1"),
                " chunks=", m_City != null ? m_City.ResidentChunks : -1,
                " cam=(", p.x.ToString("F1"), ",", p.y.ToString("F1"), ",", p.z.ToString("F1"), ")",
                " look=", cam != null ? cam.transform.forward.y.ToString("F2") : "n/a",
                " rend=", FindObjectsByType<Renderer>(FindObjectsSortMode.None).Length,
                " sunI=", m_Sun != null ? m_Sun.intensity.ToString("F2") : "null",
                " sunE=", m_Sun != null ? m_Sun.transform.eulerAngles.x.ToString("F0") : "-",
                " fog=", RenderSettings.fogDensity.ToString("F5"),
                " amb=", RenderSettings.ambientIntensity.ToString("F2"),
                " sky=", RenderSettings.skybox != null ? RenderSettings.skybox.shader.name : "null",
                " hit=", RayProbe(cam),
                " clear=", cam != null ? cam.clearFlags.ToString() : "-",
                " near=", NearestRendererDistance(p).ToString("F1"),
                " within50=", CountRenderersWithin(p, 50f),
                " tier=", QualityPreference.Resolve(),
                " eye=", m_Eye.ToString("F0"),
                " shadow=", m_Sun != null ? m_Sun.shadows.ToString() : "-",
                " tex=", ArtCatalog.ForcePlainMaterials ? "off" : "on",
                " flags=", (m_NoPost ? "nopost " : ""), (m_NoAtmosphere ? "noatm " : ""), (m_NoArt ? "noart " : ""), (m_NoQuality ? "noquality " : ""), (m_Bright ? "bright " : ""), 
                " sunc=", m_Sun != null ? ColorText(m_Sun.color) : "-",
                " ambl=", ColorText(RenderSettings.ambientLight),
                " zenith=", SkyColour("_ZenithColour", "_ZenithColor"),
                " hz=", SkyColour("_HorizonColour", "_HorizonColor"),
                " big=", DescribeLargest(),
                " cams=", DescribeCameras()));
        }

        /// <summary>The three largest renderers by volume: an object that encloses the camera explains a frame that is
        /// a single flat colour far better than any lighting value.</summary>
        static string DescribeLargest()
        {
            Renderer[] all = FindObjectsByType<Renderer>(FindObjectsSortMode.None);
            System.Array.Sort(all, (a, b) => b.bounds.size.sqrMagnitude.CompareTo(a.bounds.size.sqrMagnitude));
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < all.Length && i < 3; i++)
            {
                Vector3 s2 = all[i].bounds.size;
                sb.Append(all[i].name).Append('(').Append(s2.x.ToString("F1")).Append('x')
                  .Append(s2.y.ToString("F1")).Append('x').Append(s2.z.ToString("F1")).Append(')');
                if (i < 2 && i < all.Length - 1) sb.Append(' ');
            }

            return sb.Length == 0 ? "none" : sb.ToString();
        }

        /// <summary>
        /// Ground truth for the colour pipeline, re-asserted every frame because the atmosphere controller writes the
        /// same values each tick. If the scene is still dark with an enabled white sun and flat bright ambient, the
        /// fault is in the materials, not in the palette.
        /// </summary>
        void EnforceBrightLighting()
        {
            if (m_Sun != null)
            {
                m_Sun.enabled = true;
                m_Sun.color = Color.white;
                m_Sun.intensity = 1.6f;
                m_Sun.shadows = LightShadows.None;
                m_Sun.cullingMask = ~0;
                RenderSettings.sun = m_Sun;
            }

            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.55f, 0.58f, 0.62f);
            RenderSettings.fog = false;

            Material sky = RenderSettings.skybox;
            if (sky == null) return;
            if (sky.HasProperty("_ZenithColour")) sky.SetColor("_ZenithColour", new Color(0.25f, 0.45f, 0.75f));
            if (sky.HasProperty("_HorizonColour")) sky.SetColor("_HorizonColour", new Color(0.70f, 0.80f, 0.92f));
            if (sky.HasProperty("_ZenithColor")) sky.SetColor("_ZenithColor", new Color(0.25f, 0.45f, 0.75f));
            if (sky.HasProperty("_HorizonColor")) sky.SetColor("_HorizonColor", new Color(0.70f, 0.80f, 0.92f));
        }

        static string ColorText(Color c)
        {
            return c.r.ToString("F2") + "/" + c.g.ToString("F2") + "/" + c.b.ToString("F2");
        }

        static string SkyColour(string a, string b)
        {
            Material sky = RenderSettings.skybox;
            if (sky == null) return "nosky";
            if (sky.HasProperty(a)) return ColorText(sky.GetColor(a));
            if (sky.HasProperty(b)) return ColorText(sky.GetColor(b));
            return "?";
        }

        /// <summary>Every camera that could be drawing: a second enabled camera with a higher depth clears the
        /// frame on top of the first one, which looks exactly like "nothing is being rendered".</summary>
        static string DescribeCameras()
        {
            Camera[] all = Camera.allCameras;
            var sb = new System.Text.StringBuilder();
            sb.Append(all.Length).Append('[');
            for (int i = 0; i < all.Length; i++)
            {
                Camera c = all[i];
                sb.Append(c.name).Append(':').Append(c.depth.ToString("F0"))
                  .Append(c.enabled ? "on" : "off").Append('@')
                  .Append(c.transform.position.x.ToString("F0")).Append(',')
                  .Append(c.transform.position.z.ToString("F0"));
                if (i < all.Length - 1) sb.Append(' ');
            }

            return sb.Append(']').ToString();
        }

        /// <summary>What the camera is actually aimed at, so "uniform frame" can be told apart from "nothing in
        /// front of the lens".</summary>
        static string RayProbe(Camera cam)
        {
            if (cam == null) return "-";
            Ray ray = new Ray(cam.transform.position, cam.transform.forward);
            if (!Physics.Raycast(ray, out RaycastHit hit, 200f)) return "miss";
            if (hit.collider == null) return "hit?";
            var rend = hit.collider.GetComponentInChildren<Renderer>();
            Material mat = rend != null ? rend.sharedMaterial : null;
            string desc = mat != null ? mat.shader.name + "/" + mat.name : "nomat";
            Color baseColour = Color.white;
            if (mat != null && mat.HasProperty("_BaseColor")) baseColour = mat.GetColor("_BaseColor");
            return hit.collider.name + "@" + hit.distance.ToString("F1") + "(" + desc + ",bc=" +
                   baseColour.r.ToString("F2") + "/" + baseColour.g.ToString("F2") + "/" + baseColour.b.ToString("F2") + ")";
        }

        /// <summary>Distance from a point to the closest renderer bounds; separates "nothing was built" from
        /// "everything was built two kilometres away", which a flat screenshot cannot tell apart.</summary>
        static float NearestRendererDistance(Vector3 point)
        {
            Renderer[] all = FindObjectsByType<Renderer>(FindObjectsSortMode.None);
            float best = float.MaxValue;
            for (int i = 0; i < all.Length; i++)
            {
                float d = Vector3.Distance(point, all[i].bounds.center) - all[i].bounds.extents.magnitude;
                if (d < best) best = d;
            }
            return best == float.MaxValue ? -1f : Mathf.Max(0f, best);
        }

        static int CountRenderersWithin(Vector3 point, float radius)
        {
            Renderer[] all = FindObjectsByType<Renderer>(FindObjectsSortMode.None);
            int n = 0;
            for (int i = 0; i < all.Length; i++)
            {
                if ((all[i].bounds.center - point).sqrMagnitude <= radius * radius) n++;
            }

            return n;
        }

        /// <summary>Builds the scene graph; returns false with a single human-readable reason when a required piece is missing.</summary>
        bool TryBoot(out string reason)
        {
            reason = null;
            string url = System.Uri.UnescapeDataString(Application.absoluteURL ?? string.Empty);
            m_Probe = url.Contains("debug=1");
            m_NoPost = url.Contains("nopost=1");
            m_NoAtmosphere = url.Contains("noatm=1");
            m_NoArt = url.Contains("noart=1");
            m_NoQuality = url.Contains("noquality=1");
            m_Bright = url.Contains("bright=1");
            m_Eye = ParseFloat(url, "eye=");
            m_NoShadow = url.Contains("noshadow=1");
            ArtCatalog.ForcePlainMaterials = url.Contains("plainmat=1");

            if (m_WorldConfig == null)
            {
                m_WorldConfig = ScriptableObject.CreateInstance<WorldConfig>();
                m_WorldConfig.hideFlags = HideFlags.DontSave;
            }

            if (m_CityLayout == null)
            {
                m_CityLayout = ScriptableObject.CreateInstance<CityLayoutConfig>();
                m_CityLayout.hideFlags = HideFlags.DontSave;
                m_CityLayout.cellSize = m_WorldConfig.chunkSize;
            }
            else if (!Mathf.Approximately(m_CityLayout.cellSize, m_WorldConfig.chunkSize))
            {
                Debug.LogWarning("[GameBootstrap] CityLayoutConfig.cellSize differs from WorldConfig.chunkSize; roads will not meet at the seams.", this);
            }

            if (m_VehicleConfig == null) m_VehicleConfig = ScriptableObject.CreateInstance<VehicleConfig>();
            if (m_LocomotionConfig == null) m_LocomotionConfig = ScriptableObject.CreateInstance<LocomotionConfig>();
            if (m_AIConfig == null) m_AIConfig = ScriptableObject.CreateInstance<AIConfig>();

            if (m_Sun == null) m_Sun = FindDirectionalLight();
            if (m_Sun == null)
            {
                reason = "no Directional Light in the scene. Dev.unity ships one; re-add it or assign the Sun field.";
                return false;
            }

            Services.Clear();
            m_Clock = new WorldClock();
            Services.Register(m_Clock);

            var dayCycle = m_Sun.GetComponent<TimeOfDay>();
            if (dayCycle == null) dayCycle = m_Sun.gameObject.AddComponent<TimeOfDay>();
            SerializedBinder.TrySet(dayCycle, "m_Config", m_WorldConfig);
            SerializedBinder.TrySet(dayCycle, "m_Sun", m_Sun);
            dayCycle.Bind(m_Clock);

            // Air and sky follow the same clock as the sun, so fog, sky gradient and light cannot disagree.
            if (!m_NoAtmosphere)
            {
                var atmosphere = m_Sun.GetComponent<AtmosphereController>();
                if (atmosphere == null) atmosphere = m_Sun.gameObject.AddComponent<AtmosphereController>();
                atmosphere.Bind(dayCycle, m_SkyMaterial != null ? m_SkyMaterial : RenderSettings.skybox, m_Sun);
            }

            // One global volume for the whole scene; created with a code-built profile when the scene ships none.
            Volume volume = m_NoPost ? null : CameraLook.EnsureVolume();

            // The quality tier owns every rendering and streaming budget from here on. It is applied before the first
            // chunk is built, so the residency ring, the shadow map and the texture mips the player gets are the tier's
            // and not the authored asset's - which is the whole point on a software renderer.
            m_Quality = new QualityApplier(UrpQualityTarget.Create(m_WorldConfig, volume), new PlayerPrefsQualityStore());
            if (!m_NoQuality) m_Quality.ApplyFromUrl(Application.absoluteURL);
            Services.Register<IQualityControl>(m_Quality);

            ChunkCoord centreCell = new ChunkCoord(m_WorldConfig.chunksPerAxis / 2, m_WorldConfig.chunksPerAxis / 2);
            Vector3 spawn = new Vector3((centreCell.X + 0.5f) * m_WorldConfig.chunkSize, 0f, (centreCell.Z + 0.5f) * m_WorldConfig.chunkSize);

            Camera walkCamera = CreateWalkCamera();
            Camera chaseCamera = CreateChaseCamera();

            // One catalog for the whole boot: every Resources.Load happens here, once, and never again in a frame.
            ArtCatalog art = m_NoArt ? null : ArtCatalog.Current;
            m_FacadePalette = ModularFacadePalette.FromCatalog(m_FacadePalette, art);

            Transform playerRoot = CreatePlayer(spawn, walkCamera, art, out CharacterMotor motor, out CharacterController controller, out Transform characterRoot);
            Transform carRoot = CreateCar(spawn + CarSpawnOffset, art, out VehicleController vehicle);

            SerializedBinder.TrySet(motor, "_config", m_LocomotionConfig);
            SerializedBinder.TrySet(motor, "_cameraTransform", walkCamera.transform);

            var chaseRig = chaseCamera.GetComponent<VehicleCameraRig>();
            if (chaseRig != null)
            {
                SerializedBinder.TrySet(chaseRig, "config", m_VehicleConfig);
                SerializedBinder.TrySet(chaseRig, "target", carRoot);
            }

            m_City = CreateCity(playerRoot, art);
            if (m_City == null)
            {
                reason = "city builder could not be created (missing WorldConfig or CityLayoutConfig).";
                return false;
            }

            m_Rig = playerRoot.gameObject.AddComponent<PlayerRig>();
            m_Rig.Configure(motor, controller, characterRoot, vehicle, carRoot, walkCamera, chaseCamera, m_City);

            m_Traffic = CreateTraffic(walkCamera, spawn, centreCell, art);
            CreateHud();

            m_Telemetry = new BootstrapTelemetry { Rig = m_Rig, City = m_City, Director = m_Traffic, View = m_Traffic != null ? m_Traffic.GetComponent<TrafficView>() : null };
            Services.Register<ITelemetrySource>(m_Telemetry);

            playerRoot.gameObject.SetActive(true);
            m_City.gameObject.SetActive(true);
            if (m_Traffic != null) m_Traffic.gameObject.SetActive(true);

            Booted = true;
            return true;
        }

        static Light FindDirectionalLight()
        {
            Light[] lights = Object.FindObjectsByType<Light>(FindObjectsSortMode.None);
            for (int i = 0; i < lights.Length; i++)
            {
                if (lights[i].type == LightType.Directional) return lights[i];
            }

            return null;
        }

        Camera CreateWalkCamera()
        {
            var go = new GameObject("WalkCamera");
            var camera = go.AddComponent<Camera>();
            camera.fieldOfView = 62f;
            camera.nearClipPlane = 0.08f;
            camera.farClipPlane = 1500f;
            camera.depth = 0f;
            go.tag = "MainCamera";
            go.AddComponent<AudioListener>();
            CameraLook.Wire(camera);
            return camera;
        }

        Camera CreateChaseCamera()
        {
            var go = new GameObject("ChaseCamera");
            var camera = go.AddComponent<Camera>();
            camera.fieldOfView = 60f;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 1500f;
            camera.depth = 1f;
            go.AddComponent<VehicleCameraRig>();
            CameraLook.Wire(camera);
            camera.enabled = false;
            return camera;
        }

        /// <summary>Player root stays active while driving, so the rig can always read [E]; the character lives on a child that gets parked.</summary>
        /// <summary>
        /// Paints a placeholder primitive with a material that is actually in the build. A primitive left alone
        /// renders with the engine default, which is the magenta "missing material" look in a stripped player.
        /// </summary>
        static Material PickPalette(Material[] palette, int index)
        {
            if (palette == null || palette.Length == 0) return null;
            return palette[Mathf.Clamp(index, 0, palette.Length - 1)];
        }

        void ApplyPlaceholderMaterial(GameObject target, int paletteIndex)
        {
            if (target == null || m_CityLayout == null) return;
            Material[] palette = m_CityLayout.palette;
            if (palette == null || palette.Length == 0) return;

            int index = Mathf.Clamp(paletteIndex, 0, palette.Length - 1);
            Material material = palette[index];
            if (material == null) return;

            var renderer = target.GetComponent<MeshRenderer>();
            if (renderer != null) renderer.sharedMaterial = material;
        }

        Transform CreatePlayer(Vector3 spawn, Camera walkCamera, ArtCatalog art, out CharacterMotor motor, out CharacterController controller, out Transform characterRoot)
        {
            var root = new GameObject("Player");
            root.SetActive(false);
            root.transform.position = spawn + PlayerSpawnOffset;
            root.transform.rotation = Quaternion.identity;

            var character = new GameObject("Character");
            character.transform.SetParent(root.transform, false);
            character.SetActive(false);

            controller = character.AddComponent<CharacterController>();
            controller.height = 1.8f;
            controller.radius = 0.35f;
            controller.center = new Vector3(0f, 0.9f, 0f);
            controller.stepOffset = 0.35f;

            motor = character.AddComponent<CharacterMotor>();

            // Real character when the pack is committed; the capsule is the fallback, so a checkout with no art still walks.
            GameObject model = art != null ? art.CreateCharacter(character.transform, CharacterTint) : null;
            if (model != null)
            {
                Animator rig = model.GetComponentInChildren<Animator>();
                if (rig != null && (art.IdleClip != null || art.RunClip != null))
                {
                    CharacterClipPlayer clips = rig.gameObject.AddComponent<CharacterClipPlayer>();
                    clips.Configure(art.IdleClip, art.RunClip, motor);
                }
            }
            else
            {
                GameObject visual = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                visual.name = "CharacterVisual";
                visual.transform.SetParent(character.transform, false);
                visual.transform.localScale = new Vector3(0.7f, 0.9f, 0.7f);
                visual.transform.localPosition = new Vector3(0f, 0.9f, 0f);
                Object.Destroy(visual.GetComponent<Collider>());
                ApplyPlaceholderMaterial(visual, 0);
            }

            character.SetActive(true);
            characterRoot = character.transform;
            return root.transform;
        }

        Transform CreateCar(Vector3 position, ArtCatalog art, out VehicleController vehicle)
        {
            var root = new GameObject("Car");
            root.SetActive(false);
            root.transform.position = position;
            root.transform.rotation = Quaternion.identity;

            var body = root.AddComponent<Rigidbody>();
            body.mass = m_VehicleConfig != null ? m_VehicleConfig.mass : 1280f;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode.Continuous;

            var box = root.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, 0.62f, 0f);
            box.size = new Vector3(1.85f, 1.2f, 4.3f);

            GameObject model = art != null ? art.CreateCar(root.transform, CarTint) : null;
            if (model != null)
            {
                model.transform.localPosition = new Vector3(0f, CarVisualBaseY, 0f);
            }
            else
            {
                GameObject visual = GameObject.CreatePrimitive(PrimitiveType.Cube);
                visual.name = "CarVisual";
                visual.transform.SetParent(root.transform, false);
                visual.transform.localScale = new Vector3(1.8f, 0.95f, 4.2f);
                visual.transform.localPosition = new Vector3(0f, 0.65f, 0f);
                Object.Destroy(visual.GetComponent<Collider>());
                ApplyPlaceholderMaterial(visual, 2);
            }

            var anchors = new Transform[VehicleController.WheelCount];
            for (int i = 0; i < anchors.Length; i++)
            {
                bool front = i < 2;
                float side = (i % 2 == 0) ? -1f : 1f;
                var anchor = new GameObject("WheelAnchor" + i);
                anchor.transform.SetParent(root.transform, false);
                anchor.transform.localPosition = new Vector3(side * m_VehicleConfig.trackWidth * 0.5f, m_VehicleConfig.wheelRadius,
                    front ? m_VehicleConfig.wheelbase * 0.5f : -m_VehicleConfig.wheelbase * 0.5f);
                anchors[i] = anchor.transform;
            }

            vehicle = root.AddComponent<VehicleController>();
            SerializedBinder.TrySet(vehicle, "wheelAnchors", anchors);
            SerializedBinder.TrySet(vehicle, "config", m_VehicleConfig);

            root.SetActive(true);
            return root.transform;
        }

        CityBuilder CreateCity(Transform focus, ArtCatalog art)
        {
            var go = new GameObject("City");
            go.SetActive(false);

            var builder = go.AddComponent<CityBuilder>();
            builder.Bind(m_WorldConfig, m_CityLayout, m_FacadePalette, focus, m_Seed, art);

            // One cell must be resident before the first frame, or the player spawns over the void.
            builder.BuildChunk(new ChunkCoord(m_WorldConfig.chunksPerAxis / 2, m_WorldConfig.chunksPerAxis / 2));
            return builder;
        }

        TrafficDirector CreateTraffic(Camera camera, Vector3 spawn, ChunkCoord centreCell, ArtCatalog art)
        {
            if (!m_SpawnTraffic) return null;

            var go = new GameObject("Traffic");
            go.SetActive(false);

            var director = go.AddComponent<TrafficDirector>();
            director.Configure(m_AIConfig, camera.transform);

            CityLayout layout = ProceduralCity.Generate(centreCell, m_Seed, m_CityLayout);
            var view = go.AddComponent<TrafficView>();
            // The catalog's cars and animated character: without this line the actors stay grey primitives even
            // though the models are committed.
            view.Catalog = art;
            if (m_CityLayout != null)
            {
                // Materials that ship inside the build; Shader.Find cannot resurrect a stripped URP shader.
                view.CarMaterial = PickPalette(m_CityLayout.palette, 2);
                view.PedestrianMaterial = m_CityLayout.propMaterials != null && m_CityLayout.propMaterials.Length > 0
                    ? m_CityLayout.propMaterials[0]
                    : PickPalette(m_CityLayout.palette, 4);
            }
            SerializedBinder.TrySet(view, "m_CarCount", m_CarCount);
            SerializedBinder.TrySet(view, "m_PedestrianCount", m_PedestrianCount);
            Vector3 origin = new Vector3(centreCell.X * m_WorldConfig.chunkSize, 0f, centreCell.Z * m_WorldConfig.chunkSize);
            view.Configure(director, layout, m_WorldConfig.chunkSize, origin);

            go.transform.position = origin;
            return director;
        }

        void CreateHud()
        {
            var go = new GameObject("HUD");
            go.AddComponent<Hud>();
        }

        /// <summary>Adapter that reads the rig, the city and the traffic view once per HUD frame; the HUD itself only sees Core types.</summary>
        sealed class BootstrapTelemetry : ITelemetrySource
        {
            public PlayerRig Rig;
            public CityBuilder City;
            public TrafficDirector Director;
            public TrafficView View;

            public PlayerTelemetry Read()
            {
                PlayerTelemetry telemetry = default;

                if (Rig != null)
                {
                    telemetry.SpeedMetersPerSecond = Rig.SpeedMetersPerSecond;
                    telemetry.Gear = Rig.Gear;
                    telemetry.Rpm = Rig.Rpm;
                    telemetry.DistanceMetres = Rig.DistanceMetres;
                    telemetry.Driving = Rig.Driving;
                }

                if (City != null)
                {
                    telemetry.ResidentChunks = City.ResidentChunks;
                    telemetry.LiveChunkMeshes = City.LiveMeshCount;
                }

                if (View != null)
                {
                    telemetry.TrafficVehicles = View.CarCount;
                    telemetry.Pedestrians = View.PedestrianCount;
                }

                return telemetry;
            }
        }

        /// <summary>Lifts the camera to ?eye= metres and tilts it down, so a scene that reads as flat from the pavement
        /// can be inspected from above - an aerial frame says immediately whether the city exists.</summary>
        void ApplyEye()
        {
            Camera cam = Camera.main;
            if (cam == null) return;

            Vector3 position = cam.transform.position;
            cam.transform.position = new Vector3(position.x, m_Eye, position.z);
            Vector3 euler = cam.transform.eulerAngles;
            cam.transform.rotation = Quaternion.Euler(38f, euler.y, 0f);
        }

        static float ParseFloat(string url, string key)
        {
            int index = url.IndexOf(key, System.StringComparison.Ordinal);
            if (index < 0) return 0f;

            int start = index + key.Length;
            int end = start;
            while (end < url.Length && (char.IsDigit(url[end]) || url[end] == '.' || url[end] == '-')) end++;
            if (end <= start) return 0f;

            float value;
            return float.TryParse(url.Substring(start, end - start), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out value) ? value : 0f;
        }
    }
}
