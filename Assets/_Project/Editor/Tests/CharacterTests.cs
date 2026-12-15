using System.Collections.Generic;
using NUnit.Framework;
using OpenCity.Character;
using UnityEngine;

namespace OpenCity.Editor.Tests
{
    /// <summary>
    /// Verifies the locomotion decision logic that gameplay depends on, without a scene, Animator or physics tick.
    /// </summary>
    public class CharacterTests
    {
        const float Dt = 1f / 60f;

        LocomotionConfig _config;
        LocomotionStateMachine _machine;

        [SetUp]
        public void SetUp()
        {
            _config = ScriptableObject.CreateInstance<LocomotionConfig>();
            _machine = new LocomotionStateMachine(_config);
        }

        [TearDown]
        public void TearDown()
        {
            if (_config != null) Object.DestroyImmediate(_config);
        }

        [Test]
        public void GroundedSpeedRampVisitsIdleWalkRunSprintInOrder()
        {
            var visited = new List<LocomotionState>();

            for (int i = 0; i < 300; i++)
            {
                float speed = Mathf.Lerp(0f, _config.SprintSpeed, i / 299f);
                _machine.Tick(speed, true, 0f, Dt);
                if (visited.Count == 0 || visited[visited.Count - 1] != _machine.Current) visited.Add(_machine.Current);
            }

            CollectionAssert.AreEqual(
                new[] { LocomotionState.Idle, LocomotionState.Walk, LocomotionState.Run, LocomotionState.Sprint },
                visited);
        }

        [Test]
        public void LeavingGroundGoesToAirAndLandHoldsBeforeLocomotion()
        {
            _machine.Tick(4f, true, 0f, Dt);
            Assert.AreEqual(LocomotionState.Run, _machine.Current);

            _machine.Tick(4f, false, 2f, Dt);
            Assert.AreEqual(LocomotionState.Air, _machine.Current);
            Assert.IsFalse(_machine.IsGrounded);

            _machine.Tick(4f, true, -4f, Dt);
            Assert.AreEqual(LocomotionState.Land, _machine.Current);
            Assert.AreEqual(LocomotionState.Air, _machine.Previous);

            _machine.Tick(4f, true, 0f, Dt);
            Assert.AreEqual(LocomotionState.Land, _machine.Current, "Land must hold for LandRecoveryTime.");

            for (int i = 0; i < 10; i++) _machine.Tick(4f, true, 0f, Dt);
            Assert.AreEqual(LocomotionState.Run, _machine.Current);
        }

        [Test]
        public void CoyoteWindowLetsOneJumpThenExpires()
        {
            _machine.Tick(3f, true, 0f, Dt);
            Assert.IsTrue(_machine.CanJump);

            _machine.Tick(3f, false, 1f, Dt);
            Assert.IsTrue(_machine.CanJump, "Coyote time must open when walking off a ledge.");
            Assert.Greater(_machine.CoyoteTimeRemaining, 0f);

            _machine.Tick(3f, false, 1f, Dt);
            _machine.Tick(3f, false, 1f, Dt);
            _machine.Tick(3f, false, 1f, Dt);
            _machine.Tick(3f, false, 1f, Dt);
            _machine.Tick(3f, false, 1f, Dt);
            _machine.Tick(3f, false, 1f, Dt);
            _machine.Tick(3f, false, 1f, Dt);
            _machine.Tick(3f, false, 1f, Dt);

            Assert.IsFalse(_machine.CanJump, "Coyote time must expire after CoyoteTime seconds.");
            Assert.AreEqual(0f, _machine.CoyoteTimeRemaining);
        }

        [Test]
        public void NotifyJumpedConsumesCoyoteAndEntersAir()
        {
            _machine.Tick(3f, true, 0f, Dt);
            _machine.Tick(3f, false, 0.5f, Dt);
            Assert.IsTrue(_machine.CanJump);

            _machine.NotifyJumped();

            Assert.AreEqual(LocomotionState.Air, _machine.Current);
            Assert.IsFalse(_machine.CanJump);
            Assert.AreEqual(0f, _machine.CoyoteTimeRemaining);
        }

        [Test]
        public void SpeedAtWalkRunBoundaryDoesNotOscillate()
        {
            _machine.Tick(3.2f, true, 0f, Dt);
            Assert.AreEqual(LocomotionState.Run, _machine.Current);

            int changes = 0;
            LocomotionState previous = _machine.Current;
            float threshold = _config.WalkToRunSpeed;

            for (int i = 0; i < 240; i++)
            {
                float speed = (i & 1) == 0 ? threshold - 0.02f : threshold + 0.02f;
                _machine.Tick(speed, true, 0f, Dt);
                if (_machine.Current != previous)
                {
                    changes++;
                    previous = _machine.Current;
                }
            }

            Assert.AreEqual(0, changes, "Hysteresis must absorb a speed hovering on the threshold.");
            Assert.AreEqual(LocomotionState.Run, _machine.Current);

            _machine.Tick(2.4f, true, 0f, Dt);
            Assert.AreEqual(LocomotionState.Walk, _machine.Current);

            changes = 0;
            previous = _machine.Current;
            for (int i = 0; i < 240; i++)
            {
                float speed = (i & 1) == 0 ? threshold - 0.05f : threshold + 0.05f;
                _machine.Tick(speed, true, 0f, Dt);
                if (_machine.Current != previous)
                {
                    changes++;
                    previous = _machine.Current;
                }
            }

            Assert.AreEqual(0, changes, "A Walk hugging the boundary must not flip to Run.");
            Assert.AreEqual(LocomotionState.Walk, _machine.Current);
        }

        [Test]
        public void NormalizedSpeedIsClampedToUnitRange()
        {
            Assert.AreEqual(0f, _config.NormalizeSpeed(0f));
            Assert.AreEqual(0f, _config.NormalizeSpeed(-12f));
            Assert.AreEqual(0.5f, _config.NormalizeSpeed(3.5f), 0.0001f);
            Assert.AreEqual(1f, _config.NormalizeSpeed(_config.SprintSpeed), 0.0001f);
            Assert.AreEqual(1f, _config.NormalizeSpeed(99f));

            _machine.Tick(99f, true, 0f, Dt);
            Assert.AreEqual(1f, _machine.NormalizedSpeed);
            _machine.Tick(-5f, true, 0f, Dt);
            Assert.AreEqual(0f, _machine.NormalizedSpeed);
        }
    }
}
