// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using Verse;

namespace JBDispatch
{
    /// <summary>
    /// Engine texts: Keyed key "JBD.*" through the host (Common/Languages/&lt;lang&gt;/Keyed/JBDispatch.xml, English and German), the
    /// English text in code as fallback (keep both identical). Translations are cached per language.
    /// </summary>
    public static class DispatchText
    {
        static readonly Dictionary<string, string> cache = new Dictionary<string, string>();
        static string cacheLang;

        /// <summary>The text of <paramref name="key"/> (or <paramref name="english"/>), formatted with <paramref name="args"/> ({0}, {1}, …).</summary>
        public static string T(string key, string english, params object[] args)
        {
            string s = Raw(key, english);
            if (args == null || args.Length == 0) return s;
            try { return string.Format(s, args); } catch { return s; }
        }

        static string Raw(string key, string english)
        {
            string lang = LanguageDatabase.activeLanguage?.folderName ?? "";
            if (lang != cacheLang) { cache.Clear(); cacheLang = lang; }
            if (cache.TryGetValue(key, out var hit)) return hit;
            string tr = null;
            try
            {
                var host = DispatchEngine.Host;
                tr = host != null ? host.Translate(key) : (key.CanTranslate() ? key.Translate().ToString() : null);
            }
            catch { }
            string r = string.IsNullOrEmpty(tr) ? english : tr;
            if (LanguageDatabase.activeLanguage != null) cache[key] = r;
            return r;
        }

        /// <summary>"3 h ago", "2 d ago", "now" for a game tick.</summary>
        public static string Ago(int tick)
        {
            int now = Find.TickManager?.TicksGame ?? tick;
            int d = Math.Max(0, now - tick);
            if (d < 2500) return T("JBD.Ago.Now", "just now");
            if (d < 60000) return T("JBD.Ago.Hours", "{0} h ago", d / 2500);
            return T("JBD.Ago.Days", "{0} d ago", d / 60000);
        }

        /// <summary>Label of a tier.</summary>
        public static string Tier(DispatchTier t)
        {
            switch (t)
            {
                case DispatchTier.Critical: return T("JBD.Tier.Critical", "Critical");
                case DispatchTier.Important: return T("JBD.Tier.Important", "Important");
                case DispatchTier.Normal: return T("JBD.Tier.Normal", "Normal");
                case DispatchTier.Low: return T("JBD.Tier.Low", "Low");
                default: return T("JBD.Tier.Muted", "Muted");
            }
        }

        /// <summary>Label of a message mode.</summary>
        public static string Mode(DispatchMessageMode m)
        {
            switch (m)
            {
                case DispatchMessageMode.Show: return T("JBD.Mode.Show", "Show");
                case DispatchMessageMode.Fold: return T("JBD.Mode.Fold", "Fold");
                case DispatchMessageMode.Badge: return T("JBD.Mode.Badge", "Badge only");
                default: return T("JBD.Mode.Mute", "Mute");
            }
        }

        /// <summary>Label of a preset.</summary>
        public static string Preset(DispatchPreset p)
        {
            switch (p)
            {
                case DispatchPreset.Vanilla: return T("JBD.Preset.Vanilla", "Vanilla");
                case DispatchPreset.Balanced: return T("JBD.Preset.Balanced", "Balanced");
                case DispatchPreset.Quiet: return T("JBD.Preset.Quiet", "Quiet");
                default: return T("JBD.Preset.Verbose", "Verbose");
            }
        }
    }
}
