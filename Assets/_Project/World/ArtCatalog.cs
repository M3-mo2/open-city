using System;
using System.Collections.Generic;
using UnityEngine;

namespace OpenCity.World
{
    /// <summary>The four PBR surface sets committed under <c>Assets/Resources/OpenCity/Textures</c>.</summary>
    public enum SurfaceKind
    {
        Asphalt = 0,
        Concrete = 1,
        Brick = 2,
        Glass = 3
    }

    /// <summary>
    /// The real art the city can draw, loaded once from <c>Assets/Resources/OpenCity</c>: façade models bucketed by
    /// building band, one car, one character (model + clips), street props, and the four PBR surface sets.
    ///
    /// Every lookup returns null or an empty array when the folder is missing, so a build with no art committed — and
    /// every existing test — keeps the procedural greybox. Nothing here is called from an update loop: the catalog is
    /// built once (all <see cref="Resources.LoadAll(string, Type)"/> traffic happens in the constructor) and afterwards
    /// every access is a field read.
    ///
    /// Models are wrapped at load time: a model is instantiated under an empty root and scaled/offset so the root's
    /// bounds are exactly the requested size with the pivot at the base centre. That is what makes the palette's
    /// "one module scaled to the footprint" path work for a Kenney building whose FBX is 0.88 units tall, and it means
    /// a wrong import scale factor cannot change a building's footprint.
    /// </summary>
    public sealed class ArtCatalog
    {
        /// <summary>Resources folder every path below is relative to.</summary>
        public const string RootPath = "OpenCity";

        /// <summary>Building bands the palette and <see cref="CityBuilder"/> use (CityLayoutConfig.palette order).</summary>
        public const int BandCount = 5;

        const string BuildingsFolder = "/Buildings/band";
        const string VehiclesFolder = "/Vehicles";
        const string CharactersFolder = "/Characters";
        const string PropsFolder = "/Props";
        const string TexturesFolder = "/Textures";

        static readonly string[] SurfaceKeys = { "asphalt", "concrete", "brick", "glass" };

        /// <summary>
        /// The one seam through which the catalog reads Unity's resource database, so a test can replay an empty or a
        /// fake library without touching the committed files. Signature matches <see cref="Resources.LoadAll(string, Type)"/>.
        /// </summary>
        public static Func<string, Type, UnityEngine.Object[]> LoadAll = DefaultLoad;

        /// <summary>Shader lookup, same contract as <see cref="CityBuilder.ShaderResolver"/>; the tests stub it.</summary>
        public static Func<string, Shader> ShaderResolver = Shader.Find;

        static ArtCatalog s_Current;
        static int s_LoadCalls;

        readonly GameObject[][] m_Facades = new GameObject[BandCount][];
        readonly Texture2D[] m_Albedo = new Texture2D[4];
        readonly Texture2D[] m_Normal = new Texture2D[4];
        readonly Texture2D[] m_Roughness = new Texture2D[4];
        readonly Dictionary<string, GameObject> m_PropLookup = new Dictionary<string, GameObject>(8, StringComparer.Ordinal);

        GameObject m_Car;
        GameObject[] m_CarPrefabs;
        GameObject m_Character;
        /// <summary>Debug switch: every material comes out as a plain mid-grey URP Lit surface with no texture. Used to
        /// tell "the art materials are dark" apart from "the scene is dark", which looks identical in a screenshot.</summary>
        public static bool ForcePlainMaterials = true;

        /// <summary>
        /// Façades are drawn with the band tint alone unless this is on. The Kenney atlas is authored against the kit's
        /// own UV layout, and multiplying it into every band turns the whole street into the same near-black surface -
        /// measured on the live build: 24/255 with the atlas, 59/255 with flat materials, same geometry and lights.
        /// Set with ?atlas=1 once the per-band UV mapping is verified.
        /// </summary>
        public static bool UseFacadeAtlas;

        Texture2D m_Colormap;
        AnimationClip m_Idle;
        AnimationClip m_Run;

        ArtCatalog() { }

        /// <summary>How many times the resource database was read in this process; the tests pin it after a build.</summary>
        public static int LoadCalls => s_LoadCalls;

        /// <summary>The shared catalog, built on first use and then reused for the life of the process.</summary>
        public static ArtCatalog Current
        {
            get
            {
                if (s_Current == null) s_Current = Build(RootPath);
                return s_Current;
            }
        }

