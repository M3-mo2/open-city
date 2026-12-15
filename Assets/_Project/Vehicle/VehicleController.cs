using UnityEngine;
using UnityEngine.InputSystem;

namespace OpenCity.Vehicle
{
    /// <summary>
    /// The one place where the pure solvers meet a Rigidbody: four suspension sphere casts per fixed step, forces
    /// applied at the contact patches, nothing allocated, so the whole car stays inside its physics budget.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public sealed class VehicleController : MonoBehaviour
    {
        /// <summary>Front-left, front-right, rear-left, rear-right.</summary>
        public const int WheelCount = 4;

        [SerializeField] VehicleConfig config;

        [Tooltip("Four wheel anchor transforms in body space, order FL, FR, RL, RR.")]
        [SerializeField] Transform[] wheelAnchors = new Transform[WheelCount];

        [Tooltip("Layers the suspension rays may hit.")]
        [SerializeField] LayerMask groundMask = ~0;

        [SerializeField] InputActionReference throttleAction;
        [SerializeField] InputActionReference brakeAction;
        [SerializeField] InputActionReference steerAction;
        [SerializeField] InputActionReference handbrakeAction;

        Rigidbody m_Body;
        Suspension m_Suspension;
        TyreModel m_Tyre;
        Gearbox m_Gearbox;
        WheelState[] m_Wheels;
        Vector3[] m_LocalAnchors;
        float m_SteerAngle;

        /// <summary>Speed over ground, m/s.</summary>
        public float Speed => m_Body != null ? m_Body.linearVelocity.magnitude : 0f;

        /// <summary>Selected gear, -1 reverse, 0 neutral, 1..N forward.</summary>
        public int Gear => m_Gearbox != null ? m_Gearbox.Gear : 0;

        /// <summary>Engine speed, rpm.</summary>
        public float Rpm => m_Gearbox != null ? m_Gearbox.Rpm : 0f;

        /// <summary>The asset this car was built from; the camera rig and HUD read it through here.</summary>
        public VehicleConfig Config => config;

        void Awake()
        {
            m_Body = GetComponent<Rigidbody>();
            m_Wheels = new WheelState[WheelCount];
            m_LocalAnchors = new Vector3[WheelCount];

            if (config == null)
            {
                enabled = false;
                return;
            }

            m_Body.centerOfMass = config.centreOfMassOffset;
            m_Body.maxAngularVelocity = config.maxAngularVelocity;
            m_Suspension = new Suspension(config.BuildSuspension());
            m_Tyre = config.BuildTyre();
            m_Gearbox = new Gearbox(config.BuildGearbox());

            float frontDrive = config.driveTorqueFrontShare;
            float frontBrake = config.brakeBiasFront;

            for (int i = 0; i < WheelCount; i++)
            {
                bool front = i < 2;
                m_Wheels[i].IsFront = front;
                m_Wheels[i].IsSteerable = front;
                m_Wheels[i].DriveShare = (front ? frontDrive : 1f - frontDrive) * 0.5f;
                m_Wheels[i].BrakeShare = (front ? frontBrake : 1f - frontBrake) * 0.5f;
                m_Wheels[i].SpinAngle = 0f;

                if (wheelAnchors != null && i < wheelAnchors.Length && wheelAnchors[i] != null)
                {
                    m_LocalAnchors[i] = transform.InverseTransformPoint(wheelAnchors[i].position);
                    m_Wheels[i].LocalAnchor = m_LocalAnchors[i];
                }
                else
                {
                    // Fall back to a symmetric layout so a half-authored prefab still drives to a workshop.
                    float halfWheelbase = config.wheelbase * 0.5f;
                    float halfTrack = config.trackWidth * 0.5f;
                    m_LocalAnchors[i] = new Vector3((i % 2 == 0 ? -1f : 1f) * halfTrack, 0f,
                        front ? halfWheelbase : -halfWheelbase);
                    m_Wheels[i].LocalAnchor = m_LocalAnchors[i];
                }
            }
        }

        void OnEnable()
        {
            SetActionEnabled(throttleAction, true);
            SetActionEnabled(brakeAction, true);
            SetActionEnabled(steerAction, true);
            SetActionEnabled(handbrakeAction, true);
        }

        void OnDisable()
        {
            SetActionEnabled(throttleAction, false);
            SetActionEnabled(brakeAction, false);
            SetActionEnabled(steerAction, false);
            SetActionEnabled(handbrakeAction, false);
        }

        static void SetActionEnabled(InputActionReference reference, bool enabled)
        {
            if (reference == null || reference.action == null) return;
            if (enabled) reference.action.Enable();
            else reference.action.Disable();
        }

        void FixedUpdate()
        {
            if (m_Wheels == null || m_Gearbox == null) return;

            float dt = Time.fixedDeltaTime;
            if (dt <= 0f) return;

            ReadInput(out float throttle, out float brake, out float steer, out bool handbrake);

            Vector3 velocity = m_Body.linearVelocity;
            float forwardSpeed = Vector3.Dot(velocity, transform.forward);

            // Brake held at a standstill is the reverse request; anything else drives forward.
            m_Gearbox.RequestReverse(brake > 0.9f && throttle < 0.05f && forwardSpeed < config.reverseEngageSpeed);
            m_Gearbox.Tick(dt, forwardSpeed, throttle, brake > 0.1f);

            m_SteerAngle = Mathf.MoveTowards(m_SteerAngle,
                steer * config.MaxSteerAngleAt(m_Body.linearVelocity.magnitude), config.steerRateRadPerSecond * dt);

            float crank = config.EvaluateEngineTorque(m_Gearbox.Rpm) * throttle - config.engineBrakingTorque * (1f - throttle);
            float axleDriveTorque = crank * m_Gearbox.TotalRatio * config.drivetrainEfficiency * m_Gearbox.Clutch;
            float brakeTorque = brake * config.maxBrakeTorque;

            StepSuspension();
            ApplySpringForces();
            ApplyTyreForces(dt, axleDriveTorque, brakeTorque, handbrake);
            ApplyAero(velocity);
        }

        void ReadInput(out float throttle, out float brake, out float steer, out bool handbrake)
        {
            throttle = throttleAction != null && throttleAction.action != null
                ? Mathf.Clamp01(throttleAction.action.ReadValue<float>())
                : 0f;
            brake = brakeAction != null && brakeAction.action != null
                ? Mathf.Clamp01(brakeAction.action.ReadValue<float>())
                : 0f;
            steer = steerAction != null && steerAction.action != null
                ? Mathf.Clamp(steerAction.action.ReadValue<float>(), -1f, 1f)
                : 0f;
            handbrake = handbrakeAction != null && handbrakeAction.action != null
                        && handbrakeAction.action.ReadValue<float>() > 0.5f;
        }

        /// <summary>
        /// Four suspension sphere casts. The cast runs from the top of the stroke downward with the wheel's own
        /// radius, so the hit distance plus the radius is the hub-to-ground distance the spring is measured from.
        /// </summary>
        void StepSuspension()
        {
            Vector3 up = transform.up;
            float restLength = m_Suspension.Settings.RestLength;

            for (int i = 0; i < WheelCount; i++)
            {
                Vector3 origin = transform.TransformPoint(m_LocalAnchors[i] + Vector3.up * restLength);
                m_Wheels[i].SteerAngle = m_Wheels[i].IsSteerable ? m_SteerAngle : 0f;
                m_Wheels[i].Grounded = false;
                m_Wheels[i].NormalLoad = 0f;
                m_Wheels[i].LateralForce = 0f;
                m_Wheels[i].LongitudinalForce = 0f;
                m_Wheels[i].Saturation = 0f;
                m_Wheels[i].AntiRollForce = 0f;

                if (Physics.SphereCast(origin, config.wheelRadius, -up, out RaycastHit hit, restLength, groundMask,
                        QueryTriggerInteraction.Ignore))
                {
                    float hubDistance = hit.distance + config.wheelRadius;
                    float compression = m_Suspension.CompressionFromDistance(hubDistance);
                    if (compression > 0f)
                    {
                        Vector3 pointVelocity = m_Body.GetPointVelocity(hit.point);
                        m_Wheels[i].Compression = compression;
                        m_Wheels[i].CompressionVelocity = -Vector3.Dot(pointVelocity, hit.normal);
                        m_Wheels[i].ContactPoint = hit.point;
                        m_Wheels[i].ContactNormal = hit.normal;
                        m_Wheels[i].Grounded = true;
                        continue;
                    }
                }

                m_Wheels[i].Compression = 0f;
                m_Wheels[i].CompressionVelocity = 0f;
            }

            AddAntiRoll(0, 1, config.antiRollFront);
            AddAntiRoll(2, 3, config.antiRollRear);
        }

        /// <summary>Anti-roll bar: k * (left - right) pushes the compressed corner down and the light one up.</summary>
        void AddAntiRoll(int left, int right, float stiffness)
        {
            if (!m_Wheels[left].Grounded || !m_Wheels[right].Grounded) return;
            float delta = m_Wheels[left].Compression - m_Wheels[right].Compression;
            float force = stiffness * delta;
            m_Wheels[left].AntiRollForce = -force;
            m_Wheels[right].AntiRollForce = force;
        }

        /// <summary>Spring, damper and anti-roll as one normal force per contact patch.</summary>
        void ApplySpringForces()
        {
            for (int i = 0; i < WheelCount; i++)
            {
                if (!m_Wheels[i].Grounded) continue;

                float force = m_Suspension.Force(m_Wheels[i].Compression, m_Wheels[i].CompressionVelocity)
                              + m_Wheels[i].AntiRollForce;
                if (force < 0f) force = 0f;

                m_Wheels[i].NormalLoad = force;
                m_Body.AddForceAtPosition(m_Wheels[i].ContactNormal * force, m_Wheels[i].ContactPoint,
                    ForceMode.Force);
            }
        }

        /// <summary>
        /// Tyre forces and wheel spin. Slip is measured in the wheel's own frame on the ground plane, the model
        /// returns a force that opposes it, and the wheel's spin is integrated from drive torque minus the force it
        /// just made — that reaction is what stops a wheel spinning up forever.
        /// </summary>
        void ApplyTyreForces(float dt, float axleDriveTorque, float brakeTorque, bool handbrake)
        {
            float radius = config.wheelRadius;
            float inertia = config.WheelInertia;

            for (int i = 0; i < WheelCount; i++)
            {
                float wheelDrive = axleDriveTorque * m_Wheels[i].DriveShare;
                float wheelBrake = brakeTorque * m_Wheels[i].BrakeShare + config.rollingResistanceTorque;
                if (handbrake && !m_Wheels[i].IsFront) wheelBrake += config.handbrakeTorque * 0.5f;

                if (!m_Wheels[i].Grounded)
                {
                    m_Wheels[i].IntegrateSpin(dt, wheelDrive, wheelBrake, 0f, radius, inertia);
                    continue;
                }

                Vector3 normal = m_Wheels[i].ContactNormal;
                Vector3 pointVelocity = m_Body.GetPointVelocity(m_Wheels[i].ContactPoint);
                Vector3 groundVelocity = pointVelocity - normal * Vector3.Dot(pointVelocity, normal);

                Vector3 bodyForward = Vector3.ProjectOnPlane(transform.forward, normal);
                if (bodyForward.sqrMagnitude < 1e-4f) bodyForward = Vector3.ProjectOnPlane(transform.right, normal);
                bodyForward = bodyForward.normalized;
                Vector3 bodyRight = Vector3.Cross(normal, bodyForward);

                Quaternion steerRotation = Quaternion.AngleAxis(m_Wheels[i].SteerAngle * Mathf.Rad2Deg, normal);
                Vector3 forward = steerRotation * bodyForward;
                Vector3 right = steerRotation * bodyRight;

                float forwardVelocity = Vector3.Dot(groundVelocity, forward);
                float lateralVelocity = Vector3.Dot(groundVelocity, right);

                float slipAngle = TyreModel.SlipAngle(forwardVelocity, lateralVelocity, config.slipSpeedFloor);
                float slipRatio = TyreModel.SlipRatio(m_Wheels[i].SurfaceSpeed(radius), forwardVelocity,
                    config.slipSpeedFloor);

                TyreForces forces = m_Tyre.Evaluate(slipAngle, slipRatio, m_Wheels[i].NormalLoad);
                m_Wheels[i].SlipAngle = slipAngle;
                m_Wheels[i].SlipRatio = slipRatio;
                m_Wheels[i].LateralForce = forces.Lateral;
                m_Wheels[i].LongitudinalForce = forces.Longitudinal;
                m_Wheels[i].Saturation = forces.Saturation;

                m_Body.AddForceAtPosition(forward * forces.Longitudinal + right * forces.Lateral,
                    m_Wheels[i].ContactPoint, ForceMode.Force);

                m_Wheels[i].IntegrateSpin(dt, wheelDrive, wheelBrake, forces.Longitudinal, radius, inertia);
            }
        }

        /// <summary>Drag along the velocity vector and downforce split front/rear: q = 0.5 * rho * v^2.</summary>
        void ApplyAero(Vector3 velocity)
        {
            float speed = velocity.magnitude;
            if (speed > 0.01f)
            {
                m_Body.AddForce(-velocity / speed * config.DragForce(speed), ForceMode.Force);
            }

            float downforce = config.Downforce(speed);
            if (downforce <= 0f) return;

            Vector3 halfWheelbase = transform.forward * (config.wheelbase * 0.5f);
            m_Body.AddForceAtPosition(-transform.up * (downforce * config.downforceFrontBias),
                transform.position + halfWheelbase, ForceMode.Force);
            m_Body.AddForceAtPosition(-transform.up * (downforce * (1f - config.downforceFrontBias)),
                transform.position - halfWheelbase, ForceMode.Force);
        }
    }
}
