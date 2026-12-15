using UnityEngine;

namespace OpenCity.Vehicle
{
    /// <summary>One leg's spring/damper numbers as plain values, so the force law can be built in a test without touching an asset.</summary>
    public readonly struct SuspensionSettings
    {
        /// <summary>Fully extended distance from the hub anchor to the wheel centre, in metres.</summary>
        public readonly float RestLength;

        /// <summary>Usable compression before the wheel is considered bottomed out, in metres.</summary>
        public readonly float Travel;

        /// <summary>Linear spring rate in newtons per metre of compression.</summary>
        public readonly float SpringRate;

        /// <summary>Damper rate in newton-seconds per metre of compression velocity.</summary>
        public readonly float DamperRate;

        /// <summary>Last part of the travel that is rubber stop, in metres.</summary>
        public readonly float BumpStopLength;

        /// <summary>Extra rate in newtons per metre applied inside the bump stop.</summary>
        public readonly float BumpStopRate;

        /// <summary>Hard cap on the force a single leg may produce, in newtons; keeps the solver stable on kerbs.</summary>
        public readonly float MaxForce;

        public SuspensionSettings(float restLength, float travel, float springRate, float damperRate,
            float bumpStopLength, float bumpStopRate, float maxForce)
        {
            RestLength = Mathf.Max(0.01f, restLength);
            Travel = Mathf.Clamp(travel, 0.01f, RestLength);
            SpringRate = Mathf.Max(1f, springRate);
            DamperRate = Mathf.Max(0f, damperRate);
            BumpStopLength = Mathf.Clamp(bumpStopLength, 0f, Travel);
            BumpStopRate = Mathf.Max(0f, bumpStopRate);
            MaxForce = Mathf.Max(SpringRate * Travel, maxForce);
        }
    }

    /// <summary>
    /// The spring-damper law of one corner in pure floating point: it exists so the ride force can be asserted
    /// (equilibrium, bump stop, cap) in EditMode without a Rigidbody, a scene or a frame.
    /// </summary>
    public readonly struct Suspension
    {
        public readonly SuspensionSettings Settings;

        public Suspension(SuspensionSettings settings) => Settings = settings;

        /// <summary>Compression that exactly carries the given share of the vehicle weight, in metres.</summary>
        public float StaticCompression(float weightShare) => Mathf.Max(0f, weightShare) / Settings.SpringRate;

        /// <summary>Compression for a measured hub-to-ground distance (metres). Negative means the wheel is hanging.</summary>
        public float CompressionFromDistance(float wheelCentreDistance) => Settings.RestLength - wheelCentreDistance;

        /// <summary>True once the leg is inside the last <see cref="SuspensionSettings.BumpStopLength"/> of travel.</summary>
        public bool OnBumpStop(float compression) => compression > Settings.Travel - Settings.BumpStopLength;

        /// <summary>Force the rubber stop adds at this compression, in newtons (zero outside the stop).</summary>
        public float BumpStopForce(float compression)
        {
            float engage = Settings.Travel - Settings.BumpStopLength;
            if (compression <= engage) return 0f;
            return Settings.BumpStopRate * (compression - engage);
        }

        /// <summary>
        /// Force along the suspension axis in newtons: F = k*c + c_damp*v + bump, floored at zero (a spring cannot
        /// pull) and capped at <see cref="SuspensionSettings.MaxForce"/>. Positive velocity is compressing.
        /// </summary>
        public float Force(float compression, float compressionVelocity)
        {
            if (compression <= 0f) return 0f;
            float spring = Settings.SpringRate * compression;
            float damper = Settings.DamperRate * compressionVelocity;
            float bump = BumpStopForce(compression);
            return Mathf.Clamp(spring + damper + bump, 0f, Settings.MaxForce);
        }
    }
}