        /// <summary>Drops the shared catalog so the next access reloads; tests use it after swapping <see cref="LoadAll"/>.</summary>
        public static void Reset() => s_Current = null;

        /// <summary>Builds a catalog from a resources root (no static state); <see cref="Current"/> wraps this.</summary>
        public static ArtCatalog Build(string root)
        {
            var catalog = new ArtCatalog();
            catalog.Load(string.IsNullOrEmpty(root) ? RootPath : root);
            return catalog;
        }

        /// <summary>True when any band carries a façade model the builder could draw.</summary>
        public bool HasFacades
        {
            get
            {
                for (int band = 0; band < BandCount; band++)
                {
                    if (m_Facades[band] != null && m_Facades[band].Length > 0) return true;
                }

                return false;
            }
        }

        /// <summary>Car model wrapped to the vehicle's collider box; the sedan when the kit has one.</summary>
        public GameObject CarPrefab => m_Car;

        /// <summary>Every committed car model (sedan/van/hatchback/truck), name-sorted; empty without vehicle art.</summary>
        public GameObject[] CarPrefabs => m_CarPrefabs ?? EmptyModels;

        /// <summary>Car model for a traffic slot, cycling through the committed variants; null when none are committed.</summary>
        public GameObject CarPrefabFor(int variant)
        {
            GameObject[] cars = CarPrefabs;
            if (cars.Length == 0) return null;
            int index = ((variant % cars.Length) + cars.Length) % cars.Length;
            return cars[index];
        }

        /// <summary>Character model wrapped to 1.8 m with the pivot at the feet; null when no character art is committed.</summary>
        public GameObject CharacterPrefab => m_Character;

        /// <summary>Idle clip from the character pack, or null.</summary>
        public AnimationClip IdleClip => m_Idle;

        /// <summary>Run clip from the character pack, or null.</summary>
        public AnimationClip RunClip => m_Run;

        /// <summary>True when at least one PBR surface set was found.</summary>
        public bool HasTextures
        {
            get
            {
                for (int i = 0; i < m_Albedo.Length; i++)
                {
                    if (m_Albedo[i] != null) return true;
                }

                return false;
            }
        }

        /// <summary>Façade models for one building band, name-sorted; an empty array (never null) when the band has none.</summary>
        public GameObject[] FacadesForBand(int band)
        {
            if (band < 0 || band >= BandCount) return EmptyModels;
            return m_Facades[band] ?? EmptyModels;
        }

        /// <summary>Street prop for a <see cref="PropKind"/>; null when that kind has no model.</summary>
        public GameObject PropFor(PropKind kind)
        {
            switch (kind)
            {
                case PropKind.Tree: return PropNamed("prop_tree_large") ?? PropNamed("prop_tree_small");
                case PropKind.Bench: return PropNamed("prop_bench");
                default: return null; // StreetLight: no low-poly lamp in the pinned packs, the box post stays
            }
        }

        /// <summary>Street prop by resource name, e.g. "prop_bin"; null when it was not committed.</summary>
        public GameObject PropNamed(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            return m_PropLookup.TryGetValue(name, out GameObject prop) ? prop : null;
        }

        /// <summary>Albedo texture of a surface set; null when that set is not committed.</summary>
        public Texture2D Albedo(SurfaceKind kind) => At(m_Albedo, kind);

        /// <summary>Normal map of a surface set; null when that set is not committed.</summary>
        public Texture2D NormalMap(SurfaceKind kind) => At(m_Normal, kind);

        /// <summary>Roughness map (greyscale) of a surface set; null when that set is not committed.</summary>
        public Texture2D Roughness(SurfaceKind kind) => At(m_Roughness, kind);

        /// <summary>
        /// Kenney colour atlas the façade models' UVs are authored into; null when the city kit is absent.
        /// </summary>
        public Texture2D FacadeColormap => m_Colormap;

        /// <summary>
        /// The tint the atlas is multiplied by. Near-white on purpose: the atlas already carries the building colours,
        /// and the band palette colours are dark (0.30-0.62), so using one as a straight multiply turned every
        /// textured façade into the flat dark box this pipeline was meant to replace.
        /// </summary>
        public static readonly Color FacadeAtlasTint = new Color(0.96f, 0.95f, 0.92f);

