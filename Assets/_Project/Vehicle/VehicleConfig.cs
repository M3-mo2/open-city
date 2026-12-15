using UnityEngine;

namespace OpenCity.Vehicle
{
    /// <summary>
    /// The single asset a designer tunes: every number the vehicle physics, gearbox and chase camera read lives here,
    /// so handling can be changed without a rebuild and no constant hides in code.
    /// </summary>
    [CreateAssetMenu(menuName = "OpenCity/Vehicle Config", fileName = "VehicleConfig")]
    public sealed class VehicleConfig : ScriptableObject
    {
        [Header("Body")]
        [Tooltip("Kerb mass in kg, without wheels.")]
        [Min(1f)] public float mass = 1280f;

        [Tooltip("Distance between the front and rear axle, m.")]
        [Min(0.5f)] public float wheelbase = 2.62f;

        [Tooltip("Distance between the left and right wheel centres, m.")]
        [Min(0.5f)] public float trackWidth = 1.58f;

        [Tooltip("Centre of mass relative to the body origin, m. Low and slightly rearward is what makes it feel planted.")]
        public Vector3 centreOfMassOffset = new Vector3(0f, -0.32f, 0.05f);

        [Tooltip("Angular velocity ceiling, rad/s; a safety net so a kerb strike cannot spin the body to infinity.")]
        [Min(1f)] public float maxAngularVelocity = 30f;

        [Header("Suspension")]
        [Tooltip("Fully extended anchor-to-wheel-centre distance, m.")]
        [Min(0.05f)] public float suspensionRestLength = 0.34f;

        [Tooltip("Usable compression before bottoming out, m.")]
        [Min(0.02f)] public float suspensionTravel = 0.24f;

        [Tooltip("Spring rate, N/m.")]
        [Min(1f)] public float springRate = 38000f;

        [Tooltip("Damper rate, N*s/m.")]
        [Min(0f)] public float damperRate = 3400f;

        [Tooltip("Last part of the travel that is rubber bump stop, m.")]
        [Min(0f)] public float bumpStopLength = 0.06f;

        [Tooltip("Extra spring rate inside the bump stop, N/m.")]
        [Min(0f)] public float bumpStopRate = 260000f;

        [Tooltip("Hard cap on one leg's force, N; the solver must never hand PhysX more than this.")]
        [Min(1f)] public float maxSuspensionForce = 45000f;

        [Tooltip("Anti-roll bar rate at the front axle, N/m of left-right compression difference.")]
        [Min(0f)] public float antiRollFront = 13000f;

        [Tooltip("Anti-roll bar rate at the rear axle, N/m of left-right compression difference.")]
        [Min(0f)] public float antiRollRear = 9500f;

        [Header("Wheels")]
        [Tooltip("Wheel radius, m.")]
        [Min(0.05f)] public float wheelRadius = 0.33f;

        [Tooltip("Mass of one wheel and tyre, kg; sets the spin inertia Iw = 0.5*m*r^2.")]
        [Min(1f)] public float wheelMass = 18f;

        [Tooltip("Speed floor in the slip-angle denominator, m/s; keeps slip bounded at a crawl.")]
        [Min(0.01f)] public float slipSpeedFloor = 1.5f;

        [Header("Tyre")]
        [Tooltip("Peak friction coefficient, dimensionless (1.0 = one g of grip).")]
        [Min(0.1f)] public float gripCoefficient = 1.05f;

        [Tooltip("Slip angle at peak lateral force, radians (0.14 rad is about 8 degrees).")]
        [Min(0.001f)] public float peakSlipAngleRadians = 0.14f;

        [Tooltip("Slip ratio at peak longitudinal force, dimensionless.")]
        [Min(0.001f)] public float peakSlipRatio = 0.11f;

        [Tooltip("Fraction of peak grip left at full slide; 0.72 means the tyre keeps 72 percent.")]
        [Range(0.05f, 0.99f)] public float slideFrictionRatio = 0.72f;

        [Tooltip("Slip, in multiples of the peak slip, over which the force decays to the slide ratio.")]
        [Min(0.25f)] public float tyreFalloffSpan = 2f;

        [Tooltip("Hand-shape the tyre instead of the magic formula: x = slip / peak slip, y = fraction of mu.")]
        public bool useTyreFrictionCurve = false;

        [Tooltip("Optional tyre shape override; ignored unless 'Use Tyre Friction Curve' is ticked.")]
        public AnimationCurve tyreFrictionCurve = new AnimationCurve(
            new Keyframe(0f, 0f), new Keyframe(1f, 1f), new Keyframe(3f, 0.72f));

        [Header("Engine And Drivetrain")]
        [Tooltip("Engine torque in N*m against engine speed in rpm.")]
        public AnimationCurve engineTorqueCurve = new AnimationCurve(
            new Keyframe(900f, 150f), new Keyframe(1600f, 255f), new Keyframe(3000f, 330f),
            new Keyframe(4500f, 350f), new Keyframe(6000f, 320f), new Keyframe(6800f, 265f),
            new Keyframe(7300f, 110f));

