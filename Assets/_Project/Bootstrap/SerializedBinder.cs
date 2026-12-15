using System;
using System.Reflection;

namespace OpenCity.Bootstrap
{
    /// <summary>
    /// Binds the serialized fields of frozen feature components once at spawn: those modules expose no setters, and a scene-authored
    /// prefab per module would duplicate their hierarchy — reflection here is one pass at boot, never per frame.
    /// </summary>
    public static class SerializedBinder
    {
        const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        /// <summary>Sets a private serialized field by its C# name; returns false (never throws) so the caller can fail loudly once.</summary>
        public static bool TrySet(object target, string fieldName, object value)
        {
            if (target == null || string.IsNullOrEmpty(fieldName)) return false;

            FieldInfo field = target.GetType().GetField(fieldName, Flags);
            if (field == null) return false;

            try
            {
                field.SetValue(target, value);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
