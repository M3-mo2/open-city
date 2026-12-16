using System.Collections.Generic;
using UnityEngine;

namespace OpenCity.World
{
    /// <summary>
    /// Vertex-level box assembly for the procedural city: geometry is appended into flat lists so a whole cell becomes a handful of
    /// meshes and the only Mesh.CombineMeshes call per chunk happens at build time, never at runtime.
    /// </summary>
    public static class CityMeshFactory
    {
        /// <summary>Writes 24 vertices and 36 indices for an axis-aligned box, optionally yawed about its centre.</summary>
        public static void AppendBox(List<Vector3> vertices, List<Vector3> normals, List<int> triangles, List<Vector2> uvs,
            float centerX, float centerZ, float sizeX, float sizeZ, float bottomY, float topY, float yawDegrees = 0f)
        {
            float halfX = sizeX * 0.5f;
            float halfZ = sizeZ * 0.5f;
            float cos = Mathf.Cos(yawDegrees * Mathf.Deg2Rad);
            float sin = Mathf.Sin(yawDegrees * Mathf.Deg2Rad);

            // Six faces, four corners each, so normals stay flat without a smoothing pass.
            AppendFace(vertices, normals, triangles, uvs, centerX, centerZ, cos, sin,
                new Vector3(-halfX, bottomY, halfZ), new Vector3(halfX, bottomY, halfZ), new Vector3(halfX, topY, halfZ), new Vector3(-halfX, topY, halfZ),
                new Vector3(0f, 0f, 1f), sizeX, topY - bottomY);
            AppendFace(vertices, normals, triangles, uvs, centerX, centerZ, cos, sin,
                new Vector3(halfX, bottomY, -halfZ), new Vector3(-halfX, bottomY, -halfZ), new Vector3(-halfX, topY, -halfZ), new Vector3(halfX, topY, -halfZ),
                new Vector3(0f, 0f, -1f), sizeX, topY - bottomY);
            AppendFace(vertices, normals, triangles, uvs, centerX, centerZ, cos, sin,
                new Vector3(halfX, bottomY, halfZ), new Vector3(halfX, bottomY, -halfZ), new Vector3(halfX, topY, -halfZ), new Vector3(halfX, topY, halfZ),
                new Vector3(1f, 0f, 0f), sizeZ, topY - bottomY);
            AppendFace(vertices, normals, triangles, uvs, centerX, centerZ, cos, sin,
                new Vector3(-halfX, bottomY, -halfZ), new Vector3(-halfX, bottomY, halfZ), new Vector3(-halfX, topY, halfZ), new Vector3(-halfX, topY, -halfZ),
                new Vector3(-1f, 0f, 0f), sizeZ, topY - bottomY);
            AppendFace(vertices, normals, triangles, uvs, centerX, centerZ, cos, sin,
                new Vector3(-halfX, topY, halfZ), new Vector3(halfX, topY, halfZ), new Vector3(halfX, topY, -halfZ), new Vector3(-halfX, topY, -halfZ),
                new Vector3(0f, 1f, 0f), sizeX, sizeZ);
            AppendFace(vertices, normals, triangles, uvs, centerX, centerZ, cos, sin,
                new Vector3(-halfX, bottomY, -halfZ), new Vector3(halfX, bottomY, -halfZ), new Vector3(halfX, bottomY, halfZ), new Vector3(-halfX, bottomY, halfZ),
                new Vector3(0f, -1f, 0f), sizeX, sizeZ);
        }

        static void AppendFace(List<Vector3> vertices, List<Vector3> normals, List<int> triangles, List<Vector2> uvs,
            float centerX, float centerZ, float cos, float sin,
            Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal, float width, float height)
        {
            int baseIndex = vertices.Count;
            vertices.Add(Rotate(a, centerX, centerZ, cos, sin));
            vertices.Add(Rotate(b, centerX, centerZ, cos, sin));
            vertices.Add(Rotate(c, centerX, centerZ, cos, sin));
            vertices.Add(Rotate(d, centerX, centerZ, cos, sin));

            Vector3 worldNormal = new Vector3(normal.x * cos + normal.z * sin, normal.y, -normal.x * sin + normal.z * cos);
            normals.Add(worldNormal);
            normals.Add(worldNormal);
            normals.Add(worldNormal);
            normals.Add(worldNormal);

            float u = Mathf.Max(0.01f, width);
            float v = Mathf.Max(0.01f, height);
            uvs.Add(new Vector2(0f, 0f));
            uvs.Add(new Vector2(u, 0f));
            uvs.Add(new Vector2(u, v));
            uvs.Add(new Vector2(0f, v));

            triangles.Add(baseIndex);
            triangles.Add(baseIndex + 1);
            triangles.Add(baseIndex + 2);
            triangles.Add(baseIndex);
            triangles.Add(baseIndex + 2);
            triangles.Add(baseIndex + 3);
        }

