// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace JBDispatch
{
    /// <summary>
    /// The research part's UI: the settings section for the settings page (<see cref="DrawSection(Rect)"/>, the UI worker's page calls it
    /// inside its scroll view) and, in the research tab, shift/ctrl-click queueing plus a small queue panel. The tab part steps aside when a
    /// mod replaces the tab window class or brings its own queue (VRPQ, ResearchPal, ...).
    /// </summary>
    public static class DispatchResearchUi
    {
        const float Row = 28f;

        // ============================================================================================================ settings section
        /// <summary>
        /// Draws the research settings starting at <paramref name="rect"/>'s top-left, <paramref name="rect"/>.width wide, and returns the height
        /// used (the rect's own height is ignored): <c>y += DispatchResearchUi.DrawSection(new Rect(0f, y, w, 0f));</c>. Every change marks the
        /// settings dirty (the file is written a moment later).
        /// </summary>
        public static float DrawSection(Rect rect) => Layout(rect, true, true);

        /// <summary>
        /// Registers this section on Dispatch's settings page (<see cref="DispatchSettingsUi.AddSection"/>, id "research", order 100); the page
        /// draws the heading, so the section draws without its own title there.
        /// </summary>
        internal static void RegisterSettingsSection()
        {
            DispatchSettingsUi.AddSection("research", "JBD.Research.Title", "Research", 100,
                (x, y, w) => y + Layout(new Rect(x, y, w, 0f), true, false));
        }

        /// <summary>The height <see cref="DrawSection(Rect)"/> needs at this width (for the scroll view's height).</summary>
        public static float SectionHeight(float width) => Layout(new Rect(0f, 0f, width, 0f), false, true);

        /// <summary>The same section inside a <see cref="Listing_Standard"/> (takes the height it needs from the listing).</summary>
        public static void DrawSection(Listing_Standard listing)
        {
            if (listing == null) return;
            var r = listing.GetRect(SectionHeight(listing.ColumnWidth));
            Layout(r, true, true);
        }

        static float Layout(Rect rect, bool draw, bool title)
        {
            float x = rect.x, w = rect.width, y = rect.y;
            var compat = DispatchResearchCompat.Current;
            var font = Text.Font; var anchor = Text.Anchor;
            try
            {
                Text.Anchor = TextAnchor.UpperLeft;
                if (title)
                {
                    Text.Font = GameFont.Medium;
                    if (draw) Widgets.Label(new Rect(x, y, w, 32f), DispatchText.T("JBD.Research.Title", "Research"));
                    y += 34f;
                }
                Text.Font = GameFont.Small;
                y = Note(x, y, w, draw, DispatchText.T("JBD.Research.Intro", "No pausing window for finished projects, a queue that keeps the benches busy, and one summary instead of twelve letters."));

                y = Drop(x, y, w, draw, DispatchText.T("JBD.Research.Popup", "Finished-project window"), DispatchResearchSettings.Popup,
                    new[] { DispatchResearchPopup.Notification, DispatchResearchPopup.Silent, DispatchResearchPopup.Vanilla },
                    v => v == DispatchResearchPopup.Notification ? DispatchText.T("JBD.Research.Popup.Notification", "Notification (no pause)") : v == DispatchResearchPopup.Silent ? DispatchText.T("JBD.Research.Popup.Silent", "Drop it (history only)") : DispatchText.T("JBD.Research.Popup.Vanilla", "Keep the vanilla window"),
                    v => DispatchResearchSettings.Popup = v,
                    compat.PopupLeftAlone ? DispatchText.T("JBD.Research.Note.AutoClose", "Auto Close Research Popup already removes the window; Dispatch leaves it alone and folds its letters into the bundle.") : null, false);
                y = Drop(x, y, w, draw, DispatchText.T("JBD.Research.Bundle.Label", "Bundle finished projects"), DispatchResearchSettings.Bundle,
                    new[] { DispatchResearchBundle.Smart, DispatchResearchBundle.Digest, DispatchResearchBundle.Off },
                    v => v == DispatchResearchBundle.Smart ? DispatchText.T("JBD.Research.Bundle.Smart", "Smart (first at once, rest joins)") : v == DispatchResearchBundle.Digest ? DispatchText.T("JBD.Research.Bundle.Digest", "Digest (one summary when quiet)") : DispatchText.T("JBD.Research.Bundle.Off", "Off (one item each)"),
                    v => DispatchResearchSettings.Bundle = v, null, false);
                if (DispatchResearchSettings.Bundle != DispatchResearchBundle.Off)
                {
                    int win = DispatchResearchSettings.BundleWindow;
                    y = Slide(x, y, w, draw, DispatchText.T("JBD.Research.Window", "Merge window: {0} h", (win / 2500f).ToString("0.#", CultureInfo.InvariantCulture)), win, DispatchResearchSettings.WindowMin, DispatchResearchSettings.WindowMax, v => DispatchResearchSettings.BundleWindow = v);
                }
                y = Drop(x, y, w, draw, DispatchText.T("JBD.Research.Started", "\"Has started a new research\" messages"), DispatchResearchSettings.Started,
                    new[] { DispatchResearchStarted.Fold, DispatchResearchStarted.Hide, DispatchResearchStarted.Vanilla },
                    v => v == DispatchResearchStarted.Fold ? DispatchText.T("JBD.Research.Started.Fold", "Fold into Research") : v == DispatchResearchStarted.Hide ? DispatchText.T("JBD.Research.Started.Hide", "Hide (history only)") : DispatchText.T("JBD.Research.Started.Vanilla", "Leave them"),
                    v => DispatchResearchSettings.Started = v,
                    compat.ResearchWhatever ? null : DispatchText.T("JBD.Research.Note.NoRw", "Only matters with Research Whatever."), !compat.ResearchWhatever);

                bool q = DispatchResearchSettings.Queue && !compat.QueueDeferred;
                y = Check(x, y, w, draw, DispatchText.T("JBD.Research.Queue", "Research queue"), q, compat.QueueDeferred, v => DispatchResearchSettings.Queue = v,
                    !compat.QueueDeferred ? null : compat.RimlingAssist && compat.QueueReason == "Rimling"
                        ? DispatchText.T("JBD.Research.Note.RimlingQueue", "Off: Rimling's research assist runs the queue and the auto-pick, so Dispatch keeps out of its way. Finished projects are still bundled. Switch Rimling's off (its queue and auto-pick settings) to use this one.")
                        : DispatchText.T("JBD.Research.Note.Queue", "Off: {0} brings its own queue and research tab. Dispatch still bundles finished projects.", compat.QueueReason));
                bool qOn = DispatchResearchSettings.Queue && !compat.QueueDeferred;
                if (qOn)
                {
                    y = Slide(x, y, w, draw, DispatchText.T("JBD.Research.QueueMax", "Longest queue: {0}", DispatchResearchSettings.QueueMax), DispatchResearchSettings.QueueMax, DispatchResearchSettings.QueueMaxMin, DispatchResearchSettings.QueueMaxMax, v => DispatchResearchSettings.QueueMax = v);
                    y = Check(x, y, w, draw, DispatchText.T("JBD.Research.QueueUi", "Shift-click queues a project, ctrl-click puts it first"), DispatchResearchSettings.QueueUi, false, v => DispatchResearchSettings.QueueUi = v, null);
                    y = Check(x, y, w, draw, DispatchText.T("JBD.Research.Prereqs", "Queuing a project also queues what it still needs"), DispatchResearchSettings.QueueWithPrereqs, false, v => DispatchResearchSettings.QueueWithPrereqs = v, null);
                }
                y = Check(x, y, w, draw, DispatchText.T("JBD.Research.AutoPick", "Pick a project when nothing is researched"), DispatchResearchSettings.AutoPick && !compat.AutoPickDeferred, compat.AutoPickDeferred, v => DispatchResearchSettings.AutoPick = v,
                    !compat.AutoPickDeferred ? null : compat.ResearchWhatever ? DispatchText.T("JBD.Research.Note.AutoPick", "Research Whatever does this.") : DispatchText.T("JBD.Research.Note.AutoPickRimling", "Rimling does this."));
                if (DispatchResearchSettings.AutoPick && !compat.AutoPickDeferred)
                    y = Drop(x, y, w, draw, DispatchText.T("JBD.Research.Strategy", "Pick rule"), DispatchResearchSettings.Strategy,
                        new[] { DispatchResearchPick.CheapestRemaining, DispatchResearchPick.Cheapest, DispatchResearchPick.Random },
                        v => v == DispatchResearchPick.CheapestRemaining ? DispatchText.T("JBD.Research.Pick.Remaining", "Least left to pay") : v == DispatchResearchPick.Cheapest ? DispatchText.T("JBD.Research.Pick.Cheapest", "Cheapest") : DispatchText.T("JBD.Research.Pick.Random", "Anything"),
                        v => DispatchResearchSettings.Strategy = v, null, false);
                if (compat.Rimling && !compat.RimlingAssist)
                    y = Note(x, y, w, draw, DispatchText.T("JBD.Research.Note.Rimling", "Rimling is active, but its research assist is off: Dispatch runs the queue (Rimling's old queue was imported once)."));
            }
            finally { Text.Font = font; Text.Anchor = anchor; }
            return y - rect.y + 6f;
        }

        static float Note(float x, float y, float w, bool draw, string text)
        {
            if (string.IsNullOrEmpty(text)) return y;
            var c = GUI.color;
            float h = Text.CalcHeight(text, w) + 2f;
            if (draw) { GUI.color = new Color(1f, 1f, 1f, 0.65f); Widgets.Label(new Rect(x, y, w, h), text); GUI.color = c; }
            return y + h + 2f;
        }

        static float Drop<T>(float x, float y, float w, bool draw, string label, T value, T[] options, Func<T, string> name, Action<T> set, string note, bool disabled)
        {
            if (draw)
            {
                float lw = w * 0.5f;
                var c = GUI.color;
                if (disabled) GUI.color = new Color(1f, 1f, 1f, 0.72f);   // readable when disabled (UI fix list 6)
                Text.Anchor = TextAnchor.MiddleLeft;
                Widgets.Label(new Rect(x, y, lw - 6f, Row), label);
                Text.Anchor = TextAnchor.UpperLeft;
                var br = new Rect(x + lw, y + 2f, w - lw, Row - 4f);
                if (Widgets.ButtonText(br, name(value)) && !disabled)
                {
                    var items = new List<FloatMenuOption>();
                    foreach (var o in options) { var oo = o; items.Add(new FloatMenuOption(name(oo), () => set(oo))); }
                    Find.WindowStack.Add(new FloatMenu(items));
                }
                GUI.color = c;
            }
            y += Row;
            return Note(x, y, w, draw, note);
        }

        static float Check(float x, float y, float w, bool draw, string label, bool value, bool disabled, Action<bool> set, string note)
        {
            if (draw)
            {
                bool v = value;
                Widgets.CheckboxLabeled(new Rect(x, y, w, Row), label, ref v, disabled);
                if (v != value && !disabled) set(v);
            }
            y += Row;
            return Note(x, y, w, draw, note);
        }

        static float Slide(float x, float y, float w, bool draw, string label, int value, int min, int max, Action<int> set)
        {
            if (draw)
            {
                float lw = w * 0.5f;
                Text.Anchor = TextAnchor.MiddleLeft;
                Widgets.Label(new Rect(x, y, lw - 6f, Row), label);
                Text.Anchor = TextAnchor.UpperLeft;
                int v = Mathf.RoundToInt(Widgets.HorizontalSlider(new Rect(x + lw, y + 4f, w - lw, Row - 8f), value, min, max, true));
                if (v != value) set(v);
            }
            return y + Row;
        }

        // ============================================================================================================ research tab
        internal struct TabState { public bool Active, Click, Front; }

        static AccessTools.FieldRef<MainTabWindow_Research, ResearchProjectDef> selected;
        static bool selectedTried;

        static ResearchProjectDef Selected(MainTabWindow_Research w)
        {
            if (!selectedTried)
            {
                selectedTried = true;
                try { selected = AccessTools.FieldRefAccess<MainTabWindow_Research, ResearchProjectDef>("selectedProject"); } catch { selected = null; }
            }
            return selected == null ? null : selected(w);
        }

        static bool TabActive(MainTabWindow_Research w)
            => w != null && w.GetType() == typeof(MainTabWindow_Research) && DispatchEngine.Intercepting && DispatchResearchSettings.Queue
               && DispatchResearchSettings.QueueUi && !DispatchResearchCompat.Current.QueueDeferred;

        internal static class P_Tab
        {
            static void Prefix(MainTabWindow_Research __instance, Rect __0, out TabState __state)
            {
                __state = default;
                try { __state = TabPrefix(__instance, __0); } catch (Exception e) { DispatchEngine.Fail("Research.TabPrefix", e); }
            }
            static void Postfix(MainTabWindow_Research __instance, Rect __0, TabState __state)
            {
                if (!__state.Active) return;
                try { TabPostfix(__instance, __0, __state); } catch (Exception e) { DispatchEngine.Fail("Research.TabPostfix", e); }
            }
        }

        static TabState TabPrefix(MainTabWindow_Research w, Rect inRect)
        {
            var st = new TabState();
            if (!TabActive(w)) return st;
            st.Active = true;
            var ev = Event.current;
            if (ev == null || ev.type != EventType.MouseDown || ev.button != 0) return st;
            var names = DispatchResearch.Names();
            var panel = PanelRect(inRect, names.Count);
            if (panel.Contains(ev.mousePosition)) { PanelClick(panel, names); ev.Use(); st.Active = true; return st; }
            if (!(ev.shift || ev.control)) return st;
            float left = Mathf.Max(270f, inRect.width * 0.22f) + 10f;
            if (ev.mousePosition.x > left && ev.mousePosition.y > 36f) { st.Click = true; st.Front = !ev.shift; }
            return st;
        }

        static void TabPostfix(MainTabWindow_Research w, Rect inRect, TabState st)
        {
            if (st.Click && Event.current != null && Event.current.type == EventType.Used)
            {
                var sel = Selected(w);
                if (sel != null) Handle(sel, st.Front);
            }
            DrawPanel(inRect);
        }

        /// <summary>A shift-click (<paramref name="front"/> false: toggle) or ctrl-click (front) on a project in the research tab.</summary>
        internal static void Handle(ResearchProjectDef def, bool front)
        {
            string label = def.LabelCap.Resolve();
            if (!front && DispatchResearch.Names().Contains(def.defName))
            {
                DispatchResearch.Dequeue(def.defName);
                Say(DispatchText.T("JBD.Research.Msg.Removed", "Removed from the research queue: {0}", label), false);
                return;
            }
            var r = DispatchResearch.Add(def, front);
            int n = DispatchResearch.Names().Count;
            switch (r)
            {
                case DispatchResearchQueueResult.Added: Say(DispatchText.T("JBD.Research.Msg.Added", "Queued: {0} ({1} in the queue)", label, n), false); break;
                case DispatchResearchQueueResult.Moved: Say(DispatchText.T("JBD.Research.Msg.Moved", "Now first in the queue: {0}", label), false); break;
                case DispatchResearchQueueResult.AlreadyQueued: break;
                case DispatchResearchQueueResult.AlreadyCurrent: Say(DispatchText.T("JBD.Research.Msg.Current", "{0} is being researched right now.", label), true); break;
                case DispatchResearchQueueResult.Full: Say(DispatchText.T("JBD.Research.Msg.Full", "The research queue is full ({0}).", DispatchResearchSettings.QueueMax), true); break;
                default: Say(DispatchText.T("JBD.Research.Msg.Refused", "{0} cannot be queued.", label), true); break;
            }
        }

        static void Say(string text, bool reject)
        {
            try
            {
                if (reject) Messages.Message(text, MessageTypeDefOf.RejectInput, false);
                else { SoundDefOf.Tick_High.PlayOneShotOnCamera(); Messages.Message(text, MessageTypeDefOf.SilentInput, false); }
            }
            catch { }
        }

        // ---- the queue panel (cached lines, rebuilt only when the queue, the running project or its percent changes)
        static string linesKey; static string[] lines = new string[0]; static string header = "";

        static Rect PanelRect(Rect inRect, int rows)
        {
            float w = Mathf.Min(420f, inRect.width * 0.4f);
            float h = rows == 0 ? 26f : 30f + rows * 22f + 6f;
            return new Rect(inRect.xMax - w - 8f, inRect.yMax - h - 8f, w, h);
        }

        static void PanelClick(Rect panel, List<string> names)
        {
            if (names.Count == 0) return;
            if (ClearRect(panel).Contains(Event.current.mousePosition)) { DispatchResearch.ClearQueue(); return; }
            for (int i = 0; i < names.Count; i++)
                if (XRect(panel, i).Contains(Event.current.mousePosition)) { DispatchResearch.Dequeue(names[i]); return; }
        }

        static Rect ClearRect(Rect p) => new Rect(p.xMax - 64f, p.y + 4f, 58f, 22f);
        static Rect XRect(Rect p, int i) => new Rect(p.xMax - 26f, p.y + 30f + i * 22f + 1f, 20f, 20f);

        static void Rebuild(List<string> names)
        {
            var cur = Find.ResearchManager?.GetProject();
            int pct = cur == null ? -1 : Mathf.RoundToInt(cur.ProgressPercent * 100f);
            string key = string.Join(",", names) + "|" + (cur?.defName ?? "") + "|" + pct;
            if (key == linesKey) return;
            linesKey = key;
            header = cur != null
                ? DispatchText.T("JBD.Research.Panel.Now", "Now: {0} ({1}%)", cur.LabelCap.Resolve(), pct)
                : DispatchText.T("JBD.Research.Panel.Title", "Research queue");
            lines = new string[names.Count];
            for (int i = 0; i < names.Count; i++)
                lines[i] = (i + 1) + ". " + (DispatchResearch.Resolve(names[i])?.LabelCap.Resolve() ?? names[i]);
        }

        static void DrawPanel(Rect inRect)
        {
            var names = DispatchResearch.Names();
            Rebuild(names);
            var p = PanelRect(inRect, names.Count);
            var font = Text.Font; var anchor = Text.Anchor; var col = GUI.color;
            try
            {
                Text.Font = GameFont.Small; Text.Anchor = TextAnchor.MiddleLeft;
                Widgets.DrawBoxSolid(p, new Color(0.08f, 0.08f, 0.1f, 0.85f));
                if (names.Count == 0)
                {
                    GUI.color = new Color(1f, 1f, 1f, 0.7f);
                    Widgets.Label(new Rect(p.x + 6f, p.y, p.width - 12f, p.height), DispatchText.T("JBD.Research.Panel.Hint", "Shift+click queues a project, ctrl+click puts it first"));
                    return;
                }
                Widgets.Label(new Rect(p.x + 6f, p.y + 2f, p.width - 76f, 26f), header);
                if (Widgets.ButtonText(ClearRect(p), DispatchText.T("JBD.Research.Panel.Clear", "Clear"))) { }
                for (int i = 0; i < lines.Length; i++)
                {
                    Widgets.Label(new Rect(p.x + 6f, p.y + 30f + i * 22f, p.width - 36f, 22f), lines[i]);
                    GUI.DrawTexture(XRect(p, i).ContractedBy(3f), TexButton.CloseXSmall);
                }
            }
            finally { Text.Font = font; Text.Anchor = anchor; GUI.color = col; }
        }
    }
}
