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
