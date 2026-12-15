using UnityEngine;

namespace OpenCity.Character
{
    /// <summary>
    /// Keeps the Animator in sync with the motor through three stable parameters, so animation graphs never read gameplay code.
    /// </summary>
    public sealed class AnimationDirector : MonoBehaviour
    {
        [SerializeField] Animator _animator;
        [SerializeField] CharacterMotor _motor;

        [Tooltip("Animator layer name for the masked upper-body aim pose.")]
        [SerializeField] string _upperBodyLayer = "UpperBody";

        [Tooltip("Seconds for the Speed parameter to catch up; hides acceleration stepping in the blend tree.")]
        [SerializeField] float _speedDamping = 0.1f;

        [Tooltip("Seconds for the aim layer to fade in and out.")]
        [SerializeField] float _aimBlendTime = 0.25f;

        int _speedHash;
        int _groundedHash;
        int _verticalSpeedHash;
        bool _hasSpeed;
        bool _hasGrounded;
        bool _hasVerticalSpeed;
        int _upperBodyIndex = -1;
        float _aimWeight;
        float _aimTarget;
        float _manualSpeed;
        bool _warned;

        void Awake()
        {
            if (_animator == null) _animator = GetComponentInChildren<Animator>();
            if (_motor == null) _motor = GetComponent<CharacterMotor>();

            _speedHash = Animator.StringToHash("Speed");
            _groundedHash = Animator.StringToHash("Grounded");
            _verticalSpeedHash = Animator.StringToHash("VerticalSpeed");

            CacheParameters();
        }

        void CacheParameters()
        {
            if (_animator == null || _animator.runtimeAnimatorController == null)
            {
                WarnOnce("no Animator or controller assigned; animation is disabled but movement still runs.");
                return;
            }

            AnimatorControllerParameter[] parameters = _animator.parameters;
            for (int i = 0; i < parameters.Length; i++)
            {
                int name = parameters[i].nameHash;
                if (name == _speedHash) _hasSpeed = true;
                else if (name == _groundedHash) _hasGrounded = true;
                else if (name == _verticalSpeedHash) _hasVerticalSpeed = true;
            }

            _upperBodyIndex = _animator.GetLayerIndex(_upperBodyLayer);
            if (_upperBodyIndex < 0)
            {
                WarnOnce($"Animator has no '{_upperBodyLayer}' layer; aim blending is disabled.");
            }

            if (!_hasSpeed && !_hasGrounded && !_hasVerticalSpeed)
            {
                WarnOnce("Animator exposes none of Speed/Grounded/VerticalSpeed; check the controller parameters.");
            }
        }

        void Update()
        {
            if (_animator == null) return;

            float dt = Time.deltaTime;
            float speed = _motor != null ? _motor.NormalizedSpeed : _manualSpeed;
            bool grounded = _motor == null || _motor.IsGrounded;
            float vertical = _motor != null ? _motor.VerticalSpeed : 0f;

            if (_hasSpeed) _animator.SetFloat(_speedHash, speed, _speedDamping, dt);
            if (_hasGrounded) _animator.SetBool(_groundedHash, grounded);
            if (_hasVerticalSpeed) _animator.SetFloat(_verticalSpeedHash, vertical, _speedDamping, dt);

            if (_upperBodyIndex >= 0)
            {
                float step = _aimBlendTime > 0f ? dt / _aimBlendTime : 1f;
                _aimWeight = Mathf.MoveTowards(_aimWeight, _aimTarget, step);
                _animator.SetLayerWeight(_upperBodyIndex, _aimWeight);
            }
        }

        /// <summary>Blend the masked aim layer in or out without touching the Animator from gameplay code.</summary>
        public void SetAiming(bool aiming) => _aimTarget = aiming ? 1f : 0f;

        /// <summary>Direct control of the aim layer weight, for cover/vehicle poses that need a partial blend.</summary>
        public void SetAimWeight(float weight) => _aimTarget = Mathf.Clamp01(weight);

        /// <summary>Feed Speed manually when no CharacterMotor is present (cinematics, AI playback).</summary>
        public void SetSpeedOverride(float normalizedSpeed) => _manualSpeed = Mathf.Clamp01(normalizedSpeed);

        void WarnOnce(string message)
        {
            if (_warned) return;
            _warned = true;
            Debug.LogWarning($"[AnimationDirector] {message}", this);
        }
    }
}
