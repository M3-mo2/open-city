using System.Collections.Generic;
using UnityEngine;

namespace OpenCity.World
{
    /// <summary>The residency policy — five states per chunk plus hysteresis — with no Unity object, I/O or clock it does not own.</summary>
    public sealed class StreamingDirector
    {
        readonly WorldConfig m_Config;
        readonly Dictionary<int, ChunkRecord> m_Records;
        readonly Stack<ChunkRecord> m_Pool = new Stack<ChunkRecord>(64);
        readonly List<ChunkRecord> m_Wanted = new List<ChunkRecord>(64);
        readonly List<ChunkRecord> m_Evictions = new List<ChunkRecord>(32);
        readonly List<int> m_PruneKeys = new List<int>(64);
        readonly List<StreamOperation> m_Operations = new List<StreamOperation>(16);
        readonly int m_TableCapacity;
        readonly System.Comparison<ChunkRecord> m_NearestFirst;
        readonly System.Comparison<ChunkRecord> m_FarthestFirst;

        int m_ResidentCount;
        int m_LoadingCount;
        int m_QueuedCount;
        int m_EvictingCount;
        float m_Now;

        public StreamingDirector(WorldConfig config)
        {
            if (config == null) throw new System.ArgumentNullException(nameof(config));
            m_Config = config;

            int keep = 2 * config.KeepRadius + 1;
            int cellCount = config.chunksPerAxis * config.chunksPerAxis;
            m_TableCapacity = Mathf.Min(cellCount, Mathf.Max(64, (keep * keep) * 4));
            m_Records = new Dictionary<int, ChunkRecord>(m_TableCapacity);

            // Every record the table can hold is allocated up front and recycled through the pool, so first-time
            // bookkeeping for a newly seen chunk costs no managed allocation either — a long drive would otherwise
            // hand the GC a few hundred bytes per new cell.
            for (int i = 0; i < m_TableCapacity; i++) m_Pool.Push(new ChunkRecord());

            // Cached delegates: a method group converted at the call site would allocate a Comparison every frame.
            m_NearestFirst = CompareNearestFirst;
            m_FarthestFirst = CompareFarthestFirst;
        }

        /// <summary>Director clock in seconds; advanced by <see cref="Tick"/>, not by Unity, so tests own time.</summary>
        public float Now => m_Now;

        /// <summary>Operations decided this frame; valid until the next <see cref="Tick"/>.</summary>
        public IReadOnlyList<StreamOperation> Operations => m_Operations;

        /// <summary>Chunks that are loaded and active.</summary>
        public int ResidentCount => m_ResidentCount;

        /// <summary>Chunk loads currently in flight.</summary>
        public int LoadingCount => m_LoadingCount;

        /// <summary>Chunks wanted but waiting for a slot.</summary>
        public int QueuedCount => m_QueuedCount;

        /// <summary>Chunks whose release is in flight.</summary>
        public int EvictingCount => m_EvictingCount;

        /// <summary>Distinct chunks the director has a record for; bounded by the table capacity.</summary>
        public int TrackedCount => m_Records.Count;

        /// <summary>Current state of a chunk; unknown chunks read as <see cref="ChunkLoadState.Unloaded"/>.</summary>
        public ChunkLoadState StateOf(ChunkCoord coord)
        {
            return m_Records.TryGetValue(coord.Id, out ChunkRecord record) ? record.State : ChunkLoadState.Unloaded;
        }

        /// <summary>Consecutive failed loads for a chunk, for diagnostics and retry assertions.</summary>
        public int FailuresOf(ChunkCoord coord)
        {
            return m_Records.TryGetValue(coord.Id, out ChunkRecord record) ? record.Failures : 0;
        }

        /// <summary>True while an Addressables handle for the chunk is in flight.</summary>
        public bool IsInFlight(ChunkCoord coord) => StateOf(coord) == ChunkLoadState.Loading;

        /// <summary>Loader callback: the prefab is instantiated and active.</summary>
        public void NotifyLoadCompleted(ChunkCoord coord)
        {
            if (!m_Records.TryGetValue(coord.Id, out ChunkRecord record)) return;
            if (record.State != ChunkLoadState.Loading) return;

            record.Failures = 0;
            record.RetryAt = 0f;
            SetState(record, ChunkLoadState.Resident);

            if (!record.WantedThisFrame)
            {
                // Loaded after it stopped being wanted: charge it the hysteresis time it never served, so the next
                // tick evicts it instead of leaving dead memory resident.
                record.OutsideSince = m_Now - m_Config.unloadHysteresisSeconds - 1f;
            }
            else
            {
                record.OutsideSince = -1f;
            }
        }

        /// <summary>Loader callback: the handle failed; the chunk goes back to Unloaded with exponential backoff.</summary>
        public void NotifyLoadFailed(ChunkCoord coord)
        {
            if (!m_Records.TryGetValue(coord.Id, out ChunkRecord record)) return;
            if (record.State != ChunkLoadState.Loading) return;

            SetState(record, ChunkLoadState.Unloaded);
            record.Failures++;
            float delay = m_Config.retryBaseDelaySeconds *
                          Mathf.Pow(2f, Mathf.Min(record.Failures - 1, 8));
            record.RetryAt = m_Now + Mathf.Min(delay, m_Config.retryMaxDelaySeconds);
            record.OutsideSince = -1f;
            record.CancelEviction = false;
        }

