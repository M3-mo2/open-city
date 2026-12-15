using UnityEngine;

namespace OpenCity.Core
{
    /// <summary>One time source for gameplay and the day/night cycle. Never read Time.time directly elsewhere.</summary>
    public sealed class WorldClock
    {
        public float DayLengthSeconds { get; set; } = 1200f;
        public float NormalizedTime { get; private set; }
        public float DeltaTime { get; private set; }

        public void Tick(float dt)
        {
            DeltaTime = dt;
            NormalizedTime = Mathf.Repeat(NormalizedTime + dt / Mathf.Max(1f, DayLengthSeconds), 1f);
        }
    }
}