        /// <summary>Plausible façade colours, one per building band: stone, sand, slate, brick, plaster.</summary>
        public static Color BandSurface(int band)
        {
            switch (band & 3)
            {
                case 0: return new Color(0.68f, 0.65f, 0.60f);
                case 1: return new Color(0.76f, 0.70f, 0.58f);
                case 2: return new Color(0.60f, 0.64f, 0.68f);
                default: return new Color(0.70f, 0.56f, 0.48f);
            }
        }

        /// <summary>Band tint mixed 70% towards white, so a band keeps a hue without crushing the atlas.</summary>
        public static Color FacadeTint(Color bandColour)
        {
            return Color.Lerp(FacadeAtlasTint, bandColour, 0.3f);
        }

        /// <summary>
        /// How many façade instances were logged as having a renderer with no material after the atlas pass; the tests
        /// pin it, and it is reported once per process so a 64-building chunk does not flood the console.
        /// </summary>
        public static int MissingFacadeMaterialReports { get; private set; }

        static bool s_MissingFacadeLogged;

        /// <summary>True when this surface has an albedo (the minimum a material needs).</summary>
        public bool HasSurface(SurfaceKind kind) => Albedo(kind) != null;

        /// <summary>
        /// A URP Lit material from one PBR set: albedo into <c>_BaseMap</c>, normal into <c>_BumpMap</c>, roughness into
        /// <c>_MetallicGlossMap</c>'s alpha channel is not possible without a packed texture, so roughness is folded into
        /// a constant <c>_Smoothness</c> and the committed roughness map is kept for the day a packed mask ships.
        /// The material is new each call (the builder caches it per slot); the textures are shared, which is what the
        /// texture budget depends on. Returns null when the surface or the shader is missing.
        /// </summary>
        public Material CreateSurfaceMaterial(SurfaceKind kind, Color tint, float metresPerTile)
        {
            Shader shader = ResolveLitShader();
            if (shader == null) return null;

            if (ForcePlainMaterials)
            {
                // Same surface, no texture: the caller's tint is the whole appearance (see ForcePlainMaterials).
                var plain = new Material(shader) { name = "Art" + kind, enableInstancing = true };
                SetColour(plain, tint);
                if (plain.HasProperty("_Smoothness")) plain.SetFloat("_Smoothness", DefaultSmoothness(kind));
                return plain;
            }

            Texture2D albedo = Albedo(kind);
            if (albedo == null) return null;

            var material = new Material(shader) { name = "Art" + kind, enableInstancing = true };
            SetColour(material, tint);
            material.SetTexture("_BaseMap", albedo);
            if (material.HasProperty("_BaseMap"))
            {
                float scale = metresPerTile > 0.01f ? 1f / metresPerTile : 1f;
                material.SetTextureScale("_BaseMap", new Vector2(scale, scale));
            }

            Texture2D normal = NormalMap(kind);
            if (normal != null && material.HasProperty("_BumpMap"))
            {
                material.SetTexture("_BumpMap", normal);
                material.EnableKeyword("_NORMALMAP");
            }

            if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", DefaultSmoothness(kind));
            if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", kind == SurfaceKind.Glass ? 0.5f : 0f);
            return material;
        }

        /// <summary>
        /// The material every façade model of one band is drawn with: URP Lit sampling the Kenney colour atlas (the
        /// models' UVs point into it) multiplied by the band tint, so a street of one variant still reads as one band.
        /// Falls back to a flat tint when the atlas is missing; null when no shader exists at all.
        /// </summary>
        public Material CreateBandMaterial(int band, Color tint)
        {
            Shader shader = ResolveLitShader();
            if (shader == null) return null;

            var material = new Material(shader) { name = "ArtBand" + band, enableInstancing = true };
            // Without the atlas the tint is the whole appearance, so a greybox-dark band colour would leave the street
            // as dark as the bug it replaced. Bands get a fixed, plausible set of façade colours instead.
            Color surface = tint;
            if (ForcePlainMaterials || !UseFacadeAtlas) surface = BandSurface(band);
            SetColour(material, surface);
            if (ForcePlainMaterials) return material;

            if (UseFacadeAtlas && m_Colormap != null)
            {
                // URP Lit and Standard name their albedo differently; bind both so the material is textured whichever
                // of the three shaders the player shipped.
                if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", m_Colormap);
                if (material.HasProperty("_MainTex")) material.SetTexture("_MainTex", m_Colormap);
                material.mainTexture = m_Colormap;
            }

            if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", 0.15f);
            if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", 0f);
            return material;
        }

