using OpenCity.Core;
using UnityEngine;

namespace OpenCity.UI
{
    /// <summary>
    /// Draws speed, gear, fps, streaming counts and distance through the telemetry service only; OnGUI because no UI package is in the
    /// manifest, and strings are rebuilt only when a displayed value changes so a steady frame allocates nothing.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Hud : MonoBehaviour
    {
        [Tooltip("Draw the readout on start.")]
        [SerializeField] bool m_Visible = true;

        [Tooltip("Readout font size in pixels.")]
        [SerializeField] int m_FontSize = 15;

        readonly HudModel m_Model = new HudModel();
        readonly string[] m_FormatBuffer = new string[HudModel.LineCount];
        readonly string[] m_Drawn = new string[HudModel.LineCount];

        ITelemetrySource m_Source;
        bool m_HasSource;
        IQualityControl m_Quality;
        GUIStyle m_Style;
        float m_Fps = 60f;

        QualityTier m_Tier = QualityPreference.DefaultTier;
        string m_TierLine;

        int m_LastSpeed = int.MinValue;
        int m_LastGear = int.MinValue;
        int m_LastRpm = int.MinValue;
        int m_LastFps = int.MinValue;
        int m_LastChunks = int.MinValue;
        int m_LastMeshes = int.MinValue;
        int m_LastTraffic = int.MinValue;
        int m_LastPeds = int.MinValue;
        int m_LastDistance = int.MinValue;
        bool m_LastDriving;

        /// <summary>Speed the last formatted frame showed, km/h; exposed so a smoke test can read the HUD without drawing it.</summary>
        public int DisplayedSpeedKmh => m_LastSpeed;

        /// <summary>Whether the readout is currently drawn.</summary>
        public bool Visible
        {
            get => m_Visible;
            set => m_Visible = value;
        }

        void Awake() => m_TierLine = TierLine(m_Tier);

        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            if (dt > 0.0001f) m_Fps += (1f / dt - m_Fps) * 0.12f;

            // The tier line must be right even before telemetry exists, so it is resolved ahead of the early return.
            if (m_Quality == null) Services.TryGet(out m_Quality);
            if (m_Quality != null && m_Quality.Tier != m_Tier)
            {
                m_Tier = m_Quality.Tier;
                m_TierLine = TierLine(m_Tier);
            }

            if (!m_HasSource)
            {
                m_HasSource = Services.TryGet(out m_Source);
                if (!m_HasSource) return;
            }

            PlayerTelemetry telemetry = m_Source.Read();

            int speed = (int)(telemetry.SpeedMetersPerSecond * 3.6f + 0.5f);
            int gear = telemetry.Gear;
            int rpm = (int)(telemetry.Rpm + 0.5f);
            int fps = (int)(m_Fps + 0.5f);
            int distance = (int)telemetry.DistanceMetres;

            if (speed == m_LastSpeed && gear == m_LastGear && rpm == m_LastRpm && fps == m_LastFps &&
                telemetry.ResidentChunks == m_LastChunks && telemetry.LiveChunkMeshes == m_LastMeshes &&
                telemetry.TrafficVehicles == m_LastTraffic && telemetry.Pedestrians == m_LastPeds &&
                distance == m_LastDistance && telemetry.Driving == m_LastDriving)
            {
                return;
            }

            m_LastSpeed = speed;
            m_LastGear = gear;
            m_LastRpm = rpm;
            m_LastFps = fps;
            m_LastChunks = telemetry.ResidentChunks;
            m_LastMeshes = telemetry.LiveChunkMeshes;
            m_LastTraffic = telemetry.TrafficVehicles;
            m_LastPeds = telemetry.Pedestrians;
            m_LastDistance = distance;
            m_LastDriving = telemetry.Driving;

            m_Model.Format(telemetry, m_Fps, m_FormatBuffer);
            for (int i = 0; i < m_Drawn.Length; i++) m_Drawn[i] = m_FormatBuffer[i];
        }

        void OnGUI()
        {
#if ENABLE_LEGACY_INPUT_MANAGER
            if (Input.GetKeyDown(KeyCode.F1)) m_Visible = !m_Visible;

            // F2 cycles the quality tier and applies it live, so a weak device can be tested without editing the URL.
            // Handled above the visibility check: hiding the readout must not disable the hotkey.
            if (Input.GetKeyDown(KeyCode.F2))
            {
                if (m_Quality == null) Services.TryGet(out m_Quality);
                if (m_Quality != null)
                {
                    m_Tier = m_Quality.Cycle();
                    m_TierLine = TierLine(m_Tier);
                }
            }
#endif
            if (!m_Visible) return;

            if (m_Style == null)
            {
                m_Style = new GUIStyle(GUI.skin != null ? GUI.skin.label : null)
                {
                    fontSize = m_FontSize,
                    richText = false
                };
                m_Style.normal.textColor = Color.white;
                m_Style.padding = new RectOffset(10, 10, 8, 8);
            }

            const float width = 330f;
            const float lineHeight = 21f;
            const int lines = HudModel.LineCount + 1; // the readout plus the quality line
            var panel = new Rect(12f, 12f, width, lineHeight * lines + 16f);

            Color previous = GUI.backgroundColor;
            GUI.backgroundColor = new Color(0.05f, 0.06f, 0.08f, 0.82f);
            GUI.Box(panel, GUIContent.none);
            GUI.backgroundColor = previous;

            for (int i = 0; i < m_Drawn.Length; i++)
            {
                GUI.Label(new Rect(panel.x, panel.y + 8f + i * lineHeight, panel.width, lineHeight),
                    m_Drawn[i] ?? string.Empty, m_Style);
            }

            GUI.Label(new Rect(panel.x, panel.y + 8f + HudModel.LineCount * lineHeight, panel.width, lineHeight),
                m_TierLine, m_Style);
        }

        /// <summary>The one string that names the live tier and the key that changes it; rebuilt only when the tier does.</summary>
        static string TierLine(QualityTier tier) => "quality " + QualityPreference.Label(tier) + "  [F2] cycle";
    }
}
