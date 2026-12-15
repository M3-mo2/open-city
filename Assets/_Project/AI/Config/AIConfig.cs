using UnityEngine;

namespace OpenCity.AI
{
    /// <summary>
    /// Every number the traffic, pedestrian and signal code reads, so the whole AI population is retuned by an asset
    /// edit and the WebGL CPU budget stays a design decision rather than a constant buried in a loop.
    /// </summary>
    [CreateAssetMenu(menuName = "OpenCity/AI Config", fileName = "AIConfig")]
    public sealed class AIConfig : ScriptableObject
    {
        [Header("Population")]
        [Tooltip("Vehicles stepped with full IDM car-following per frame. Eight is what the physics budget allows.")]
        [Min(0)] public int maxSimulatedVehicles = 8;

        [Tooltip("Vehicles that only replay a pre-baked motion, so a busy street still reads as busy.")]
        [Min(0)] public int maxKinematicVehicles = 24;

        [Tooltip("Pedestrians walking their path per frame.")]
        [Min(0)] public int maxPedestrians = 24;

        [Header("Spawning")]
        [Tooltip("Distance from the camera inside which a new vehicle may appear, m.")]
        [Min(1f)] public float spawnRadius = 120f;

        [Tooltip("Distance beyond which a kinematic vehicle is removed, m. Larger than the spawn radius on purpose.")]
        [Min(2f)] public float despawnRadius = 180f;

        [Tooltip("Metres a full vehicle must come inside the spawn radius before it is promoted. Kills boundary churn.")]
        [Min(0f)] public float spawnHysteresis = 8f;

        [Tooltip("Metres past the despawn radius a kinematic vehicle must go before it is released. Kills boundary churn.")]
        [Min(0f)] public float despawnHysteresis = 12f;

        [Header("Lanes")]
        [Tooltip("Default urban lane limit, m/s (50 km/h).")]
        [Min(1f)] public float laneSpeedLimit = 13.9f;

        [Tooltip("Arterial lane limit, m/s (70 km/h).")]
        [Min(1f)] public float arterialSpeedLimit = 19.4f;

        [Tooltip("Lane width, m. Must be at least VehicleConfig.trackWidth plus two door-widths (1.58 + 1.2).")]
        [Min(1f)] public float laneWidth = 3.2f;

        [Tooltip("Bumper-to-bumper vehicle length used for standstill spacing, m. A hatchback is 4.2 to 4.5.")]
        [Min(1f)] public float vehicleLength = 4.4f;

        [Header("Car Following (IDM)")]
        [Tooltip("Time headway at free flow, s. 1.4 is a calm urban driver.")]
        [Min(0.2f)] public float safeHeadwaySeconds = 1.4f;

        [Tooltip("Standstill bumper gap, m. The IDM rest gap and the junction creep limit.")]
        [Min(0.1f)] public float minimumGap = 2f;

        [Tooltip("Comfortable braking, m/s^2. The hard cap is 1.5x this; the stop-line planner uses the full value.")]
        [Min(0.5f)] public float brakingDeceleration = 3f;

        [Tooltip("Free-flow acceleration, m/s^2. What a car pulls away with at a green light.")]
        [Min(0.1f)] public float comfortableAcceleration = 1.6f;

        [Tooltip("IDM free-flow exponent. 4 is the published value and what stops the approach being too eager.")]
        [Min(1f)] public float idmDelta = 4f;

        [Tooltip("Lateral acceleration a lane's curvature may demand, m/s^2. Sets the curve speed cap sqrt(a/kappa).")]
        [Min(0.5f)] public float lateralAccelerationLimit = 3.5f;

        [Tooltip("How far ahead the simulator looks for a leader or a stop line, m.")]
        [Min(1f)] public float lookAheadDistance = 35f;

        [Header("Pedestrians")]
        [Tooltip("Slowest walker, m/s.")]
        [Min(0.1f)] public float pedestrianWalkSpeedMin = 1.1f;