        [Tooltip("Forward gear ratios, first gear at index 0.")]
        public float[] gearRatios = { 3.42f, 2.15f, 1.53f, 1.18f, 0.96f, 0.78f };

        [Tooltip("Reverse gear ratio.")]
        [Min(0.1f)] public float reverseRatio = 3.10f;

        [Tooltip("Differential ratio.")]
        [Min(0.1f)] public float finalDrive = 3.55f;

        [Tooltip("Share of crank torque that reaches the road.")]
        [Range(0.1f, 1f)] public float drivetrainEfficiency = 0.90f;

        [Tooltip("Share of drive torque sent to the front axle: 0 rear-wheel drive, 0.5 all-wheel drive, 1 front.")]
        [Range(0f, 1f)] public float driveTorqueFrontShare = 0.0f;

        [Tooltip("Engine braking torque at the crank, N*m.")]
        [Min(0f)] public float engineBrakingTorque = 42f;

        [Tooltip("Rolling resistance torque per wheel, N*m.")]
        [Min(0f)] public float rollingResistanceTorque = 18f;

        [Header("Gearbox")]
        [Tooltip("Idle speed, rpm.")]
        [Min(1f)] public float idleRpm = 900f;

        [Tooltip("Upshift point, rpm.")]
        [Min(100f)] public float upshiftRpm = 6300f;

        [Tooltip("Downshift point, rpm; the gap to the upshift point is the hysteresis band.")]
        [Min(0f)] public float downshiftRpm = 2400f;

        [Tooltip("Engine speed held while the clutch slips at full throttle, rpm.")]
        [Min(1f)] public float launchRpm = 3200f;

        [Tooltip("Wheel rpm at which the clutch is fully locked.")]
        [Min(1f)] public float clutchLockRpm = 1100f;

        [Tooltip("Clutch lock rate, units per second.")]
        [Min(0.01f)] public float clutchEngageRate = 3.5f;

        [Tooltip("Seconds the clutch is open per shift.")]
        [Min(0f)] public float shiftTime = 0.22f;

        [Tooltip("Seconds a shift condition must hold before it is acted on; raise it if the box hunts.")]
        [Min(0f)] public float shiftDwell = 0.45f;

        [Tooltip("Time constant of the wheel-speed filter, s; this is what makes the shifter deaf to kerb noise.")]
        [Min(0.001f)] public float rpmFilterTau = 0.08f;

        [Tooltip("Speed below which reverse may be selected, m/s.")]
        [Min(0f)] public float reverseEngageSpeed = 0.8f;

        [Tooltip("Throttle above which the box pulls away from neutral and will upshift.")]
        [Range(0f, 1f)] public float throttleShiftThreshold = 0.05f;

        [Header("Brakes")]
        [Tooltip("Brake torque at full pedal, summed over all four wheels, N*m.")]
        [Min(0f)] public float maxBrakeTorque = 3000f;

        [Tooltip("Share of brake torque sent to the front axle.")]
        [Range(0f, 1f)] public float brakeBiasFront = 0.62f;

        [Tooltip("Handbrake torque at full lever, N*m on the rear axle.")]
        [Min(0f)] public float handbrakeTorque = 1800f;

        [Header("Aero")]
        [Tooltip("Air density, kg/m^3.")]
        [Min(0f)] public float airDensity = 1.225f;

        [Tooltip("Drag area Cd*A, m^2.")]
        [Min(0f)] public float dragArea = 0.68f;

        [Tooltip("Downforce area Cl*A, m^2.")]
        [Min(0f)] public float downforceArea = 0.85f;

        [Tooltip("Share of downforce applied at the front axle.")]
        [Range(0f, 1f)] public float downforceFrontBias = 0.42f;

        [Header("Steering")]
        [Tooltip("Maximum steering angle at the road wheel, radians (0.58 rad is about 33 degrees).")]
        [Min(0.01f)] public float maxSteerAngleRadians = 0.58f;

        [Tooltip("Steering rate, rad/s.")]
        [Min(0.01f)] public float steerRateRadPerSecond = 2.6f;

        [Tooltip("Fraction of the maximum angle still available at high speed.")]
        [Range(0.05f, 1f)] public float highSpeedSteerRatio = 0.45f;

        [Tooltip("Speed at which steering starts to be reduced, m/s.")]
        [Min(0f)] public float steerSpeedLow = 2f;

        [Tooltip("Speed at which steering is reduced to 'High Speed Steer Ratio', m/s.")]
        [Min(0.1f)] public float steerSpeedHigh = 45f;

        [Header("Chase Camera")]
        [Tooltip("Distance behind the car, m.")]
        [Min(0.5f)] public float cameraDistance = 6.2f;

