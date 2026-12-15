using NUnit.Framework;
using OpenCity.Vehicle;
using UnityEngine;

namespace OpenCity.Editor.Tests
{
    /// <summary>EditMode coverage of the vehicle's pure maths: no scene, no Rigidbody, no frame — force laws, tyre curve, friction circle and shifter hysteresis.</summary>
    public class VehicleTests
    {
        const float Tolerance = 0.5f;
        const float Dt = 1f / 60f;

        VehicleConfig m_Config;

        [SetUp]
        public void SetUp() => m_Config = ScriptableObject.CreateInstance<VehicleConfig>();

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(m_Config);

        // ---------------------------------------------------------------- suspension

        [Test]
        public void SpringForceAtRestCarriesTheCornerWeight()
        {
            var suspension = new Suspension(m_Config.BuildSuspension());
            float cornerWeight = m_Config.mass * Mathf.Abs(Physics.gravity.y) / 4f;

            float compression = suspension.StaticCompression(cornerWeight);
            float force = suspension.Force(compression, 0f);

            Assert.AreEqual(cornerWeight, force, Tolerance, "a corner at equilibrium must carry its own weight");
            Assert.Less(compression, m_Config.suspensionTravel, "static sag must stay inside the travel");
            Assert.IsFalse(suspension.OnBumpStop(compression), "static ride height must not sit on the bump stop");
        }

        [Test]
        public void SpringCannotPullAndIsFreeWhenTheWheelHangs()
        {
            var suspension = new Suspension(m_Config.BuildSuspension());

            Assert.AreEqual(0f, suspension.Force(0f, 0f), 1e-4f);
            Assert.AreEqual(0f, suspension.Force(-0.05f, 0f), 1e-4f);
            Assert.Less(suspension.Force(0.1f, -80f), suspension.Force(0.1f, 0f),
                "rebound velocity must reduce the force");
        }

        [Test]
        public void DamperAddsWithCompressionVelocity()
        {
            var settings = m_Config.BuildSuspension();
            var suspension = new Suspension(settings);
            float compression = suspension.StaticCompression(settings.SpringRate * 0.1f);
            float rest = suspension.Force(compression, 0f);
            float compressing = suspension.Force(compression, 0.5f);

            Assert.AreEqual(rest + settings.DamperRate * 0.5f, compressing, 0.01f);
        }

        [Test]
        public void BumpStopAddsForceAndTheLegIsCapped()
        {
            var settings = m_Config.BuildSuspension();
            var suspension = new Suspension(settings);
            float engage = settings.Travel - settings.BumpStopLength;

            Assert.AreEqual(0f, suspension.BumpStopForce(engage - 0.01f), 1e-4f);
            Assert.Greater(suspension.Force(engage + settings.BumpStopLength * 0.5f, 0f),
                suspension.Force(engage, 0f), "the stop must add force, not replace the spring");

            float far = suspension.Force(settings.Travel + 0.3f, 0f);
            Assert.AreEqual(settings.MaxForce, far, 1e-2f, "beyond bottom-out the leg reports its cap");
            Assert.LessOrEqual(suspension.Force(10f, 0f), settings.MaxForce);
        }

        // ---------------------------------------------------------------- tyre

        [Test]
        public void TyrePeaksAtTheConfiguredSlipAngle()
        {
            TyreModel tyre = m_Config.BuildTyre();
            const float load = 4000f;
            float peak = m_Config.gripCoefficient * load;

            float atPeak = tyre.LateralForce(m_Config.peakSlipAngleRadians, load);
            float atHalf = tyre.LateralForce(m_Config.peakSlipAngleRadians * 0.5f, load);

            Assert.AreEqual(-peak, atPeak, peak * 0.01f, "peak grip is mu * Fz and it points against the slide");
            Assert.Less(Mathf.Abs(atHalf), Mathf.Abs(atPeak), "the slope before the peak must build up to it");
            Assert.AreEqual(0f, tyre.LateralForce(0f, load), 1e-3f);
        }

