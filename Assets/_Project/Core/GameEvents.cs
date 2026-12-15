using System;

namespace OpenCity.Core
{
    /// <summary>
    /// The only way features talk to each other. Keep these small and payload-light:
    /// every subscriber runs on the main thread, in registration order.
    /// </summary>
    public static class GameEvents
    {
        public static event Action<float> FrameTick;
        public static event Action<int> ChunkLoaded;
        public static event Action<int> ChunkUnloaded;
        public static event Action<bool> PlayerEnteredVehicle;

        public static void Tick(float dt) => FrameTick?.Invoke(dt);
        public static void LoadedChunk(int id) => ChunkLoaded?.Invoke(id);
        public static void UnloadedChunk(int id) => ChunkUnloaded?.Invoke(id);
        public static void EnteredVehicle(bool inside) => PlayerEnteredVehicle?.Invoke(inside);
    }
}
