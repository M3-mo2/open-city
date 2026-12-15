using System;
using System.Collections.Generic;

namespace OpenCity.Core
{
    /// <summary>
    /// Minimal service registry: modules register what they own, features resolve interfaces.
    /// No reflection, no DI container - WebGL does not need the cost and we want zero surprises at boot.
    /// </summary>
    public static class Services
    {
        static readonly Dictionary<Type, object> Registry = new Dictionary<Type, object>();

        public static void Register<T>(T service) where T : class
        {
            Registry[typeof(T)] = service ?? throw new ArgumentNullException(nameof(service));
        }

        public static T Get<T>() where T : class
        {
            if (Registry.TryGetValue(typeof(T), out var service)) return (T)service;
            throw new InvalidOperationException($"Service {typeof(T).Name} is not registered");
        }

        public static bool TryGet<T>(out T service) where T : class
        {
            if (Registry.TryGetValue(typeof(T), out var found))
            {
                service = (T)found;
                return true;
            }
            service = null;
            return false;
        }

        public static void Clear() => Registry.Clear();
    }
}
