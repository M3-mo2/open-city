using OpenCity.Core;
using UnityEngine;

namespace OpenCity.World
{
    /// <summary>Everything the day/night cycle hands to the renderer for one instant: rotation, sun colour, ambient tint.</summary>
    public readonly struct DaySample
    {
        public readonly float SunElevationDegrees;
        public readonly Quaternion SunRotation;
        public readonly Color SunColour;
        public readonly float SunIntensity;
        public readonly Color AmbientColour;
        public readonly float AmbientIntensity;

        public DaySample(float sunElevationDegrees, Quaternion sunRotation, Color sunColour, float sunIntensity,
            Color ambientColour, float ambientIntensity)
        {
            SunElevationDegrees = sunElevationDegrees;
            SunRotation = sunRotation;
            SunColour = sunColour;
            SunIntensity = sunIntensity;
            AmbientColour = ambientColour;
            AmbientIntensity = ambientIntensity;
        }
    }

    /// <summary>The sun path and the two ramps as a pure function of time, so "is it dark at 18:30" is a test assertion.</summary>
    public sealed class DayCycle
    {
        const int LutResolution = 32;

        readonly TimeOfDaySettings m_Settings;
        readonly Color[] m_SunLut;
        readonly Color[] m_AmbientLut;

        public DayCycle(TimeOfDaySettings settings)
        {
            m_Settings = settings ?? new TimeOfDaySettings();

            // Gradients are sampled once into a table: a per-frame Gradient.Evaluate is the one thing in this class
            // that could hand managed memory to the GC, and WebGL cannot afford a collection mid-drive.
            m_SunLut = new Color[LutResolution + 1];
            m_AmbientLut = new Color[LutResolution + 1];
            for (int i = 0; i <= LutResolution; i++)
            {
                float t = i / (float)LutResolution;
                m_SunLut[i] = m_Settings.SunColourAt(t);
                m_AmbientLut[i] = m_Settings.AmbientColourAt(t);
            }
        }

        /// <summary>The settings this cycle was built from.</summary>
        public TimeOfDaySettings Settings => m_Settings;

        /// <summary>Sun height in degrees: 0 at sunrise (0.25), +90 at noon (0.5), -90 at midnight (0.0).</summary>
        public static float ElevationDegrees(float normalized, float offsetDegrees)
        {
            float angle = (normalized - 0.25f) * 2f * Mathf.PI;
            return Mathf.Sin(angle) * 90f + offsetDegrees;
        }

        /// <summary>Evaluates the whole day state at a normalized time; allocation-free by construction.</summary>
        public DaySample Evaluate(float normalized)
        {
            float t = Mathf.Repeat(normalized, 1f);
            float elevation = ElevationDegrees(t, m_Settings.sunElevationOffset);
            var rotation = Quaternion.Euler(elevation, m_Settings.sunAzimuth, 0f);

            return new DaySample(
                elevation,
                rotation,
                SampleLut(m_SunLut, t),
                m_Settings.SunIntensityAt(t),
                SampleLut(m_AmbientLut, t),
                m_Settings.AmbientIntensityAt(t));
        }

        static Color SampleLut(Color[] lut, float t)
        {
            float scaled = Mathf.Clamp01(t) * LutResolution;
            int index = Mathf.FloorToInt(scaled);
            if (index >= LutResolution) return lut[LutResolution];
            float frac = scaled - index;
            Color a = lut[index];
            Color b = lut[index + 1];
            return new Color(a.r + (b.r - a.r) * frac, a.g + (b.g - a.g) * frac, a.b + (b.b - a.b) * frac,
                a.a + (b.a - a.a) * frac);
        }
    }

    /// <summary>Applies the day cycle to the light and ambient settings; the only World type that touches the renderer.</summary>
    [DisallowMultipleComponent]
    public sealed class TimeOfDay : MonoBehaviour
    {
        [Tooltip("World config holding the day/night curves; shared with the streaming systems.")]
        [SerializeField] WorldConfig m_Config;

        [Tooltip("Directional light driven by the sun path. Leave empty to search the scene once at Awake.")]
        [SerializeField] Light m_Sun;

        [Tooltip("Drive RenderSettings ambient from the ambient ramp; off if a baked probe owns ambient.")]
        [SerializeField] bool m_DriveAmbient = true;

        DayCycle m_Cycle;
        WorldClock m_Clock;
        DaySample m_Current;

        /// <summary>Day time in 0..1, read from the shared world clock.</summary>
        public float NormalizedTime => m_Clock != null ? m_Clock.NormalizedTime : 0f;

        /// <summary>Last evaluated sample; exposed for props and tests that want the sun vector without the renderer.</summary>
        public DaySample Current => m_Current;

        /// <summary>Binds the shared clock; without it the component runs its own 20-minute day.</summary>
        public void Bind(WorldClock clock) => m_Clock = clock;

        void Awake()
        {
            if (m_Sun == null) m_Sun = FindSun();
            m_Cycle = new DayCycle(m_Config != null ? m_Config.timeOfDay : new TimeOfDaySettings());
            if (m_Clock == null) m_Clock = new WorldClock { DayLengthSeconds = 1200f };
            Apply(m_Cycle.Evaluate(m_Clock.NormalizedTime));
        }

        void Update()
        {
            if (m_Cycle == null) return;

            m_Clock.Tick(Time.deltaTime);
            Apply(m_Cycle.Evaluate(m_Clock.NormalizedTime));
        }

        void Apply(DaySample sample)
        {
            m_Current = sample;

            if (m_Sun != null)
            {
                m_Sun.transform.rotation = sample.SunRotation;
                m_Sun.color = sample.SunColour;
                m_Sun.intensity = sample.SunIntensity;
            }

            if (!m_DriveAmbient) return;

            RenderSettings.ambientLight = sample.AmbientColour;
            RenderSettings.ambientIntensity = sample.AmbientIntensity;
        }

        static Light FindSun()
        {
            Light[] lights = FindObjectsByType<Light>(FindObjectsSortMode.None);
            for (int i = 0; i < lights.Length; i++)
            {
                if (lights[i].type == LightType.Directional) return lights[i];
            }

            return null;
        }
    }
}