        static Vector3 Rotate(Vector3 local, float centerX, float centerZ, float cos, float sin) =>
            new Vector3(centerX + local.x * cos + local.z * sin, local.y, centerZ - local.x * sin + local.z * cos);

        /// <summary>
        /// Writes a flat upward-facing quad: 4 vertices and 2 triangles. Road paint is a decal-sized surface, so a stripe is a
        /// quad rather than a box — a twelve-triangle slab would cost six times as much for a face nobody can see.
        /// </summary>
        public static void AppendQuad(List<Vector3> vertices, List<Vector3> normals, List<int> triangles, List<Vector2> uvs,
            float minX, float minZ, float maxX, float maxZ, float y)
        {
            int baseIndex = vertices.Count;
            vertices.Add(new Vector3(minX, y, minZ));
            vertices.Add(new Vector3(minX, y, maxZ));
            vertices.Add(new Vector3(maxX, y, maxZ));
            vertices.Add(new Vector3(maxX, y, minZ));

            for (int i = 0; i < 4; i++) normals.Add(Vector3.up);

            uvs.Add(new Vector2(0f, 0f));
            uvs.Add(new Vector2(0f, maxZ - minZ));
            uvs.Add(new Vector2(maxX - minX, maxZ - minZ));
            uvs.Add(new Vector2(maxX - minX, 0f));

            triangles.Add(baseIndex);
            triangles.Add(baseIndex + 1);
            triangles.Add(baseIndex + 2);
            triangles.Add(baseIndex);
            triangles.Add(baseIndex + 2);
            triangles.Add(baseIndex + 3);
        }

        /// <summary>Materialises a flat vertex stream into a named mesh; empty streams return null so a caller can skip a band.</summary>
        public static Mesh Create(List<Vector3> vertices, List<Vector3> normals, List<int> triangles, List<Vector2> uvs, string name)
        {
            if (vertices == null || vertices.Count == 0) return null;

            var mesh = new Mesh { name = name };
            if (vertices.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// Packs per-palette-band meshes into one mesh with one submesh per band, in band order. This is the single CombineMeshes call
        /// per chunk: after it, the temporary band meshes are destroyed and the combined mesh is the one the ledger owns.
        /// </summary>
        public static Mesh CombineBands(List<Mesh> bandMeshes, string name)
        {
            if (bandMeshes == null || bandMeshes.Count == 0) return null;
            if (bandMeshes.Count == 1)
            {
                bandMeshes[0].name = name;
                return bandMeshes[0];
            }

            var combines = new CombineInstance[bandMeshes.Count];
            for (int i = 0; i < bandMeshes.Count; i++)
            {
                combines[i].mesh = bandMeshes[i];
                combines[i].transform = Matrix4x4.identity;
                combines[i].subMeshIndex = 0;
            }

            var combined = new Mesh { name = name };
            if (bandMeshes.Count > 65000) combined.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            combined.CombineMeshes(combines, false, true);
            combined.RecalculateBounds();
            return combined;
        }

        /// <summary>Unit cube used for ground slabs and any prop that is one box; shared by every chunk so it is never rebuilt.</summary>
        public static Mesh BuildUnitCube()
        {
            var vertices = new List<Vector3>(24);
            var normals = new List<Vector3>(24);
            var triangles = new List<int>(36);
            var uvs = new List<Vector2>(24);
            AppendBox(vertices, normals, triangles, uvs, 0f, 0f, 1f, 1f, -0.5f, 0.5f);
            return Create(vertices, normals, triangles, uvs, "CityUnitCube");
        }
    }
}
