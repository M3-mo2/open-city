using OpenCity.Core;

namespace OpenCity.UI
{
    /// <summary>
    /// Pure HUD string formatting: speed, gear, fps, streaming counts and distance, with no UnityEngine dependency beyond the telemetry
    /// struct, so the exact text the player sees is unit-tested instead of eyeballed.
    /// </summary>
    public sealed class HudModel
    {
        /// <summary>Lines the HUD draws, in draw order.</summary>
        public const int LineCount = 5;

        /// <summary>Fills <paramref name="lines"/> with the five HUD lines; caller reuses the array between frames.</summary>
        public void Format(PlayerTelemetry telemetry, float fps, string[] lines)
        {
            if (lines == null || lines.Length < LineCount) return;

            lines[0] = SpeedLabel(telemetry.SpeedMetersPerSecond) + "   gear " + GearLabel(telemetry.Gear) +
                       "   " + RoundedRpm(telemetry.Rpm) + " rpm";
            lines[1] = "FPS " + RoundedFps(fps) + "   chunks " + telemetry.ResidentChunks +
                       "   meshes " + telemetry.LiveChunkMeshes;
            lines[2] = "traffic " + telemetry.TrafficVehicles + "   peds " + telemetry.Pedestrians;
            lines[3] = DistanceLabel(telemetry.DistanceMetres);
            lines[4] = ModeLabel(telemetry.Driving);
        }

        /// <summary>Speed in whole km/h with its unit, built from integers so no culture setting can change the digits.</summary>
        public static string SpeedLabel(float metersPerSecond)
        {
            float kmh = metersPerSecond * 3.6f;
            if (kmh < 0f) kmh = 0f;
            return ((int)(kmh + 0.5f)) + " km/h";
        }

        /// <summary>Gear as the player reads it: R for reverse, N for neutral, the number otherwise.</summary>
        public static string GearLabel(int gear)
        {
            if (gear < 0) return "R";
            if (gear == 0) return "N";
            return gear.ToString();
        }

        /// <summary>Engine speed rounded to whole rpm, clamped at zero.</summary>
        public static string RoundedRpm(float rpm) => rpm <= 0f ? "0" : ((int)(rpm + 0.5f)).ToString();

        /// <summary>Frames per second rounded to a whole number; negative input reads as 0.</summary>
        public static string RoundedFps(float fps) => fps <= 0f ? "0" : ((int)(fps + 0.5f)).ToString();

        /// <summary>Distance with metres below a kilometre and two decimals above it, formatted without float-to-string culture.</summary>
        public static string DistanceLabel(float metres)
        {
            if (metres < 0f) metres = 0f;
            if (metres < 1000f) return "distance " + ((int)(metres + 0.5f)) + " m";

            int kilometres = (int)(metres / 1000f);
            int hundredths = (int)((metres - kilometres * 1000f) / 10f);
            if (hundredths < 0) hundredths = 0;
            if (hundredths > 99) hundredths = 99;
            return "distance " + kilometres + "." + (hundredths < 10 ? "0" : "") + hundredths + " km";
        }

        /// <summary>Which control scheme is live, so the player knows whether WASD walks or drives.</summary>
        public static string ModeLabel(bool driving) => driving ? "DRIVING  [E] get out" : "ON FOOT  [E] enter car";
    }
}
