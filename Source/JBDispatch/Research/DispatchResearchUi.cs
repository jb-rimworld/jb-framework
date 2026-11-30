// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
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

                if (DispatchResearch.Stopped)
                {
                    y = Note(x, y, w, draw, DispatchText.T("JBD.Research.Note.Stopped", "You stopped the research. The queue and the auto-pick stay off until you start a project or resume."));
                    if (draw && Widgets.ButtonText(new Rect(x, y, 180f, 26f), DispatchText.T("JBD.Research.Panel.Resume", "Resume research"))) DispatchResearch.Resume();
                    y += 32f;
                }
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
                    !compat.AutoPickDeferred ? null : compat.ResearchWhatever ? DispatchText.T("JBD.Research.Note.AutoPick", "Research Whatever does this.")
                        : compat.RimlingAssist ? DispatchText.T("JBD.Research.Note.AutoPickRimling", "Rimling does this.")
                        : DispatchText.T("JBD.Research.Note.AutoPickQueueMod", "Off: {0} runs the research queue, so Dispatch leaves picking to it.", compat.QueueReason));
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
        internal struct TabState { public bool Active; }

        // One draw pass of the vanilla research tab (inTab). A shift, ctrl or cmd click is recognised exactly: on the MouseUp that arms it
        // (upArmed), the project node's own button reports that it was clicked (nodeClicked, from Widgets.CustomButtonText), and the bottom
        // row drawn right after it names the project (clickedProject). Nothing else in the tab (tabs, hidden projects, the sidebar) can queue.
        static bool inTab, upArmed, upFront, nodeClicked;
        static ResearchProjectDef clickedProject;
        static Rect lastNodeRect;
        static readonly Dictionary<ResearchProjectDef, int> badgeIndex = new Dictionary<ResearchProjectDef, int>();
        static List<string> badgeFor;
        /// <summary>Tests: when set, the draw pass records the screen rectangle of every project node here.</summary>
        internal static Dictionary<ResearchProjectDef, Rect> TestNodeScreen;
        /// <summary>Tests: the screen rectangle of the queue chip in the last draw pass.</summary>
        internal static Rect TestChipScreen;

        static bool TabActive(MainTabWindow_Research w)
            => w != null && w.GetType() == typeof(MainTabWindow_Research) && DispatchEngine.Intercepting && DispatchResearchSettings.Queue
               && DispatchResearchSettings.QueueUi && !DispatchResearchCompat.Current.QueueDeferred;

        static void EndPass() { inTab = false; upArmed = false; nodeClicked = false; clickedProject = null; }

        internal static class P_Tab
        {
            static void Prefix(MainTabWindow_Research __instance, Rect __0, out TabState __state)
            {
                __state = default;
                try { __state = TabPrefix(__instance, __0); } catch (Exception e) { EndPass(); DispatchEngine.Fail("Research.TabPrefix", e); }
            }
            static void Postfix(MainTabWindow_Research __instance, Rect __0, TabState __state)
            {
                if (!__state.Active) { EndPass(); return; }
                try { TabPostfix(__0); } catch (Exception e) { DispatchEngine.Fail("Research.TabPostfix", e); }
                finally { EndPass(); }
            }
            static Exception Finalizer(Exception __exception) { EndPass(); return __exception; }
        }

        /// <summary>Widgets.CustomButtonText: the project nodes. Cheap outside the research tab (one static flag).</summary>
        internal static class P_Node
        {
            static void Prefix(ref Rect __0)
            {
                if (!inTab) return;
                lastNodeRect = __0; nodeClicked = false;
            }
            static void Postfix(bool __result)
            {
                if (upArmed && __result) nodeClicked = true;
            }
        }

        /// <summary>MainTabWindow_Research.DrawBottomRow: called once per visible project node, right after its button.</summary>
        internal static class P_Row
        {
            static void Prefix(ResearchProjectDef __1)
            {
                if (!upArmed) return;
                if (nodeClicked && clickedProject == null) clickedProject = __1;
                nodeClicked = false;
            }
            static void Postfix(ResearchProjectDef __1)
            {
                if (!inTab) return;
                try { AfterNode(__1); } catch { }
            }
        }

        static TabState TabPrefix(MainTabWindow_Research w, Rect inRect)
        {
            EndPass();
            var st = new TabState();
            if (!TabActive(w)) return st;
            st.Active = true; inTab = true;
            var names = DispatchResearch.Names();
            if (!ReferenceEquals(names, badgeFor))
            {
                badgeFor = names; badgeIndex.Clear();
                for (int i = 0; i < names.Count; i++) { var d = DispatchResearch.Resolve(names[i]); if (d != null) badgeIndex[d] = i + 1; }
            }
            var ev = Event.current;
            if (ev != null && ev.type == EventType.MouseUp && (ev.shift || ev.control || ev.command) && (ev.button == 0 || (ev.button == 1 && ev.control)))
            {
                float left = Mathf.Max(270f, inRect.width * 0.22f) + 10f;
                if (ev.mousePosition.x > left) { upArmed = true; upFront = !ev.shift; }   // shift toggles; ctrl or cmd (macOS) puts it first
            }
            return st;
        }

        static void TabPostfix(Rect inRect)
        {
            if (upArmed && clickedProject != null) Click(clickedProject, upFront);
            DrawChip(inRect);
        }

        static void AfterNode(ResearchProjectDef project)
        {
            var ev = Event.current;
            if (ev == null || ev.type != EventType.Repaint) return;
            if (TestNodeScreen != null) { var off = UI.MousePositionOnUIInverted - ev.mousePosition; TestNodeScreen[project] = new Rect(lastNodeRect.x + off.x, lastNodeRect.y + off.y, lastNodeRect.width, lastNodeRect.height); }
            if (badgeIndex.Count == 0 || !badgeIndex.TryGetValue(project, out int n)) return;
            var r = new Rect(lastNodeRect.xMax - 24f, lastNodeRect.y - 8f, 26f, 17f);
            var font = Text.Font; var anchor = Text.Anchor; var col = GUI.color;
            try
            {
                Widgets.DrawBoxSolid(r, new Color(0.08f, 0.08f, 0.1f, 0.95f));
                GUI.color = new Color(0.95f, 0.8f, 0.3f, 1f); Widgets.DrawBox(r, 1);
                Text.Font = GameFont.Tiny; Text.Anchor = TextAnchor.MiddleCenter; GUI.color = Color.white;
                Widgets.Label(r, n.ToString(CultureInfo.InvariantCulture));
            }
            finally { Text.Font = font; Text.Anchor = anchor; GUI.color = col; }
        }

        /// <summary>A shift-click (<paramref name="front"/> false: toggle) or ctrl/cmd-click (front) on a project node: asks first when vanilla would warn about missing memes.</summary>
        internal static void Click(ResearchProjectDef def, bool front)
        {
            bool removing = !front && DispatchResearch.Names().Contains(def.defName);
            if (!removing && DispatchResearch.QueueActive)
            {
                var lines = new List<(BuildableDef, List<string>)>();
                foreach (var d in DispatchResearch.ChainFor(def)) lines.AddRange(DispatchResearch.MissingMemes(d));
                if (lines.Count > 0)
                {
                    var sb = new StringBuilder();
                    sb.Append("ResearchProjectHasDefsWithMissingMemes".Translate(def.LabelCap)).Append(':').AppendLine();
                    foreach (var (buildable, memes) in lines) sb.AppendLine().Append("  - ").Append(buildable.LabelCap.Resolve()).Append(" (").Append(string.Join(", ", memes)).Append(')');
                    SoundDefOf.Tick_Low.PlayOneShotOnCamera();
                    Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(sb.ToString(), () => Handle(def, front)));
                    return;
                }
            }
            Handle(def, front);
        }

        /// <summary>Queues (<paramref name="front"/> false: toggle) or puts first a project. The queue panel and the numbers on the nodes are the feedback; only refusals say something.</summary>
        internal static void Handle(ResearchProjectDef def, bool front)
        {
            string label = def.LabelCap.Resolve();
            if (!front && DispatchResearch.Names().Contains(def.defName))
            {
                DispatchResearch.Dequeue(def.defName);
                Tick();
                return;
            }
            var r = DispatchResearch.Add(def, front);
            switch (r)
            {
                case DispatchResearchQueueResult.Added: case DispatchResearchQueueResult.Moved: Tick(); break;
                case DispatchResearchQueueResult.AlreadyQueued: break;
                case DispatchResearchQueueResult.AlreadyCurrent: Reject(DispatchText.T("JBD.Research.Msg.Current", "{0} is being researched right now.", label)); break;
                case DispatchResearchQueueResult.Full: Reject(DispatchText.T("JBD.Research.Msg.Full", "The research queue is full ({0}).", DispatchResearchSettings.QueueMax)); break;
                default: Reject(DispatchText.T("JBD.Research.Msg.Refused", "{0} cannot be queued.", label)); break;
            }
        }

        static void Tick() { try { SoundDefOf.Tick_High.PlayOneShotOnCamera(); } catch { } }

        static void Reject(string text)
        {
            try { Messages.Message(text, MessageTypeDefOf.RejectInput, false); } catch { }
        }

        // ---- the queue chip: one line in the empty part of the tab strip (never over the tree), details in a menu
        static Rect ChipRect(Rect inRect)
        {
            float left = Mathf.Max(270f, inRect.width * 0.22f);
            float baseX = left + 10f, maxX = inRect.xMax - 200f - 4f, baseW = maxX - baseX;
            int n = Math.Max(1, DefDatabase<ResearchTabDef>.AllDefsListForReading.Count);
            if (baseW < 200f || Mathf.CeilToInt(n * 100f / baseW) > 1) return Rect.zero;   // the tabs wrap into rows: no room we know of
            float tabW = Mathf.Min(200f, (baseW + (n - 1) * 10f) / n);
            float end = baseX + (n - 1) * (tabW - 10f) + tabW;
            float x0 = end + 12f, x1 = maxX - 6f;
            float w = Mathf.Min(340f, x1 - x0);
            return w < 120f ? Rect.zero : new Rect(x1 - w, 5f, w, 24f);
        }

        static void DrawChip(Rect inRect)
        {
            var r = ChipRect(inRect);
            if (r.width <= 0f) { TestChipScreen = Rect.zero; return; }
            var names = DispatchResearch.Names();
            bool stopped = DispatchResearch.Stopped;
            string text;
            if (stopped) text = DispatchText.T("JBD.Research.Chip.Stopped", "Research stopped: queue and auto-pick paused");
            else if (names.Count > 0) text = DispatchText.T("JBD.Research.Chip.Next", "Queue: {0}, next: {1}", names.Count, DispatchResearch.Resolve(names[0])?.LabelCap.Resolve() ?? names[0]);
            else text = DispatchText.T("JBD.Research.Chip.Empty", "Queue: empty (shift+click a project)");
            var font = Text.Font; var anchor = Text.Anchor; var col = GUI.color;
            try
            {
                Widgets.DrawBoxSolid(r, stopped ? new Color(0.28f, 0.16f, 0.06f, 0.92f) : new Color(0.08f, 0.08f, 0.1f, 0.85f));
                GUI.color = stopped ? new Color(0.95f, 0.65f, 0.25f, 1f) : new Color(1f, 1f, 1f, 0.35f);
                Widgets.DrawBox(r, 1);
                GUI.color = names.Count == 0 && !stopped ? new Color(1f, 1f, 1f, 0.7f) : Color.white;
                Text.Font = GameFont.Small; Text.Anchor = TextAnchor.MiddleLeft;
                Widgets.Label(new Rect(r.x + 6f, r.y, r.width - 10f, r.height), text.Truncate(r.width - 14f));
                Widgets.DrawHighlightIfMouseover(r);
                TooltipHandler.TipRegion(r, DispatchResearch.StatusLine() + "\n\n" + DispatchText.T("JBD.Research.Menu.Hint", "Shift+click a project queues it; ctrl or cmd+click puts it first."));
                if (Widgets.ButtonInvisible(r)) OpenMenu();
                var ev = Event.current;
                if (ev != null && ev.type == EventType.Repaint) { var off = UI.MousePositionOnUIInverted - ev.mousePosition; TestChipScreen = new Rect(r.x + off.x, r.y + off.y, r.width, r.height); }
            }
            finally { Text.Font = font; Text.Anchor = anchor; GUI.color = col; }
        }

        internal static void OpenMenu()
        {
            var opts = new List<FloatMenuOption>();
            var names = new List<string>(DispatchResearch.Names());
            if (DispatchResearch.Stopped) opts.Add(new FloatMenuOption(DispatchText.T("JBD.Research.Menu.Resume", "Resume research (queue and auto-pick)"), DispatchResearch.Resume));
            for (int i = 0; i < names.Count; i++)
            {
                string n = names[i];
                opts.Add(new FloatMenuOption(DispatchText.T("JBD.Research.Menu.Remove", "Remove {0}. {1}", i + 1, DispatchResearch.Resolve(n)?.LabelCap.Resolve() ?? n), () => DispatchResearch.Dequeue(n)));
            }
            if (names.Count > 0) opts.Add(new FloatMenuOption(DispatchText.T("JBD.Research.Menu.Clear", "Clear the queue"), DispatchResearch.ClearQueue));
            if (opts.Count == 0) opts.Add(new FloatMenuOption(DispatchText.T("JBD.Research.Menu.Hint", "Shift+click a project queues it; ctrl or cmd+click puts it first."), null) { Disabled = true });
            Find.WindowStack.Add(new FloatMenu(opts));
        }
    }
}
