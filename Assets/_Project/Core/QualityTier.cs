using System;
using UnityEngine;

namespace OpenCity.Core
{
    /// <summary>
    /// The three budgets the game ships. The order is the ladder, not a label set: the quality table in the World
    /// assembly indexes its columns with these values and the HUD's cycle walks them in this order, so do not reorder
    /// the members.
    /// </summary>
    public enum QualityTier
    {
        Low = 0,
        Medium = 1,
        High = 2
    }

    /// <summary>Where the tier came from, for the HUD and for a bug report that starts with "it looks wrong".</summary>
    public enum QualitySource
    {
        Default,
        Query,
        PlayerPrefs
    }

    /// <summary>
    /// Storage seam for the remembered tier, so the resolution rules can be tested without Unity's PlayerPrefs and a
    /// build can swap in another store (a cookie, a launch argument) without touching the parser.
    /// </summary>
    public interface IQualityStore
    {
        bool TryGet(string key, out string value);
        void Set(string key, string value);
    }

    /// <summary>The shipped store: PlayerPrefs, which on WebGL is IndexedDB and survives a reload of the tab.</summary>
    public sealed class PlayerPrefsQualityStore : IQualityStore
    {
        public bool TryGet(string key, out string value)
        {
            if (!PlayerPrefs.HasKey(key))
            {
                value = null;
                return false;
            }

            value = PlayerPrefs.GetString(key, string.Empty);
            return true;
        }

        public void Set(string key, string value)
        {
            PlayerPrefs.SetString(key, value);
            PlayerPrefs.Save();
        }
    }

    /// <summary>
    /// Reads the tier from, in order: the URL query (<c>?q=low|medium|high</c>), the remembered PlayerPrefs value, and
    /// finally <see cref="DefaultTier"/>. Pure C# apart from the two UnityEngine calls in the convenience overloads, so
    /// the rules below are unit-tested instead of inferred from a build.
    /// </summary>
    public static class QualityPreference
    {
        /// <summary>Query-string key the tier is read from, matched case-insensitively.</summary>
        public const string QueryKey = "q";

        /// <summary>PlayerPrefs key the chosen tier is remembered under.</summary>
        public const string PrefsKey = "opencity.quality";

        /// <summary>Tier used when neither the URL nor the store names a valid one.</summary>
        public const QualityTier DefaultTier = QualityTier.Medium;

        /// <summary>Parses one tier name, case-insensitively and ignoring surrounding whitespace.</summary>
        public static bool TryParse(string value, out QualityTier tier)
        {
            tier = DefaultTier;
            if (string.IsNullOrEmpty(value)) return false;

            string name = value.Trim();
            if (name.Equals("low", StringComparison.OrdinalIgnoreCase))
            {
                tier = QualityTier.Low;
                return true;
            }

            if (name.Equals("medium", StringComparison.OrdinalIgnoreCase))
            {
                tier = QualityTier.Medium;
                return true;
            }

            if (name.Equals("high", StringComparison.OrdinalIgnoreCase))
            {
                tier = QualityTier.High;
                return true;
            }

            return false;
        }

        /// <summary>Parses a tier name, falling back to <see cref="DefaultTier"/> for anything unrecognised.</summary>
        public static QualityTier ParseOrDefault(string value) => TryParse(value, out QualityTier tier) ? tier : DefaultTier;

        /// <summary>Display name of a tier, as the HUD and a log line print it.</summary>
        public static string Label(QualityTier tier)
        {
            switch (tier)
            {
                case QualityTier.Low: return "Low";
                case QualityTier.High: return "High";
                default: return "Medium";
            }
        }

        /// <summary>Value written to the store; lower-case so the same parser reads it back unchanged.</summary>
        public static string StoredValue(QualityTier tier) => Label(tier).ToLowerInvariant();

        /// <summary>
        /// Finds the raw <c>q</c> value in a URL. Accepts a full URL with a query (<c>https://host/?q=low</c>), a bare
        /// query (<c>?q=low</c>) and a fragment-style hash (<c>https://host/#q=low</c>, which is how a static host
        /// sometimes serves a SPA). The first occurrence wins, and the key is matched case-insensitively.
        /// </summary>
        public static bool TryReadQuery(string url, out string rawValue)
        {
            rawValue = null;
            if (string.IsNullOrEmpty(url)) return false;

            int separator = url.IndexOf('?');
            if (separator < 0) separator = url.IndexOf('#');
            if (separator < 0 || separator + 1 >= url.Length) return false;

            string query = url.Substring(separator + 1);
            int hash = query.IndexOf('#');
            if (hash >= 0) query = query.Substring(0, hash);

            int start = 0;
            while (start < query.Length)
            {
                int end = query.IndexOf('&', start);
                if (end < 0) end = query.Length;

                int equals = query.IndexOf('=', start);
                if (equals >= 0 && equals < end &&
                    string.Equals(query.Substring(start, equals - start), QueryKey, StringComparison.OrdinalIgnoreCase))
                {
                    rawValue = query.Substring(equals + 1, end - equals - 1);
                    return true;
                }

                start = end + 1;
            }

            return false;
        }

        /// <summary>
        /// The full rule: a valid query value wins and is remembered; a present but unrecognised value falls back to
        /// <see cref="DefaultTier"/> without touching the store (a typo in a link must not erase a player's choice);
        /// with no query the stored value decides; otherwise the default.
        /// </summary>
        public static QualityTier Resolve(string url, IQualityStore store, out QualitySource source)
        {
            if (TryReadQuery(url, out string raw))
            {
                if (TryParse(raw, out QualityTier fromQuery))
                {
                    source = QualitySource.Query;
                    store?.Set(PrefsKey, StoredValue(fromQuery));
                    return fromQuery;
                }

                source = QualitySource.Query;
                return DefaultTier;
            }

            if (store != null && store.TryGet(PrefsKey, out string stored) && TryParse(stored, out QualityTier fromStore))
            {
                source = QualitySource.PlayerPrefs;
                return fromStore;
            }

            source = QualitySource.Default;
            return DefaultTier;
        }

        /// <summary>Resolves against a URL the caller supplies; the editor has no absolute URL worth reading.</summary>
        public static QualityTier Resolve(string url, IQualityStore store) => Resolve(url, store, out QualitySource _);

        /// <summary>Resolves against the running page's URL and the shipped PlayerPrefs store.</summary>
        public static QualityTier Resolve() => Resolve(Application.absoluteURL, new PlayerPrefsQualityStore(), out QualitySource _);
    }

    /// <summary>What the HUD needs from whatever owns the tier: read it, and advance it for the F2 key.</summary>
    public interface IQualityControl
    {
        QualityTier Tier { get; }
        QualityTier Cycle();
    }
}