        [Test]
        public void TyreFallsOffToTheSlideRatioAndStaysThere()
        {
            TyreModel tyre = m_Config.BuildTyre();
            const float load = 4000f;
            float limit = m_Config.gripCoefficient * load;
            float falloffSlip = m_Config.peakSlipAngleRadians * (1f + m_Config.tyreFalloffSpan);

            float sliding = tyre.LateralForce(falloffSlip, load);
            float wayPast = tyre.LateralForce(falloffSlip * 4f, load);

            Assert.AreEqual(-limit * m_Config.slideFrictionRatio, sliding, limit * 0.01f);
            Assert.AreEqual(sliding, wayPast, limit * 1e-3f, "past the falloff the force is flat, not oscillating");
        }

        [Test]
        public void LongitudinalSignFollowsTheSlipRatio()
        {
            TyreModel tyre = m_Config.BuildTyre();
            const float load = 4000f;

            Assert.Greater(tyre.LongitudinalForce(m_Config.peakSlipRatio, load), 0f, "wheelspin drives the car forward");
            Assert.Less(tyre.LongitudinalForce(-m_Config.peakSlipRatio, load), 0f, "a locked wheel brakes the car");
        }

        [Test]
        public void CombinedSlipSaturatesAtTheFrictionCircle()
        {
            TyreModel tyre = m_Config.BuildTyre();
            const float load = 4500f;
            float limit = m_Config.gripCoefficient * load;

            for (float multiplier = 0.5f; multiplier <= 6f; multiplier += 0.5f)
            {
                TyreForces forces = tyre.Evaluate(m_Config.peakSlipAngleRadians * multiplier,
                    m_Config.peakSlipRatio * multiplier, load);
                float magnitude = Mathf.Sqrt(forces.Lateral * forces.Lateral + forces.Longitudinal * forces.Longitudinal);

                Assert.LessOrEqual(magnitude, limit * (1f + 1e-3f),
                    $"combined grip exceeded mu*Fz at {multiplier} x peak slip");
            }

            TyreForces saturated = tyre.Evaluate(m_Config.peakSlipAngleRadians * 4f, m_Config.peakSlipRatio * 4f, load);
            Assert.AreEqual(1f, saturated.Saturation, 0.02f, "asking for both axes at once must reach the limit");
        }

        [Test]
        public void TyreWithoutLoadMakesNoForce()
        {
            TyreModel tyre = m_Config.BuildTyre();
            TyreForces forces = tyre.Evaluate(0.4f, 0.3f, 0f);

            Assert.AreEqual(0f, forces.Lateral, 1e-4f);
            Assert.AreEqual(0f, forces.Longitudinal, 1e-4f);
        }

        [Test]
        public void DesignerCurveOverridesTheMagicFormula()
        {
            var curve = new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(1f, 1f), new Keyframe(3f, 0.5f));
            var tyre = new TyreModel(1f, 0.1f, 0.1f, 0.72f, 2f, curve);
            const float load = 1000f;

            Assert.AreEqual(-1000f, tyre.LateralForce(0.1f, load), 0.5f);
            Assert.AreEqual(-500f, tyre.LateralForce(0.3f, load), 0.5f, "x = slip / peak, y = fraction of mu");
        }

        [Test]
        public void SlipHelpersAreSignedAndBoundedAtACrawl()
        {
            Assert.AreEqual(Mathf.PI / 4f, TyreModel.SlipAngle(2f, 2f, 1.5f), 1e-3f);
            Assert.AreEqual(0.5f, TyreModel.SlipRatio(1.5f, 1f, 0f), 1e-3f);

            float belowFloor = TyreModel.SlipAngle(1f, 1f, 1.5f);
            Assert.AreEqual(Mathf.Atan2(1f, 1.5f), belowFloor, 1e-4f, "under the floor the angle is capped");

            float crawl = TyreModel.SlipAngle(0.01f, 0.4f, 1.5f);
            Assert.Less(Mathf.Abs(crawl), Mathf.PI / 2f, "the speed floor keeps the angle short of 90 degrees");
        }

