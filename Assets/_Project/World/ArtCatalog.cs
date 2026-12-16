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
        GameObject m_Character;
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

        /// <summary>Car model wrapped to the vehicle's collider box; null when no vehicle art is committed.</summary>
        public GameObject CarPrefab => m_Car;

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

        /// <summary>Kenney colour atlas the façade models' UVs are authored into; null when the city kit is absent.</summary>
        public Texture2D FacadeColormap => m_Colormap;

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
            Texture2D albedo = Albedo(kind);
            if (albedo == null) return null;

            Shader shader = ResolveLitShader();
            if (shader == null) return null;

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
            SetColour(material, tint);
            if (m_Colormap != null && material.HasProperty("_BaseMap"))
            {
                material.SetTexture("_BaseMap", m_Colormap);
            }

            if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", 0.15f);
            if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", 0f);
            return material;
        }

        /// <summary>A car body under <paramref name="parent"/>, painted <paramref name="paint"/>; null when there is no car art.</summary>
        public GameObject CreateCar(Transform parent, Color paint)
        {
            return Spawn(m_Car, parent, "CarArt", paint, true);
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

            MeshRenderer[] renderers = instance.GetComponentsInChildren<MeshRenderer>(true);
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

            m_Car = FirstModel(LoadModels(root + VehiclesFolder, new Vector3(1.85f, 1.2f, 4.3f), false), "car_sedan");
            m_Character = Wrap(FirstRaw(root + CharactersFolder, "character_medium"), "character_medium",
                new Vector3(1f, 1.8f, 1f), true);

            // Props keep their authored size and pivot: a bench is not a module, and scaling it to a cube would squash it.
            GameObject[] props = LoadModels(root + PropsFolder, Vector3.zero, false);
            for (int i = 0; i < props.Length; i++)
            {
                if (props[i] != null) m_PropLookup[props[i].name] = props[i];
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
        /// Instantiates a model under an empty root and fits it to <paramref name="targetSize"/> with the pivot at the
        /// base centre. `uniform` keeps the aspect (characters) instead of stretching to the box (cars).
        /// </summary>
        static GameObject Wrap(GameObject model, string name, Vector3 targetSize, bool uniform)
        {
            if (model == null) return null;

            var root = new GameObject(name);
            GameObject copy = UnityEngine.Object.Instantiate(model, root.transform, false);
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

            Transform t = copy.transform;
            t.localScale = new Vector3(sx, sy, sz);
            t.localPosition = new Vector3(-bounds.center.x * sx, -bounds.min.y * sy, -bounds.center.z * sz);
            return root;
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
