using UnityEngine;

namespace OpenCity.Vehicle
{
    /// <summary>
    /// Per-corner state and its spin integration: it exists so the wheel's own rotation (and therefore the slip
    /// ratio it feeds the tyre model) is one small struct the controller only has to tick, not to recompute.
    /// </summary>
    public struct WheelState
    {
        /// <summary>Anchor in body space at the top of the suspension stroke, metres.</summary>
        public Vector3 LocalAnchor;

        /// <summary>True for the two front wheels, which carry the steering angle.</summary>
        public bool IsFront;

        /// <summary>Share of the axle drive torque this corner takes, 0..1.</summary>
        public float DriveShare;

        /// <summary>True if the steering input rotates this wheel.</summary>
        public bool IsSteerable;

        /// <summary>Share of the braking torque this corner takes, 0..1.</summary>
        public float BrakeShare;

        /// <summary>Spring compression this step, metres; negative means the wheel is hanging.</summary>
        public float Compression;

        /// <summary>Rate of change of compression, m/s; positive is compressing.</summary>
        public float CompressionVelocity;

        /// <summary>Vertical load carried by the corner, newtons.</summary>
        public float NormalLoad;

        /// <summary>Extra upward force from the anti-roll bar, newtons; negative presses the corner down.</summary>
        public float AntiRollForce;

        /// <summary>Wheel angular velocity, radians per second, positive forward.</summary>
        public float AngularVelocity;

        /// <summary>Accumulated visual rotation, radians, wrapped to one turn.</summary>
        public float SpinAngle;

        /// <summary>Steering angle applied to this wheel this step, radians.</summary>
        public float SteerAngle;

        /// <summary>Slip angle, radians, positive when the contact patch slides to the right.</summary>
        public float SlipAngle;

        /// <summary>Slip ratio, dimensionless, positive when the tread runs faster than the road.</summary>
        public float SlipRatio;

        /// <summary>Lateral force produced this step, newtons.</summary>
        public float LateralForce;

        /// <summary>Longitudinal force produced this step, newtons.</summary>
        public float LongitudinalForce;

        /// <summary>Fraction of the friction circle in use this step, 0..1.</summary>
        public float Saturation;

        /// <summary>True when the suspension ray found ground.</summary>
        public bool Grounded;

        /// <summary>World-space contact point, valid when <see cref="Grounded"/>.</summary>
        public Vector3 ContactPoint;

        /// <summary>World-space ground normal, valid when <see cref="Grounded"/>.</summary>
        public Vector3 ContactNormal;

        /// <summary>Tread speed, m/s, for the tyre model's slip ratio.</summary>
        public float SurfaceSpeed(float radius) => AngularVelocity * radius;

        /// <summary>
        /// One step of wheel spin: Iw * dw/dt = T_drive - Fx*r, then the brake can only ever remove rotation.
        /// Keeping the reaction here means a spinning wheel stops spinning itself instead of gaining free grip.
        /// </summary>
        public void IntegrateSpin(float dt, float driveTorque, float brakeTorque, float longitudinalForce,
            float radius, float inertia)
        {
            if (dt <= 0f) return;
            float invInertia = inertia > 1e-6f ? 1f / inertia : 0f;

            AngularVelocity += (driveTorque - longitudinalForce * radius) * invInertia * dt;

            if (brakeTorque > 0f)
            {
                float drop = brakeTorque * invInertia * dt;
                AngularVelocity = Mathf.MoveTowards(AngularVelocity, 0f, drop);
            }

            SpinAngle = Mathf.Repeat(SpinAngle + AngularVelocity * dt, 2f * Mathf.PI);
        }
    }
}
