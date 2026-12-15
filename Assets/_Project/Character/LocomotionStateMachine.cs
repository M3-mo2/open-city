using UnityEngine;

namespace OpenCity.Character
{
    /// <summary>
    /// The six poses the motor and Animator must agree on; ordered so the ground states rank as 0..3.
    /// </summary>
    public enum LocomotionState
    {
        Idle = 0,
        Walk = 1,
        Run = 2,
        Sprint = 3,
        Air = 4,
        Land = 5
    }

    /// <summary>
    /// Owns the Idle/Walk/Run/Sprint/Air/Land decision as plain C# so it can be tested without a scene or Animator.
    /// </summary>
    public sealed class LocomotionStateMachine
    {
        readonly LocomotionConfig _config;

        public LocomotionStateMachine(LocomotionConfig config)
        {
            _config = config;
            Reset();
        }

        public LocomotionState Current { get; private set; }
        public LocomotionState Previous { get; private set; }
        public float NormalizedSpeed { get; private set; }
        public bool IsGrounded { get; private set; }
        public float AirTime { get; private set; }
        public float LandTimeRemaining { get; private set; }
        public float CoyoteTimeRemaining { get; private set; }
        public float Speed { get; private set; }

        /// <summary>True while a jump may still be issued, including the post-ledge coyote window.</summary>
        public bool CanJump => IsGrounded || CoyoteTimeRemaining > 0f;

        public void Reset()
        {
            Current = LocomotionState.Idle;
            Previous = LocomotionState.Idle;
            NormalizedSpeed = 0f;
            IsGrounded = true;
            AirTime = 0f;
            LandTimeRemaining = 0f;
            CoyoteTimeRemaining = 0f;
            Speed = 0f;
        }

        /// <summary>
        /// Call once per frame with the smoothed desired speed (not raw input) and the motor's ground probe result.
        /// </summary>
        public void Tick(float desiredSpeed, bool grounded, float verticalVelocity, float deltaTime)
        {
            float dt = Mathf.Max(0f, deltaTime);
            float speed = Mathf.Max(0f, desiredSpeed);
            Speed = speed;
            NormalizedSpeed = _config.NormalizeSpeed(speed);

            bool wasGrounded = IsGrounded;
            IsGrounded = grounded;

            if (grounded)
            {
                AirTime = 0f;
                CoyoteTimeRemaining = 0f;
                if (!wasGrounded)
                {
                    Enter(LocomotionState.Land);
                    LandTimeRemaining = _config.LandRecoveryTime;
                    return;
                }
            }
            else
            {
                if (wasGrounded)
                {
                    // Walking off a ledge (not jumping) opens the coyote window; a jump clears it via NotifyJumped.
                    CoyoteTimeRemaining = _config.CoyoteTime;
                    AirTime = 0f;
                    Enter(LocomotionState.Air);
                }
                else
                {
                    AirTime += dt;
                    CoyoteTimeRemaining = Mathf.Max(0f, CoyoteTimeRemaining - dt);
                }

                if (Current != LocomotionState.Air) Enter(LocomotionState.Air);
                return;
            }

            if (Current == LocomotionState.Land)
            {
                LandTimeRemaining -= dt;
                if (LandTimeRemaining > 0f) return;
            }

            Enter(ResolveGroundState(speed));
        }

        /// <summary>Called by the motor when a jump actually fires, so coyote cannot be reused mid-air.</summary>
        public void NotifyJumped()
        {
            CoyoteTimeRemaining = 0f;
            IsGrounded = false;
            Enter(LocomotionState.Air);
        }

        LocomotionState ResolveGroundState(float speed)
        {
            float h = Mathf.Max(0f, _config.SpeedHysteresis);
            int rank = Current switch
            {
                LocomotionState.Walk => 1,
                LocomotionState.Run => 2,
                LocomotionState.Sprint => 3,
                _ => 0
            };

            if (rank == 0)
            {
                if (speed > _config.StopSpeed) rank = 1;
            }
            else if (speed < _config.StopSpeed)
            {
                rank = 0;
            }

            if (rank <= 1 && speed > _config.WalkToRunSpeed + h) rank = 2;
            if (rank <= 2 && speed > _config.RunToSprintSpeed + h) rank = 3;
            if (rank >= 3 && speed < _config.RunToSprintSpeed - h) rank = 2;
            if (rank >= 2 && speed < _config.WalkToRunSpeed - h) rank = 1;
            if (rank == 1 && speed < _config.StopSpeed) rank = 0;

            return (LocomotionState)rank;
        }

        void Enter(LocomotionState next)
        {
            if (next == Current) return;
            Previous = Current;
            Current = next;
        }
    }
}