        // ---------------------------------------------------------------- gearbox

        [Test]
        public void RpmFromWheelSpeedMatchesAKnownRatio()
        {
            var settings = new GearboxSettings(new[] { 2f }, 3f, 4f, 0.25f, 900f, 6000f, 2000f, 0.2f, 0.4f, 0.08f,
                1000f, 3f, 3000f, 0.8f, 0.05f);
            var gearbox = new Gearbox(settings);

            // 5 m/s, 0.25 m wheel, 2:1 gear and 4:1 diff: 20 rad/s * 8 = 160 rad/s = 1527.9 rpm.
            Assert.AreEqual(1527.89f, gearbox.RpmFromWheelSpeed(5f, 1), 0.1f);
            Assert.AreEqual(3055.77f, gearbox.RpmFromWheelSpeed(10f, 1), 0.1f, "rpm must scale linearly with speed");
            Assert.AreEqual(5f, gearbox.SpeedFromRpm(gearbox.RpmFromWheelSpeed(5f, 1), 1), 1e-3f);
            Assert.AreEqual(0f, gearbox.RpmFromWheelSpeed(5f, Gearbox.Neutral), 1e-4f);
        }

        [Test]
        public void HigherGearLowersRpmByTheRatioStep()
        {
            var gearbox = new Gearbox(m_Config.BuildGearbox());
            const float speed = 20f;

            float first = gearbox.RpmFromWheelSpeed(speed, 1);
            float second = gearbox.RpmFromWheelSpeed(speed, 2);

            Assert.AreEqual(m_Config.gearRatios[1] / m_Config.gearRatios[0], second / first, 1e-4f);
        }

        [Test]
        public void GearboxHoldsAGearWhenTheSpeedSignalIsNoisy()
        {
            var gearbox = new Gearbox(m_Config.BuildGearbox());
            // A cruise that sits mid-band in second: fast enough that first would be past the upshift point.
            float cruise = gearbox.SpeedFromRpm(m_Config.upshiftRpm * 0.78f, 2);

            int gearAtThreeSeconds = 0;
            int shiftCountAtThreeSeconds = 0;

            for (int step = 0; step < 360; step++)
            {
                float t = step * Dt;
                float noise = Mathf.Sin(t * 37.1f) * 0.6f + Mathf.Sin(t * 91.7f) * 0.3f;
                gearbox.Tick(Dt, cruise + noise, 1f, false);

                if (step == 180)
                {
                    gearAtThreeSeconds = gearbox.Gear;
                    shiftCountAtThreeSeconds = gearbox.ShiftCount;
                }
            }

            Assert.AreEqual(2, gearAtThreeSeconds, "a mid-band cruise belongs in second");
            Assert.AreEqual(gearAtThreeSeconds, gearbox.Gear, "the gear must not move once settled");
            Assert.AreEqual(shiftCountAtThreeSeconds, gearbox.ShiftCount, "no shift may happen on noise alone");
            Assert.LessOrEqual(gearbox.ShiftCount, 1, "1 -> 2 only");
        }

