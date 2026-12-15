using UnityEngine;

namespace OpenCity.Character
{
    /// <summary>
    /// Moves the player capsule with CharacterController so animation, IK and netcode all agree on one authoritative velocity.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public sealed class CharacterMotor : MonoBehaviour
    {
        [SerializeField] LocomotionConfig _config;
        [SerializeField] InputReader _input;
        [SerializeField] Transform _cameraTransform;
        [SerializeField] LayerMask _groundMask = ~0;

        CharacterController _controller;
        LocomotionStateMachine _stateMachine;
        Vector2 _moveInput;
        Vector3 _planarVelocity;
        float _verticalVelocity;
        bool _sprintHeld;
        bool _jumpQueued;

        public LocomotionStateMachine StateMachine => _stateMachine;
        public LocomotionState State => _stateMachine.Current;
        public bool IsGrounded => _stateMachine.IsGrounded;
        public float CurrentSpeed => _planarVelocity.magnitude;
        public float VerticalSpeed => _verticalVelocity;
        public Vector3 PlanarVelocity => _planarVelocity;
        public LocomotionConfig Config => _config;
        public float NormalizedSpeed => _config != null ? _config.NormalizeSpeed(CurrentSpeed) : 0f;

        void Awake()
        {
            _controller = GetComponent<CharacterController>();

            if (_config == null)
            {
                Debug.LogWarning("[CharacterMotor] No LocomotionConfig assigned; using runtime defaults.", this);
                _config = ScriptableObject.CreateInstance<LocomotionConfig>();
                _config.hideFlags = HideFlags.DontSave;
            }

            _stateMachine = new LocomotionStateMachine(_config);
            ApplyControllerSettings();
        }

        void OnEnable()
        {
            if (_input == null) return;
            _input.MoveChanged += OnMove;
            _input.SprintChanged += OnSprint;
            _input.JumpPressed += OnJump;
        }

        void OnDisable()
        {
            if (_input == null) return;
            _input.MoveChanged -= OnMove;
            _input.SprintChanged -= OnSprint;
            _input.JumpPressed -= OnJump;
        }

        void OnValidate()
        {
            if (_controller != null) ApplyControllerSettings();
        }

        void ApplyControllerSettings()
        {
            _controller.slopeLimit = _config.MaxSlopeDegrees;
            _controller.stepOffset = _config.StepHeight;
            _controller.skinWidth = 0.02f;
            _controller.minMoveDistance = 0f;
        }

        void OnMove(Vector2 value) => _moveInput = Vector2.ClampMagnitude(value, 1f);
        void OnSprint(bool value) => _sprintHeld = value;
        void OnJump() => _jumpQueued = true;

        /// <summary>Drive from AI or tests instead of the InputReader.</summary>
        public void SetMoveInput(Vector2 value) => _moveInput = Vector2.ClampMagnitude(value, 1f);

        /// <summary>Sets the sprint intent without an InputReader.</summary>
        public void SetSprint(bool sprinting) => _sprintHeld = sprinting;

        /// <summary>Queues a jump for the next Update; ignored when neither grounded nor inside coyote time.</summary>
        public void QueueJump() => _jumpQueued = true;

        void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            bool grounded = ProbeGround(out RaycastHit hit);
            Vector3 wish = CameraRelative(_moveInput);
            float targetSpeed = _config.SpeedForInput(wish.magnitude, _sprintHeld);
            Vector3 desiredVelocity = wish.sqrMagnitude > 0.0001f ? wish.normalized * targetSpeed : Vector3.zero;

            float accel = targetSpeed >= _planarVelocity.magnitude ? _config.Acceleration : _config.Deceleration;
            if (!grounded) accel *= _config.AirControlFactor;
            _planarVelocity = Vector3.MoveTowards(_planarVelocity, desiredVelocity, accel * dt);

            if (_jumpQueued)
            {
                _jumpQueued = false;
                if (_stateMachine.CanJump)
                {
                    _verticalVelocity = _config.JumpImpulse;
                    _stateMachine.NotifyJumped();
                    grounded = false;
                }
            }

            if (grounded && _verticalVelocity <= 0f)
            {
                // Small constant downforce keeps the capsule welded to slopes without fighting step-ups.
                _verticalVelocity = -2f;

                if (hit.normal != Vector3.zero && Vector3.Angle(hit.normal, Vector3.up) > _config.MaxSlopeDegrees)
                {
                    grounded = false;
                }
            }
            else
            {
                _verticalVelocity += _config.Gravity * dt;
            }

            Turn(dt);

            Vector3 motion = _planarVelocity + Vector3.up * _verticalVelocity;
            CollisionFlags flags = _controller.Move(motion * dt);
            if ((flags & CollisionFlags.Above) != 0 && _verticalVelocity > 0f) _verticalVelocity = 0f;

            // Never report grounded while moving up: CharacterController.isGrounded lingers a frame after a jump.
            bool groundedNow = _verticalVelocity <= 0f && (grounded || _controller.isGrounded || ProbeGround(out _));
            _stateMachine.Tick(_planarVelocity.magnitude, groundedNow, _verticalVelocity, dt);
        }

        bool ProbeGround(out RaycastHit hit)
        {
            Vector3 origin = transform.position + Vector3.up * (_controller.radius + 0.05f);
            float distance = _controller.radius + _config.GroundSnapDistance;
            if (Physics.SphereCast(origin, _controller.radius * 0.95f, Vector3.down, out hit, distance, _groundMask, QueryTriggerInteraction.Ignore))
            {
                return true;
            }

            hit = default;
            return _controller.isGrounded;
        }

        Vector3 CameraRelative(Vector2 input)
        {
            if (input.sqrMagnitude < 0.0001f) return Vector3.zero;

            Vector3 forward = _cameraTransform != null ? _cameraTransform.forward : transform.forward;
            Vector3 right = _cameraTransform != null ? _cameraTransform.right : transform.right;
            forward.y = 0f;
            right.y = 0f;

            if (forward.sqrMagnitude < 0.0001f) forward = transform.forward;
            if (right.sqrMagnitude < 0.0001f) right = transform.right;

            return (forward.normalized * input.y + right.normalized * input.x).normalized * input.magnitude;
        }

        void Turn(float dt)
        {
            if (_planarVelocity.sqrMagnitude < 0.01f) return;
            Quaternion target = Quaternion.LookRotation(_planarVelocity, Vector3.up);
            transform.rotation = Quaternion.RotateTowards(transform.rotation, target, _config.TurnSpeedDegrees * dt);
        }
    }
}
