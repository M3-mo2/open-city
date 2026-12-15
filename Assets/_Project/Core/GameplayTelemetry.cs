namespace OpenCity.Core
{
    /// <summary>
    /// The flat, module-agnostic snapshot the HUD draws: whoever owns the player fills it in, so the UI never references a feature module.
    /// </summary>
    public struct PlayerTelemetry
    {
        /// <summary>Speed over ground of whatever the player currently controls, m/s.</summary>
        public float SpeedMetersPerSecond;

        /// <summary>Selected gear of the controlled vehicle; 0 when on foot.</summary>
        public int Gear;

        /// <summary>Engine speed in rpm; 0 when on foot.</summary>
        public float Rpm;

        /// <summary>Chunks currently built and active around the player.</summary>
        public int ResidentChunks;

        /// <summary>Generated meshes currently held by resident chunks.</summary>
        public int LiveChunkMeshes;

        /// <summary>Distance travelled since boot, metres, on foot and in the car together.</summary>
        public float DistanceMetres;

        /// <summary>True while the player is driving rather than walking.</summary>
        public bool Driving;

        /// <summary>Traffic vehicles the AI director is currently simulating.</summary>
        public int TrafficVehicles;

        /// <summary>Pedestrians the AI director is currently simulating.</summary>
        public int Pedestrians;
    }

    /// <summary>
    /// Implemented by whoever owns the player rig; registered in <see cref="Services"/> so the HUD asks for numbers and nothing else.
    /// </summary>
    public interface ITelemetrySource
    {
        /// <summary>Current values to draw; called once per HUD frame and must not allocate.</summary>
        PlayerTelemetry Read();
    }
}
