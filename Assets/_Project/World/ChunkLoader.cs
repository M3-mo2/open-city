using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace OpenCity.World
{
    /// <summary>One row of the chunk-to-prefab table, wired once so a typo is a visible missing row and not a hole in the city.</summary>
    [Serializable]
    public struct ChunkAddress
    {
        [Tooltip("Chunk X on the grid, may be negative.")]
        public int x;

        [Tooltip("Chunk Z on the grid, may be negative.")]
        public int z;

        [Tooltip("Addressables reference to the chunk prefab, addressed as chunk_{x}_{z}.")]
        public AssetReferenceGameObject prefab;

        [Tooltip("Cached ChunkCoord.Id; filled by the loader at Awake so lookup needs no allocation.")]
        [HideInInspector] public int id;
    }

    /// <summary>The only type that talks to Addressables, turning the director's plan into instantiate/release with no per-frame garbage.</summary>
    [DisallowMultipleComponent]
    public sealed class ChunkLoader : MonoBehaviour
    {
        [Tooltip("World config; the same asset the director and the LOD selector read.")]
        [SerializeField] WorldConfig m_Config;

        [Tooltip("Player or camera transform the residency set is centred on.")]
        [SerializeField] Transform m_Focus;

        [Tooltip("Every chunk prefab in the world. Sorted by id at Awake; missing rows simply never stream.")]
        [SerializeField] ChunkAddress[] m_Chunks = Array.Empty<ChunkAddress>();

        [Tooltip("Parent for streamed chunk roots. Chunks are positioned at the chunk centre, not the origin.")]
        [SerializeField] Transform m_ChunkRoot;

        [Tooltip("Log every failed chunk load with its chunk coordinate.")]
        [SerializeField] bool m_LogFailures = true;

        StreamingDirector m_Director;
        ChunkGrid m_Grid;
        List<ChunkCoord> m_Desired;
        List<ChunkCoord> m_ImpostorCells;
        ChunkCoord m_FocusChunk;
        bool m_HasFocusChunk;

        // Resident instance table: fixed size, linear scan, no dictionary churn in the hot path.
        int[] m_InstanceIds;
        GameObject[] m_Instances;

        // In-flight loads: fixed size, one slot per allowed concurrent load.
        int[] m_PendingIds;
        AsyncOperationHandle<GameObject>[] m_PendingHandles;

        int m_FrameLoads;
        int m_FrameUnloads;

        /// <summary>The residency state machine, exposed for the HUD and for tests that drive it directly.</summary>
        public StreamingDirector Director => m_Director;

        /// <summary>Chunks currently instantiated and active.</summary>
        public int ResidentInstances
        {
            get
            {
                if (m_Instances == null) return 0;
                int count = 0;
                for (int i = 0; i < m_Instances.Length; i++)
                {
                    if (m_Instances[i] != null) count++;
                }

                return count;
            }
        }

        /// <summary>
        /// Cells the impostor atlas must cover: the residency ring plus the rings still rendered as billboards.
        /// Rebuilt only when the focus chunk changes, and only so the atlas builder and the perf tests can read it.
        /// </summary>
        public IReadOnlyList<ChunkCoord> ImpostorRing => m_ImpostorCells;

        /// <summary>Loads dispatched in the last Update, for the on-screen streaming readout.</summary>
        public int FrameLoads => m_FrameLoads;

        /// <summary>Releases dispatched in the last Update.</summary>
        public int FrameUnloads => m_FrameUnloads;

        /// <summary>Wires the focus target from code (bootstrap) instead of the inspector.</summary>
        public void Bind(Transform focus) => m_Focus = focus;

        void Awake()
        {
            if (m_Config == null)
            {
                Debug.LogError("ChunkLoader: no WorldConfig assigned, streaming is disabled.", this);
                enabled = false;
                return;
            }

            m_Grid = m_Config.BuildGrid();
            m_Director = new StreamingDirector(m_Config);

            int keep = 2 * m_Config.residencyRadius + 1;
            m_Desired = new List<ChunkCoord>(keep * keep);
            int impostorSpan = 2 * m_Config.impostorRadius + 1;
            m_ImpostorCells = new List<ChunkCoord>(impostorSpan * impostorSpan);
            m_InstanceIds = new int[m_Config.maxResidentChunks + m_Config.maxConcurrentLoads];
            m_Instances = new GameObject[m_InstanceIds.Length];
            m_PendingIds = new int[m_Config.maxConcurrentLoads];
            m_PendingHandles = new AsyncOperationHandle<GameObject>[m_Config.maxConcurrentLoads];

            if (m_ChunkRoot == null) m_ChunkRoot = transform;

            for (int i = 0; i < m_Chunks.Length; i++)
            {
                m_Chunks[i].id = new ChunkCoord(m_Chunks[i].x, m_Chunks[i].z).Id;
            }

            Array.Sort(m_Chunks, CompareAddresses);
        }

        void Update()
        {
            if (m_Director == null || m_Focus == null) return;

            m_FrameLoads = 0;
            m_FrameUnloads = 0;

            ChunkCoord focus = m_Grid.WorldToChunk(m_Focus.position);
            if (!m_HasFocusChunk || focus != m_FocusChunk)
            {
                m_FocusChunk = focus;
                m_HasFocusChunk = true;
                m_Grid.SquareNeighbourhood(focus, m_Config.impostorRadius, m_ImpostorCells);
            }

            m_Grid.SquareNeighbourhood(m_FocusChunk, m_Config.residencyRadius, m_Desired);

            StreamingBudget budget = StreamingBudget.FromConfig(m_Config);

            // Poll before the tick so a slot freed this frame is offered to the director in the same frame.
            PollPendingLoads();
            m_Director.Tick(Time.deltaTime, m_Desired, budget);
            ExecuteOperations();
        }

        void OnDestroy()
        {
            for (int i = 0; i < m_PendingHandles.Length; i++)
            {
                if (m_PendingHandles[i].IsValid()) Addressables.Release(m_PendingHandles[i]);
                m_PendingHandles[i] = default;
            }

            for (int i = 0; i < m_Instances.Length; i++)
            {
                if (m_Instances[i] == null) continue;
                Addressables.ReleaseInstance(m_Instances[i]);
                m_Instances[i] = null;
            }
        }

        /// <summary>Completes or fails in-flight loads; called before dispatching, so a freed slot is reused the same frame.</summary>
        void PollPendingLoads()
        {
            for (int i = 0; i < m_PendingHandles.Length; i++)
            {
                if (!m_PendingHandles[i].IsValid()) continue;

                AsyncOperationHandle<GameObject> handle = m_PendingHandles[i];
                if (!handle.IsDone) continue;

                ChunkCoord coord = ChunkCoord.FromId(m_PendingIds[i]);
                m_PendingIds[i] = 0;
                m_PendingHandles[i] = default;

                GameObject instance = handle.Status == AsyncOperationStatus.Succeeded ? handle.Result : null;
                if (instance == null)
                {
                    if (handle.IsValid()) Addressables.Release(handle);
                    m_Director.NotifyLoadFailed(coord);
                    if (m_LogFailures) Debug.LogWarning("ChunkLoader: load failed for " + coord, this);
                    continue;
                }

                instance.transform.SetParent(m_ChunkRoot, false);
                instance.SetActive(true); // the prefab ships inactive; activation is the load completing
                StoreInstance(coord, instance);
                m_Director.NotifyLoadCompleted(coord);
            }
        }

        /// <summary>Runs the director's plan for this frame: it has already priced each operation against the budget.</summary>
        void ExecuteOperations()
        {
            IReadOnlyList<StreamOperation> operations = m_Director.Operations;
            for (int i = 0; i < operations.Count; i++)
            {
                StreamOperation op = operations[i];
                if (op.Kind == StreamOperationKind.Load) DispatchLoad(op.Coord);
                else DispatchUnload(op.Coord);
            }
        }

        void DispatchLoad(ChunkCoord coord)
        {
            int slot = FreePendingSlot();
            if (slot < 0)
            {
                // The director allowed a load the loader has no slot for (concurrency was lowered in the inspector).
                m_Director.NotifyLoadFailed(coord);
                return;
            }

            AssetReferenceGameObject prefab = FindPrefab(coord);
            if (prefab == null || !prefab.RuntimeKeyIsValid())
            {
                if (m_LogFailures) Debug.LogWarning("ChunkLoader: no prefab for " + coord, this);
                m_Director.NotifyLoadFailed(coord);
                return;
            }

            Vector3 position = m_Grid.ChunkCentre(coord);
            AsyncOperationHandle<GameObject> handle = prefab.InstantiateAsync(position, Quaternion.identity, m_ChunkRoot);
            m_PendingIds[slot] = coord.Id;
            m_PendingHandles[slot] = handle;
            m_FrameLoads++;
        }

        void DispatchUnload(ChunkCoord coord)
        {
            for (int i = 0; i < m_InstanceIds.Length; i++)
            {
                if (m_InstanceIds[i] != coord.Id || m_Instances[i] == null) continue;

                Addressables.ReleaseInstance(m_Instances[i]);
                m_Instances[i] = null;
                m_InstanceIds[i] = 0;
                break;
            }

            // ReleaseInstance destroys the instance at the end of the frame, so the memory is already spoken for by
            // the time the director books the release; the callback is what lets the policy leave Evicting.
            m_FrameUnloads++;
            m_Director.NotifyUnloadCompleted(coord);
        }

        void StoreInstance(ChunkCoord coord, GameObject instance)
        {
            for (int i = 0; i < m_Instances.Length; i++)
            {
                if (m_Instances[i] != null) continue;
                m_Instances[i] = instance;
                m_InstanceIds[i] = coord.Id;
                return;
            }

            // Over the instance ceiling: keep the policy honest by dropping the oldest slot.
            if (m_Instances[0] != null) Addressables.ReleaseInstance(m_Instances[0]);
            m_Instances[0] = instance;
            m_InstanceIds[0] = coord.Id;
        }

        int FreePendingSlot()
        {
            for (int i = 0; i < m_PendingHandles.Length; i++)
            {
                if (!m_PendingHandles[i].IsValid()) return i;
            }

            return -1;
        }

        AssetReferenceGameObject FindPrefab(ChunkCoord coord)
        {
            int id = coord.Id;
            int lo = 0;
            int hi = m_Chunks.Length - 1;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1;
                int midId = m_Chunks[mid].id;
                if (midId == id) return m_Chunks[mid].prefab;
                if (midId < id) lo = mid + 1;
                else hi = mid - 1;
            }

            return null;
        }

        static int CompareAddresses(ChunkAddress a, ChunkAddress b) => a.id.CompareTo(b.id);

        void OnDrawGizmosSelected()
        {
            if (m_Config == null) return;
            Gizmos.color = new Color(0.25f, 0.9f, 0.9f, 0.35f);
            var grid = m_Config.BuildGrid();
            Gizmos.DrawWireCube(new Vector3(grid.WorldSize * 0.5f, 0f, grid.WorldSize * 0.5f),
                new Vector3(grid.WorldSize, 0.1f, grid.WorldSize));
        }
    }
}
