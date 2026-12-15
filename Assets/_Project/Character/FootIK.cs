using UnityEngine;

namespace OpenCity.Character
{
    /// <summary>
    /// Plants feet on uneven city geometry and lowers the pelvis, so the character stops floating on steps and kerbs.
    /// </summary>
    [RequireComponent(typeof(Animator))]
    public sealed class FootIK : MonoBehaviour
    {
        [SerializeField] Animator _animator;
        [SerializeField] CharacterMotor _motor;
        [SerializeField] LocomotionConfig _config;
        [SerializeField] LayerMask _groundMask = ~0;

        [Tooltip("Overall IK weight; fade this to zero when seated or inside a vehicle.")]
        [Range(0f, 1f)]
        [SerializeField] float _weight = 1f;

        [Tooltip("Distance above the animated foot to start the ground ray.")]
        [SerializeField] float _rayStartHeight = 0.5f;

        [Tooltip("How far the pelvis may sink to reach the lowest planted foot.")]
        [SerializeField] float _maxPelvisDrop = 0.35f;

        [Tooltip("Vertical offset of the foot above the hit point.")]
        [SerializeField] float _footOffset = 0.05f;

        [Tooltip("Seconds to blend the whole rig in and out of IK.")]
        [SerializeField] float _blendTime = 0.15f;

        static readonly float HeelOffset = -0.08f;
        static readonly float ToeOffset = 0.12f;

        float _currentWeight;
        bool _disabled;

        void Awake()
        {
            if (_animator == null) _animator = GetComponent<Animator>();
            if (_motor == null) _motor = GetComponent<CharacterMotor>();
            if (_config == null) _config = _motor != null ? _motor.Config : null;

            if (_animator == null || !_animator.isHuman)
            {
                _disabled = true;
                enabled = false;
            }
        }

        void OnEnable()
        {
            if (_animator == null) _animator = GetComponent<Animator>();
            if (_animator != null && !_animator.isHuman)
            {
                _disabled = true;
                enabled = false;
            }
        }

        /// <summary>Fade IK out for seated, vehicle and cinematic poses without disabling the component.</summary>
        public void SetWeight(float weight) => _weight = Mathf.Clamp01(weight);

        void OnAnimatorIK(int layerIndex)
        {
            if (_disabled || _animator == null || !_animator.isHuman) return;
            if (layerIndex != 0) return;

            float dt = Time.deltaTime;
            float target = _weight;
            if (_motor != null && !_motor.IsGrounded) target = 0f;
            _currentWeight = _blendTime > 0f
                ? Mathf.MoveTowards(_currentWeight, target, dt / _blendTime)
                : target;

            if (_currentWeight <= 0.001f)
            {
                _animator.SetIKPositionWeight(AvatarIKGoal.LeftFoot, 0f);
                _animator.SetIKPositionWeight(AvatarIKGoal.RightFoot, 0f);
                _animator.SetIKRotationWeight(AvatarIKGoal.LeftFoot, 0f);
                _animator.SetIKRotationWeight(AvatarIKGoal.RightFoot, 0f);
                return;
            }

            bool left = SolveFoot(AvatarIKGoal.LeftFoot, out float leftDrop);
            bool right = SolveFoot(AvatarIKGoal.RightFoot, out float rightDrop);
            LowerPelvis(left, right, leftDrop, rightDrop);
        }

        bool SolveFoot(AvatarIKGoal goal, out float drop)
        {
            drop = 0f;
            Vector3 animated = _animator.GetIKPosition(goal);
            Quaternion animatedRotation = _animator.GetIKRotation(goal);
            float rayLength = (_config != null ? _config.GroundSnapDistance : 0.35f) + _rayStartHeight;
            Vector3 origin = animated + Vector3.up * _rayStartHeight;

            // Two rays per foot (heel and toe): plant on the higher contact so the sole does not sink into a step edge.
            bool heelHit = Physics.Raycast(origin + animatedRotation * new Vector3(0f, 0f, HeelOffset), Vector3.down,
                out RaycastHit heel, rayLength, _groundMask, QueryTriggerInteraction.Ignore);
            bool toeHit = Physics.Raycast(origin + animatedRotation * new Vector3(0f, 0f, ToeOffset), Vector3.down,
                out RaycastHit toe, rayLength, _groundMask, QueryTriggerInteraction.Ignore);

            if (!heelHit && !toeHit)
            {
                _animator.SetIKPositionWeight(goal, 0f);
                _animator.SetIKRotationWeight(goal, 0f);
                return false;
            }

            RaycastHit hit = !heelHit ? toe : !toeHit ? heel : (heel.point.y >= toe.point.y ? heel : toe);

            float maxLift = _config != null ? _config.StepHeight : 0.3f;
            float lift = Mathf.Clamp(hit.point.y - animated.y + _footOffset, -maxLift, maxLift);
            Vector3 target = animated + Vector3.up * (lift + _footOffset);
            drop = Mathf.Min(0f, lift);

            Quaternion slope = Quaternion.FromToRotation(Vector3.up, hit.normal) * animatedRotation;
            Quaternion rotation = Quaternion.Slerp(animatedRotation, slope, _currentWeight);

            _animator.SetIKPositionWeight(goal, _currentWeight);
            _animator.SetIKRotationWeight(goal, _currentWeight * 0.75f);
            _animator.SetIKPosition(goal, target);
            _animator.SetIKRotation(goal, rotation);
            return true;
        }

        void LowerPelvis(bool left, bool right, float leftDrop, float rightDrop)
        {
            if (!left && !right) return;

            float drop = left && right ? Mathf.Max(leftDrop, rightDrop) : left ? leftDrop : rightDrop;
            float clamped = Mathf.Clamp(drop, -_maxPelvisDrop, 0f) * _currentWeight;
            if (clamped >= -0.0001f) return;

            Vector3 body = _animator.bodyPosition;
            body.y += clamped;
            _animator.bodyPosition = body;
        }
    }
}