        /// <summary>Loader callback: the instance is destroyed and memory handed back.</summary>
        public void NotifyUnloadCompleted(ChunkCoord coord)
        {
            if (!m_Records.TryGetValue(coord.Id, out ChunkRecord record)) return;
            if (record.State != ChunkLoadState.Evicting) return;

            SetState(record, ChunkLoadState.Unloaded);
            record.OutsideSince = -1f;
            if (record.CancelEviction)
            {
                // It became wanted again while the release was in flight: let the next tick queue it afresh.
                record.CancelEviction = false;
                record.RetryAt = 0f;
            }
        }

        /// <summary>Clears every record; used when the world is torn down or a test restarts the scenario.</summary>
        public void Reset()
        {
            foreach (var pair in m_Records)
            {
                pair.Value.Reset();
                m_Pool.Push(pair.Value);
            }

            m_Records.Clear();
            m_Operations.Clear();
            m_Wanted.Clear();
            m_Evictions.Clear();
            m_PruneKeys.Clear();
            m_ResidentCount = 0;
            m_LoadingCount = 0;
            m_QueuedCount = 0;
            m_EvictingCount = 0;
            m_Now = 0f;
        }

        /// <summary>
        /// Advances the machine one frame: marks what is wanted, starts queuing, hands out load slots inside the budget,
        /// and starts evictions for what has been out of range long enough. Writes the frame's operations into
        /// <see cref="Operations"/>; allocates nothing once the chunk table has settled.
        /// </summary>
        public void Tick(float deltaTime, IReadOnlyList<ChunkCoord> desired, StreamingBudget budget)
        {
            if (desired == null) throw new System.ArgumentNullException(nameof(desired));
            if (deltaTime < 0f) deltaTime = 0f;

            m_Now += deltaTime;
            m_Operations.Clear();
            m_Wanted.Clear();
            m_Evictions.Clear();

            // Clear last frame's "wanted" flags: the loader's completion callbacks read them, so they must survive
            // until the next Tick, which is why the reset happens here and not at the end of the frame.
            foreach (var pair in m_Records) pair.Value.WantedThisFrame = false;

            ChunkCoord focus = desired.Count > 0 ? desired[0] : default;
            int keepRadius = m_Config.KeepRadius;

            // ---- 1. desired: reset dwell timers, queue what is missing, and remember what came back.
            for (int i = 0; i < desired.Count; i++)
            {
                ChunkCoord coord = desired[i];
                ChunkRecord record = GetOrCreate(coord);
                record.WantedThisFrame = true;
                record.RingDistance = coord.RingDistance(focus);
                m_Wanted.Add(record);

                if (record.OutsideSince >= 0f) record.OutsideSince = -1f;

                switch (record.State)
                {
                    case ChunkLoadState.Evicting:
                        // Release already issued; reload once the loader confirms the instance is gone.
                        record.CancelEviction = true;
                        break;

                    case ChunkLoadState.Unloaded:
                        if (m_Now >= record.RetryAt) SetState(record, ChunkLoadState.Queued);
                        break;
                }
            }

            // ---- 2. everything previously tracked that is not wanted this frame.
            MarkUnwanted(focus, keepRadius);

            m_Wanted.Sort(m_NearestFirst);

            // Memory pressure is "what is resident plus what we still want exceeds the ceiling": the queue counts,
            // because those chunks are about to become resident and there will be no room for them. Under pressure
            // the release outranks the load, which is the difference between a hitch and an out-of-memory tab.
            bool pressure = ProjectedResidents > m_Config.maxResidentChunks;
            if (pressure)
            {
                DispatchEvictions(budget, true);
                DispatchLoads(budget);
            }
            else
            {
                DispatchLoads(budget);
                DispatchEvictions(budget, false);
            }

            PruneIfNeeded();
        }

        void MarkUnwanted(ChunkCoord focus, int keepRadius)
        {
            bool haveFocus = m_Wanted.Count > 0;

            foreach (var pair in m_Records)
            {
                ChunkRecord record = pair.Value;
                if (record.WantedThisFrame) continue;

                // No wanted set means nobody is driving the world (loading screen, cutscene): treat every chunk as
                // infinitely far so the dwell timer can run it down instead of keeping a stale ring distance.
                record.RingDistance = haveFocus ? ChunkCoord.FromId(pair.Key).RingDistance(focus) : int.MaxValue;

                switch (record.State)
                {
                    case ChunkLoadState.Queued:
                        // Nothing was loaded, so dropping it costs nothing and needs no budget.
                        SetState(record, ChunkLoadState.Unloaded);
                        record.OutsideSince = -1f;
                        break;

                    case ChunkLoadState.Resident:
                        bool inBand = record.RingDistance <= keepRadius;
                        if (inBand) record.OutsideSince = -1f;                 // band chunk: dwell clock stays at zero
                        else if (record.OutsideSince < 0f) record.OutsideSince = m_Now;

                        // Every unwanted resident is offered to DispatchEvictions, which normally enforces the band and
                        // the dwell timer — but a chunk inside the band is still evictable when the ceiling is in
                        // danger, because no hysteresis is worth a tab that runs out of memory.
                        m_Evictions.Add(record);
                        break;

                    case ChunkLoadState.Evicting:
                        record.CancelEviction = false; // still unwanted, so finish the release
                        break;
                }
            }

            m_Evictions.Sort(m_FarthestFirst);
        }

