using System;
using System.Collections.Generic;
using UnityEngine;

namespace OpenCity.World
{
    /// <summary>
    /// Turns one generated cell into combined meshes, flat BoxColliders and a chunk root, and streams those roots in and out for the
    /// bootstrap — the mesh ledger is what makes an unload actually free memory.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CityBuilder : MonoBehaviour
    {
        sealed class BuiltChunk
        {
            public GameObject Root;
            public ChunkMeshLedger Ledger;
            public CityLayout Layout;
            public int Facades;
        }

        [Tooltip("Streaming config; the same asset WorldConfig uses. Empty means runtime defaults.")]
        [SerializeField] WorldConfig m_WorldConfig;

        [Tooltip("City look and density; empty means runtime defaults.")]
        [SerializeField] CityLayoutConfig m_LayoutConfig;

        [Tooltip("Optional modular façade art. Empty, switched off, or a band with no prefabs keeps the procedural boxes.")]
        [SerializeField] ModularFacadePalette m_FacadePalette;

        [Tooltip("Optional runtime art catalog. Empty keeps every material the config specifies, which is the shipped greybox look.")]
        [NonSerialized] ArtCatalog m_Art;

        [Tooltip("Transform the residency set is centred on; the bootstrap binds the player here.")]
        [SerializeField] Transform m_Focus;

        [Tooltip("Parent for chunk roots. Empty means this transform.")]
        [SerializeField] Transform m_ChunkRoot;

        [Tooltip("World seed; the same seed and cell always produce the same block.")]
        [SerializeField] int m_Seed = 1337;

        /// <summary>
        /// Shader lookup used by <see cref="CreateMaterials"/>; the tests replace it to replay a player where every
        /// URP shader was stripped. Put <see cref="Shader.Find"/> back when the test is done.
        /// </summary>
        public static Func<string, Shader> ShaderResolver = Shader.Find;

        static int s_MissingShaderReports;

        readonly Dictionary<int, BuiltChunk> m_Built = new Dictionary<int, BuiltChunk>(24);
        readonly List<ChunkCoord> m_Desired = new List<ChunkCoord>(9);
        readonly List<Mesh> m_BandMeshes = new List<Mesh>(6);
        readonly List<Vector3> m_Vertices = new List<Vector3>(4096);
        readonly List<Vector3> m_Normals = new List<Vector3>(4096);
        readonly List<int> m_Triangles = new List<int>(8192);
        readonly List<Vector2> m_UVs = new List<Vector2>(4096);

        ChunkGrid m_Grid;
        StreamingDirector m_Director;
        Material[] m_BuildingMaterials;
        Material[] m_FacadeMaterials;
        Material m_GroundMaterial;
        Material m_PavementMaterial;
        Material[] m_PropMaterials;
        Material m_CrosswalkMaterial;
        Material m_CurbMaterial;
        Material m_StorefrontMaterial;
        Material m_RoofMaterial;
        Mesh m_UnitCube;
        ChunkCoord m_FocusChunk;
        bool m_HasFocus;
        int m_DesiredRadius = -1;
        bool m_Initialised;
        bool m_MaterialsReady;
        bool m_ConfiguredMaterials;
        int m_LiveMeshes;
        int m_LiveFacades;

        /// <summary>Generated meshes currently held by resident chunks; drops back to 0 when the last chunk unloads.</summary>
        public int LiveMeshCount => m_LiveMeshes;

        /// <summary>Façade prefab instances currently under resident chunks; 0 whenever the palette is off, empty or unset.</summary>
        public int LiveFacadeInstances => m_LiveFacades;

        /// <summary>Optional real art (façade models and PBR surfaces); null keeps the procedural materials untouched.</summary>
        public ArtCatalog Art
        {
            get => m_Art;
            set => m_Art = value;
        }

        /// <summary>The optional façade palette; assigning null is how a build reverts to greybox boxes.</summary>
        public ModularFacadePalette FacadePalette
        {
            get => m_FacadePalette;
            set => m_FacadePalette = value;
        }

        /// <summary>True when this builder would swap boxes for façades on at least one band.</summary>
        public bool UsingModularFacades => ModularFacadePalette.IsActive(m_FacadePalette) && m_FacadePalette.HasAnyPrefabs;

        /// <summary>Process-wide generated mesh count, for the HUD and the unload test.</summary>
        public static int TotalLiveMeshes => ChunkMeshLedger.TotalLiveMeshes;

        /// <summary>Chunks currently built and activated.</summary>
        public int ResidentChunks => m_Built.Count;

        /// <summary>True once the city has materials: either the config's material assets or a resolved shader; false in a shader-stripped player.</summary>
        public bool MaterialsReady => m_MaterialsReady;

        /// <summary>How often the shader-stripped error was logged in this process; the tests pin it at one.</summary>
        public static int MissingShaderReports => s_MissingShaderReports;

        /// <summary>Seed in use, exposed so the HUD and the docs can name the city being played.</summary>
        public int Seed => m_Seed;

        /// <summary>Grid the builder streams on; null before <see cref="Bind"/> or Awake.</summary>
        public ChunkGrid Grid => m_Grid;

        /// <summary>Layout of a resident chunk, for the bootstrap's lane graph and spawn points; null when it is not resident.</summary>
        public CityLayout LayoutOf(ChunkCoord coord) =>
            m_Built.TryGetValue(coord.Id, out BuiltChunk built) ? built.Layout : null;

        /// <summary>Wires configs, seed and focus from code so the scene needs nothing but this component.</summary>
        public void Bind(WorldConfig worldConfig, CityLayoutConfig layoutConfig, Transform focus, int seed)
        {
            if (worldConfig != null) m_WorldConfig = worldConfig;
            if (layoutConfig != null) m_LayoutConfig = layoutConfig;
            if (focus != null) m_Focus = focus;
            m_Seed = seed;
            Initialise();
        }

        /// <summary>Same wiring, with the optional façade palette; an empty palette keeps today's boxes.</summary>
        public void Bind(WorldConfig worldConfig, CityLayoutConfig layoutConfig, ModularFacadePalette facadePalette,
            Transform focus, int seed)
        {
            if (facadePalette != null) m_FacadePalette = facadePalette;
            Bind(worldConfig, layoutConfig, focus, seed);
        }

        /// <summary>Full wiring: the palette for the boxes-to-models switch and the catalog for the models and PBR surfaces.</summary>
        public void Bind(WorldConfig worldConfig, CityLayoutConfig layoutConfig, ModularFacadePalette facadePalette,
            Transform focus, int seed, ArtCatalog art)
        {
            if (art != null) m_Art = art;
            Bind(worldConfig, layoutConfig, facadePalette, focus, seed);
        }

        /// <summary>Moves the streaming centre without a rebind.</summary>
        public void SetFocus(Transform focus) => m_Focus = focus;

        void Awake() => Initialise();

        void Initialise()
        {
            if (m_Initialised) return;

            if (m_WorldConfig == null)
            {
                m_WorldConfig = ScriptableObject.CreateInstance<WorldConfig>();
                m_WorldConfig.hideFlags = HideFlags.DontSave;
            }

            if (m_LayoutConfig == null)
            {
                m_LayoutConfig = ScriptableObject.CreateInstance<CityLayoutConfig>();
                m_LayoutConfig.hideFlags = HideFlags.DontSave;
            }

            if (m_ChunkRoot == null) m_ChunkRoot = transform;
            m_Grid = m_WorldConfig.BuildGrid();
            m_Director = new StreamingDirector(m_WorldConfig);
            m_UnitCube = CityMeshFactory.BuildUnitCube();
            // The asphalt shader paints its lane markings from world position, so it needs the grid this config defines.
            CityLook.PublishRoadGrid(m_LayoutConfig);
            CreateMaterials();
            m_Initialised = true;
        }

        /// <summary>One material per palette band plus asphalt, pavement and prop colours, taken from the config's material assets when it has them.</summary>
        void CreateMaterials()
        {
            if (!UseConfigMaterials()) CreateFallbackMaterials();
            AdoptArtMaterials();
        }

        /// <summary>The procedural materials: one per band plus asphalt, pavement and prop colours, all from one shader.</summary>
        void CreateFallbackMaterials()
        {
            Shader shader = ResolveLitShader();
            if (shader == null)
            {
                // Strip a player of URP and this is what you get: no shader at all, not a slow city. Report once and
                // build nothing, so the log says why instead of throwing ArgumentNullException per chunk.
                m_MaterialsReady = false;
                ReportMissingShader();
                return;
            }

            m_MaterialsReady = true;

            int bandCount = Mathf.Max(1, m_LayoutConfig.PaletteSize);
            m_BuildingMaterials = new Material[bandCount];
            for (int i = 0; i < bandCount; i++)
            {
                Color colour = m_LayoutConfig.paletteColors != null && i < m_LayoutConfig.paletteColors.Length
                    ? m_LayoutConfig.paletteColors[i]
                    : Color.gray;
                m_BuildingMaterials[i] = MakeMaterial(shader, "CityBand" + i, colour);
            }

            m_GroundMaterial = MakeMaterial(shader, "CityAsphalt", new Color(0.30f, 0.31f, 0.33f));
            m_PavementMaterial = MakeMaterial(shader, "CityPavement", new Color(0.55f, 0.55f, 0.53f));
            m_PropMaterials = new[]
            {
                MakeMaterial(shader, "CityLamp", new Color(0.20f, 0.22f, 0.24f)),
                MakeMaterial(shader, "CityFoliage", new Color(0.22f, 0.40f, 0.20f)),
                MakeMaterial(shader, "CityBench", new Color(0.42f, 0.28f, 0.18f))
            };
            m_CrosswalkMaterial = MakeMaterial(shader, "CityCrosswalk", new Color(0.82f, 0.81f, 0.76f));
            m_CurbMaterial = MakeMaterial(shader, "CityCurb", new Color(0.60f, 0.59f, 0.56f));
            m_StorefrontMaterial = MakeMaterial(shader, "CityStorefront", new Color(0.30f, 0.32f, 0.35f));
            m_RoofMaterial = MakeMaterial(shader, "CityRoof", new Color(0.44f, 0.45f, 0.46f));
        }

        /// <summary>
        /// Swaps in the catalog's art where it has some, and leaves every other slot exactly as the config or the fallback
        /// built it. Two slots are deliberately never replaced: the ground keeps <c>OpenCity/Asphalt</c> because that shader
        /// paints the lane markings the city is read by, and the band boxes keep <c>OpenCity/Facade</c> because that shader
        /// draws their windows — the PBR asphalt only stands in for the ground when no config material exists at all.
        /// Each material is created once per builder and shared by every chunk, so texture memory does not multiply.
        /// </summary>
        void AdoptArtMaterials()
        {
            if (m_Art == null || !m_MaterialsReady) return;

            Material pavement = m_Art.CreateSurfaceMaterial(SurfaceKind.Concrete, TintOf(m_PavementMaterial, new Color(0.58f, 0.58f, 0.56f)), SurfacePavementMetres);
            if (pavement != null) m_PavementMaterial = pavement;

            Material kerb = m_Art.CreateSurfaceMaterial(SurfaceKind.Concrete, TintOf(m_CurbMaterial, new Color(0.6f, 0.59f, 0.56f)), SurfaceKerbMetres);
            if (kerb != null) m_CurbMaterial = kerb;

            Material roof = m_Art.CreateSurfaceMaterial(SurfaceKind.Brick, TintOf(m_RoofMaterial, new Color(0.44f, 0.45f, 0.46f)), SurfaceRoofMetres);
            if (roof != null) m_RoofMaterial = roof;

            Material storefront = m_Art.CreateSurfaceMaterial(SurfaceKind.Glass, TintOf(m_StorefrontMaterial, new Color(0.3f, 0.32f, 0.35f)), SurfaceStorefrontMetres);
            if (storefront != null) m_StorefrontMaterial = storefront;

            if (!m_ConfiguredMaterials)
            {
                // Fallback ground only: with a config asset the ground is the lane-marking shader and must stay that.
                Material ground = m_Art.CreateSurfaceMaterial(SurfaceKind.Asphalt, TintOf(m_GroundMaterial, new Color(0.30f, 0.31f, 0.33f)), SurfaceGroundMetres);
                if (ground != null) m_GroundMaterial = ground;
            }

            int bands = m_BuildingMaterials != null ? m_BuildingMaterials.Length : 0;
            m_FacadeMaterials = bands > 0 ? new Material[bands] : null;
            for (int band = 0; band < bands; band++)
            {
                if (m_Art.FacadesForBand(band).Length == 0) continue;
                // The atlas carries the building colour; multiply it by a near-white band tint, never by the dark
                // greybox palette colour, or every textured façade comes out as the same dark box.
                m_FacadeMaterials[band] = m_Art.CreateBandMaterial(band,
                    ArtCatalog.FacadeTint(TintOf(m_BuildingMaterials[band], Color.gray)));
            }
        }

        /// <summary>
        /// The atlas material a band's façades are drawn with; null when that band has no art or no shader.
        /// Exposed so the HUD/diagnostics and the tests can prove the atlas is bound without reaching into a chunk.
        /// </summary>
        public Material FacadeMaterialFor(int band)
        {
            return m_FacadeMaterials != null && band >= 0 && band < m_FacadeMaterials.Length
                ? m_FacadeMaterials[band]
                : null;
        }

        /// <summary>Metres one tile of each surface texture covers; the generator's UVs are authored in metres.</summary>
        const float SurfaceGroundMetres = 8f;
        const float SurfacePavementMetres = 4f;
        const float SurfaceKerbMetres = 2f;
        const float SurfaceRoofMetres = 3f;
        const float SurfaceStorefrontMetres = 2.5f;

        /// <summary>A material's main colour, or the supplied fallback when the shader does not expose one.</summary>
        static Color TintOf(Material material, Color fallback)
        {
            if (material == null) return fallback;
            if (material.HasProperty("_BaseColor")) return material.GetColor("_BaseColor");
            if (material.HasProperty("_Color")) return material.color;
            return fallback;
        }

        /// <summary>
        /// Adopts the config's material assets when every slot it needs is filled. A material asset in the build drags
        /// in exactly the shader variants it uses, which is what lets URP Lit/Unlit stay out of
        /// GraphicsSettings.m_AlwaysIncludedShaders (those three entries cost 294,912 variants and hours of build time).
        /// The assets are shared, so every chunk reuses the same Material instances and nothing is allocated per chunk.
        /// </summary>
        bool UseConfigMaterials()
        {
            CityLayoutConfig config = m_LayoutConfig;
            if (config == null) return false;
            if (!HasEveryMaterial(config.palette)) return false;
            if (config.groundMaterial == null || config.pavementMaterial == null) return false;
            if (!HasEveryMaterial(config.propMaterials)) return false;

            m_BuildingMaterials = config.palette;
            m_GroundMaterial = config.groundMaterial;
            m_PavementMaterial = config.pavementMaterial;
            m_PropMaterials = config.propMaterials;
            // Detail art is optional: a config that predates it falls back to the pavement asset, which is already in the
            // build, so no new shader variant is pulled in and no renderer ever gets a null material.
            m_CrosswalkMaterial = config.crosswalkMaterial != null ? config.crosswalkMaterial : config.pavementMaterial;
            m_CurbMaterial = config.curbMaterial != null ? config.curbMaterial : config.pavementMaterial;
            m_StorefrontMaterial = config.storefrontMaterial != null ? config.storefrontMaterial : config.pavementMaterial;
            m_RoofMaterial = config.roofMaterial != null ? config.roofMaterial : config.pavementMaterial;
            m_MaterialsReady = true;
            m_ConfiguredMaterials = true;
            return true;
        }

        static bool HasEveryMaterial(Material[] materials)
        {
            if (materials == null || materials.Length == 0) return false;
            for (int i = 0; i < materials.Length; i++)
            {
                if (materials[i] == null) return false;
            }

            return true;
        }

        /// <summary>URP Lit, then URP Unlit, then the built-in Standard shader; null when the player carries none of them.</summary>
        static Shader ResolveLitShader()
        {
            Shader shader = ShaderResolver("Universal Render Pipeline/Lit");
            if (shader == null) shader = ShaderResolver("Universal Render Pipeline/Unlit");
            if (shader == null) shader = ShaderResolver("Standard");
            return shader;
        }

        /// <summary>
        /// Logs the stripped-shader failure once per process. A player built without URP as the render pipeline has no
        /// URP shader in it at all, so there is nothing to retry per chunk - one actionable error beats a log flood.
        /// </summary>
        public static void ReportMissingShader()
        {
            if (s_MissingShaderReports > 0) return;
            s_MissingShaderReports++;
            Debug.LogError("[Open City] No lit shader in this player: 'Universal Render Pipeline/Lit', " +
                "'Universal Render Pipeline/Unlit' and 'Standard' all resolved to null, so no material can be created " +
                "and the city cannot be drawn - a WebGL build in this state shows a blank screen. The player was built " +
                "without URP registered in ProjectSettings/GraphicsSettings.asset and the URP shaders were stripped; " +
                "see docs/BUILD-NOTES.md. Chunks are skipped instead of throwing per chunk.");
        }

        static Material MakeMaterial(Shader shader, string name, Color colour)
        {
            var material = new Material(shader) { name = name, enableInstancing = true };
            material.color = colour;
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", colour);
            return material;
        }

        void Update()
        {
            if (!m_Initialised || m_Focus == null) return;

            ChunkCoord focus = m_Grid.WorldToChunk(m_Focus.position);

            // The radius is re-read every frame: the quality tier rewrites WorldConfig at runtime (F2), and a new ring
            // must apply without a respawn. One int compare per frame is cheaper than a callback that can be missed.
            int radius = m_WorldConfig.residencyRadius;
            if (!m_HasFocus || focus != m_FocusChunk || radius != m_DesiredRadius)
            {
                m_FocusChunk = focus;
                m_HasFocus = true;
                m_DesiredRadius = radius;
                m_Grid.SquareNeighbourhood(focus, radius, m_Desired);
            }

            StreamingBudget budget = StreamingBudget.FromConfig(m_WorldConfig);
            m_Director.Tick(Time.deltaTime, m_Desired, budget);

            IReadOnlyList<StreamOperation> operations = m_Director.Operations;
            for (int i = 0; i < operations.Count; i++)
            {
                StreamOperation op = operations[i];
                if (op.Kind == StreamOperationKind.Load)
                {
                    if (BuildChunk(op.Coord) != null) m_Director.NotifyLoadCompleted(op.Coord);
                    else m_Director.NotifyLoadFailed(op.Coord);
                }
                else
                {
                    ReleaseChunk(op.Coord);
                    m_Director.NotifyUnloadCompleted(op.Coord);
                }
            }
        }

        void OnDestroy()
        {
            ReleaseAll();
            if (m_UnitCube != null) ChunkMeshLedger.DestroyNow(m_UnitCube);
            m_UnitCube = null;
        }

        /// <summary>Builds one cell and returns its root; the caller (or the director callback) owns the residency bookkeeping.</summary>
        public GameObject BuildChunk(ChunkCoord coord)
        {
            if (!m_Initialised) Initialise();
            if (!m_MaterialsReady) return null;
            if (m_Built.ContainsKey(coord.Id)) return m_Built[coord.Id].Root;

            CityLayout layout = ProceduralCity.Generate(coord, m_Seed, m_LayoutConfig);
            if (layout.BuildingCount == 0) return null;

            var root = new GameObject("Chunk_" + coord.X + "_" + coord.Z);
            root.transform.SetParent(m_ChunkRoot != null ? m_ChunkRoot : transform, false);
            root.transform.position = m_Grid.ChunkOrigin(coord);

            var ledger = new ChunkMeshLedger(12);
            var built = new BuiltChunk { Root = root, Ledger = ledger, Layout = layout };
            m_Built[coord.Id] = built;

            BuildGround(layout, root.transform);
            built.Facades = BuildBuildings(layout, root.transform, ledger);
            BuildPavements(layout, root.transform, ledger);
            BuildProps(layout, root.transform, ledger);
            BuildStreetDetail(layout, root.transform, ledger);
            BuildColliders(layout, root.transform);

            m_LiveMeshes += ledger.Count;
            m_LiveFacades += built.Facades;
            return root;
        }

        /// <summary>Destroys the chunk root and every mesh it owns, so the live mesh counter returns to its previous value.</summary>
        public bool ReleaseChunk(ChunkCoord coord)
        {
            if (!m_Built.TryGetValue(coord.Id, out BuiltChunk built)) return false;
            m_Built.Remove(coord.Id);
            m_LiveMeshes -= built.Ledger.Count;
            m_LiveFacades -= built.Facades;
            built.Ledger.ReleaseAll();
            if (built.Root != null) ChunkMeshLedger.DestroyNow(built.Root);
            return true;
        }

        /// <summary>Drops every resident chunk; called on teardown and by the bootstrap on scene reload.</summary>
        public void ReleaseAll()
        {
            foreach (var pair in m_Built)
            {
                pair.Value.Ledger.ReleaseAll();
                if (pair.Value.Root != null) ChunkMeshLedger.DestroyNow(pair.Value.Root);
            }

            m_Built.Clear();
            m_LiveMeshes = 0;
            m_LiveFacades = 0;
            m_Desired.Clear();
            m_HasFocus = false;
        }

        /// <summary>Flat asphalt slab plus a BoxCollider, so the character has ground and WebGL never sees a MeshCollider.</summary>
        void BuildGround(CityLayout layout, Transform parent)
        {
            var ground = new GameObject("Ground");
            ground.transform.SetParent(parent, false);
            ground.transform.localPosition = new Vector3(layout.CellSize * 0.5f, -0.3f, layout.CellSize * 0.5f);
            ground.transform.localScale = new Vector3(layout.CellSize, 0.6f, layout.CellSize);
            AddRenderer(ground, m_UnitCube, m_GroundMaterial);

            var collider = ground.AddComponent<BoxCollider>();
            collider.size = Vector3.one;
            collider.center = Vector3.zero;
        }

        /// <summary>
        /// One combined mesh for the bands that have no art, plus one prefab instance per building for the bands that do. The
        /// returned count is the number of façade instances created, so an unload can put the ledger back where it started.
        /// </summary>
        int BuildBuildings(CityLayout layout, Transform parent, ChunkMeshLedger ledger)
        {
            var materials = new List<Material>(4);
            m_BandMeshes.Clear();
            materials.Clear();

            int facades = 0;
            Transform facadeRoot = null;

            for (int band = 0; band < m_BuildingMaterials.Length; band++)
            {
                if (TryBuildFacadeBand(layout, parent, band, ref facadeRoot, ref facades)) continue;

                ClearBuffers();
                for (int i = 0; i < layout.BuildingCount; i++)
                {
                    CityBuilding building = layout.Buildings[i];
                    if (building.MaterialIndex != band) continue;
                    CityMeshFactory.AppendBox(m_Vertices, m_Normals, m_Triangles, m_UVs,
                        building.CenterX, building.CenterZ, building.Footprint.Width, building.Footprint.Depth,
                        0f, building.Height);
                }

                Mesh bandMesh = CityMeshFactory.Create(m_Vertices, m_Normals, m_Triangles, m_UVs, "CityBandMesh" + band);
                if (bandMesh == null) continue;
                m_BandMeshes.Add(bandMesh);
                materials.Add(m_BuildingMaterials[band]);
            }

            if (m_BandMeshes.Count > 0)
            {
                Mesh combined = CityMeshFactory.CombineBands(m_BandMeshes, "CityBuildings");
                for (int i = 0; i < m_BandMeshes.Count; i++)
                {
                    if (m_BandMeshes[i] != combined) ChunkMeshLedger.DestroyNow(m_BandMeshes[i]);
                }

                m_BandMeshes.Clear();
                ledger.Track(combined);

                var buildings = new GameObject("Buildings");
                buildings.transform.SetParent(parent, false);
                AddRenderer(buildings, combined, materials.ToArray());
            }
            else
            {
                m_BandMeshes.Clear();
            }

            return facades;
        }

        /// <summary>
        /// Instantiates one façade prefab per building of <paramref name="band"/> when the palette is on and that band has art.
        /// Returns false — and leaves the band to the box path — when the switch is off, the palette is null, or the band is empty,
        /// which is what keeps a build with no downloaded art identical to the greybox.
        /// </summary>
        bool TryBuildFacadeBand(CityLayout layout, Transform parent, int band, ref Transform facadeRoot, ref int facades)
        {
            if (!ModularFacadePalette.IsActive(m_FacadePalette)) return false;

            int prefabCount = m_FacadePalette.PrefabCount(band);
            if (prefabCount == 0) return false;

            int inBand = 0;
            for (int i = 0; i < layout.BuildingCount; i++)
            {
                if (layout.Buildings[i].MaterialIndex == band) inBand++;
            }

            if (inBand == 0) return false;

            if (facadeRoot == null)
            {
                var root = new GameObject("Facades");
                root.transform.SetParent(parent, false);
                facadeRoot = root.transform;
            }

            // The index within the band is the deterministic salt: the same seed always picks the same variant per lot.
            int salt = 0;
            int spawned = 0;
            for (int i = 0; i < layout.BuildingCount; i++)
            {
                CityBuilding building = layout.Buildings[i];
                if (building.MaterialIndex != band) continue;

                GameObject prefab = m_FacadePalette.PrefabFor(band, salt++);
                if (prefab == null) continue;

                GameObject instance = UnityEngine.Object.Instantiate(prefab, facadeRoot, false);
                if (instance == null) continue;

                Material facadeMaterial = FacadeMaterialFor(band);
                if (m_Art != null)
                {
                    // Every renderer under the instance must end up sampling the atlas: the FBX import ships no
                    // materials at all (materialImportMode = None), so without this the façade draws untextured.
                    m_Art.BindFacadeMaterials(instance, facadeMaterial);
                }
                else if (facadeMaterial != null)
                {
                    ArtCatalog.ApplyMaterial(instance, facadeMaterial);
                }
                else
                {
                    ArtCatalog.ReportMissingFacadeMaterial(instance.GetComponentsInChildren<Renderer>(true).Length);
                }

                Transform t = instance.transform;
                t.localRotation = Quaternion.identity;
                t.localScale = Vector3.one;

                // Fit by MEASURED bounds, not by a module count: ScaleFor multiplied the footprint in metres by the
                // model's own size, so a Kenney façade authored at ~4 m became 4x the building and swallowed the
                // camera (the shipped build rendered an empty frame with one wall at the edge).
                Vector3 target = new Vector3(
                    Mathf.Max(0.01f, building.Footprint.Width),
                    Mathf.Max(0.01f, building.Height),
                    Mathf.Max(0.01f, building.Footprint.Depth));
                Bounds measured = ArtCatalog.MeasureBounds(instance);
                if (measured.size.x > 1e-4f && measured.size.y > 1e-4f && measured.size.z > 1e-4f)
                {
                    Vector3 fit = new Vector3(target.x / measured.size.x, target.y / measured.size.y, target.z / measured.size.z);
                    t.localScale = fit;
                    t.localPosition = new Vector3(building.CenterX, -measured.min.y * fit.y, building.CenterZ);
                }
                else
                {
                    t.localPosition = new Vector3(building.CenterX, 0f, building.CenterZ);
                }
                instance.name = "Facade_" + band + "_" + salt;
                spawned++;
                facades++;
            }

            return spawned > 0;
        }

        /// <summary>Four non-overlapping pavement strips per block, flat on the ground so the character never clips a curb.</summary>
        void BuildPavements(CityLayout layout, Transform parent, ChunkMeshLedger ledger)
        {
            float walk = layout.SidewalkWidth;
            ClearBuffers();

            for (int i = 0; i < layout.BlockCount; i++)
            {
                CityRect block = layout.Blocks[i].Bounds;
                AppendSlab(block.MinX - walk, block.MinZ - walk, block.MaxX + walk, block.MinZ);
                AppendSlab(block.MinX - walk, block.MaxZ, block.MaxX + walk, block.MaxZ + walk);
                AppendSlab(block.MinX - walk, block.MinZ, block.MinX, block.MaxZ);
                AppendSlab(block.MaxX, block.MinZ, block.MaxX + walk, block.MaxZ);
            }

            Mesh mesh = CityMeshFactory.Create(m_Vertices, m_Normals, m_Triangles, m_UVs, "CityPavement");
            if (mesh == null) return;

            ledger.Track(mesh);
            var pavements = new GameObject("Pavements");
            pavements.transform.SetParent(parent, false);
            AddRenderer(pavements, mesh, m_PavementMaterial);
        }

        void AppendSlab(float minX, float minZ, float maxX, float maxZ)
        {
            CityMeshFactory.AppendBox(m_Vertices, m_Normals, m_Triangles, m_UVs,
                (minX + maxX) * 0.5f, (minZ + maxZ) * 0.5f, maxX - minX, maxZ - minZ, 0f, 0.05f);
        }

        const int DetailCrosswalks = 0;
        const int DetailCurbs = 1;
        const int DetailStorefronts = 2;
        const int DetailRoofs = 3;

        /// <summary>
        /// The four street-detail categories as four merged meshes: one renderer and one draw call each, never one per
        /// stripe or per kerb. An empty category produces no mesh and no renderer, which is what an off switch looks like.
        /// </summary>
        void BuildStreetDetail(CityLayout layout, Transform parent, ChunkMeshLedger ledger)
        {
            BuildDetailMesh(layout, parent, ledger, DetailCrosswalks, m_CrosswalkMaterial);
            BuildDetailMesh(layout, parent, ledger, DetailCurbs, m_CurbMaterial);
            BuildDetailMesh(layout, parent, ledger, DetailStorefronts, m_StorefrontMaterial);
            BuildDetailMesh(layout, parent, ledger, DetailRoofs, m_RoofMaterial);
        }

        /// <summary>One detail category: clear the shared buffers, emit through <see cref="CityDetailMesh"/>, publish one mesh.</summary>
        void BuildDetailMesh(CityLayout layout, Transform parent, ChunkMeshLedger ledger, int category, Material material)
        {
            if (material == null) return;

            ClearBuffers();
            switch (category)
            {
                case DetailCrosswalks:
                    CityDetailMesh.AppendCrosswalks(layout, m_Vertices, m_Normals, m_Triangles, m_UVs);
                    break;
                case DetailCurbs:
                    CityDetailMesh.AppendCurbs(layout, m_Vertices, m_Normals, m_Triangles, m_UVs);
                    break;
                case DetailStorefronts:
                    CityDetailMesh.AppendStorefronts(layout, m_Vertices, m_Normals, m_Triangles, m_UVs);
                    break;
                default:
                    CityDetailMesh.AppendRoofFurniture(layout, m_Vertices, m_Normals, m_Triangles, m_UVs);
                    break;
            }

            Mesh mesh = CityMeshFactory.Create(m_Vertices, m_Normals, m_Triangles, m_UVs, DetailName(category));
            if (mesh == null) return;

            ledger.Track(mesh);
            var detail = new GameObject(DetailName(category));
            detail.transform.SetParent(parent, false);
            AddRenderer(detail, mesh, material);
        }

        /// <summary>Child name for one detail category; constant strings, so a chunk build allocates nothing here.</summary>
        static string DetailName(int category)
        {
            switch (category)
            {
                case DetailCrosswalks: return "Crosswalks";
                case DetailCurbs: return "Curbs";
                case DetailStorefronts: return "Storefronts";
                default: return "RoofFurniture";
            }
        }

        /// <summary>One combined mesh per prop material for the whole cell: static boxes beat hundreds of renderers and an instancing pass.</summary>
        void BuildProps(CityLayout layout, Transform parent, ChunkMeshLedger ledger)
        {
            m_BandMeshes.Clear();
            var materials = new List<Material>(3);

            for (int kind = 0; kind < 3; kind++)
            {
                ClearBuffers();
                for (int i = 0; i < layout.PropCount; i++)
                {
                    PropSlot prop = layout.Props[i];
                    if ((int)prop.Kind != kind) continue;

                    switch (prop.Kind)
                    {
                        case PropKind.StreetLight:
                            CityMeshFactory.AppendBox(m_Vertices, m_Normals, m_Triangles, m_UVs, prop.X, prop.Z, 0.22f, 0.22f, 0f, 5.6f);
                            CityMeshFactory.AppendBox(m_Vertices, m_Normals, m_Triangles, m_UVs, prop.X, prop.Z, 0.55f, 1.4f, 5.6f, 5.85f);
                            break;

                        case PropKind.Tree:
                            CityMeshFactory.AppendBox(m_Vertices, m_Normals, m_Triangles, m_UVs, prop.X, prop.Z, 0.32f, 0.32f, 0f, 2.2f);
                            CityMeshFactory.AppendBox(m_Vertices, m_Normals, m_Triangles, m_UVs, prop.X, prop.Z, 2.6f, 2.6f, 2.2f, 4.4f);
                            break;

                        default:
                            CityMeshFactory.AppendBox(m_Vertices, m_Normals, m_Triangles, m_UVs, prop.X, prop.Z, 1.8f, 0.55f, 0.4f, 0.5f, prop.Yaw);
                            CityMeshFactory.AppendBox(m_Vertices, m_Normals, m_Triangles, m_UVs, prop.X, prop.Z, 1.8f, 0.12f, 0.5f, 1.0f, prop.Yaw);
                            break;
                    }
                }

                Mesh mesh = CityMeshFactory.Create(m_Vertices, m_Normals, m_Triangles, m_UVs, "CityPropMesh" + kind);
                if (mesh == null) continue;
                m_BandMeshes.Add(mesh);
                // A config may ship fewer prop materials than kinds; the last one covers the rest instead of indexing past the array.
                materials.Add(m_PropMaterials[Mathf.Min(kind, m_PropMaterials.Length - 1)]);
            }

            if (m_BandMeshes.Count == 0) return;

            Mesh combined = CityMeshFactory.CombineBands(m_BandMeshes, "CityProps");
            for (int i = 0; i < m_BandMeshes.Count; i++)
            {
                if (m_BandMeshes[i] != combined) ChunkMeshLedger.DestroyNow(m_BandMeshes[i]);
            }

            m_BandMeshes.Clear();
            ledger.Track(combined);

            var props = new GameObject("Props");
            props.transform.SetParent(parent, false);
            AddRenderer(props, combined, materials.ToArray());
        }

        /// <summary>One BoxCollider per building, all on a single child object: box colliders only, as WebGL requires.</summary>
        void BuildColliders(CityLayout layout, Transform parent)
        {
            if (layout.BuildingCount == 0) return;

            var colliders = new GameObject("Colliders");
            colliders.transform.SetParent(parent, false);

            for (int i = 0; i < layout.BuildingCount; i++)
            {
                CityBuilding building = layout.Buildings[i];
                var box = colliders.AddComponent<BoxCollider>();
                box.center = new Vector3(building.CenterX, building.Height * 0.5f, building.CenterZ);
                box.size = new Vector3(building.Footprint.Width, building.Height, building.Footprint.Depth);
            }
        }

        void ClearBuffers()
        {
            m_Vertices.Clear();
            m_Normals.Clear();
            m_Triangles.Clear();
            m_UVs.Clear();
        }

        static void AddRenderer(GameObject target, Mesh mesh, Material material)
        {
            var filter = target.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;
            var renderer = target.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
        }

        static void AddRenderer(GameObject target, Mesh mesh, Material[] materials)
        {
            var filter = target.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;
            var renderer = target.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = materials;
        }
    }
}