        [Test]
        public void GearboxDoesNotChatterAtTheUpshiftThreshold()
        {
            var gearbox = new Gearbox(m_Config.BuildGearbox());
            float boundary = gearbox.SpeedFromRpm(m_Config.upshiftRpm, 2);
            int shiftsAtFiveSeconds = 0;
            int gearAtFiveSeconds = 0;

            for (int step = 0; step < 360; step++)
            {
                float t = step * Dt;
                float noise = Mathf.Sin(t * 23.3f) * 0.9f + Mathf.Sin(t * 71.9f) * 0.4f;
                gearbox.Tick(Dt, boundary + noise, 1f, false);

                if (step == 300)
                {
                    shiftsAtFiveSeconds = gearbox.ShiftCount;
                    gearAtFiveSeconds = gearbox.Gear;
                }
            }

            Assert.LessOrEqual(gearbox.ShiftCount, 2, "crossing the threshold must not produce a shift per sample");
            Assert.AreEqual(shiftsAtFiveSeconds, gearbox.ShiftCount, "the last second must be quiet");
            Assert.AreEqual(gearAtFiveSeconds, gearbox.Gear, "the gear must settle, not oscillate");
        }

        [Test]
        public void GearboxDownshiftsWhenTheSpeedFalls()
        {
            var gearbox = new Gearbox(m_Config.BuildGearbox());
            float fast = gearbox.SpeedFromRpm(m_Config.upshiftRpm * 0.9f, 2);

            for (int step = 0; step < 120; step++) gearbox.Tick(Dt, fast, 1f, false);
            Assert.AreEqual(2, gearbox.Gear);

            float slow = gearbox.SpeedFromRpm(m_Config.downshiftRpm * 0.6f, 2);
            for (int step = 0; step < 120; step++) gearbox.Tick(Dt, slow, 0f, false);
            Assert.AreEqual(1, gearbox.Gear, "under the downshift point it must take the lower gear");
        }

        [Test]
        public void ReverseOnlyEngagesOnceStopped()
        {
            var gearbox = new Gearbox(m_Config.BuildGearbox());
            gearbox.RequestReverse(true);

            gearbox.Tick(Dt, 12f, 0f, true);
            Assert.AreNotEqual(Gearbox.Reverse, gearbox.Gear, "reverse must not engage at road speed");

            gearbox.Tick(Dt, 0f, 0f, true);
            Assert.AreEqual(Gearbox.Reverse, gearbox.Gear);
            Assert.Less(gearbox.TotalRatio, 0f, "reverse ratio is negative torque in the same convention");
        }

        // ---------------------------------------------------------------- config maths

        [Test]
        public void SteeringLockShrinksWithSpeed()
        {
            Assert.AreEqual(m_Config.maxSteerAngleRadians, m_Config.MaxSteerAngleAt(0f), 1e-4f);

            float fast = m_Config.MaxSteerAngleAt(m_Config.steerSpeedHigh * 2f);
            Assert.AreEqual(m_Config.maxSteerAngleRadians * m_Config.highSpeedSteerRatio, fast, 1e-4f);
            Assert.Less(fast, m_Config.maxSteerAngleRadians);
        }

        [Test]
        public void DragAndDownforceFollowSpeedSquared()
        {
            Assert.AreEqual(m_Config.DragForce(40f), m_Config.DragForce(20f) * 4f, 0.01f);
            Assert.AreEqual(0.5f * m_Config.airDensity * m_Config.downforceArea * 1600f, m_Config.Downforce(40f), 0.01f);
        }

        [Test]
        public void WheelSpinIntegratesDriveTorque()
        {
            var wheel = new WheelState();
            float inertia = m_Config.WheelInertia;
            float torque = 300f;

            wheel.IntegrateSpin(Dt, torque, 0f, 0f, m_Config.wheelRadius, inertia);

            Assert.AreEqual(torque / inertia * Dt, wheel.AngularVelocity, 1e-3f);
        }

        [Test]
        public void WheelSpinIsHeldStillByTheBrake()
        {
            var wheel = new WheelState { AngularVelocity = 30f };
            wheel.IntegrateSpin(Dt, 0f, 2000f, 0f, m_Config.wheelRadius, m_Config.WheelInertia);

            Assert.AreEqual(0f, wheel.AngularVelocity, 1e-3f);
            Assert.GreaterOrEqual(wheel.AngularVelocity, 0f, "a brake never reverses the wheel");
        }
    }
}
