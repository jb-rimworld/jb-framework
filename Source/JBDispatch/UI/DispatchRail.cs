// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace JBDispatch
{
    /// <summary>
    /// The rail (contract 4.1), SIMPLE FUNCTIONAL PLACEHOLDER of the core worker: the UI worker replaces its look. It replaces vanilla's
    /// LettersOnGUI at the same anchor: from the bottom up the pinned lane (vanilla tiles via DrawButtonAt), a 2 px divider, the category
    /// tray (pills [icon | n]) and the Dispatch button; height budget <see cref="DispatchSettings.railMaxHeight"/>; sets lastTopYInt and
    /// keeps Find.Alerts.AlertsHeight free, so alerts stack above it. Two passes like vanilla: draw, then mouse-over texts on repaint.
    /// </summary>
    public static class DispatchRail
    {
        /// <summary>Tile height and spacing of vanilla letters.</summary>
        public const float LetterH = 30f, LetterGap = 12f;
        /// <summary>Pill size.</summary>
        public const float PillW = 54f, PillH = 24f, PillGap = 4f;
        /// <summary>Dispatch button height.</summary>
        public const float ButtonH = 26f;

        static AccessTools.FieldRef<LetterStack, float> lastTopY;
        static readonly List<(Letter letter, float y)> drawn = new List<(Letter, float)>();
        static readonly List<Letter> bundled = new List<Letter>();
        /// <summary>Milliseconds of the last rail draw call of any event (Stopwatch).</summary>
        public static double LastDrawMs { get; private set; }
        /// <summary>Milliseconds of the last Repaint pass (the expensive one), for the perf suite.</summary>
        public static double LastRepaintMs { get; private set; }
        /// <summary>Top y of the rail after the last draw.</summary>
        public static float LastTop { get; private set; }
        /// <summary>Category pills drawn in the last draw ("+N more" not counted).</summary>
        public static int LastPills { get; private set; }
        /// <summary>Lane letters drawn in the last draw (the "+N letters" tile not counted).</summary>
        public static int LastLetters { get; private set; }
        static readonly System.Diagnostics.Stopwatch sw = new System.Diagnostics.Stopwatch();

        static Texture2D buttonIcon; static bool iconTried;
        static Texture2D ButtonIcon
        {
            get
            {
                if (!iconTried) { iconTried = true; try { buttonIcon = ContentFinder<Texture2D>.Get("JBDispatch/UI/dispatch", false); } catch { } }
                return buttonIcon;
            }
        }

        /// <summary>Draws the rail instead of vanilla's letter column. Returns true when it drew (vanilla must not).</summary>
        public static bool Draw(LetterStack stack, float baseY)
        {
            if (stack == null || Event.current == null) return false;
            sw.Restart();
            if (lastTopY == null) lastTopY = AccessTools.FieldRefAccess<LetterStack, float>("lastTopYInt");
            var s = DispatchSettings.Current;
            float alerts = Find.Alerts?.AlertsHeight ?? 0f;
            float available = Mathf.Max(0f, baseY - alerts);
            float budget = Mathf.Min(available, UI.screenHeight * s.railMaxHeight);
            float right = UI.screenWidth - 12f;
            var lane = DispatchView.Lane();
            var tiles = DispatchView.Tiles();
            int unread = 0; foreach (var t in tiles) unread += t.Unread;

            float reserveButton = ButtonH + 6f;
            float reserveTray = tiles.Count > 0 ? PillH + PillGap + 10f : 0f;
            float laneBudget = Mathf.Max(0f, budget - reserveButton - reserveTray);
            int laneSlots = Mathf.FloorToInt(laneBudget / (LetterH + LetterGap));
            int showLetters = lane.Count;
            bool overflowLetters = false;
            if (lane.Count > laneSlots) { overflowLetters = true; showLetters = Mathf.Max(0, laneSlots - 1); }

            float y = baseY;
            drawn.Clear();
            Event ev = Event.current;
            // 1. pinned lane, newest at the bottom
            for (int i = lane.Count - 1, n = 0; i >= 0 && n < showLetters; i--, n++)
            {
                var e = lane[i];
                y -= LetterH;
                var rect = new Rect(UI.screenWidth - 38f - 12f, y, 38f, LetterH);
                bool clicked = ev.type == EventType.MouseDown && ev.button == 0 && Mouse.IsOver(rect);
                e.Letter.DrawButtonAt(y);
                if (clicked && e.Item != null) DispatchView.MarkRead(e.Item);
                if (e.Toast && ev.type == EventType.Repaint)
                {
                    float frac = Mathf.Clamp01(e.ToastRemaining / Mathf.Max(1f, s.toastSeconds));
                    Widgets.DrawBoxSolid(new Rect(rect.x, rect.yMax + 1f, rect.width * frac, 2f), new Color(1f, 1f, 1f, 0.45f));
                }
                drawn.Add((e.Letter, y));
                y -= LetterGap;
            }
            if (overflowLetters)
            {
                bundled.Clear();
                for (int i = 0; i < lane.Count - showLetters; i++) bundled.Add(lane[i].Letter);
                y -= LetterH;
                stack.BundleLetter.SetLetters(bundled);
                stack.BundleLetter.DrawButtonAt(y);
                drawn.Add((stack.BundleLetter, y));
                y -= LetterGap;
            }
            LastLetters = Mathf.Min(showLetters, lane.Count);

            // 2. divider, 3. tray
            LastPills = 0;
            if (tiles.Count > 0)
            {
                if (lane.Count > 0)
                {
                    y -= 4f;
                    if (ev.type == EventType.Repaint) Widgets.DrawBoxSolid(new Rect(right - PillW, y - 2f, PillW, 2f), new Color(1f, 1f, 1f, 0.18f));
                    y -= 6f;
                }
                float railTop = baseY - budget;
                float trayBudget = Mathf.Max(0f, y - railTop - reserveButton);
                int slots = Mathf.Max(1, Mathf.FloorToInt(trayBudget / (PillH + PillGap)));
                int show = tiles.Count <= slots ? tiles.Count : Mathf.Max(0, slots - 1);
                float trayTop = y - (show + (tiles.Count > show ? 1 : 0)) * (PillH + PillGap) - 2f;
                if (ev.type == EventType.Repaint) Widgets.DrawBoxSolid(new Rect(right - PillW - 4f, trayTop, PillW + 8f, y - trayTop + 2f), new Color(0f, 0f, 0f, 0.35f));
                for (int i = 0; i < show; i++)
                {
                    y -= PillH;
                    DrawPill(new Rect(right - PillW, y, PillW, PillH), tiles[i]);
                    y -= PillGap;
                    LastPills++;
                }
                if (tiles.Count > show)
                {
                    y -= PillH;
                    var r = new Rect(right - PillW, y, PillW, PillH);
                    int more = tiles.Count - show;
                    Text.Font = GameFont.Tiny; Text.Anchor = TextAnchor.MiddleCenter;
                    Widgets.Label(r, DispatchText.T("JBD.Rail.More", "+{0} more", more));
                    Text.Anchor = TextAnchor.UpperLeft; Text.Font = GameFont.Small;
                    if (Widgets.ButtonInvisible(r)) DispatchView.OpenDrawer(null);
                    y -= PillGap;
                }
                y -= 4f;
            }

            // 4. the Dispatch button, always present
            y -= ButtonH;
            var br = new Rect(right - PillW, y, PillW, ButtonH);
            DrawButton(br, unread);
            y -= 6f;

            lastTopY(stack) = y;
            LastTop = y;

            // second pass: mouse-over texts of the letters (vanilla's order)
            if (ev.type == EventType.Repaint)
                foreach (var d in drawn) d.letter.CheckForMouseOverTextAt(d.y);
            sw.Stop();
            LastDrawMs = sw.Elapsed.TotalMilliseconds;
            if (ev.type == EventType.Repaint) LastRepaintMs = LastDrawMs;
            return true;
        }

        static void DrawPill(Rect r, DispatchTile t)
        {
            var ev = Event.current;
            bool att = t.Attention;
            if (ev.type == EventType.Repaint)
            {
                Color bg = att ? new Color(1f, 1f, 1f, 0.28f + 0.12f * Mathf.Sin(Time.realtimeSinceStartup * 10f)) : new Color(1f, 1f, 1f, Mouse.IsOver(r) ? 0.16f : 0.08f);
                Widgets.DrawBoxSolid(r, bg);
                var icon = t.Icon;
                var ir = new Rect(r.x + 3f, r.y + 2f, r.height - 4f, r.height - 4f);
                if (icon != null) { GUI.color = t.Snoozed ? new Color(1f, 1f, 1f, 0.45f) : Color.white; GUI.DrawTexture(ir, icon); GUI.color = Color.white; }
                Text.Font = GameFont.Small; Text.Anchor = TextAnchor.MiddleRight;
                GUI.color = att ? Color.white : new Color(1f, 1f, 1f, 0.85f);
                Widgets.Label(new Rect(r.x, r.y, r.width - 4f, r.height), t.Unread > 99 ? "99+" : t.Unread.ToString());
                GUI.color = Color.white; Text.Anchor = TextAnchor.UpperLeft;
            }
            if (Mouse.IsOver(r)) TooltipHandler.TipRegion(r, () => Preview(t.Key), 9_310_000 + (t.Key?.GetHashCode() ?? 0) % 1000);
            if (ev.type == EventType.MouseDown && Mouse.IsOver(r))
            {
                if (ev.button == 0) { DispatchView.OpenDrawer(t.Key); ev.Use(); }
                else if (ev.button == 1)
                {
                    if (ev.shift) CategoryMenu(t.Key);
                    else { DispatchView.MarkRead(t.Key); SoundDefOf.Click.PlayOneShotOnCamera(); }
                    ev.Use();
                }
            }
        }

        static void DrawButton(Rect r, int unread)
        {
            var ev = Event.current;
            if (ev.type == EventType.Repaint)
            {
                Widgets.DrawBoxSolid(r, new Color(0f, 0f, 0f, Mouse.IsOver(r) ? 0.55f : 0.4f));
                var icon = ButtonIcon;
                if (icon != null) GUI.DrawTexture(new Rect(r.x + 3f, r.y + 3f, r.height - 6f, r.height - 6f), icon);
                Text.Font = GameFont.Small; Text.Anchor = TextAnchor.MiddleRight;
                Widgets.Label(new Rect(r.x, r.y, r.width - 4f, r.height), unread > 0 ? (unread > 99 ? "99+" : unread.ToString()) : (DispatchView.Focus ? "F" : ""));
                Text.Anchor = TextAnchor.UpperLeft;
            }
            if (Mouse.IsOver(r)) TooltipHandler.TipRegion(r, DispatchText.T("JBD.Rail.ButtonTip", "Dispatch: {0} unread. Click: open. Right click: mark all read.", unread));
            if (ev.type == EventType.MouseDown && Mouse.IsOver(r))
            {
                if (ev.button == 0) DispatchView.OpenDrawer(null);
                else if (ev.button == 1) { DispatchView.MarkRead((string)null); SoundDefOf.Click.PlayOneShotOnCamera(); }
                ev.Use();
            }
        }

        /// <summary>Hover text of a pill: the newest five items.</summary>
        public static string Preview(string category)
        {
            var cat = DispatchCategories.GetOrOther(category);
            var items = DispatchView.Items(category);
            var lines = new List<string> { cat.Label };
            foreach (var it in items.Take(5))
                lines.Add((it.Read ? "  " : "• ") + it.Label + "  (" + DispatchText.Ago(it.Tick) + (it.Count > 1 ? ", x" + it.Count : "") + (it.Source != DispatchClassifier.Vanilla ? ", " + it.SourceName : "") + ")");
            lines.Add("");
            lines.Add(DispatchText.T("JBD.Rail.PillTip", "Click: open. Right click: mark read. Shift + right click: snooze, mute, settings."));
            return string.Join("\n", lines);
        }

        /// <summary>Snooze / mute / settings menu of a category (shift + right click).</summary>
        public static void CategoryMenu(string category)
        {
            var opts = new List<FloatMenuOption>
            {
                new FloatMenuOption(DispatchText.T("JBD.Menu.Snooze1h", "Snooze 1 hour"), () => DispatchView.Snooze(category, 2500)),
                new FloatMenuOption(DispatchText.T("JBD.Menu.Snooze1d", "Snooze 1 day"), () => DispatchView.Snooze(category, 60000)),
                new FloatMenuOption(DispatchText.T("JBD.Menu.SnoozeSession", "Snooze until restart"), () => DispatchView.Snooze(category, -1)),
            };
            if (DispatchView.IsSnoozed(category)) opts.Add(new FloatMenuOption(DispatchText.T("JBD.Menu.Wake", "Wake up"), () => DispatchView.Snooze(category, 0)));
            var newest = DispatchView.Items(category).FirstOrDefault();
            if (newest != null)
                opts.Add(new FloatMenuOption(DispatchText.T("JBD.Menu.MuteKind", "Mute this kind ({0})", newest.Label), () => DispatchView.SetKindTier(newest, DispatchTier.Muted)));
            opts.Add(new FloatMenuOption(DispatchText.T("JBD.Menu.Settings", "Category settings"), DispatchView.OpenSettings));
            Find.WindowStack.Add(new FloatMenu(opts));
        }

        /// <summary>Placeholder drawer: a float menu with the newest items of a category (null = all).</summary>
        public static void PlaceholderMenu(string category)
        {
            var opts = new List<FloatMenuOption>();
            foreach (var it in DispatchView.Items(category).Take(12))
            {
                var item = it;
                string label = (it.Read ? "" : "• ") + it.Label + " (" + DispatchText.Ago(it.Tick) + (it.Count > 1 ? ", x" + it.Count : "") + ")";
                opts.Add(new FloatMenuOption(label, () =>
                {
                    if (item.Letter != null || item.Targets == null || !item.Targets.IsValid) DispatchView.OpenLetter(item);
                    else DispatchView.Jump(item);
                }, item.Icon, Color.white));
            }
            if (opts.Count == 0) opts.Add(new FloatMenuOption(DispatchText.T("JBD.Rail.Empty", "Nothing here. Enjoy it while it lasts."), null));
            opts.Add(new FloatMenuOption(DispatchText.T("JBD.Menu.MarkAllRead", "Mark all read"), () => DispatchView.MarkRead(category)));
            opts.Add(new FloatMenuOption(DispatchView.Focus ? DispatchText.T("JBD.Menu.FocusOff", "Focus mode off") : DispatchText.T("JBD.Menu.FocusOn", "Focus mode on"), DispatchView.ToggleFocus));
            opts.Add(new FloatMenuOption(DispatchText.T("JBD.Menu.Settings", "Category settings"), DispatchView.OpenSettings));
            Find.WindowStack.Add(new FloatMenu(opts));
        }
    }
}