        [Tooltip("Height above the car origin, m.")]
        public float cameraHeight = 2.05f;

        [Tooltip("Height of the look-at point above the car origin, m.")]
        public float cameraLookHeight = 1.15f;

        [Tooltip("Position smoothing time constant, s; smaller is stiffer.")]
        [Min(0.001f)] public float cameraFollowTau = 0.12f;

        [Tooltip("Rotation smoothing time constant, s.")]
        [Min(0.001f)] public float cameraRotateTau = 0.08f;

        [Tooltip("Field of view at a standstill, degrees.")]
        [Range(20f, 120f)] public float cameraFovIdle = 58f;

        [Tooltip("Field of view at 'Camera Fov Speed Ref', degrees.")]
        [Range(20f, 140f)] public float cameraFovSpeed = 72f;

        [Tooltip("Speed at which the wide field of view is reached, m/s.")]
        [Min(1f)] public float cameraFovSpeedRef = 45f;

        [Tooltip("Look-ahead along the velocity vector, s; a little stops the car sliding out of frame.")]
        [Min(0f)] public float cameraLookAhead = 0.18f;

        [Tooltip("Radius of the camera's occlusion probe, m.")]
        [Min(0.01f)] public float cameraCollisionRadius = 0.30f;

        /// <summary>Spin inertia of one wheel, kg*m^2 (uniform disc).</summary>
        public float WheelInertia => 0.5f * wheelMass * wheelRadius * wheelRadius;

        /// <summary>Crank torque at the given engine speed, N*m.</summary>
        public float EvaluateEngineTorque(float rpm)
        {
            return engineTorqueCurve != null ? Mathf.Max(0f, engineTorqueCurve.Evaluate(rpm)) : 0f;
        }

        /// <summary>Aerodynamic drag at the given speed, N: 0.5 * rho * Cd*A * v^2.</summary>
        public float DragForce(float speed) => 0.5f * airDensity * dragArea * speed * speed;

        /// <summary>Downforce at the given speed, N: 0.5 * rho * Cl*A * v^2.</summary>
        public float Downforce(float speed) => 0.5f * airDensity * downforceArea * speed * speed;

        /// <summary>Steering angle actually available at this speed: the lock is reduced as pace builds.</summary>
        public float MaxSteerAngleAt(float speed)
        {
            float t = Mathf.InverseLerp(steerSpeedLow, steerSpeedHigh, Mathf.Abs(speed));
            return maxSteerAngleRadians * Mathf.Lerp(1f, highSpeedSteerRatio, t);
        }

        /// <summary>Suspension settings for one corner, built once at Awake.</summary>
        public SuspensionSettings BuildSuspension()
        {
            return new SuspensionSettings(suspensionRestLength, suspensionTravel, springRate, damperRate,
                bumpStopLength, bumpStopRate, maxSuspensionForce);
        }

        /// <summary>Tyre model built from the tyre section, with the optional designer curve.</summary>
        public TyreModel BuildTyre()
        {
            AnimationCurve shape = useTyreFrictionCurve ? tyreFrictionCurve : null;
            return new TyreModel(gripCoefficient, peakSlipAngleRadians, peakSlipRatio, slideFrictionRatio,
                tyreFalloffSpan, shape);
        }

        /// <summary>Gearbox settings built from the drivetrain section.</summary>
        public GearboxSettings BuildGearbox()
        {
            return new GearboxSettings(gearRatios, reverseRatio, finalDrive, wheelRadius, idleRpm, upshiftRpm,
                downshiftRpm, shiftTime, shiftDwell, rpmFilterTau, clutchLockRpm, clutchEngageRate, launchRpm,
                reverseEngageSpeed, throttleShiftThreshold);
        }

        void OnValidate()
        {
            mass = Mathf.Max(1f, mass);
            wheelbase = Mathf.Max(0.5f, wheelbase);
            trackWidth = Mathf.Max(0.5f, trackWidth);
            suspensionRestLength = Mathf.Max(0.05f, suspensionRestLength);
            suspensionTravel = Mathf.Clamp(suspensionTravel, 0.02f, suspensionRestLength);
            springRate = Mathf.Max(1f, springRate);
            bumpStopLength = Mathf.Clamp(bumpStopLength, 0f, suspensionTravel);
            wheelRadius = Mathf.Max(0.05f, wheelRadius);
            gearRatios = gearRatios == null || gearRatios.Length == 0 ? new[] { 3.42f } : gearRatios;
            downshiftRpm = Mathf.Clamp(downshiftRpm, 0f, upshiftRpm - 1f);
            launchRpm = Mathf.Clamp(launchRpm, idleRpm, upshiftRpm);
            steerSpeedHigh = Mathf.Max(steerSpeedLow + 0.1f, steerSpeedHigh);
        }
    }
}
