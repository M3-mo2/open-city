namespace OpenCity.World
{
    /// <summary>The five states a chunk moves through; naming them turns the policy into a table instead of nested booleans.</summary>
    public enum ChunkLoadState
    {
        /// <summary>Nothing loaded; no prefab instance, no texture set.</summary>
        Unloaded = 0,

        /// <summary>Wanted this frame, waiting for a load slot; still nothing in memory.</summary>
        Queued = 1,

        /// <summary>An Addressables handle is in flight.</summary>
        Loading = 2,

        /// <summary>Prefab instantiated and active; counted against the resident budget.</summary>
        Resident = 3,

        /// <summary>Release issued; the instance is being torn down and memory handed back.</summary>
        Evicting = 4
    }

    /// <summary>What the director asks the loader to do this frame; the loader owns the actual Addressables call.</summary>
    public enum StreamOperationKind
    {
        /// <summary>Load and instantiate a chunk prefab (Unloaded/Queued -> Loading).</summary>
        Load = 0,

        /// <summary>Release a chunk prefab and its asset handles (Resident -> Evicting).</summary>
        Unload = 1
    }

    /// <summary>One unit of work for this frame, a struct in a reused list so a steady-state frame allocates nothing.</summary>
    public readonly struct StreamOperation
    {
        public readonly ChunkCoord Coord;
        public readonly StreamOperationKind Kind;
        public readonly int RingDistance;

        public StreamOperation(ChunkCoord coord, StreamOperationKind kind, int ringDistance)
        {
            Coord = coord;
            Kind = kind;
            RingDistance = ringDistance;
        }

        public override string ToString() => Kind + " " + Coord + " ring " + RingDistance;
    }

    /// <summary>The per-frame envelope: a millisecond allowance plus a hard operation cap, priced by a cost model.</summary>
    public struct StreamingBudget
    {
        /// <summary>Main-thread milliseconds available this frame.</summary>
        public float Milliseconds;

        /// <summary>Modeled cost of one load, ms.</summary>
        public float LoadCostMs;

        /// <summary>Modeled cost of one release, ms.</summary>
        public float UnloadCostMs;

        /// <summary>Hard cap on operations this frame; 0 or less means only the millisecond budget applies.</summary>
        public int MaxOperations;

        /// <summary>Milliseconds already spent this frame; advanced by <see cref="Spend"/>.</summary>
        public float SpentMs;

        /// <summary>Operations already dispatched this frame.</summary>
        public int Count;

        public static StreamingBudget FromConfig(WorldConfig config, int frameLimitOverride = 0)
        {
            return new StreamingBudget
            {
                Milliseconds = config.loadBudgetMsPerFrame,
                LoadCostMs = config.estimatedChunkLoadMs,
                UnloadCostMs = config.estimatedChunkUnloadMs,
                MaxOperations = frameLimitOverride > 0 ? frameLimitOverride : config.maxOperationsPerFrame,
                SpentMs = 0f,
                Count = 0
            };
        }

        /// <summary>True when one more operation of this kind still fits the envelope.</summary>
        public bool CanAfford(StreamOperationKind kind)
        {
            if (MaxOperations > 0 && Count >= MaxOperations) return false;
            return SpentMs + CostOf(kind) <= Milliseconds + 1e-4f;
        }

        /// <summary>Modeled cost of one operation of this kind, ms.</summary>
        public float CostOf(StreamOperationKind kind) =>
            kind == StreamOperationKind.Load ? LoadCostMs : UnloadCostMs;

        /// <summary>Books the cost and the count for one dispatched operation.</summary>
        public void Spend(StreamOperationKind kind)
        {
            SpentMs += CostOf(kind);
            Count++;
        }
    }

    /// <summary>
    /// Per-chunk bookkeeping the director needs but nobody else should see: when it was last wanted, how many times
    /// it failed, how long it has been out of range. Kept as a class so the table can be indexed in place.
    /// </summary>
    internal sealed class ChunkRecord
    {
        public ChunkCoord Coord;     // carried so operations need no reverse lookup
        public ChunkLoadState State;
        public int RingDistance;
        public float OutsideSince;   // director time the chunk first left the keep radius
        public float RetryAt;        // director time a failed chunk may be retried
        public int Failures;
        public bool WantedThisFrame;
        public bool CancelEviction;  // wanted again after the release was issued

        public int Key => Coord.Id;

        public void Reset()
        {
            Coord = default;
            State = ChunkLoadState.Unloaded;
            RingDistance = int.MaxValue;
            OutsideSince = -1f;
            RetryAt = 0f;
            Failures = 0;
            WantedThisFrame = false;
            CancelEviction = false;
        }
    }
}
