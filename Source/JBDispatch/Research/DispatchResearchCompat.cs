// SPDX-License-Identifier: MIT
using System;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using RimWorld;
using Verse;

namespace JBDispatch
{
    /// <summary>
    /// What other research mods do (contract 3.6 deferral): Research Whatever auto-picks and says so with a message, VRPQ (and the other
    /// panel mods) own the queue and the research tab, Auto Close Research Popup already removes the dialog. Decided by packageId (and by the
    /// tab window class), pure and testable: <see cref="Evaluate(Func{string, bool}, bool, bool, bool)"/>.
    /// </summary>
    public sealed class DispatchResearchCompat
    {
        /// <summary>packageId of Research Whatever.</summary>
        public const string ResearchWhateverId = "avilmask.researchwhatever";
        /// <summary>packageId of Vanilla Research Panel (Queue).</summary>
        public const string VrpqId = "a3i.mods.vrpq";
        /// <summary>packageId of Auto Close Research Popup.</summary>
        public const string AutoCloseId = "amro.autocloseresearchpopup";
        /// <summary>packageId of Rimling (its own research queue is imported once).</summary>
        public const string RimlingId = "juliusberger00.rimling";
        /// <summary>Other mods that replace the research tab or bring their own queue.</summary>
        public static readonly string[] PanelModIds = { "notfood.researchpal", "mlie.researchtree", "neigh.researchpalrepackage", "petetimessix.researchreinvented" };

        /// <summary>Research Whatever is active.</summary>
        public bool ResearchWhatever;
        /// <summary>VRPQ is active.</summary>
        public bool Vrpq;
        /// <summary>A research panel replacement (ResearchPal and friends) is active.</summary>
        public bool PanelMod;
        /// <summary>Auto Close Research Popup is active.</summary>
        public bool AutoClose;
        /// <summary>Rimling is active.</summary>
        public bool Rimling;
        /// <summary>The Research main button no longer opens the vanilla research window class.</summary>
        public bool TabReplaced;
        /// <summary>Rimling's own research assist runs (its game component exists and its queue or auto-pick setting is on).</summary>
        public bool RimlingAssist;
        /// <summary>Rimling's own research queue is switched on (then its queue is never imported).</summary>
        public bool RimlingQueue;

        /// <summary>The queue, its driver and its tab UI step aside.</summary>
        public bool QueueDeferred => Vrpq || PanelMod || TabReplaced || RimlingAssist;
        /// <summary>
        /// The auto-pick steps aside: Research Whatever or Rimling picks projects themselves, and whoever owns the queue (VRPQ, a panel mod, a
        /// replaced tab) starts its own queue head when nothing runs, which an auto-pick of ours would race.
        /// </summary>
        public bool AutoPickDeferred => ResearchWhatever || RimlingAssist || Vrpq || PanelMod || TabReplaced;
        /// <summary>The one-time import of Rimling's queue may run (Rimling is not active or its queue is off).</summary>
        public bool RimlingImportAllowed => !RimlingQueue;
        /// <summary>The completion dialog is left alone (already removed by the other mod).</summary>
        public bool PopupLeftAlone => AutoClose;

        /// <summary>Research Whatever's own notify mode for a finished project (a per-game setting on its bench gizmo).</summary>
        internal enum RwMode { Default, Letter, Notice, Mute }

        static bool rwLooked; static Type rwComp; static PropertyInfo rwProp; static FieldInfo rwField;
        internal static RwMode? RwStub;

