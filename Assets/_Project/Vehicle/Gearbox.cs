using UnityEngine;

namespace OpenCity.Vehicle
{
    /// <summary>Everything the shifter needs as plain values, so gear logic can be exercised in a test without a car.</summary>
    public readonly struct GearboxSettings
    {
        /// <summary>Forward ratios, first gear at index 0, before the final drive.</summary>
        public readonly float[] Ratios;

        /// <summary>Reverse ratio, before the final drive.</summary>
        public readonly float ReverseRatio;

        /// <summary>Differential ratio applied to every gear.</summary>
        public readonly float FinalDrive;

        /// <summary>Driven wheel radius in metres, used to turn road speed into engine speed.</summary>
        public readonly float WheelRadius;

        /// <summary>Idle speed in rpm.</summary>
        public readonly float IdleRpm;

        /// <summary>Engine speed in rpm above which the box takes the next gear up.</summary>
        public readonly float UpshiftRpm;

        /// <summary>Engine speed in rpm below which the box takes the next gear down.</summary>
        public readonly float DownshiftRpm;

        /// <summary>Seconds the clutch stays open for a shift.</summary>
        public readonly float ShiftTime;

        /// <summary>Seconds a shift condition must persist before it is acted on; this is what kills hunting.</summary>
        public readonly float ShiftDwell;

        /// <summary>Time constant in seconds of the low-pass filter on wheel speed.</summary>
        public readonly float RpmFilterTau;

        /// <summary>Wheel rpm at which the clutch is fully locked.</summary>
        public readonly float ClutchLockRpm;

        /// <summary>Clutch travel rate in units per second.</summary>
        public readonly float ClutchEngageRate;

        /// <summary>Engine speed in rpm held while the clutch slips at full throttle.</summary>
        public readonly float LaunchRpm;

        /// <summary>Speed in m/s below which reverse may be selected.</summary>
        public readonly float ReverseEngageSpeed;

        /// <summary>Throttle above which the box will upshift and pull away from neutral.</summary>
        public readonly float ThrottleShiftThreshold;

        public GearboxSettings(float[] ratios, float reverseRatio, float finalDrive, float wheelRadius, float idleRpm,
            float upshiftRpm, float downshiftRpm, float shiftTime, float shiftDwell, float rpmFilterTau,
            float clutchLockRpm, float clutchEngageRate, float launchRpm, float reverseEngageSpeed,
            float throttleShiftThreshold)
        {
            Ratios = ratios ?? new float[0];
            ReverseRatio = reverseRatio;
            FinalDrive = Mathf.Max(0.01f, finalDrive);
            WheelRadius = Mathf.Max(0.01f, wheelRadius);
            IdleRpm = Mathf.Max(1f, idleRpm);
            UpshiftRpm = Mathf.Max(idleRpm + 1f, upshiftRpm);
            DownshiftRpm = Mathf.Clamp(downshiftRpm, 0f, UpshiftRpm - 1f);
            ShiftTime = Mathf.Max(0f, shiftTime);
            ShiftDwell = Mathf.Max(0f, shiftDwell);
            RpmFilterTau = Mathf.Max(1e-3f, rpmFilterTau);
            ClutchLockRpm = Mathf.Max(1f, clutchLockRpm);
            ClutchEngageRate = Mathf.Max(0.01f, clutchEngageRate);
            LaunchRpm = Mathf.Clamp(launchRpm, idleRpm, upshiftRpm);
            ReverseEngageSpeed = Mathf.Max(0f, reverseEngageSpeed);
            ThrottleShiftThreshold = Mathf.Clamp01(throttleShiftThreshold);
        }

        /// <summary>Number of forward gears.</summary>
        public int GearCount => Ratios.Length;
    }

    /// <summary>
    /// Six-speed auto with a clutch and a hysteresis band: it exists so the car shifts like a driver would — once,
    /// at the right moment — instead of hunting between two gears when the speed signal is noisy.
    /// </summary>
    public sealed class Gearbox
    {
        /// <summary>Gear value that means the box is in neutral.</summary>
        public const int Neutral = 0;

        /// <summary>Gear value that means reverse.</summary>
        public const int Reverse = -1;

        /// <summary>Lowest forward gear.</summary>
        public const int FirstGear = 1;

        readonly GearboxSettings m_Settings;
        float m_Dwell;
        float m_ShiftTimer;
        float m_FilteredRpm;
        bool m_HasSample;
        bool m_ReverseRequested;

        public Gearbox(GearboxSettings settings)
        {
            m_Settings = settings;
            Gear = FirstGear;
            Clutch = 1f;
        }

        /// <summary>Current gear: -1 reverse, 0 neutral, 1..N forward.</summary>
        public int Gear { get; private set; }

        /// <summary>Engine speed in rpm, the value the torque curve is read at.</summary>
        public float Rpm { get; private set; }

        /// <summary>Clutch lock, 0 = open (slipping), 1 = fully engaged.</summary>
        public float Clutch { get; private set; }

        /// <summary>Number of shifts performed, used by tests and by the HUD to prove there is no hunting.</summary>
        public int ShiftCount { get; private set; }

        /// <summary>Total ratio of the selected gear including the final drive; 0 in neutral.</summary>
        public float TotalRatio => TotalRatioFor(Gear);

