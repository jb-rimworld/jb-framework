// SPDX-License-Identifier: MIT
using System;
using System.Text;
using System.Text.RegularExpressions;
using RimWorld;
using Verse;

namespace JBDispatch
{
    /// <summary>
    /// What other research mods do (contract 3.6 deferral): Research Whatever auto-picks and says so with a message, VRPQ (and the other
    /// panel mods) own the queue and the research tab, Auto Close Research Popup already removes the dialog. Decided by packageId (and by the
    /// tab window class), pure and testable: <see cref="Evaluate"/>.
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

        /// <summary>The queue, its driver and its tab UI step aside.</summary>
        public bool QueueDeferred => Vrpq || PanelMod || TabReplaced;
        /// <summary>The auto-pick steps aside (Research Whatever does it).</summary>
        public bool AutoPickDeferred => ResearchWhatever;
        /// <summary>The completion dialog is left alone (already removed by the other mod).</summary>
        public bool PopupLeftAlone => AutoClose;

        /// <summary>Who is behind the deferral of the queue, for the settings note (empty = nobody).</summary>
        public string QueueReason => Vrpq ? "Vanilla Research Panel (Queue)" : PanelMod ? "a research panel mod" : TabReplaced ? "a mod that replaces the research tab" : "";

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

        static Func<string, bool> stub;
        static bool? stubTab;
        static DispatchResearchCompat cached;

        /// <summary>The decision for this game session (computed once; mods cannot change while the game runs).</summary>
        public static DispatchResearchCompat Current
        {
            get
            {
                if (cached != null && stub == null) { cached.TabReplaced = TabReplacedNow(); return cached; }
                var c = Evaluate(stub ?? IsActiveReal, stubTab ?? TabReplacedNow());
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
