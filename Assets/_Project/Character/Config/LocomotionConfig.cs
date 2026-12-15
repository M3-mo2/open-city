using UnityEngine;

namespace OpenCity.Character
{
    /// <summary>
    /// Single source of truth for movement feel so designers can tune locomotion without touching code or scenes.
    /// </summary>
    [CreateAssetMenu(menuName = "Open City/Character/Locomotion Config", fileName = "LocomotionConfig")]
    public sealed class LocomotionConfig : ScriptableObject
    {
        [Header("Speeds (m/s)")]
        public float WalkSpeed = 1.6f;
        public float RunSpeed = 4.2f;
        public float SprintSpeed = 7f;

        [Header("Acceleration")]
        [Tooltip("m/s^2 while accelerating toward the desired speed.")]
        public float Acceleration = 14f;

        [Tooltip("m/s^2 while slowing down or reversing.")]
        public float Deceleration = 20f;

        [Tooltip("Degrees per second the body turns toward its movement direction.")]
        public float TurnSpeedDegrees = 540f;

        [Header("Grounding")]
        [Tooltip("How far below the capsule we look for ground before declaring the character airborne.")]
        public float GroundSnapDistance = 0.35f;

        [Range(1f, 89f)]
        public float MaxSlopeDegrees = 45f;

        public float StepHeight = 0.3f;

        [Header("Jump")]
        [Tooltip("Vertical velocity applied on jump, in m/s.")]
        public float JumpImpulse = 5.5f;

        public float Gravity = -25f;

        [Tooltip("Grace window after walking off a ledge in which a jump still fires.")]
        public float CoyoteTime = 0.12f;

        [Tooltip("How long the Land state holds before blending back into locomotion.")]
        public float LandRecoveryTime = 0.12f;

        [Tooltip("Fraction of ground acceleration available while airborne.")]
        [Range(0f, 1f)]
        public float AirControlFactor = 0.35f;

        [Header("State thresholds")]
        [Tooltip("Below this speed the character is Idle.")]
        public float StopSpeed = 0.1f;

        [Tooltip("Walk blends into Run here; raise it to keep a longer walk range.")]
        public float WalkToRunSpeed = 2.9f;

        [Tooltip("Run blends into Sprint here.")]
        public float RunToSprintSpeed = 5.6f;

        [Tooltip("Dead band around each threshold so speed smoothing cannot flip states every frame.")]
        public float SpeedHysteresis = 0.25f;

        /// <summary>
        /// Maps a world speed onto the 0..1 blend parameter the Locomotion layer expects.
        /// </summary>
        public float NormalizeSpeed(float speed)
        {
            if (SprintSpeed <= 0f) return 0f;
            return Mathf.Clamp01(speed / SprintSpeed);
        }

        /// <summary>
        /// Target ground speed for an input magnitude, so analog sticks keep their range.
        /// </summary>
        public float SpeedForInput(float magnitude, bool sprinting)
        {
            float m = Mathf.Clamp01(magnitude);
            float top = sprinting ? SprintSpeed : RunSpeed;
            float speed = m * top;
            return speed < StopSpeed ? 0f : Mathf.Max(speed, WalkSpeed * m);
        }

        /// <summary>
        /// Blend-tree thresholds in normalized units, used by docs/ANIMATION.md and the Animator setup.
        /// </summary>
        public Vector3 NormalizedThresholds =>
            new Vector3(NormalizeSpeed(WalkSpeed), NormalizeSpeed(RunSpeed), NormalizeSpeed(SprintSpeed));
    }
}
