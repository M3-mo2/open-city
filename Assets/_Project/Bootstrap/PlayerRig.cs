using OpenCity.Character;
using OpenCity.Core;
using OpenCity.Vehicle;
using OpenCity.World;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace OpenCity.Bootstrap
{
    /// <summary>
    /// The single input path for the first playable: it walks the character, drives the car through generated input actions, moves the
    /// walk camera and switches between the two, so no feature module owns a key.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PlayerRig : MonoBehaviour
    {
        /// <summary>How close the player must stand to the car before [E] puts them in it, metres.</summary>
        public const float EnterVehicleRadius = 8f;

        const float LookSensitivity = 0.12f;
        const float WalkDistance = 4.2f;
        const float WalkHeight = 1.6f;
        const float MinPitch = -25f;
        const float MaxPitch = 65f;

        CharacterMotor m_Motor;
        CharacterController m_Controller;
        VehicleController m_Vehicle;
        Transform m_CharacterRoot;
        Transform m_CarBody;
        Camera m_WalkCamera;
        Camera m_ChaseCamera;
        CityBuilder m_City;

        float m_Yaw;
        float m_Pitch = 14f;
        float m_Distance;
        bool m_Driving;
        Vector3 m_CameraPosition;

#if ENABLE_INPUT_SYSTEM
        InputActionAsset m_VehicleAsset;
#endif

        /// <summary>True while the car has control; walking input is ignored then.</summary>
        public bool Driving => m_Driving;

        /// <summary>Metres travelled since boot, on foot and in the car together.</summary>
        public float DistanceMetres => m_Distance;

        /// <summary>Speed of whatever is currently controlled, m/s.</summary>
        public float SpeedMetersPerSecond => m_Driving
            ? (m_Vehicle != null ? m_Vehicle.Speed : 0f)
            : (m_Motor != null ? m_Motor.CurrentSpeed : 0f);

        /// <summary>Gear of the car while driving, 0 on foot.</summary>
        public int Gear => m_Driving && m_Vehicle != null ? m_Vehicle.Gear : 0;

        /// <summary>Engine speed of the car while driving, 0 on foot.</summary>
        public float Rpm => m_Driving && m_Vehicle != null ? m_Vehicle.Rpm : 0f;

        /// <summary>Wires the rig to the spawned character, car and cameras, and builds the runtime vehicle input actions.</summary>
        public void Configure(CharacterMotor motor, CharacterController controller, Transform characterRoot, VehicleController vehicle,
            Transform carBody, Camera walkCamera, Camera chaseCamera, CityBuilder city)
        {
            m_Motor = motor;
            m_Controller = controller;
            m_CharacterRoot = characterRoot != null ? characterRoot : transform;
            m_Vehicle = vehicle;
            m_CarBody = carBody;
            m_WalkCamera = walkCamera;
            m_ChaseCamera = chaseCamera;
            m_City = city;

            m_Yaw = transform.eulerAngles.y;
            m_CameraPosition = DesiredCameraPosition();
            WireVehicleInput();
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            if (EnterExitPressed()) ToggleVehicle();
            if (!m_Driving) Look(dt);
            else m_Distance += (m_Vehicle != null ? m_Vehicle.Speed : 0f) * dt;

            if (m_Driving) return;

            if (m_Motor == null) return;

            Vector2 move = ReadMove();
            m_Motor.SetMoveInput(move);
            m_Motor.SetSprint(SprintHeld());
            if (JumpPressed()) m_Motor.QueueJump();
            m_Distance += m_Motor.CurrentSpeed * dt;
        }

        /// <summary>Switches control between walking and driving; the city streaming focus follows the active body.</summary>
        public void ToggleVehicle()
        {
            if (!m_Driving) EnterVehicle();
            else ExitVehicle();
        }

        void EnterVehicle()
        {
            if (m_Vehicle == null || m_CarBody == null) return;
            if ((m_CarBody.position - (m_CharacterRoot != null ? m_CharacterRoot.position : transform.position)).sqrMagnitude >
                EnterVehicleRadius * EnterVehicleRadius) return;

            m_Driving = true;
            if (m_Controller != null) m_Controller.enabled = false;
            if (m_Motor != null) m_Motor.enabled = false;
            if (m_CharacterRoot != null) m_CharacterRoot.gameObject.SetActive(false);
            if (m_WalkCamera != null) m_WalkCamera.enabled = false;
            if (m_ChaseCamera != null) m_ChaseCamera.enabled = true;
            if (m_City != null) m_City.SetFocus(m_CarBody);
            GameEvents.EnteredVehicle(true);
        }

        void ExitVehicle()
        {
            m_Driving = false;

            if (m_CarBody != null)
            {
                Vector3 exit = m_CarBody.position + m_CarBody.right * 2.6f + Vector3.up * 0.1f;
                transform.position = exit;
                m_Yaw = m_CarBody.eulerAngles.y;
            }

            if (m_CharacterRoot != null)
            {
                m_CharacterRoot.localPosition = Vector3.zero;
                m_CharacterRoot.localRotation = Quaternion.identity;
                m_CharacterRoot.gameObject.SetActive(true);
            }

            if (m_Controller != null) m_Controller.enabled = true;
            if (m_Motor != null) m_Motor.enabled = true;
            if (m_ChaseCamera != null) m_ChaseCamera.enabled = false;
            if (m_WalkCamera != null) m_WalkCamera.enabled = true;

            m_CameraPosition = DesiredCameraPosition();
            if (m_WalkCamera != null) m_WalkCamera.transform.position = m_CameraPosition;
            if (m_City != null) m_City.SetFocus(transform);
            GameEvents.EnteredVehicle(false);
        }

        void Look(float dt)
        {
            Vector2 delta = ReadLook();
            if (delta.sqrMagnitude > 0f)
            {
                m_Yaw += delta.x * LookSensitivity;
                m_Pitch = Mathf.Clamp(m_Pitch - delta.y * LookSensitivity, MinPitch, MaxPitch);
            }

            PositionWalkCamera(dt);
        }

        Vector3 DesiredCameraPosition()
        {
            Vector3 target = (m_CharacterRoot != null ? m_CharacterRoot.position : transform.position) + Vector3.up * WalkHeight;
            Quaternion rotation = Quaternion.Euler(m_Pitch, m_Yaw, 0f);
            return target + rotation * Vector3.back * WalkDistance + Vector3.up * 0.35f;
        }

        void PositionWalkCamera(float dt)
        {
            if (m_WalkCamera == null) return;

            Vector3 desired = DesiredCameraPosition();
            float alpha = 1f - Mathf.Exp(-dt * 16f);
            m_CameraPosition = Vector3.Lerp(m_CameraPosition, desired, alpha);

            Vector3 target = (m_CharacterRoot != null ? m_CharacterRoot.position : transform.position) + Vector3.up * 1.45f;
            Vector3 forward = target - m_CameraPosition;
            if (forward.sqrMagnitude < 0.0001f) forward = transform.forward;

            m_WalkCamera.transform.position = m_CameraPosition;
            m_WalkCamera.transform.rotation = Quaternion.LookRotation(forward, Vector3.up);
        }

        /// <summary>Builds the car's throttle/brake/steer/handbrake actions at runtime and binds them into the frozen VehicleController.</summary>
        void WireVehicleInput()
        {
#if ENABLE_INPUT_SYSTEM
            if (m_Vehicle == null) return;

            var asset = ScriptableObject.CreateInstance<InputActionAsset>();
            asset.name = "RuntimeVehicleControls";
            InputActionMap map = asset.AddActionMap("Vehicle");

            InputAction throttle = map.AddAction("Throttle", InputActionType.Value, "<Keyboard>/w");
            InputAction brake = map.AddAction("Brake", InputActionType.Value, "<Keyboard>/s");
            InputAction steer = map.AddAction("Steer", InputActionType.Value);
            steer.AddCompositeBinding("1DAxis").With("Negative", "<Keyboard>/a").With("Positive", "<Keyboard>/d");
            InputAction handbrake = map.AddAction("Handbrake", InputActionType.Value, "<Keyboard>/space");
            map.Enable();

            bool bound = SerializedBinder.TrySet(m_Vehicle, "throttleAction", InputActionReference.Create(throttle));
            bound &= SerializedBinder.TrySet(m_Vehicle, "brakeAction", InputActionReference.Create(brake));
            bound &= SerializedBinder.TrySet(m_Vehicle, "steerAction", InputActionReference.Create(steer));
            bound &= SerializedBinder.TrySet(m_Vehicle, "handbrakeAction", InputActionReference.Create(handbrake));

            if (!bound)
            {
                Debug.LogError("[PlayerRig] Could not bind vehicle input fields; the car will not drive.", this);
            }

            m_VehicleAsset = asset;
#else
            Debug.LogWarning("[PlayerRig] Input System package backend is off: the car has no throttle. " +
                             "Set Player Settings > Active Input Handling to 'Both' or 'Input System Package'.", this);
#endif
        }

        static Vector2 ReadMove()
        {
#if ENABLE_INPUT_SYSTEM
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null) return Vector2.zero;
            float x = (keyboard.dKey.isPressed ? 1f : 0f) - (keyboard.aKey.isPressed ? 1f : 0f);
            float y = (keyboard.wKey.isPressed ? 1f : 0f) - (keyboard.sKey.isPressed ? 1f : 0f);
            return new Vector2(x, y);
#else
            return new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
#endif
        }

        static Vector2 ReadLook()
        {
#if ENABLE_INPUT_SYSTEM
            Mouse mouse = Mouse.current;
            return mouse != null ? mouse.delta.ReadValue() : Vector2.zero;
#else
            return new Vector2(Input.GetAxis("Mouse X") * 8f, Input.GetAxis("Mouse Y") * 8f);
#endif
        }

        static bool SprintHeld()
        {
#if ENABLE_INPUT_SYSTEM
            Keyboard keyboard = Keyboard.current;
            return keyboard != null && keyboard.leftShiftKey.isPressed;
#else
            return Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.LeftShift);
#endif
        }

        static bool JumpPressed()
        {
#if ENABLE_INPUT_SYSTEM
            Keyboard keyboard = Keyboard.current;
            return keyboard != null && keyboard.spaceKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.Space);
#endif
        }

        static bool EnterExitPressed()
        {
#if ENABLE_INPUT_SYSTEM
            Keyboard keyboard = Keyboard.current;
            return keyboard != null && keyboard.eKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.E);
#endif
        }
    }
}
