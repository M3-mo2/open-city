using System;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace OpenCity.Character
{
    /// <summary>
    /// The single door between the Input System and gameplay, so motor, UI and vehicles all read the same intents.
    /// </summary>
    public sealed class InputReader : MonoBehaviour
    {
        [Header("Action references (drag from PlayerControls)")]
#if ENABLE_INPUT_SYSTEM
        [SerializeField] InputActionReference _moveAction;
        [SerializeField] InputActionReference _lookAction;
        [SerializeField] InputActionReference _sprintAction;
        [SerializeField] InputActionReference _jumpAction;
        [SerializeField] InputActionReference _interactAction;
        [SerializeField] InputActionReference _vehicleAction;

        [Header("Optional fallback when references are empty")]
        [Tooltip("The generated PlayerControls asset; actions are looked up as Player/Move, Player/Look, ...")]
        [SerializeField] InputActionAsset _controlsAsset;
#endif


        public Vector2 Move { get; private set; }
        public Vector2 Look { get; private set; }
        public bool Sprint { get; private set; }

        public event Action<Vector2> MoveChanged;
        public event Action<Vector2> LookChanged;
        public event Action<bool> SprintChanged;
        public event Action JumpPressed;
        public event Action InteractPressed;
        public event Action EnterExitVehiclePressed;

#if ENABLE_INPUT_SYSTEM
        InputAction _move;
        InputAction _look;
        InputAction _sprint;
        InputAction _jump;
        InputAction _interact;
        InputAction _vehicle;

        void OnEnable()
        {
            _move = Resolve(_moveAction, "Player/Move");
            _look = Resolve(_lookAction, "Player/Look");
            _sprint = Resolve(_sprintAction, "Player/Sprint");
            _jump = Resolve(_jumpAction, "Player/Jump");
            _interact = Resolve(_interactAction, "Player/Interact");
            _vehicle = Resolve(_vehicleAction, "Player/EnterExitVehicle");

            if (_move != null)
            {
                _move.performed += OnMovePerformed;
                _move.canceled += OnMoveCanceled;
                _move.Enable();
            }

            if (_look != null)
            {
                _look.performed += OnLookPerformed;
                _look.canceled += OnLookCanceled;
                _look.Enable();
            }

            if (_sprint != null)
            {
                _sprint.performed += OnSprintPerformed;
                _sprint.canceled += OnSprintCanceled;
                _sprint.Enable();
            }

            if (_jump != null)
            {
                _jump.performed += OnJumpPerformed;
                _jump.Enable();
            }

            if (_interact != null)
            {
                _interact.performed += OnInteractPerformed;
                _interact.Enable();
            }

            if (_vehicle != null)
            {
                _vehicle.performed += OnVehiclePerformed;
                _vehicle.Enable();
            }

            if (_move == null && _look == null && _jump == null)
            {
                Debug.LogWarning("[InputReader] No input actions resolved; assign PlayerControls references or asset.", this);
            }
        }

        void OnDisable()
        {
            if (_move != null)
            {
                _move.performed -= OnMovePerformed;
                _move.canceled -= OnMoveCanceled;
            }

            if (_look != null)
            {
                _look.performed -= OnLookPerformed;
                _look.canceled -= OnLookCanceled;
            }

            if (_sprint != null)
            {
                _sprint.performed -= OnSprintPerformed;
                _sprint.canceled -= OnSprintCanceled;
            }

            if (_jump != null) _jump.performed -= OnJumpPerformed;
            if (_interact != null) _interact.performed -= OnInteractPerformed;
            if (_vehicle != null) _vehicle.performed -= OnVehiclePerformed;
        }

        InputAction Resolve(InputActionReference reference, string path)
        {
            if (reference != null) return reference.action;
            return _controlsAsset != null ? _controlsAsset.FindAction(path, throwIfNotFound: false) : null;
        }

        void OnMovePerformed(InputAction.CallbackContext context) => SetMove(context.ReadValue<Vector2>());
        void OnMoveCanceled(InputAction.CallbackContext context) => SetMove(Vector2.zero);
        void OnLookPerformed(InputAction.CallbackContext context) => SetLook(context.ReadValue<Vector2>());
        void OnLookCanceled(InputAction.CallbackContext context) => SetLook(Vector2.zero);
        void OnJumpPerformed(InputAction.CallbackContext context) => JumpPressed?.Invoke();
        void OnInteractPerformed(InputAction.CallbackContext context) => InteractPressed?.Invoke();
        void OnVehiclePerformed(InputAction.CallbackContext context) => EnterExitVehiclePressed?.Invoke();

        void OnSprintPerformed(InputAction.CallbackContext context) => SetSprint(context.ReadValueAsButton());
        void OnSprintCanceled(InputAction.CallbackContext context) => SetSprint(false);
#endif

        void SetMove(Vector2 value)
        {
            Move = Vector2.ClampMagnitude(value, 1f);
            MoveChanged?.Invoke(Move);
        }

        void SetLook(Vector2 value)
        {
            Look = value;
            LookChanged?.Invoke(Look);
        }

        void SetSprint(bool value)
        {
            if (Sprint == value) return;
            Sprint = value;
            SprintChanged?.Invoke(Sprint);
        }
    }
}
