using OpenCity.Core;
using UnityEngine;

namespace OpenCity.World
{
    /// <summary>
    /// The look of the air: exponential height fog, a gradient skybox, the night factor the façades read, and the
    /// sun direction the sky shader draws its disk from. It follows <see cref="TimeOfDay"/> instead of recomputing the
    /// sun, so the light, the haze and the sky can never disagree about the hour.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AtmosphereController : MonoBehaviour
    {
        [Tooltip("Day/night source. Found on this object, then in the scene, when empty.")]
        [SerializeField] TimeOfDay m_DayCycle;

        [Tooltip("Skybox material. Empty means RenderSettings.skybox, which Dev.unity ships as CitySky.mat.")]
        [SerializeField] Material m_SkyMaterial;

        [Tooltip("Directional light; its forward vector is the sun direction the sky disk is drawn at.")]
        [SerializeField] Light m_Sun;

        [Tooltip("Day, dusk and night haze and sky colours. Edit this to re-grade the whole atmosphere.")]
        public AtmospherePalette palette = new AtmospherePalette();

        [Tooltip("Write RenderSettings.fog as well, so URP Lit props and pavement fade with the same haze.")]
        [SerializeField] bool m_DriveBuiltInFog = true;

        [Tooltip("Peak sun intensity the day cycle can reach, used to normalise the sky's sun disk brightness. " +
                 "Must match TimeOfDaySettings.maxSunIntensity (1.9) or the disk saturates before noon.")]
        [Min(0.01f)] [SerializeField] float m_MaxSunIntensity = 1.9f;

        [Header("Sun Grade (applied after the day cycle, in LateUpdate)")]
        [Tooltip("How far the sun colour is pulled towards the dusk tint while the sun sits on the horizon. 0 = off.")]
        [Range(0f, 1f)] [SerializeField] float m_DuskSunWarmth = 0.25f;

        [Tooltip("Colour the low sun is warmed towards; should match the dusk key of the palette.")]
        [SerializeField] Color m_DuskSunTint = new Color(1f, 0.62f, 0.34f);

        [Tooltip("Directional intensity never drops below this, so night façades keep a direction instead of flat ambient.")]
        [Min(0f)] [SerializeField] float m_SunIntensityFloor = 0.06f;

        /// <summary>Last blended atmosphere; props and tests can read it without touching the renderer.</summary>
        public AtmosphereSample Current { get; private set; }

        /// <summary>Night factor last published, 0 by day and 1 at night.</summary>
        public float Night => Current.Night;

        /// <summary>Wires the controller from code so the scene needs nothing but GameBootstrap.</summary>
        public void Bind(TimeOfDay dayCycle, Material skyMaterial, Light sun)
        {
            if (dayCycle != null) m_DayCycle = dayCycle;
            if (skyMaterial != null) m_SkyMaterial = skyMaterial;
            if (sun != null) m_Sun = sun;
            Apply();
        }

        void Awake()
        {
            if (m_DayCycle == null) m_DayCycle = GetComponent<TimeOfDay>();
            if (m_DayCycle == null) m_DayCycle = Object.FindAnyObjectByType<TimeOfDay>();
            if (m_Sun == null && m_DayCycle != null) m_Sun = m_DayCycle.GetComponent<Light>();
            if (m_SkyMaterial == null) m_SkyMaterial = RenderSettings.skybox;
            Apply();
        }

        void Update() => Apply();

        /// <summary>
        /// Runs after <see cref="TimeOfDay"/>'s own Update, so the grade is applied to the colour the day cycle just
        /// wrote rather than racing it. TimeOfDay overwrites the light every frame, so the tint never compounds.
        /// </summary>
        void LateUpdate()
        {
            if (m_Sun == null || m_DayCycle == null) return;

            SunGrade grade = AtmosphereRamp.GradeSun(m_Sun.color, m_Sun.intensity, m_DuskSunTint, Current.Dusk,
                m_DuskSunWarmth, m_SunIntensityFloor);
            m_Sun.color = grade.Colour;
            m_Sun.intensity = grade.Intensity;
        }

        void Apply()
        {
            if (m_DayCycle == null) return;

            DaySample day = m_DayCycle.Current;
            float sunAmount = m_MaxSunIntensity > 0f ? day.SunIntensity / m_MaxSunIntensity : 0f;
            Current = AtmosphereRamp.Evaluate(day.SunElevationDegrees, sunAmount, palette);

            CityLook.PublishAtmosphere(Current, SunDirection());

            if (m_DriveBuiltInFog) ApplyBuiltInFog(Current);

            if (m_SkyMaterial != null) ApplySky(Current);
        }

        /// <summary>Direction towards the sun: a directional light points from the sun at the scene, so its forward is negated.</summary>
        Vector3 SunDirection()
        {
            if (m_Sun == null) return new Vector3(0f, 1f, 0f);
            Vector3 forward = m_Sun.transform.forward;
            return forward.sqrMagnitude > 1e-6f ? -forward : new Vector3(0f, 1f, 0f);
        }

        /// <summary>
        /// RenderSettings fog is what URP Lit compiles into every material it owns (pavements, props, traffic), and it
        /// only knows linear/exponential fog. It gets the same colour and density the custom shaders integrate
        /// per-vertex, so a bench in the distance fades at the same rate as the façade behind it.
        /// </summary>
        static void ApplyBuiltInFog(AtmosphereSample sample)
        {
            RenderSettings.fog = sample.FogDensity > 0f;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = sample.FogColour;
            RenderSettings.fogDensity = sample.FogDensity;
        }

        /// <summary>
        /// Only the two colours are material properties; night and dusk travel as globals (<see cref="CityLook"/>),
        /// so the sky shader can never disagree with the façades about how dark it is.
        /// </summary>
        void ApplySky(AtmosphereSample sample)
        {
            m_SkyMaterial.SetColor(CityLook.ZenithColourProperty, sample.ZenithColour);
            m_SkyMaterial.SetColor(CityLook.HorizonColourProperty, sample.HorizonColour);
        }
    }
}