        /// <summary>Read only, by reflection: the per-game notify mode of Research Whatever (default when it cannot be read).</summary>
        internal static RwMode RwNotify()
        {
            if (RwStub.HasValue) return RwStub.Value;
            try
            {
                if (!rwLooked)
                {
                    rwLooked = true;
                    foreach (var t in GenTypes.AllTypes)
                        if (t.Name == "ResearchWhateverGameComp" && typeof(GameComponent).IsAssignableFrom(t)) { rwComp = t; break; }
                    rwProp = rwComp?.GetProperty("NotifyMode", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                    rwField = rwProp == null ? rwComp?.GetField("NotifyMode", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) ?? rwComp?.GetField("notifyMode", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) : null;
                }
                if (rwComp == null || Verse.Current.Game == null) return RwMode.Default;
                var comp = Verse.Current.Game.GetComponent(rwComp);
                if (comp == null) return RwMode.Default;
                string v = (rwProp != null ? rwProp.GetValue(comp) : rwField?.GetValue(comp))?.ToString() ?? "";
                if (v.IndexOf("Letter", StringComparison.OrdinalIgnoreCase) >= 0) return RwMode.Letter;
                if (v.IndexOf("Notice", StringComparison.OrdinalIgnoreCase) >= 0) return RwMode.Notice;
                if (v.IndexOf("Mute", StringComparison.OrdinalIgnoreCase) >= 0) return RwMode.Mute;
            }
            catch { }
            return RwMode.Default;
        }

        /// <summary>Who is behind the deferral of the queue, for the settings note (empty = nobody).</summary>
        public string QueueReason => Vrpq ? "Vanilla Research Panel (Queue)" : PanelMod ? "a research panel mod" : TabReplaced ? "a mod that replaces the research tab" : RimlingAssist ? "Rimling" : "";

        /// <summary>Decides from an "is this packageId active" test and the tab check.</summary>
        public static DispatchResearchCompat Evaluate(Func<string, bool> isActive, bool tabReplaced)
        {
            if (isActive == null) isActive = _ => false;
            var c = new DispatchResearchCompat
            {
                ResearchWhatever = isActive(ResearchWhateverId), Vrpq = isActive(VrpqId), AutoClose = isActive(AutoCloseId),
                Rimling = isActive(RimlingId), TabReplaced = tabReplaced,
            };
            foreach (var id in PanelModIds) if (isActive(id)) c.PanelMod = true;
            return c;
        }

        /// <summary>
        /// Like <see cref="Evaluate(Func{string, bool}, bool)"/>, plus Rimling's research assist: <paramref name="rimlingAssist"/> = its queue
        /// or auto-pick runs, <paramref name="rimlingQueue"/> = its queue is on.
        /// </summary>
        public static DispatchResearchCompat Evaluate(Func<string, bool> isActive, bool tabReplaced, bool rimlingAssist, bool rimlingQueue)
        {
            var c = Evaluate(isActive, tabReplaced);
            c.RimlingAssist = rimlingAssist;
            c.RimlingQueue = rimlingQueue;
            return c;
        }

        static Func<string, bool> stub;
        static bool? stubTab;
        static DispatchResearchCompat cached;

        /// <summary>The decision for this game session (computed once; mods cannot change while the game runs).</summary>
        public static DispatchResearchCompat Current
        {
            get
            {
                RimlingNow(out bool assist, out bool queue);
                if (cached != null && stub == null) { cached.TabReplaced = TabReplacedNow(); cached.RimlingAssist = assist; cached.RimlingQueue = queue; return cached; }
                var c = Evaluate(stub ?? IsActiveReal, stubTab ?? TabReplacedNow(), assist, queue);
                if (stub == null) cached = c;
                return c;
            }
        }

        static bool IsActiveReal(string id)
        {
            try { return ModLister.GetActiveModWithIdentifier(id, true) != null; } catch { return false; }
        }

        static bool TabReplacedNow()
        {
            if (stubTab.HasValue) return stubTab.Value;
            try { var t = MainButtonDefOf.Research?.tabWindowClass; return t != null && t != typeof(MainTabWindow_Research); } catch { return false; }
        }

        // ---------------------------------------------------------------------------------------------- Rimling's research assist
        const string RimlingCompType = "Rimling.Core.GameComponent_Rimling", RimlingModType = "Rimling.Core.RimlingMod";
        static bool rimlingLooked; static Type rimlingComp; static FieldInfo rimlingSettings, rimlingQueueUi, rimlingAutoPick;
        static bool? stubRimAssist, stubRimQueue;

        /// <summary>
        /// Rimling's research assist (by reflection, read only): it runs when its game component type exists and its queue
        /// (<c>researchQueueUi</c>) or auto-pick (<c>researchAutoPick</c>) setting is on. Unreadable settings count as on.
        /// </summary>
        static void RimlingNow(out bool assist, out bool queue)
        {
            if (stubRimAssist.HasValue || stubRimQueue.HasValue) { assist = stubRimAssist ?? false; queue = stubRimQueue ?? false; return; }
            assist = queue = false;
            try
            {
                if (!rimlingLooked)
                {
                    rimlingLooked = true;
                    rimlingComp = GenTypes.GetTypeInAnyAssembly(RimlingCompType);
                    var mod = rimlingComp == null ? null : GenTypes.GetTypeInAnyAssembly(RimlingModType);
                    rimlingSettings = mod?.GetField("Settings", BindingFlags.Public | BindingFlags.Static);
                    var st = rimlingSettings?.FieldType;
                    rimlingQueueUi = st?.GetField("researchQueueUi", BindingFlags.Public | BindingFlags.Instance);
                    rimlingAutoPick = st?.GetField("researchAutoPick", BindingFlags.Public | BindingFlags.Instance);
                }
                if (rimlingComp == null) return;
                var s = rimlingSettings?.GetValue(null);
                bool q = s == null || rimlingQueueUi == null || (bool)rimlingQueueUi.GetValue(s);
                bool p = s == null || rimlingAutoPick == null || (bool)rimlingAutoPick.GetValue(s);
                queue = q; assist = q || p;
            }
            catch { assist = queue = false; }
        }

        internal static void SetRimlingStub(bool? assist, bool? queue) { stubRimAssist = assist; stubRimQueue = queue; }

        internal static void SetStub(Func<string, bool> isActive, bool? tabReplaced) { stub = isActive; stubTab = tabReplaced; cached = null; rwRegex = null; rwFor = null; }

        // ---------------------------------------------------------------------------------------------- Research Whatever messages
        static Regex rwRegex, rwIdleRegex; static string rwFor;

        /// <summary>
        /// Is <paramref name="text"/> one of Research Whatever's own messages ("X has started a new research: Y", "Z has nothing left to
        /// research")? Recognised through the player's language (the Keyed text of that mod), never through its assembly.
        /// </summary>
        public static bool IsResearchWhateverMessage(string text, out bool idle)
        {
            idle = false;
            if (string.IsNullOrEmpty(text)) return false;
            string lang = LanguageDatabase.activeLanguage?.folderName ?? "";
            if (rwRegex == null || rwFor != lang)
            {
                rwFor = lang;
                rwRegex = FromKey("ResearchWhateverNewResearch");
                rwIdleRegex = FromKey("ResearchWhateverNothingLeftToResearch");
            }
            if (rwRegex != null && rwRegex.IsMatch(text)) return true;
            if (rwIdleRegex != null && rwIdleRegex.IsMatch(text)) { idle = true; return true; }
            return false;
        }

        internal static void SetTemplates(string started, string idle) { rwFor = LanguageDatabase.activeLanguage?.folderName ?? ""; rwRegex = FromTemplate(started); rwIdleRegex = FromTemplate(idle); }

        static Regex FromKey(string key)
        {
            try
            {
                if (!LanguageDatabase.activeLanguage.TryGetTextFromKey(key, out var raw) && !LanguageDatabase.defaultLanguage.TryGetTextFromKey(key, out raw)) return null;
                return FromTemplate(raw.ToString());
            }
            catch { return null; }
        }

        /// <summary>A regex for a translated template with {0}, {1} placeholders (fixed parts escaped, placeholders match anything).</summary>
        public static Regex FromTemplate(string template)
        {
            if (string.IsNullOrEmpty(template)) return null;
            var sb = new StringBuilder("^");
            int i = 0;
            foreach (Match m in Regex.Matches(template, @"\{\d+\}"))
            {
                sb.Append(Regex.Escape(template.Substring(i, m.Index - i))).Append("(.+?)");
                i = m.Index + m.Length;
            }
            sb.Append(Regex.Escape(template.Substring(i))).Append("$");
            return new Regex(sb.ToString(), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline);
        }
    }
}
