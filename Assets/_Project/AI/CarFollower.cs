using UnityEngine;

namespace OpenCity.AI
{
    /// <summary>
    /// One vehicle's longitudinal state and the single IDM acceleration that drives it, kept as a struct so a platoon is
    /// an array and a 60 s safety test needs no scene, no rigidbody and no physics timestep.
    /// </summary>
    public struct CarFollower
    {
        /// <summary>Lane segment the vehicle is on.</summary>
        public int Segment;

        /// <summary>Arc length into that segment, m.</summary>
        public float Distance;

        /// <summary>Ground speed, m/s; never negative, because an AI car does not reverse on a lane.</summary>
        public float Speed;

        /// <summary>The acceleration the last <see cref="Step"/> produced, m/s^2; the smoothness tests read this.</summary>
        public float LastAcceleration;

        /// <summary>Puts the car at the start of a segment at rest, e.g. when it is pulled from the pool.</summary>
        public void Reset(int segment, float distance, float speed)
        {
            Segment = segment;
            Distance = Mathf.Max(0f, distance);
            Speed = Mathf.Max(0f, speed);
            LastAcceleration = 0f;
        }

        /// <summary>
        /// Advances one frame: free-flow acceleration towards the curve-capped limit, IDM interaction with the leader,
        /// then a stop-line clamp so a red light or a blocked exit is a stop, not a late brake.
        /// </summary>
        /// <param name="dt">Frame time, s.</param>
        /// <param name="leaderGap">Bumper-to-bumper gap to the leader, m; <see cref="float.MaxValue"/> when clear.</param>
        /// <param name="leaderSpeed">Leader speed, m/s; ignored when there is no leader.</param>
        /// <param name="stopDistance">Distance to the next hard stop, m; <see cref="float.MaxValue"/> when none.</param>
        /// <param name="laneSpeedLimit">Posted limit of the current lane, m/s.</param>
        /// <param name="curvature">Curvature of the current lane, 1/m.</param>
        /// <param name="config">Tunables; the hard-brake cap is 1.5x its comfortable braking.</param>
        public float Step(float dt, float leaderGap, float leaderSpeed, float stopDistance, float laneSpeedLimit,
            float curvature, AIConfig config)
        {
            if (dt <= 0f) return 0f;

            float v0 = config.CurveSpeedLimit(Mathf.Max(0.5f, laneSpeedLimit), curvature);
            float a = Mathf.Max(0.1f, config.comfortableAcceleration);
            float b = Mathf.Max(0.5f, config.brakingDeceleration);
            float hardBrake = b * 1.5f;

            float free = a * (1f - Mathf.Pow(Mathf.Clamp01(Speed / v0), config.idmDelta));

            float interaction = 0f;
            if (leaderGap < float.MaxValue * 0.5f)
            {
                float gap = Mathf.Max(0.5f, leaderGap);
                float closing = Speed * (Speed - Mathf.Max(0f, leaderSpeed));
                float desired = config.minimumGap +
                                Mathf.Max(0f, Speed * config.safeHeadwaySeconds + closing / (2f * Mathf.Sqrt(a * b)));
                float ratio = desired / gap;
                interaction = -a * ratio * ratio;
            }

            float accel = Mathf.Clamp(free + interaction, -hardBrake, a);

            if (stopDistance < float.MaxValue * 0.5f)
            {
                // Stop exactly on the line rather than "somewhere near it": v^2 / (2 * room).
                float room = Mathf.Max(0.5f, stopDistance);
                float stopAccel = -(Speed * Speed) / (2f * room);
                if (stopAccel < accel) accel = Mathf.Max(stopAccel, -hardBrake);
                if (stopDistance <= 0.05f) accel = -hardBrake;
            }

            float previous = Speed;
            Speed = Mathf.Max(0f, Speed + accel * dt);
            Distance += 0.5f * (previous + Speed) * dt;
            LastAcceleration = accel;
            return accel;
        }

        /// <summary>Total bumper-to-bumper gap that IDM settles at for a given speed, m; used by spawners and tests.</summary>
        public static float RestGap(float speed, AIConfig config) => config.minimumGap + speed * config.safeHeadwaySeconds;
    }
}