        /// <summary>True while the clutch is open for a shift.</summary>
        public bool IsShifting => m_ShiftTimer > 0f;

        /// <summary>Total ratio for any gear, final drive included; negative in reverse so torque follows the sign.</summary>
        public float TotalRatioFor(int gear)
        {
            if (gear == Reverse) return -m_Settings.ReverseRatio * m_Settings.FinalDrive;
            if (gear < FirstGear || gear > m_Settings.GearCount) return 0f;
            return m_Settings.Ratios[gear - 1] * m_Settings.FinalDrive;
        }

        /// <summary>Engine rpm for a road speed in m/s: rpm = (v / r) * ratio * 60 / (2*pi).</summary>
        public float RpmFromWheelSpeed(float speed, int gear)
        {
            float ratio = TotalRatioFor(gear);
            if (ratio == 0f) return 0f;
            float wheelRadPerSecond = Mathf.Abs(speed) / m_Settings.WheelRadius;
            return wheelRadPerSecond * ratio * (60f / (2f * Mathf.PI));
        }

        /// <summary>Road speed in m/s that the given rpm corresponds to in the given gear.</summary>
        public float SpeedFromRpm(float rpm, int gear)
        {
            float ratio = TotalRatioFor(gear);
            if (ratio == 0f) return 0f;
            return rpm * (2f * Mathf.PI / 60f) * m_Settings.WheelRadius / ratio;
        }

        /// <summary>Ask for reverse (true) or drive (false); the change happens on the next tick once stopped.</summary>
        public void RequestReverse(bool reverse) => m_ReverseRequested = reverse;

        /// <summary>
        /// Advances clutch, rpm and gear for one step. <paramref name="speed"/> is signed forward speed in m/s;
        /// the shifter sees only a low-pass filtered copy of it, which is why kerb noise cannot make it hunt.
        /// </summary>
        public void Tick(float dt, float speed, float throttle, bool brakeHeld)
        {
            if (dt <= 0f) return;
            float pedal = Mathf.Clamp01(throttle);

            if (m_ShiftTimer > 0f) m_ShiftTimer = Mathf.Max(0f, m_ShiftTimer - dt);

            UpdateDirection(speed);

            float wheelRpm = RpmFromWheelSpeed(speed, Gear);
            if (!m_HasSample)
            {
                m_FilteredRpm = wheelRpm;
                m_HasSample = true;
            }
            else
            {
                float alpha = 1f - Mathf.Exp(-dt / m_Settings.RpmFilterTau);
                m_FilteredRpm = Mathf.Lerp(m_FilteredRpm, wheelRpm, alpha);
            }

            float lockBySpeed = Mathf.Abs(wheelRpm) / m_Settings.ClutchLockRpm;
            float clutchTarget = m_ShiftTimer > 0f ? 0f : Mathf.Clamp01(Mathf.Max(pedal, lockBySpeed));
            Clutch = Mathf.MoveTowards(Clutch, clutchTarget, m_Settings.ClutchEngageRate * dt);

            float freeRpm = Mathf.Lerp(m_Settings.IdleRpm, m_Settings.LaunchRpm, pedal);
            Rpm = Mathf.Lerp(freeRpm, Mathf.Abs(wheelRpm), Clutch);

            if (m_ShiftTimer <= 0f) UpdateGear(dt, speed, pedal, brakeHeld);
        }

        void UpdateDirection(float speed)
        {
            bool stopped = Mathf.Abs(speed) <= m_Settings.ReverseEngageSpeed;
            if (m_ReverseRequested)
            {
                if (Gear != Reverse && stopped) SetGear(Reverse);
            }
            else if (Gear == Reverse && stopped)
            {
                SetGear(FirstGear);
            }
        }

        void UpdateGear(float dt, float speed, float pedal, bool brakeHeld)
        {
            if (Gear <= Neutral)
            {
                m_Dwell = 0f;
                if (Gear == Neutral && pedal > m_Settings.ThrottleShiftThreshold) SetGear(FirstGear);
                return;
            }

            bool wantsUp = m_FilteredRpm > m_Settings.UpshiftRpm
                           && pedal > m_Settings.ThrottleShiftThreshold
                           && !brakeHeld
                           && Gear < m_Settings.GearCount;
            // The hysteresis: a downshift is refused if the lower gear would already be above the upshift point,
            // so the band [DownshiftRpm, UpshiftRpm] can never be crossed twice by the same speed.
            bool wantsDown = m_FilteredRpm < m_Settings.DownshiftRpm
                             && Gear > FirstGear
                             && RpmFromWheelSpeed(speed, Gear - 1) < m_Settings.UpshiftRpm;

            if (!wantsUp && !wantsDown)
            {
                m_Dwell = 0f;
                return;
            }

            m_Dwell += dt;
            if (m_Dwell < m_Settings.ShiftDwell) return;

            SetGear(Gear + (wantsUp ? 1 : -1));
            m_ShiftTimer = m_Settings.ShiftTime;
            Clutch = 0f;
            m_Dwell = 0f;
            ShiftCount++;
        }

        void SetGear(int gear)
        {
            Gear = Mathf.Clamp(gear, Reverse, m_Settings.GearCount);
        }
    }
}
