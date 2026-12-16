using System;
using UnityEngine;

namespace OpenCity.World
{
    /// <summary>
    /// Optional modular façade art, one prefab list per building band. With <see cref="useModularFacades"/> off — or with a band
    /// that has no prefabs — <see cref="CityBuilder"/> keeps drawing the procedural box for that band, so the greybox build and CI
    /// never depend on any art being present.
    /// </summary>
    [CreateAssetMenu(menuName = "OpenCity/Modular Facade Palette", fileName = "FacadePalette")]
    public sealed class ModularFacadePalette : ScriptableObject
    {
        [Tooltip("Master switch. Off (or an empty palette) keeps the procedural boxes; on swaps in façade prefabs band by band.")]
        public bool useModularFacades;

        [Tooltip("Edge length of one façade module in metres. Prefabs are authored as a module cube with the pivot at the base " +
                 "centre, so the builder can scale one module to any footprint.")]
        [Min(0.01f)] public float moduleSize = 1f;

        [Tooltip("One entry per building band, in the same order as CityLayoutConfig.palette (0 = lowest band).")]
        public FacadeBand[] bands = new FacadeBand[0];

        /// <summary>True only when the palette is present and its master switch is on.</summary>
        public static bool IsActive(ModularFacadePalette palette) => palette != null && palette.useModularFacades;

        /// <summary>Number of band entries; a palette may have fewer bands than the layout palette, the rest stay procedural.</summary>
        public int BandCount => bands != null ? bands.Length : 0;

        /// <summary>True when this band has at least one non-null prefab to draw.</summary>
        public bool HasPrefabs(int band) => PrefabCount(band) > 0;

        /// <summary>True when any band carries art; the builder uses this for its HUD/diagnostic switch.</summary>
        public bool HasAnyPrefabs
        {
            get
            {
                for (int band = 0; band < BandCount; band++)
                {
                    if (HasPrefabs(band)) return true;
                }

                return false;
            }
        }

        /// <summary>Non-null prefab count for a band; 0 for a missing band or a band whose slots are all empty.</summary>
        public int PrefabCount(int band)
        {
            if (bands == null || band < 0 || band >= bands.Length) return 0;
            GameObject[] facades = bands[band].facades;
            if (facades == null) return 0;

            int count = 0;
            for (int i = 0; i < facades.Length; i++)
            {
                if (facades[i] != null) count++;
            }

            return count;
        }

        /// <summary>
        /// Deterministic pick: the salt is the building's index within its band, so a replayed seed always gets the same façade
        /// on the same lot and a cell never flickers between variants.
        /// </summary>
        public GameObject PrefabFor(int band, int salt)
        {
            int count = PrefabCount(band);
            if (count == 0) return null;

            int wanted = ((salt % count) + count) % count;
            GameObject[] facades = bands[band].facades;
            for (int i = 0; i < facades.Length; i++)
            {
                if (facades[i] == null) continue;
                if (wanted-- == 0) return facades[i];
            }

            return null;
        }

        /// <summary>
        /// Local scale that turns one authored module into this building's footprint and height. Clamped: a zero-sized building
        /// would otherwise produce a degenerate transform and a mesh Unity refuses to draw.
        /// </summary>
        public Vector3 ScaleFor(CityBuilding building)
        {
            float module = Mathf.Max(0.01f, moduleSize);
            return new Vector3(
                Mathf.Max(0.01f, building.Footprint.Width / module),
                Mathf.Max(0.01f, building.Height / module),
                Mathf.Max(0.01f, building.Footprint.Depth / module));
        }

        /// <summary>
        /// Copies the catalog's façade models into the bands they were bucketed for and switches the master switch on when at
        /// least one band got art. Returns the number of bands that gained prefabs, so the caller can tell "no art" from
        /// "art everywhere" without inspecting the array.
        /// </summary>
        public int FillFrom(ArtCatalog catalog)
        {
            if (catalog == null) return 0;

            // New band objects, never mutations of the ones handed in: a copy of the shipped asset must not be able to
            // write through to it just because both share a FacadeBand instance.
            int count = Mathf.Max(ArtCatalog.BandCount, bands != null ? bands.Length : 0);
            var filled = new FacadeBand[count];
            int withArt = 0;

            for (int band = 0; band < count; band++)
            {
                string label = bands != null && band < bands.Length && bands[band] != null && !string.IsNullOrEmpty(bands[band].name)
                    ? bands[band].name
                    : "band" + band;

                GameObject[] facades = catalog.FacadesForBand(band);
                if (facades == null || facades.Length == 0)
                {
                    // No art for this band: keep whatever the template had (usually an empty slot) instead of wiping it.
                    GameObject[] kept = bands != null && band < bands.Length && bands[band] != null ? bands[band].facades : null;
                    filled[band] = new FacadeBand { name = label, facades = kept ?? new GameObject[0] };
                    continue;
                }

                filled[band] = new FacadeBand { name = label, facades = facades };
                withArt++;
            }

            bands = filled;
            if (withArt > 0) useModularFacades = true;
            return withArt;
        }

        /// <summary>
        /// A palette for this run: a copy of <paramref name="template"/> filled from the catalog, so the shipped asset is never
        /// written to at play time. Returns the template untouched when the catalog has no façades, which is how a build
        /// without art keeps the greybox that the asset already describes.
        /// </summary>
        public static ModularFacadePalette FromCatalog(ModularFacadePalette template, ArtCatalog catalog)
        {
            if (catalog == null || !catalog.HasFacades) return template;

            ModularFacadePalette palette = template != null
                ? Instantiate(template)
                : CreateInstance<ModularFacadePalette>();

            if (palette == null) return template;

            // A runtime copy must never be saved over the asset; the copy exists only for this session.
            palette.hideFlags = HideFlags.DontSave;
            return palette.FillFrom(catalog) > 0 ? palette : template;
        }

        void OnValidate()
        {
            moduleSize = Mathf.Max(0.01f, moduleSize);
            if (bands == null) bands = new FacadeBand[0];
            for (int i = 0; i < bands.Length; i++)
            {
                if (bands[i] == null) bands[i] = new FacadeBand();
                if (string.IsNullOrEmpty(bands[i].name)) bands[i].name = "band" + i;
            }
        }
    }

    /// <summary>One building band's façade prefabs; an empty list means the band stays procedural.</summary>
    [Serializable]
    public sealed class FacadeBand
    {
        [Tooltip("Band label, band0 is the lowest band — matches CityLayoutConfig.palette index.")]
        public string name;

        [Tooltip("Prefabs authored on the module grid (facade_a, facade_b, ...); the builder picks one per building.")]
        public GameObject[] facades = new GameObject[0];
    }
}
