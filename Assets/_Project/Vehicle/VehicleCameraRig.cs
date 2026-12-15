using UnityEngine;

namespace OpenCity.Vehicle
{
    /// <summary>
    /// Chase camera that exists so the car can be framed without Cinemachine: a critically damped follow, a
    /// speed-widened field of view, and a single probe that keeps walls between it and the car from happening.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public sealed class VehicleCameraRig : MonoBehaviour
    {
        [SerializeField] VehicleConfig config;

        [Tooltip("The vehicle body to follow.")]
        [SerializeField] Transform target;

        [Tooltip("Pull the camera in when geometry would sit between it and the car.")]
        [SerializeField] bool avoidWalls = true;

        [Tooltip("Layers the occlusion probe may hit.")]
        [SerializeField] LayerMask obstructionMask = ~0;

        Camera m_Camera;
        Rigidbody m_TargetBody;
        Vector3 m_Position;
        float m_Fov;

        void Awake()
        {
            m_Camera = GetComponent<Camera>();
            if (target != null) target.TryGetComponent(out m_TargetBody);
            if (config == null) return;

            m_Fov = config.cameraFovIdle;
            if (m_Camera != null) m_Camera.fieldOfView = m_Fov;
            m_Position = DesiredPosition();
            transform.position = m_Position;
        }

        void LateUpdate()
        {
            if (target == null || config == null) return;

            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            Vector3 desired = DesiredPosition();
            if (avoidWalls) desired = ResolveOcclusion(desired);

            // Exact first-order lag: alpha = 1 - exp(-dt/tau) is the discrete critically damped spring, and it
            // stays stable at any frame time (a raw Lerp factor would change stiffness with frame rate).
            float positionAlpha = 1f - Mathf.Exp(-dt / config.cameraFollowTau);
            m_Position = Vector3.Lerp(m_Position, desired, positionAlpha);
            transform.position = m_Position;

            Vector3 lookAt = LookTarget();
            Vector3 toTarget = lookAt - m_Position;
            if (toTarget.sqrMagnitude > 1e-6f)
            {
                float rotationAlpha = 1f - Mathf.Exp(-dt / config.cameraRotateTau);
                Quaternion wanted = Quaternion.LookRotation(toTarget, Vector3.up);
                transform.rotation = Quaternion.Slerp(transform.rotation, wanted, rotationAlpha);
            }

            float speed = m_TargetBody != null ? m_TargetBody.linearVelocity.magnitude : 0f;
            float fovTarget = Mathf.Lerp(config.cameraFovIdle, config.cameraFovSpeed,
                Mathf.InverseLerp(0f, config.cameraFovSpeedRef, speed));
            m_Fov = Mathf.Lerp(m_Fov, fovTarget, positionAlpha);
            if (m_Camera != null) m_Camera.fieldOfView = m_Fov;
        }

        Vector3 DesiredPosition()
        {
            if (target == null) return transform.position;

            Vector3 flatForward = Vector3.ProjectOnPlane(target.forward, Vector3.up);
            if (flatForward.sqrMagnitude < 1e-4f) flatForward = Vector3.ProjectOnPlane(target.right, Vector3.up);
            flatForward = flatForward.sqrMagnitude > 1e-6f ? flatForward.normalized : Vector3.forward;

            Vector3 lead = m_TargetBody != null ? m_TargetBody.linearVelocity * config.cameraLookAhead * 0.5f : Vector3.zero;
            return target.position + Vector3.up * config.cameraHeight - flatForward * config.cameraDistance + lead;
        }

        Vector3 LookTarget()
        {
            Vector3 lead = m_TargetBody != null ? m_TargetBody.linearVelocity * config.cameraLookAhead * 0.5f : Vector3.zero;
            return target.position + Vector3.up * config.cameraLookHeight + lead;
        }

        Vector3 ResolveOcclusion(Vector3 desired)
        {
            Vector3 origin = target.position + Vector3.up * config.cameraLookHeight;
            Vector3 toCamera = desired - origin;
            float distance = toCamera.magnitude;
            if (distance < 1e-3f) return desired;

            Vector3 direction = toCamera / distance;
            if (Physics.SphereCast(origin, config.cameraCollisionRadius, direction, out RaycastHit hit, distance,
                    obstructionMask, QueryTriggerInteraction.Ignore))
            {
                float allowed = Mathf.Max(config.cameraCollisionRadius, hit.distance);
                return origin + direction * allowed;
            }

            return desired;
        }
    }
}