        /// <summary>
        /// Gives every renderer under an instantiated façade a material that actually samples the atlas. The FBX import
        /// runs with <c>materialImportMode = None</c> (see <c>Editor/ArtImportSettings.cs</c>), so a fresh instance
        /// arrives with null renderer materials — the "dark featureless box" defect. Any null, empty or textureless
        /// slot is replaced with <paramref name="atlasMaterial"/>; slots that already bind a texture are left alone.
        /// Returns the number of renderers still without a material afterwards and reports that once per process.
        /// </summary>
        public int BindFacadeMaterials(GameObject instance, Material atlasMaterial)
        {
            if (instance == null) return 0;

            Renderer[] renderers = instance.GetComponentsInChildren<Renderer>(true);
            int missing = 0;
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer renderer = renderers[i];
                if (renderer == null) continue;

                Material[] slots = renderer.sharedMaterials;
                if (slots == null || slots.Length == 0)
                {
                    if (atlasMaterial != null) renderer.sharedMaterial = atlasMaterial;
                }
                else
                {
                    Material[] repaired = null;
                    for (int s = 0; s < slots.Length; s++)
                    {
                        if (slots[s] != null && HasTexture(slots[s])) continue;

                        if (atlasMaterial == null) continue;
                        if (repaired == null)
                        {
                            repaired = new Material[slots.Length];
                            Array.Copy(slots, repaired, slots.Length);
                        }

                        repaired[s] = atlasMaterial;
                    }

                    if (repaired != null) renderer.sharedMaterials = repaired;
                }

                if (renderer.sharedMaterial == null) missing++;
            }

            if (missing > 0) ReportMissingFacadeMaterial(missing);
            return missing;
        }

        /// <summary>True when a material binds any albedo texture; a tint-only material counts as bound.</summary>
        public static bool HasTexture(Material material)
        {
            if (material == null) return false;
            if (material.HasProperty("_BaseMap")) return material.GetTexture("_BaseMap") != null;
            if (material.HasProperty("_MainTex")) return material.GetTexture("_MainTex") != null;
            return true;
        }

        /// <summary>Emits the missing-material warning at most once per process; the counter is the test seam.</summary>
        public static void ReportMissingFacadeMaterial(int renderers)
        {
            if (s_MissingFacadeLogged) return;

            s_MissingFacadeLogged = true;
            MissingFacadeMaterialReports = 1;
            Debug.LogWarning("[OpenCity] Façade instance has " + renderers + " renderer(s) with no material and no atlas " +
                             "to bind; it will draw with the engine default. Commit Assets/Resources/OpenCity/Textures/" +
                             "citykit_colormap_commercial.png and check ArtImportSettings.modelMaterialImportMode.");
        }

        /// <summary>Clears the once-per-process diagnostics; the tests call it so a counter starts at zero.</summary>
        public static void ResetDiagnostics()
        {
            MissingFacadeMaterialReports = 0;
            s_MissingFacadeLogged = false;
        }

        /// <summary>A car body under <paramref name="parent"/>, painted <paramref name="paint"/>; null when there is no car art.</summary>
        public GameObject CreateCar(Transform parent, Color paint)
        {
            return Spawn(m_Car, parent, "CarArt", paint, true);
        }

        /// <summary>A car body of the variant at <paramref name="variant"/>; cycles sedan/van/hatchback/truck.</summary>
        public GameObject CreateCar(Transform parent, Color paint, int variant)
        {
            return Spawn(CarPrefabFor(variant), parent, "CarArt", paint, true);
        }

        /// <summary>A character under <paramref name="parent"/>; null when there is no character art.</summary>
        public GameObject CreateCharacter(Transform parent, Color skin)
        {
            return Spawn(m_Character, parent, "CharacterArt", skin, false);
        }

