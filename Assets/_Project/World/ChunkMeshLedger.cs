using System.Collections.Generic;
using UnityEngine;

namespace OpenCity.World
{
    /// <summary>
    /// Owns the generated meshes of one built chunk and destroys every one of them on unload: a destroyed GameObject does not free a
    /// Mesh, and on WebGL that leak is the whole tab.
    /// </summary>
    public sealed class ChunkMeshLedger
    {
        static int s_TotalLive;

        readonly List<Mesh> m_Meshes;

        public ChunkMeshLedger(int capacity = 8)
        {
            m_Meshes = new List<Mesh>(capacity < 1 ? 1 : capacity);
        }

        /// <summary>Meshes this chunk still owns.</summary>
        public int Count => m_Meshes.Count;

        /// <summary>Meshes owned by every live chunk in the process; the bookkeeping test drives this back to zero.</summary>
        public static int TotalLiveMeshes => s_TotalLive;

        /// <summary>Mesh at an index, for diagnostics.</summary>
        public Mesh this[int index] => m_Meshes[index];

        /// <summary>Takes ownership of a freshly built mesh; a null mesh is ignored so a skipped band needs no branch at the call site.</summary>
        public void Track(Mesh mesh)
        {
            if (mesh == null) return;
            m_Meshes.Add(mesh);
            s_TotalLive++;
        }

        /// <summary>Destroys every tracked mesh and empties the ledger; the counter returning to its baseline is the unload contract.</summary>
        public void ReleaseAll()
        {
            for (int i = 0; i < m_Meshes.Count; i++)
            {
                Mesh mesh = m_Meshes[i];
                if (mesh == null) continue;
                DestroyNow(mesh);
                s_TotalLive--;
            }

            m_Meshes.Clear();
        }

        /// <summary>
        /// Destroys immediately outside play mode: Object.Destroy is deferred and, in the editor, Unity logs
        /// "Destroy may not be called from edit mode" and keeps the object alive - which is exactly the leak this
        /// ledger exists to prevent, so EditMode tests would report a phantom mesh.
        /// </summary>
        internal static void DestroyNow(Object target)
        {
            if (target == null) return;
            if (Application.isPlaying) Object.Destroy(target);
            else Object.DestroyImmediate(target);
        }
    }
}
