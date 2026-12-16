using UnityEngine;

namespace OpenCity.Core
{
    /// <summary>One time source for gameplay and the day/night cycle. Never read Time.time directly elsewhere.</summary>
    public sealed class WorldClock
    {
        /// <summary>
        /// The hour a session opens at: 0.38 of the day (mid-morning, sun ~66 degrees up). Named here because the
        /// lighting ramp and the look tests both key off this exact value.
        /// </summary>
        public const float MidMorning = 0.38f;

        public float DayLengthSeconds { get; set; } = 1200f;

        /// <summary>Normalized 0..1 day time the clock starts at; 0 is midnight, so a fresh session would open
        /// in the dark. Sessions start mid-morning instead, which is what a first look at the city should show.</summary>
        public float StartTime { get; set; } = MidMorning;

        public float NormalizedTime { get; private set; }

        public WorldClock()
        {
            NormalizedTime = StartTime;
        }
        public float DeltaTime { get; private set; }

        public void Tick(float dt)
        {
            DeltaTime = dt;
            NormalizedTime = Mathf.Repeat(NormalizedTime + dt / Mathf.Max(1f, DayLengthSeconds), 1f);
        }
    }
}
