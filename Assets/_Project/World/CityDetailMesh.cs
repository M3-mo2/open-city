using System.Collections.Generic;
using UnityEngine;

namespace OpenCity.World
{
    /// <summary>
    /// Vertex-level geometry for the four street-detail categories, in one place so the builder and the triangle-budget
    /// test assemble exactly the same triangles. Every appender writes into flat lists the caller already owns, so a
    /// chunk build allocates nothing here beyond the mesh it is about to create anyway.
    /// </summary>
    public static class CityDetailMesh
    {
        /// <summary>Triangles one crosswalk stripe costs: a flat quad, top face only.</summary>
        public const int CrosswalkTriangles = 2;

        /// <summary>Triangles one kerb segment costs: a box, because a kerb has a visible top and two visible sides.</summary>
        public const int CurbTriangles = 12;

        /// <summary>Triangles one shopfront band costs: a box standing proud of the façade.</summary>
        public const int StorefrontTriangles = 12;

        /// <summary>Triangles one rooftop box costs (AC unit or parapet segment).</summary>
        public const int RoofTriangles = 12;

        /// <summary>Height the road paint sits above the asphalt, metres: enough to beat z-fighting, below the 5 cm pavement slab.</summary>
        public const float PaintHeight = 0.02f;

        /// <summary>Appends every crosswalk stripe as a flat quad on the asphalt.</summary>
        public static void AppendCrosswalks(CityLayout layout, List<Vector3> vertices, List<Vector3> normals,
            List<int> triangles, List<Vector2> uvs)
        {
            IReadOnlyList<CrosswalkStripe> stripes = layout.Crosswalks;
            for (int i = 0; i < stripes.Count; i++)
            {
                CityRect paint = stripes[i].Surface;
                CityMeshFactory.AppendQuad(vertices, normals, triangles, uvs, paint.MinX, paint.MinZ, paint.MaxX, paint.MaxZ, PaintHeight);
            }
        }

        /// <summary>Appends every kerb segment as a box resting on the ground.</summary>
        public static void AppendCurbs(CityLayout layout, List<Vector3> vertices, List<Vector3> normals,
            List<int> triangles, List<Vector2> uvs)
        {
            IReadOnlyList<CurbStrip> curbs = layout.Curbs;
            for (int i = 0; i < curbs.Count; i++)
            {
                CurbStrip curb = curbs[i];
                CityMeshFactory.AppendBox(vertices, normals, triangles, uvs, curb.Surface.CenterX, curb.Surface.CenterZ,
                    curb.Surface.Width, curb.Surface.Depth, 0f, curb.Height);
            }
        }

        /// <summary>Appends every shopfront band as a slab standing on the ground against its façade.</summary>
        public static void AppendStorefronts(CityLayout layout, List<Vector3> vertices, List<Vector3> normals,
            List<int> triangles, List<Vector2> uvs)
        {
            IReadOnlyList<StorefrontSlot> bands = layout.Storefronts;
            for (int i = 0; i < bands.Count; i++)
            {
                StorefrontSlot band = bands[i];
                CityMeshFactory.AppendBox(vertices, normals, triangles, uvs, band.Surface.CenterX, band.Surface.CenterZ,
                    band.Surface.Width, band.Surface.Depth, 0f, band.Height);
            }
        }

        /// <summary>Appends every rooftop box (AC units and parapet segments) on the roof slab that owns it.</summary>
        public static void AppendRoofFurniture(CityLayout layout, List<Vector3> vertices, List<Vector3> normals,
            List<int> triangles, List<Vector2> uvs)
        {
            IReadOnlyList<RoofFurnitureSlot> slots = layout.RoofFurniture;
            for (int i = 0; i < slots.Count; i++)
            {
                RoofFurnitureSlot slot = slots[i];
                CityMeshFactory.AppendBox(vertices, normals, triangles, uvs, slot.X, slot.Z,
                    slot.SizeX, slot.SizeZ, slot.Y, slot.Top);
            }
        }
    }
}