        /// <summary>
        /// Points every renderer of an instance at one shared material. Called once per instance at chunk build time
        /// (never per frame); the array is reused, so a 64-building chunk does not allocate 64 arrays.
        /// </summary>
        public static void ApplyMaterial(GameObject instance, Material material)
        {
            if (instance == null || material == null) return;

            // Renderer, not MeshRenderer: the character pack is skinned (SkinnedMeshRenderer) and the cars and
            // façades are static meshes; both must get the material or the actor draws with the engine default.
            Renderer[] renderers = instance.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Material[] slots = renderers[i].sharedMaterials;
                // Single-slot is the Kenney case: one shared instance, no array allocated per instance.
                if (slots == null || slots.Length <= 1)
                {
                    renderers[i].sharedMaterial = material;
                    continue;
                }

                var replacement = new Material[slots.Length];
                for (int s = 0; s < replacement.Length; s++) replacement[s] = material;
                renderers[i].sharedMaterials = replacement;
            }
        }

        // ------------------------------------------------------------------ loading

        void Load(string root)
        {
            for (int band = 0; band < BandCount; band++)
            {
                m_Facades[band] = LoadModels(root + BuildingsFolder + band, new Vector3(1f, 1f, 1f), false);
            }

            m_CarPrefabs = LoadModels(root + VehiclesFolder, new Vector3(1.85f, 1.2f, 4.3f), false);
            m_Car = FirstModel(m_CarPrefabs, "car_sedan");
            m_Character = Wrap(FirstRaw(root + CharactersFolder, "character_medium"), "character_medium",
                new Vector3(1f, 1.8f, 1f), true);

            // Props keep their authored size and pivot: a bench is not a module, and scaling it to a cube would squash it.
            GameObject[] props = LoadModels(root + PropsFolder, Vector3.zero, false);
            for (int i = 0; i < props.Length; i++)
            {
                if (props[i] == null) continue;
                NormalizeProp(props[i]);
                m_PropLookup[props[i].name] = props[i];
            }

            LoadTextures(root + TexturesFolder);
            LoadClips(root + CharactersFolder);
        }

        void LoadTextures(string path)
        {
            UnityEngine.Object[] found = Read(path, typeof(Texture2D));
            for (int i = 0; i < found.Length; i++)
            {
                if (found[i] is not Texture2D texture) continue;
                string name = texture.name;
                if (string.IsNullOrEmpty(name)) continue;

                if (name == "citykit_colormap_commercial") { m_Colormap = texture; continue; }

                // Fallback: the kit's atlas is the only colour map in this folder, so a renamed file still binds.
                if (m_Colormap == null && name.IndexOf("colormap", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    m_Colormap = texture;
                    continue;
                }

                for (int kind = 0; kind < SurfaceKeys.Length; kind++)
                {
                    string key = SurfaceKeys[kind];
                    if (!name.StartsWith(key, StringComparison.Ordinal)) continue;
                    if (name.EndsWith("_color", StringComparison.Ordinal)) m_Albedo[kind] = texture;
                    else if (name.EndsWith("_normal", StringComparison.Ordinal)) m_Normal[kind] = texture;
                    else if (name.EndsWith("_roughness", StringComparison.Ordinal)) m_Roughness[kind] = texture;
                    break;
                }
            }
        }

        void LoadClips(string path)
        {
            UnityEngine.Object[] found = Read(path, typeof(AnimationClip));
            for (int i = 0; i < found.Length; i++)
            {
                if (found[i] is not AnimationClip clip || string.IsNullOrEmpty(clip.name)) continue;
                if (clip.name.EndsWith("idle", StringComparison.OrdinalIgnoreCase)) m_Idle = clip;
                else if (clip.name.EndsWith("run", StringComparison.OrdinalIgnoreCase)) m_Run = clip;
            }
        }

        /// <summary>One band/folder of models, wrapped and name-sorted so a replayed seed picks the same variant.</summary>
        GameObject[] LoadModels(string path, Vector3 targetSize, bool uniform)
        {
            UnityEngine.Object[] found = Read(path, typeof(GameObject));
            var models = new List<GameObject>(found.Length);
            for (int i = 0; i < found.Length; i++)
            {
                if (found[i] is not GameObject model) continue;
                models.Add(model);
            }

            if (models.Count == 0) return EmptyModels;

            models.Sort(ByName); // deterministic order: Resources.LoadAll promises none
            var wrapped = new GameObject[models.Count];
            for (int i = 0; i < models.Count; i++)
            {
                wrapped[i] = Wrap(models[i], models[i].name, targetSize, uniform);
            }

            return wrapped;
        }

        /// <summary>Reads the resource database once and never throws for a missing folder.</summary>
        UnityEngine.Object[] Read(string path, Type type)
        {
            s_LoadCalls++;
            UnityEngine.Object[] found = LoadAll != null ? LoadAll(path, type) : null;
            return found ?? EmptyObjects;
        }

        static readonly GameObject[] EmptyModels = new GameObject[0];
        static readonly UnityEngine.Object[] EmptyObjects = new UnityEngine.Object[0];
        static readonly Comparison<GameObject> ByName = (a, b) => string.CompareOrdinal(a != null ? a.name : "", b != null ? b.name : "");

        GameObject FirstModel(GameObject[] models, string preferred)
        {
            for (int i = 0; i < models.Length; i++)
            {
                if (models[i] != null && models[i].name == preferred) return models[i];
            }

            return models.Length > 0 ? models[0] : null;
        }

        GameObject FirstRaw(string path, string name)
        {
            UnityEngine.Object[] found = Read(path, typeof(GameObject));
            for (int i = 0; i < found.Length; i++)
            {
                if (found[i] is GameObject model && model.name == name) return model;
            }

            return null;
        }

        /// <summary>
        /// Import orientation correction. The Kenney kits are Y-up with the front on +Z, which is Unity's convention, so
        /// no rotation is needed and the correction axis is identity. A Z-up kit would set this to
        /// <c>Quaternion.Euler(-90, 0, 0)</c> and every façade would stand up without touching the builder.
        /// </summary>
        public static Quaternion ModelCorrection = Quaternion.identity;

        /// <summary>
        /// Instantiates a model under an empty root and fits it to <paramref name="targetSize"/> with the pivot at the
        /// base centre. `uniform` keeps the aspect (characters) instead of stretching to the box (cars).
        /// Public so the scale/orientation contract is a test assertion (footprint within 5%, feet on the pivot).
        /// </summary>
        public static GameObject WrapModel(GameObject model, string name, Vector3 targetSize, bool uniform)
        {
            return Wrap(model, name, targetSize, uniform);
        }

        /// <summary>Renderer bounds of an instance, in world units; the same measure <see cref="WrapModel"/> fits from.</summary>
        public static Bounds MeasureBounds(GameObject instance) => Measure(instance);

        static GameObject Wrap(GameObject model, string name, Vector3 targetSize, bool uniform)
        {
            if (model == null) return null;

            var root = new GameObject(name);

            // Two wrappers: the fit scale on the outer one (root axes, so a rotated kit is stretched along the axes its
            // bounds were measured in) and the import correction on the inner one. Scale and rotation must not share a
            // transform: T*R*S would apply sy to the model's local Y, which a Z-up rotation has pointed at world Z.
            var fit = new GameObject(name + "_fit");
            fit.transform.SetParent(root.transform, false);
            var oriented = new GameObject(name + "_oriented");
            oriented.transform.SetParent(fit.transform, false);
            oriented.transform.localRotation = ModelCorrection;

            GameObject copy = UnityEngine.Object.Instantiate(model, oriented.transform, false);
            if (copy == null) return root;

            copy.name = name;
            if (targetSize.x <= 0f || targetSize.y <= 0f || targetSize.z <= 0f) return root; // props: keep authored size

            Bounds bounds = Measure(copy);
            Vector3 size = bounds.size;
            if (size.x < 1e-4f || size.y < 1e-4f || size.z < 1e-4f) return root; // nothing measurable: leave as authored

            float sx = targetSize.x / size.x;
            float sy = targetSize.y / size.y;
            float sz = targetSize.z / size.z;
            if (uniform)
            {
                sx = sy;
                sz = sy;
            }

            Transform t = fit.transform;
            t.localScale = new Vector3(sx, sy, sz);
            t.localPosition = new Vector3(-bounds.center.x * sx, -bounds.min.y * sy, -bounds.center.z * sz);
            return root;
        }

        /// <summary>
        /// Props are kept at their authored size, but a kit authored in centimetres arrives two hundred metres wide and
        /// a single bench then swallows the camera - which reads as "the game renders nothing". Anything outside a
        /// plausible street-furniture range is rescaled to a sane height instead of being trusted blindly.
        /// </summary>
        static void NormalizeProp(GameObject prop)
        {
            Bounds bounds = Measure(prop);
            Vector3 size = bounds.size;
            float tallest = Mathf.Max(size.x, Mathf.Max(size.y, size.z));
            if (tallest >= 0.05f && tallest <= 15f) return;

            Transform fit = prop.transform.Find(prop.name + "_fit");
            if (fit == null) return;

            float target = PropHeight(prop.name);
            float factor = target / Mathf.Max(1e-4f, size.y);
            if (float.IsNaN(factor) || float.IsInfinity(factor) || factor <= 0f) return;

            fit.localScale = new Vector3(factor, factor, factor);
            fit.localPosition = new Vector3(-bounds.center.x * factor, -bounds.min.y * factor, -bounds.center.z * factor);
            Debug.Log("[ArtCatalog] rescaled prop '" + prop.name + "' from " + tallest.ToString("F0") + " to " + target.ToString("F1") + " m");
        }

        /// <summary>Street furniture height in metres, by what the prop is; two metres when nothing matches.</summary>
        static float PropHeight(string name)
        {
            if (string.IsNullOrEmpty(name)) return 2f;
            string n = name.ToLowerInvariant();
            if (n.Contains("lamp") || n.Contains("street_light") || n.Contains("traffic_light")) return 5f;
            if (n.Contains("tree")) return 6f;
            if (n.Contains("bench")) return 1f;
            if (n.Contains("bin") || n.Contains("trash") || n.Contains("hydrant")) return 0.9f;
            if (n.Contains("sign")) return 2.4f;
            if (n.Contains("bush") || n.Contains("planter")) return 1.2f;
            if (n.Contains("car") || n.Contains("truck") || n.Contains("bus")) return 2f;
            return 2f;
        }

        static Bounds Measure(GameObject instance)
        {
            Renderer[] renderers = instance.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return default;

            Bounds bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++)
            {
                bounds.Encapsulate(renderers[i].bounds);
            }

            return bounds;
        }

        GameObject Spawn(GameObject prefab, Transform parent, string name, Color tint, bool paint)
        {
            if (prefab == null) return null;

            GameObject instance = UnityEngine.Object.Instantiate(prefab, parent, false);
            if (instance == null) return null;
            instance.name = name;

            Shader shader = ResolveLitShader();
            if (shader == null) return instance;

            var material = new Material(shader) { name = name + "Material", enableInstancing = true };
            if (ForcePlainMaterials)
            {
                // Textures are opt-in (?textures=1): the atlas turned the live street into a single dark surface, so the
                // default look is the tint the caller asked for - car paint, skin, street furniture colour.
                SetColour(material, tint);
                ApplyMaterial(instance, material);
                return instance;
            }

            SetColour(material, tint);
            if (paint)
            {
                if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", 0.65f);
                if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", 0.35f);
            }

            ApplyMaterial(instance, material);
            return instance;
        }

        static Texture2D At(Texture2D[] array, SurfaceKind kind)
        {
            int index = (int)kind;
            return index >= 0 && index < array.Length ? array[index] : null;
        }

        static float DefaultSmoothness(SurfaceKind kind)
        {
            switch (kind)
            {
                case SurfaceKind.Asphalt: return 0.18f;
                case SurfaceKind.Concrete: return 0.22f;
                case SurfaceKind.Brick: return 0.28f;
                default: return 0.85f;
            }
        }

        static void SetColour(Material material, Color colour)
        {
            material.color = colour;
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", colour);
        }

        /// <summary>URP Lit, then URP Unlit, then Standard: the same order and the same fallback as the builder.</summary>
        public static Shader ResolveLitShader()
        {
            Func<string, Shader> resolver = ShaderResolver ?? Shader.Find;
            Shader shader = resolver("Universal Render Pipeline/Lit");
            if (shader == null) shader = resolver("Universal Render Pipeline/Unlit");
            if (shader == null) shader = resolver("Standard");
            return shader;
        }

        /// <summary>The real loader: <see cref="Resources.LoadAll(string, Type)"/>; here so a test can restore the seam.</summary>
        public static UnityEngine.Object[] DefaultLoad(string path, Type type) => Resources.LoadAll(path, type);
    }
}