        /// <summary>Residents now plus everything already on its way in; the number the ceiling is really about.</summary>
        int ProjectedResidents => m_ResidentCount + m_LoadingCount + m_QueuedCount;

        void DispatchLoads(StreamingBudget budget)
        {
            int maxInFlight = m_Config.maxConcurrentLoads;
            for (int i = 0; i < m_Wanted.Count; i++)
            {
                ChunkRecord record = m_Wanted[i];
                if (record.State != ChunkLoadState.Queued) continue;
                if (m_LoadingCount >= maxInFlight) break;
                if (!budget.CanAfford(StreamOperationKind.Load)) break;

                SetState(record, ChunkLoadState.Loading);
                budget.Spend(StreamOperationKind.Load);
                m_Operations.Add(new StreamOperation(record.Coord, StreamOperationKind.Load, record.RingDistance));
            }
        }

        void DispatchEvictions(StreamingBudget budget, bool pressure)
        {
            for (int i = 0; i < m_Evictions.Count; i++)
            {
                ChunkRecord record = m_Evictions[i];
                if (record.State != ChunkLoadState.Resident) continue;

                if (!pressure)
                {
                    // Hysteresis: a chunk inside the keep band stays, and one outside it must have served its dwell.
                    if (record.RingDistance <= m_Config.KeepRadius) continue;
                    if (m_Now - record.OutsideSince < m_Config.unloadHysteresisSeconds) continue;
                }
                if (!budget.CanAfford(StreamOperationKind.Unload)) break;

                SetState(record, ChunkLoadState.Evicting);
                budget.Spend(StreamOperationKind.Unload);
                m_Operations.Add(new StreamOperation(record.Coord, StreamOperationKind.Unload, record.RingDistance));

                if (pressure) pressure = ProjectedResidents > m_Config.maxResidentChunks;
            }
        }

        ChunkRecord GetOrCreate(ChunkCoord coord)
        {
            int key = coord.Id;
            if (m_Records.TryGetValue(key, out ChunkRecord record)) return record;

            record = m_Pool.Count > 0 ? m_Pool.Pop() : new ChunkRecord();
            record.Reset();
            record.Coord = coord;
            record.RingDistance = int.MaxValue;
            m_Records[key] = record;
            return record;
        }

        void SetState(ChunkRecord record, ChunkLoadState next)
        {
            ChunkLoadState previous = record.State;
            if (previous == next) return;

            switch (previous)
            {
                case ChunkLoadState.Resident: m_ResidentCount--; break;
                case ChunkLoadState.Loading: m_LoadingCount--; break;
                case ChunkLoadState.Queued: m_QueuedCount--; break;
                case ChunkLoadState.Evicting: m_EvictingCount--; break;
            }

            switch (next)
            {
                case ChunkLoadState.Resident: m_ResidentCount++; break;
                case ChunkLoadState.Loading: m_LoadingCount++; break;
                case ChunkLoadState.Queued: m_QueuedCount++; break;
                case ChunkLoadState.Evicting: m_EvictingCount++; break;
            }

            record.State = next;
        }

        /// <summary>
        /// The record table must never grow without bound: a long drive touches the whole map. Dropping the bookkeeping
        /// of a chunk that is unloaded and unwanted costs nothing but its retry timer, which is zero anyway.
        /// </summary>
        void PruneIfNeeded()
        {
            int softCap = (m_TableCapacity * 3) / 4;
            if (m_Records.Count <= softCap) return;

            m_PruneKeys.Clear();
            foreach (var pair in m_Records)
            {
                if (pair.Value.State == ChunkLoadState.Unloaded && !pair.Value.WantedThisFrame)
                {
                    m_PruneKeys.Add(pair.Key);
                }
            }

            for (int i = 0; i < m_PruneKeys.Count && m_Records.Count > softCap; i++)
            {
                if (!m_Records.TryGetValue(m_PruneKeys[i], out ChunkRecord record)) continue;
                m_Records.Remove(m_PruneKeys[i]);
                record.Reset();
                m_Pool.Push(record);
            }
        }

        int CompareNearestFirst(ChunkRecord a, ChunkRecord b)
        {
            if (a.RingDistance != b.RingDistance) return a.RingDistance < b.RingDistance ? -1 : 1;
            return a.Key.CompareTo(b.Key);
        }

        int CompareFarthestFirst(ChunkRecord a, ChunkRecord b)
        {
            if (a.RingDistance != b.RingDistance) return a.RingDistance > b.RingDistance ? -1 : 1;
            return a.Key.CompareTo(b.Key);
        }
    }
}