        [Tooltip("Fastest walker, m/s.")]
        [Min(0.1f)] public float pedestrianWalkSpeedMax = 1.6f;

        [Tooltip("Seconds a pedestrian waits at a crossing before stepping off, even on a green man.")]
        [Min(0f)] public float crossingWaitSeconds = 1.5f;

        [Tooltip("Radius inside which a pedestrian steers around another, m.")]
        [Min(0.1f)] public float pedestrianAvoidRadius = 1.6f;

        [Tooltip("Weight of the avoidance push relative to the path direction.")]
        [Min(0f)] public float pedestrianAvoidStrength = 1.2f;

        [Tooltip("Hard cap on heading change, degrees per second. This is what stops a walker jittering on a corner.")]
        [Range(30f, 720f)] public float maxTurnRateDegreesPerSecond = 240f;

        [Header("Signals")]
        [Tooltip("Shortest green, s. A green shorter than this cannot clear the queue it started with.")]
        [Min(1f)] public float minGreenSeconds = 8f;

        [Tooltip("Longest green before the cycle moves on, s.")]
        [Min(2f)] public float maxGreenSeconds = 30f;

        [Tooltip("Amber, s.")]
        [Min(0.5f)] public float amberSeconds = 3f;

        [Tooltip("All-red clearance between conflicting groups, s. Must exceed the junction crossing time.")]
        [Min(0.5f)] public float allRedClearanceSeconds = 2f;

        [Header("Budget")]
        [Tooltip("Main-thread milliseconds the AI may spend per frame on WebGL. The rest of the frame is streaming.")]
        [Min(0.01f)] public float aiBudgetMsPerFrame = 0.5f;

        [Tooltip("Modelled cost of stepping one full vehicle, ms. Used to slice the per-frame work, not measured.")]
        [Min(0.001f)] public float costPerSimulatedVehicleMs = 0.06f;

        [Tooltip("Modelled cost of stepping one pedestrian, ms.")]
        [Min(0.001f)] public float costPerPedestrianMs = 0.004f;

        /// <summary>Distance at which a despawned vehicle may be promoted to full again; below the spawn radius by design.</summary>
        public float FullEnterRadius => Mathf.Max(0f, spawnRadius - spawnHysteresis);

        /// <summary>Distance past which a full vehicle drops to kinematic.</summary>
        public float FullLeaveRadius => spawnRadius + spawnHysteresis;

        /// <summary>Distance at which a despawned vehicle may become kinematic again.</summary>
        public float KinematicEnterRadius => Mathf.Max(0f, despawnRadius - despawnHysteresis);

        /// <summary>Distance past which a kinematic vehicle is released to the pool.</summary>
        public float KinematicLeaveRadius => despawnRadius + despawnHysteresis;

        /// <summary>Curve speed cap from lateral acceleration, never above the posted limit.</summary>
        public float CurveSpeedLimit(float speedLimit, float curvature)
        {
            if (curvature <= 0.0001f) return speedLimit;
            return Mathf.Min(speedLimit, Mathf.Sqrt(lateralAccelerationLimit / curvature));
        }

        void OnValidate()
        {
            maxSimulatedVehicles = Mathf.Max(0, maxSimulatedVehicles);
            maxKinematicVehicles = Mathf.Max(0, maxKinematicVehicles);
            maxPedestrians = Mathf.Max(0, maxPedestrians);
            despawnRadius = Mathf.Max(spawnRadius + 1f, despawnRadius);
            spawnHysteresis = Mathf.Clamp(spawnHysteresis, 0f, spawnRadius - 1f);
            despawnHysteresis = Mathf.Clamp(despawnHysteresis, 0f, despawnRadius - spawnRadius - 1f);
            pedestrianWalkSpeedMax = Mathf.Max(pedestrianWalkSpeedMin, pedestrianWalkSpeedMax);
            maxGreenSeconds = Mathf.Max(minGreenSeconds + 1f, maxGreenSeconds);
            brakingDeceleration = Mathf.Max(0.5f, brakingDeceleration);
        }
    }
}
