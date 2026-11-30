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
    /// The rail (contract 4.1). It replaces vanilla's LettersOnGUI at the same anchor: from the bottom up the pinned lane (vanilla tiles via
    /// DrawButtonAt), a 2 px divider, the category tray (a dark tray at 35 % holding pills [icon | badge]) and the Dispatch button with the
    /// total unread count. Height budget <see cref="DispatchSettings.railMaxHeight"/> with "+N more" and vanilla's "+N letters" bundle;
    /// sets lastTopYInt and keeps Find.Alerts.AlertsHeight free, so alerts stack above it. Two passes like vanilla: draw, then mouse-over
    /// texts on repaint. New items get a 2 s attention phase (glow pulse, scale bounce), then a calm badge in the tier colour. Hover shows
    /// a card with the latest five items; left click opens the drawer, right click marks read, shift + right click opens the menu.
    /// Drawing data is cached by <see cref="DispatchView.Version"/>: a frame without changes allocates nothing.
    /// </summary>
    public static class DispatchRail
    {
        /// <summary>Tile height and spacing of vanilla letters.</summary>
        public const float LetterH = 30f, LetterGap = 12f;
        /// <summary>Pill size and spacing.</summary>
        public const float PillW = 60f, PillH = 26f, PillGap = 4f;
        /// <summary>Dispatch button height.</summary>
        public const float ButtonH = 28f;
        /// <summary>Distance of the rail from the right screen edge (vanilla letter tiles end there).</summary>
        public const float RightMargin = 12f;
        const float TrayPad = 4f;
        const int CardId = 0x4A4244;   // "JBD"

        static AccessTools.FieldRef<LetterStack, float> lastTopY;
        static readonly List<(Letter letter, float y)> drawn = new List<(Letter, float)>();
        static readonly List<Letter> bundled = new List<Letter>();
        static readonly System.Diagnostics.Stopwatch sw = new System.Diagnostics.Stopwatch();

        /// <summary>Milliseconds of the last rail draw call of any event (Stopwatch).</summary>
        public static double LastDrawMs { get; private set; }
        /// <summary>Milliseconds of the last Repaint pass (the expensive one), for the perf suite.</summary>
        public static double LastRepaintMs { get; private set; }
        /// <summary>Top y of the rail after the last draw.</summary>
        public static float LastTop { get; private set; }
        /// <summary>The y the rail was drawn up from (top of the time controls), for docking the drawer.</summary>
        public static float LastBaseY { get; private set; }
        /// <summary>Category pills drawn in the last draw ("+N more" not counted).</summary>
        public static int LastPills { get; private set; }
        /// <summary>Lane letters drawn in the last draw (the "+N letters" tile not counted).</summary>
        public static int LastLetters { get; private set; }
        /// <summary>The area of the tray and the button in the last draw (screen coordinates); clicks there never close the drawer.</summary>
        public static Rect LastRailRect { get; private set; }
        /// <summary>Left edge of the tray and the button in the last draw (the drawer docks left of it).</summary>
        public static float LastRailLeft { get; private set; }
        /// <summary>The Dispatch button in the last draw (screen coordinates).</summary>
        public static Rect ButtonRect { get; private set; }
        /// <summary>Bytes allocated while drawing the tray and the button in the last repaint (1.7 only; -1 = not measured).</summary>
        public static long LastTrayAllocBytes { get; private set; } = -1;
        /// <summary>Frame of the last rail draw.</summary>
        public static int LastFrame { get; private set; } = -1;
        /// <summary>
        /// The pinned lane in the last draw (screen coordinates): its letter tiles plus vanilla's text labels left of them, or an empty rect
        /// when the lane is empty. The drawer never overlaps it.
        /// </summary>
        public static Rect LastLaneRect { get; private set; }
        /// <summary>The area the rail swallows clicks in (tray, divider, gaps and the button; screen coordinates) in the last draw.</summary>
        public static Rect LastAbsorbRect { get; private set; }

        // ============================================================================================================ cache
        sealed class Pill
        {
            public DispatchTile Tile;
            public string Count;
            public DispatchTier Best = DispatchTier.Normal;
            public float BadgeW;
            public Rect Rect;
        }
        static readonly List<Pill> pills = new List<Pill>();
        static readonly Dictionary<string, DispatchTier> bestByCat = new Dictionary<string, DispatchTier>();
        static List<DispatchTile> pillsSource;
        static int pillsVersion = int.MinValue;
        static DispatchTier bestAll = DispatchTier.Normal;
        static string buttonTip = "";
        static string moreLabel = ""; static int moreFor = -1;
        static int totalUnread;
        /// <summary>The number on the Dispatch button: every unread item, docked or still in the pinned lane (the drawer's "Unread" count).</summary>
        public static int ButtonTotal { get { EnsureCache(); return totalUnread; } }
        static Rect moreRect, trayRect;

        static void EnsureCache()
        {
            int v = DispatchView.Version;
            var tiles = DispatchView.Tiles();
            if (v == pillsVersion && ReferenceEquals(tiles, pillsSource)) return;
            pillsVersion = v; pillsSource = tiles;
            bestByCat.Clear();
            var all = DispatchStore.All;
            for (int i = 0; i < all.Count; i++)
            {
                var it = all[i];
                if (!it.CountsOnBadge) continue;
                if (!bestByCat.TryGetValue(it.Category, out var b) || it.Tier < b) bestByCat[it.Category] = it.Tier;
            }
            while (pills.Count < tiles.Count) pills.Add(new Pill());
            if (pills.Count > tiles.Count) pills.RemoveRange(tiles.Count, pills.Count - tiles.Count);
            totalUnread = 0; bestAll = DispatchTier.Muted;
            var of = Text.Font; Text.Font = GameFont.Tiny;
            for (int i = 0; i < tiles.Count; i++)
            {
                var p = pills[i]; var t = tiles[i];
                p.Tile = t;
                p.Count = t.Unread > 0 ? DispatchStyle.Count(t.Unread) : null;
                p.Best = bestByCat.TryGetValue(t.Key ?? "", out var b) ? b : (t.Category?.DefaultTier ?? DispatchTier.Normal);
                p.BadgeW = p.Count == null ? 0f : Mathf.Max(18f, Text.CalcSize(p.Count).x + 10f);
                totalUnread += t.Unread;
                if (t.Unread > 0 && p.Best < bestAll) bestAll = p.Best;
            }
            Text.Font = of;
            // the button counts what the drawer's "Unread" counts: docked items plus unread letters still in the pinned lane
            int docked = totalUnread, unreadAll = 0;
            foreach (var it in DispatchView.Items(null))
                if (!it.Read)
                {
                    unreadAll++;
                    if (it.Tier < bestAll) bestAll = it.Tier;
                }
            totalUnread = Math.Max(docked, unreadAll);
            if (bestAll == DispatchTier.Muted) bestAll = DispatchTier.Normal;
            buttonTip = DispatchText.T("JBD.UI.ButtonTip", "Dispatch: {0} unread.\n\nClick: open the drawer.\nRight click: mark everything read.", totalUnread)
                + (totalUnread > docked ? "\n" + DispatchText.T("JBD.UI.ButtonLaneTip", "{0} of them wait in the letter column below.", totalUnread - docked) : "")
                + (DispatchView.Focus ? "\n\n" + DispatchText.T("JBD.UI.FocusOnTip", "Focus mode is on: only Critical and Important get through.") : "");
        }

        /// <summary>The rect of a category's pill in the last draw (screen coordinates), or an empty rect. For tests and tutorials.</summary>
        public static Rect PillRect(string category)
        {
            for (int i = 0; i < pills.Count && i < LastPills; i++) if (pills[i].Tile?.Key == category) return pills[i].Rect;
            return default;
        }

        // ============================================================================================================ draw
        /// <summary>Draws the rail instead of vanilla's letter column. Returns true when it drew (vanilla must not).</summary>
        public static bool Draw(LetterStack stack, float baseY)
        {
            if (stack == null || Event.current == null) return false;
            sw.Restart();
            if (lastTopY == null) lastTopY = AccessTools.FieldRefAccess<LetterStack, float>("lastTopYInt");
            var s = DispatchSettings.Current;
            Event ev = Event.current;
            bool repaint = ev.type == EventType.Repaint;
            float now = Time.realtimeSinceStartup;
            EnsureCache();
            LastBaseY = baseY; LastFrame = Time.frameCount;

            float alerts = Find.Alerts?.AlertsHeight ?? 0f;
            float available = Mathf.Max(0f, baseY - alerts);
            float budget = Mathf.Min(available, UI.screenHeight * s.railMaxHeight);
            float right = UI.screenWidth - RightMargin;
            var lane = DispatchView.Lane();
            int tileCount = pills.Count;

            float reserveButton = ButtonH + 8f;
            float reserveTray = tileCount > 0 ? PillH + PillGap + 2f * TrayPad + 8f : 0f;
            float laneBudget = Mathf.Max(0f, budget - reserveButton - reserveTray);
            int laneSlots = Mathf.FloorToInt(laneBudget / (LetterH + LetterGap));
            int showLetters = lane.Count;
            bool overflowLetters = false;
            if (lane.Count > laneSlots) { overflowLetters = true; showLetters = Mathf.Max(0, laneSlots - 1); }

            float y = baseY;
            drawn.Clear();
            // 1. pinned lane, newest at the bottom (vanilla tiles)
            for (int i = lane.Count - 1, n = 0; i >= 0 && n < showLetters; i--, n++)
            {
                var e = lane[i];
                y -= LetterH;
                var rect = new Rect(UI.screenWidth - 38f - RightMargin, y, 38f, LetterH);
                bool clicked = ev.type == EventType.MouseDown && ev.button == 0 && Mouse.IsOver(rect);
                e.Letter.DrawButtonAt(y);
                if (clicked && e.Item != null) DispatchView.MarkRead(e.Item);
                if (e.Toast && repaint) DrawToastBar(rect, e, s.toastSeconds);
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
            float railBottom = y;
            LastLaneRect = drawn.Count == 0 ? default : LaneRect(drawn[drawn.Count - 1].y, baseY);

            // 2. divider, 3. tray
#if RW17
            long alloc0 = repaint ? GC.GetAllocatedBytesForCurrentThread() : 0L;
#endif
            LastPills = 0;
            moreRect = default;
            trayRect = default;
            if (tileCount > 0)
            {
                if (drawn.Count > 0)
                {
                    y -= 2f;
                    DispatchStyle.Box(new Rect(right - PillW + 6f, y - 2f, PillW - 12f, 2f), new Color(1f, 1f, 1f, 0.16f));
                    y -= 8f;
                }
                float railTop = baseY - budget;
                float trayBudget = Mathf.Max(0f, y - railTop - reserveButton - 2f * TrayPad);
                int slots = Mathf.Max(1, Mathf.FloorToInt((trayBudget + PillGap) / (PillH + PillGap)));
                // one column while it fits, else two (small screens, many categories), then "+N more"
                int cols = tileCount > slots ? 2 : 1;
                int capacity = slots * cols;
                int show = tileCount <= capacity ? tileCount : Mathf.Max(0, capacity - 1);
                int cells = show + (tileCount > show ? 1 : 0);
                int rows = (cells + cols - 1) / cols;
                float trayW = cols * PillW + (cols - 1) * PillGap + 2f * TrayPad;
                float trayH = rows * PillH + (rows - 1) * PillGap + 2f * TrayPad;
                var tray = new Rect(right + TrayPad - trayW, y - trayH, trayW, trayH);
                trayRect = tray;
                DispatchStyle.Rounded(tray, DispatchStyle.Tray, 10f);
                float rowBottom = y - TrayPad;
                for (int i = 0; i < cells; i++)
                {
                    int row = i / cols, col = i % cols;
                    var r = new Rect(right - PillW - col * (PillW + PillGap), rowBottom - PillH - row * (PillH + PillGap), PillW, PillH);
                    if (i < show) { pills[i].Rect = r; DrawPill(r, pills[i], now); LastPills++; }
                    else { moreRect = r; DrawMore(r, tileCount - show); }
                }
                y = tray.y - 8f;
            }
            else y -= 4f;

            // 4. the Dispatch button, always present
            y -= ButtonH;
            var br = new Rect(right - PillW, y, PillW, ButtonH);
            ButtonRect = br;
            DrawButton(br, now);
#if RW17
            if (repaint) LastTrayAllocBytes = GC.GetAllocatedBytesForCurrentThread() - alloc0;
#endif
            y -= 6f;

            lastTopY(stack) = y;
            LastTop = y;
            float left = Mathf.Min(br.x, trayRect.width > 0f ? trayRect.x : br.x);
            LastRailRect = new Rect(left, y, UI.screenWidth - left, Mathf.Max(0f, railBottom - y));
            LastRailLeft = left;
            // the tray looks solid: its padding, the gaps between pills, the divider band and the strip up to the button take the click
            // (pills, "+N more" and the button used theirs already), so a right click there never orders the selected pawns around
            LastAbsorbRect = new Rect(left, br.y, UI.screenWidth - RightMargin + TrayPad - left, Mathf.Max(0f, railBottom - br.y));
            if (ev.type == EventType.MouseDown) GenUI.AbsorbClicksInRect(LastAbsorbRect);

            // hover card (an immediate window, so its rows take clicks)
            HoverCardUpdate(now);

            // second pass: mouse-over texts of the letters (vanilla's order)
            if (repaint)
                foreach (var d in drawn) d.letter.CheckForMouseOverTextAt(d.y);
            sw.Stop();
            LastDrawMs = sw.Elapsed.TotalMilliseconds;
            if (repaint) LastRepaintMs = LastDrawMs;
            return true;
        }

        /// <summary>
        /// The classic letter column (setting): vanilla drew every letter; this draws the Dispatch button (unread count, click opens the
        /// drawer, right click marks everything read) right above them and moves lastTopYInt above it, so alerts stack on top and the
        /// drawer stays reachable. Called from the LettersOnGUI postfix.
        /// </summary>
        public static void DrawClassicButton(LetterStack stack, float baseY)
        {
            if (stack == null || Event.current == null) return;
            if (lastTopY == null) lastTopY = AccessTools.FieldRefAccess<LetterStack, float>("lastTopYInt");
            EnsureCache();
            float right = UI.screenWidth - RightMargin;
            float y = lastTopY(stack) - ButtonH;   // vanilla's top already holds its 12 px gap
            var br = new Rect(right - PillW, y, PillW, ButtonH);
            ButtonRect = br;
            DrawButton(br, Time.realtimeSinceStartup);
            y -= 6f;
            lastTopY(stack) = y;
            LastTop = y;
            LastBaseY = baseY;
            LastRailLeft = br.x;
            LastRailRect = br;
            LastPills = 0; LastLetters = stack.LettersListForReading.Count;
            LastLaneRect = LastLetters == 0 ? default : ClassicColumnRect(stack, br.yMax + 6f, baseY);   // the drawer keeps clear of vanilla's column too
            LastAbsorbRect = default;
            LastFrame = Time.frameCount;
        }

        static int classicLabelCount = -1, classicLabelFrame = -1000; static float classicLabelW, classicLabelScreen;

        /// <summary>The vanilla column in classic mode, widened to its widest label; measured only when the column or the screen changed, or once a second.</summary>
        static Rect ClassicColumnRect(LetterStack stack, float topY, float baseY)
        {
            var letters = stack.LettersListForReading;
            if (classicLabelCount != letters.Count || classicLabelScreen != UI.screenWidth || Time.frameCount - classicLabelFrame > 60)
            {
                classicLabelCount = letters.Count; classicLabelScreen = UI.screenWidth; classicLabelFrame = Time.frameCount;
                if (postLabel == null)
                {
                    try { postLabel = AccessTools.MethodDelegate<Func<Letter, string>>(AccessTools.Method(typeof(Letter), "PostProcessedLabel"), null, true); }
                    catch { postLabel = l => l.Label; }
                }
                float widest = 0f;
                var of = Text.Font; Text.Font = GameFont.Small;
                try
                {
                    for (int i = 0; i < letters.Count; i++)
                    {
                        string t; try { t = postLabel(letters[i]); } catch { t = letters[i]?.Label; }
                        if (!string.IsNullOrEmpty(t)) widest = Mathf.Max(widest, Text.CalcSize(t).x);
                    }
                }
                finally { Text.Font = of; }
                classicLabelW = widest;
            }
            float tileX = UI.screenWidth - 38f - RightMargin;
            float labelRight = Mathf.Min(tileX + 19f + classicLabelW / 2f, UI.screenWidth - 2f);
            float left = Mathf.Min(tileX, labelRight - classicLabelW - 7f);
            return new Rect(left, topY, UI.screenWidth - left, Mathf.Max(0f, baseY - topY));
        }

        // ------------------------------------------------------------------------------------------------------------ lane geometry
        static Func<Letter, string> postLabel;
        static int laneLabelVersion = int.MinValue, laneLabelCount = -1, laneLabelFrame = -1000; static float laneLabelW, laneLabelScreen;

        /// <summary>
        /// The lane's rect from its top tile down to <paramref name="baseY"/>, widened left to vanilla's widest text label
        /// (Letter.DrawButtonAt: the label is centred on the tile and clamped to screenWidth - 2, on a grey band 12 px wider).
        /// Label widths are measured only when the lane or the screen changed, or once a second (timeout counters), never per frame.
        /// </summary>
        static Rect LaneRect(float topY, float baseY)
        {
            float tileX = UI.screenWidth - 38f - RightMargin;
            if (laneLabelVersion != DispatchView.Version || laneLabelCount != drawn.Count || laneLabelScreen != UI.screenWidth || Time.frameCount - laneLabelFrame > 60)
            {
                laneLabelVersion = DispatchView.Version; laneLabelCount = drawn.Count; laneLabelScreen = UI.screenWidth; laneLabelFrame = Time.frameCount;
                if (postLabel == null)
                {
                    try { postLabel = AccessTools.MethodDelegate<Func<Letter, string>>(AccessTools.Method(typeof(Letter), "PostProcessedLabel"), null, true); }
                    catch { postLabel = l => l.Label; }
                }
                float widest = 0f;
                var of = Text.Font; Text.Font = GameFont.Small;
                try
                {
                    for (int i = 0; i < drawn.Count; i++)
                    {
                        string t; try { t = postLabel(drawn[i].letter); } catch { t = drawn[i].letter?.Label; }
                        if (!string.IsNullOrEmpty(t)) widest = Mathf.Max(widest, Text.CalcSize(t).x);
                    }
                }
                finally { Text.Font = of; }
                laneLabelW = widest;
            }
            float center = tileX + 19f;
            float labelRight = Mathf.Min(center + laneLabelW / 2f, UI.screenWidth - 2f);
            float left = Mathf.Min(tileX, labelRight - laneLabelW - 7f);
            return new Rect(left, topY, UI.screenWidth - left, Mathf.Max(0f, baseY - topY));
        }

        // ------------------------------------------------------------------------------------------------------------ middle click
        static string cycleCat; static int cycleIndex; static float cycleAt;
        static readonly List<DispatchItem> cycleItems = new List<DispatchItem>();

        /// <summary>Middle click on a pill: jumps the camera to the next target of the category's unread items (then of all its items).</summary>
        public static void CycleCamera(string category)
        {
            float now = Time.realtimeSinceStartup;
            if (category != cycleCat || now - cycleAt > 8f || cycleItems.Count == 0)
            {
                cycleCat = category; cycleIndex = 0; cycleItems.Clear();
                var items = DispatchView.Items(category);
                foreach (var it in items) if (!it.Read && it.Targets != null && it.Targets.IsValid) cycleItems.Add(it);
                if (cycleItems.Count == 0) foreach (var it in items) if (it.Targets != null && it.Targets.IsValid) cycleItems.Add(it);
            }
            cycleAt = now;
            if (cycleItems.Count == 0) { SoundDefOf.ClickReject.PlayOneShotOnCamera(); return; }
            var target = cycleItems[cycleIndex % cycleItems.Count];
            cycleIndex++;
            if (target.Targets == null || !target.Targets.IsValid) { cycleItems.Clear(); return; }
            DispatchView.Jump(target);
        }

        static void DrawToastBar(Rect tile, DispatchLaneEntry e, float toastSeconds)
        {
            float frac = Mathf.Clamp01(e.ToastRemaining / Mathf.Max(1f, toastSeconds));
            var c = e.Item != null ? DispatchStyle.TierColor(e.Item.Tier) : DispatchStyle.Normal;
            var bar = new Rect(tile.x + 2f, tile.yMax + 2f, tile.width - 4f, 2f);
            DispatchStyle.Box(bar, new Color(0f, 0f, 0f, 0.45f));
            DispatchStyle.Box(new Rect(bar.x, bar.y, bar.width * frac, bar.height), new Color(c.r, c.g, c.b, 0.85f));
        }

        static void DrawPill(Rect r, Pill p, float now)
        {
            var ev = Event.current;
            var t = p.Tile;
            bool over = Mouse.IsOver(r);
            float left = t.AttentionUntil - now;
            bool att = left > 0f;
            float f = att ? Mathf.Clamp01(1f - left / DispatchStore.AttentionSeconds) : 1f;
            var acc = DispatchStyle.TierColor(p.Best);
            if (ev.type == EventType.Repaint)
            {
                Rect d = r;
                float pulse = 0f;
                if (att)
                {
                    // 2 s: two glow pulses and a decaying scale bounce, anchored at the right edge (the rail's edge stays put)
                    float bounce = 1f + 0.16f * Mathf.Abs(Mathf.Sin(f * Mathf.PI * 3f)) * (1f - f);
                    d = new Rect(r.xMax - r.width * bounce, r.center.y - r.height * bounce / 2f, r.width * bounce, r.height * bounce);
                    pulse = 0.5f - 0.5f * Mathf.Cos(f * Mathf.PI * 4f);
                    DispatchStyle.GlowAround(d, new Color(acc.r, acc.g, acc.b, (0.30f + 0.50f * pulse) * (1f - 0.5f * f)), 12f);
                }
                DispatchStyle.Rounded(d, over ? DispatchStyle.PillBgHover : DispatchStyle.PillBg, d.height / 2f);
                if (att) DispatchStyle.Rounded(d, new Color(acc.r, acc.g, acc.b, 0.12f + 0.22f * pulse), d.height / 2f);
                float s = d.height / PillH;
                float iz = 18f * s;
                var ir = new Rect(d.x + 7f * s, d.center.y - iz / 2f, iz, iz);
                DispatchStyle.Icon(ir, t.Icon, t.Snoozed ? new Color(1f, 1f, 1f, 0.40f) : (att || over ? Color.white : new Color(0.92f, 0.92f, 0.94f)));
                if (t.Snoozed) DispatchStyle.Icon(new Rect(ir.xMax - 6f, ir.yMax - 9f, 11f, 11f), DispatchStyle.Snooze, DispatchStyle.TextDim);
                if (p.Count != null)
                {
                    float bh = 18f * s, bw = p.BadgeW * s;
                    var b = new Rect(d.xMax - 4f * s - bw, d.center.y - bh / 2f, bw, bh);
                    var bc = t.Snoozed ? DispatchStyle.Muted : acc;
                    if (att) bc = Color.Lerp(bc, Color.white, 0.25f * pulse);
                    DispatchStyle.Rounded(b, bc, bh / 2f);
                    DispatchStyle.Label(new Rect(b.x, b.y + 0.5f, b.width, b.height), p.Count, t.Snoozed ? Color.white : DispatchStyle.TierInk(p.Best), GameFont.Tiny, TextAnchor.MiddleCenter);
                }
            }
            if (over) Hover(t.Key, r);
            if (ev.type == EventType.MouseDown && over)
            {
                if (ev.button == 0) { CloseCard(); DispatchView.OpenDrawer(t.Key); SoundDefOf.Click.PlayOneShotOnCamera(); ev.Use(); }
                else if (ev.button == 1)
                {
                    if (ev.shift) { CloseCard(); CategoryMenu(t.Key); }
                    else { DispatchView.MarkRead(t.Key); SoundDefOf.Click.PlayOneShotOnCamera(); }
                    ev.Use();
                }
                else if (ev.button == 2) { CycleCamera(t.Key); ev.Use(); }
            }
        }

        static void DrawMore(Rect r, int more)
        {
            var ev = Event.current;
            bool over = Mouse.IsOver(r);
            if (more != moreFor) { moreFor = more; moreLabel = DispatchText.T("JBD.Rail.More", "+{0} more", more); }
            DispatchStyle.Rounded(r, over ? DispatchStyle.PillBgHover : new Color(0.09f, 0.10f, 0.11f, 0.55f), r.height / 2f);
            DispatchStyle.Label(r, moreLabel, over ? Color.white : DispatchStyle.TextDim, GameFont.Tiny, TextAnchor.MiddleCenter);
            if (over) TooltipHandler.TipRegion(r, DispatchText.T("JBD.UI.MoreTip", "More categories with news. Click: open the drawer."));
            if (ev.type == EventType.MouseDown && over && ev.button == 0) { DispatchView.OpenDrawer(null); ev.Use(); }
        }

        static void DrawButton(Rect r, float now)
        {
            var ev = Event.current;
            bool over = Mouse.IsOver(r);
            bool open = DispatchDrawer.IsShown;
            if (ev.type == EventType.Repaint)
            {
                var acc = DispatchStyle.Accent;
                DispatchStyle.Rounded(r, open ? new Color(acc.r * 0.35f, acc.g * 0.35f, acc.b * 0.35f, 0.92f) : over ? DispatchStyle.PillBgHover : new Color(0.09f, 0.10f, 0.11f, 0.88f), 8f);
                if (open) DispatchStyle.Box(new Rect(r.x + 8f, r.yMax - 2f, r.width - 16f, 2f), acc);
                var ir = new Rect(r.x + 6f, r.center.y - 10f, 20f, 20f);
                DispatchStyle.Icon(ir, DispatchView.Focus ? DispatchStyle.Focus : DispatchStyle.Logo, DispatchView.Focus ? acc : Color.white);
                if (totalUnread > 0)
                {
                    var c = DispatchStyle.TierColor(bestAll);
                    var label = DispatchStyle.Count(totalUnread);
                    DispatchStyle.Label(new Rect(r.x + 28f, r.y, r.width - 32f, r.height), label, Color.Lerp(c, Color.white, 0.35f), GameFont.Small, TextAnchor.MiddleCenter);
                }
                else DispatchStyle.Box(new Rect(r.x + 36f, r.center.y - 1f, 12f, 2f), new Color(1f, 1f, 1f, 0.25f));
            }
            if (over) TooltipHandler.TipRegion(r, buttonTip);
            if (ev.type == EventType.MouseDown && over)
            {
                if (ev.button == 0) { CloseCard(); DispatchView.OpenDrawer(null); SoundDefOf.Click.PlayOneShotOnCamera(); }
                else if (ev.button == 1) { DispatchView.MarkRead((string)null); SoundDefOf.Click.PlayOneShotOnCamera(); }
                ev.Use();
            }
        }

        // ============================================================================================================ hover card
        static string hoverCat;
        static float hoverSince, lastOver;
        static Rect hoverPill;
        static Rect cardRect;
        static int cardShownFrame = -10;
        static readonly Action cardFunc = DrawCardContents;
        /// <summary>Seconds the mouse rests on a pill before the card opens.</summary>
        public const float CardDelay = 0.18f;
        /// <summary>Seconds the card stays while the mouse travels from the pill to it.</summary>
        public const float CardGrace = 0.35f;

        /// <summary>The hover card is showing (requested in the last two frames).</summary>
        public static bool HoverCardOpen => Time.frameCount - cardShownFrame <= 2;
        /// <summary>The card's screen rect when it last showed.</summary>
        public static Rect HoverCardRect => cardRect;
        /// <summary>The category of the hover card (null when none).</summary>
        public static string HoverCategory => HoverCardOpen ? hoverCat : null;

        static void Hover(string category, Rect pill)
        {
            float now = Time.realtimeSinceStartup;
            if (hoverCat != category) { hoverCat = category; hoverSince = now; }
            hoverPill = pill;
            lastOver = now;
        }

        static void CloseCard() { hoverCat = null; cardShownFrame = -10; }

        static void HoverCardUpdate(float now)
        {
            if (hoverCat == null || Event.current.type != EventType.Repaint) return;
            if (now - lastOver > CardGrace || DispatchDrawer.IsShown) { hoverCat = null; return; }
            if (now - hoverSince < CardDelay) return;
            var rows = CardRows(hoverCat);
            // fewer rows on a short screen, so the card fits above the pinned lane
            float floor = LastLaneRect.height > 0f ? LastLaneRect.y - 8f : UI.screenHeight - 40f;
            cardMaxRows = Mathf.Clamp(Mathf.FloorToInt((floor - 8f - 66f) / CardRowH), 1, 5);
            float h = 40f + Mathf.Max(1, Mathf.Min(rows.Count, cardMaxRows)) * CardRowH + 26f;
            float w = 320f;
            float x = Mathf.Min(hoverPill.x, trayRect.width > 0f ? trayRect.x : hoverPill.x) - CardGap - w;
            // the card's header row lines up with its pill (a caret in the gap points at the pill); clamped into the screen
            float maxY = UI.screenHeight - h - 40f;
            if (LastLaneRect.height > 0f) maxY = Mathf.Min(maxY, LastLaneRect.y - 8f - h);   // never over the pinned lane's labels
            float y = Mathf.Clamp(hoverPill.center.y - CardHeaderH / 2f, 8f, Mathf.Max(8f, maxY));
            cardRect = new Rect(x, y, w, h);
            cardShownFrame = Time.frameCount;
            DrawCaret(cardRect.xMax, Mathf.Clamp(hoverPill.center.y, cardRect.y + 10f, cardRect.yMax - 10f));
            Find.WindowStack.ImmediateWindow(CardId, cardRect, WindowLayer.GameUI, cardFunc, true, false, 0.9f);
        }

        const float CardRowH = 38f, CardHeaderH = 40f, CardGap = 8f;
        static int cardMaxRows = 5;

        /// <summary>A small caret in the gap between the card and its pill (three steps, no texture).</summary>
        static void DrawCaret(float x, float cy)
        {
            var c = new Color(0.13f, 0.14f, 0.15f, 0.92f);
            for (int i = 0; i < 3; i++)
            {
                float hh = 7f - i * 2.5f;
                DispatchStyle.Box(new Rect(x + i * 2f, cy - hh, 2f, hh * 2f), c);
            }
        }
        static string cardRowsCat; static int cardRowsVersion = int.MinValue, cardRowsHour = -1;
        static readonly List<(DispatchItem item, string meta)> cardRows = new List<(DispatchItem, string)>();
        static string cardTitle = "", cardHint = "";

        static List<(DispatchItem item, string meta)> CardRows(string cat)
        {
            int v = DispatchView.Version, hour = (Find.TickManager?.TicksGame ?? 0) / 2500;
            if (cat == cardRowsCat && v == cardRowsVersion && hour == cardRowsHour) return cardRows;
            cardRowsCat = cat; cardRowsVersion = v; cardRowsHour = hour;
            cardRows.Clear();
            var items = DispatchView.Items(cat);
            int unread = 0;
            foreach (var it in items) if (!it.Read && it.CountsOnBadge) unread++;
            for (int i = 0; i < items.Count && cardRows.Count < 5; i++) cardRows.Add((items[i], DispatchUi.Meta(items[i])));
            var c = DispatchCategories.GetOrOther(cat);
            cardTitle = c.Label + (unread > 0 ? "  ·  " + DispatchText.T("JBD.UI.NUnread", "{0} unread", unread) : "");
            cardHint = DispatchText.T("JBD.UI.CardHint", "Right click: mark read · Shift + right click: menu");
            return cardRows;
        }

        static void DrawCardContents()
        {
            string cat = hoverCat;
            if (cat == null) return;
            var r = new Rect(0f, 0f, cardRect.width, cardRect.height);
            if (Mouse.IsOver(r)) lastOver = Time.realtimeSinceStartup;
            var c = DispatchCategories.GetOrOther(cat);
            var rows = CardRows(cat);
            // header
            DispatchStyle.Icon(new Rect(10f, 9f, 22f, 22f), c.Icon, Color.white);
            DispatchStyle.Label(new Rect(38f, 6f, r.width - 38f - 64f, 28f), DispatchStyle.Fit(cardTitle, r.width - 110f, GameFont.Small), Color.white, GameFont.Small, TextAnchor.MiddleLeft);
            if (DispatchStyle.IconButton(new Rect(r.width - 30f, 9f, 22f, 22f), DispatchStyle.Gear, DispatchStyle.TextDim, DispatchText.T("JBD.UI.GearTip", "Snooze, mute, settings")))
                CategoryMenu(cat);
            if (DispatchStyle.IconButton(new Rect(r.width - 58f, 9f, 22f, 22f), DispatchStyle.Logo, DispatchStyle.TextDim, DispatchText.T("JBD.UI.OpenDrawerTip", "Open in the drawer")))
            { string k = cat; CloseCard(); DispatchView.OpenDrawer(k); return; }
            DispatchStyle.Box(new Rect(8f, 38f, r.width - 16f, 1f), DispatchStyle.Line);
            float y = 40f;
            if (rows.Count == 0)
            {
                DispatchStyle.Label(new Rect(12f, y, r.width - 24f, CardRowH), DispatchText.T("JBD.Rail.Empty", "Nothing here. Enjoy it while it lasts."), DispatchStyle.TextDim, GameFont.Small, TextAnchor.MiddleLeft);
                y += CardRowH;
            }
            int shown = 0;
            foreach (var (it, meta) in rows)
            {
                if (shown++ >= cardMaxRows) break;
                var row = new Rect(4f, y, r.width - 8f, CardRowH);
                bool over = Mouse.IsOver(row);
                if (over) DispatchStyle.Rounded(row, DispatchStyle.RowHover, 4f);
                if (!it.Read) DispatchStyle.Box(new Rect(row.x + 2f, row.y + 7f, 3f, row.height - 14f), DispatchStyle.TierColor(it.Tier));
                // no icon per row: the header shows the category's icon once
                float tx = row.x + 12f, tw = row.width - 18f;
                string title = DispatchStyle.Fit(it.Label, tw, GameFont.Small);
                if (it.Read) DispatchStyle.Label(new Rect(tx, row.y + 1f, tw, 22f), title, DispatchStyle.TextDim, GameFont.Small, TextAnchor.MiddleLeft);
                else DispatchStyle.Strong(new Rect(tx, row.y + 1f, tw, 22f), title, Color.white, GameFont.Small, TextAnchor.MiddleLeft);
                DispatchStyle.Label(new Rect(tx, row.y + 20f, tw, 16f), meta, DispatchStyle.TextFaint, GameFont.Tiny, TextAnchor.MiddleLeft);
                if (over) TooltipHandler.TipRegion(row, DispatchText.T("JBD.UI.RowTip", "Click: jump there, or open it."));
                if (Widgets.ButtonInvisible(row))
                {
                    var item = it;
                    CloseCard();
                    if (item.Targets != null && item.Targets.IsValid) DispatchView.Jump(item); else DispatchView.OpenLetter(item);
                    return;
                }
                y += CardRowH;
            }
            DispatchStyle.Box(new Rect(8f, y + 2f, r.width - 16f, 1f), DispatchStyle.Line);
            DispatchStyle.Label(new Rect(10f, y + 4f, r.width - 20f, 20f), cardHint, DispatchStyle.TextFaint, GameFont.Tiny, TextAnchor.MiddleLeft);
            var hintR = new Rect(10f, y + 4f, r.width - 20f, 20f);
            if (Mouse.IsOver(hintR)) TooltipHandler.TipRegion(hintR, DispatchText.T("JBD.UI.MiddleClickHint", "Middle click: cycle the camera through its news"));
        }

        // ============================================================================================================ menus
        /// <summary>Hover text of a pill: the newest five items (plain text, for tooltips and logs).</summary>
        public static string Preview(string category)
        {
            var cat = DispatchCategories.GetOrOther(category);
            var items = DispatchView.Items(category);
            var lines = new List<string> { cat.Label };
            foreach (var it in items.Take(5))
                lines.Add((it.Read ? "  " : "• ") + it.Label + "  (" + DispatchUi.Meta(it) + ")");
            return string.Join("\n", lines);
        }

        /// <summary>Snooze / mute / settings menu of a category (shift + right click, or the gear on the hover card).</summary>
        public static void CategoryMenu(string category)
        {
            var opts = new List<FloatMenuOption>();
            if (DispatchView.IsSnoozed(category))
                opts.Add(new FloatMenuOption(DispatchText.T("JBD.Menu.Wake", "Wake up"), () => DispatchView.Snooze(category, 0), DispatchStyle.Snooze, Color.white));
            opts.Add(new FloatMenuOption(DispatchText.T("JBD.Menu.Snooze1h", "Snooze 1 hour"), () => DispatchView.Snooze(category, 2500), DispatchStyle.Snooze, Color.white));
            opts.Add(new FloatMenuOption(DispatchText.T("JBD.Menu.Snooze1d", "Snooze 1 day"), () => DispatchView.Snooze(category, 60000), DispatchStyle.Snooze, Color.white));
            opts.Add(new FloatMenuOption(DispatchText.T("JBD.Menu.SnoozeSession", "Snooze until restart"), () => DispatchView.Snooze(category, -1), DispatchStyle.Snooze, Color.white));
            var newest = DispatchView.Items(category).FirstOrDefault();
            if (newest != null)
            {
                if (newest.Floor <= DispatchTier.Important)
                    opts.Add(new FloatMenuOption(DispatchText.T("JBD.UI.MuteFloored", "Mute this kind: not possible, it can cost you a colonist"), null));
                else
                    opts.Add(new FloatMenuOption(DispatchText.T("JBD.Menu.MuteKind", "Mute this kind ({0})", newest.Label.Truncate(220f)), () =>
                    {
                        DispatchView.SetKindTier(newest, DispatchTier.Muted);
                        DispatchUndo.Show(DispatchText.T("JBD.UI.Undo.Muted", "{0}: muted now.", DispatchUi.KindLabel(newest)));
                    }, DispatchStyle.Bell, Color.white));
            }
            opts.Add(new FloatMenuOption(DispatchText.T("JBD.Menu.MarkAllRead", "Mark all read"), () => DispatchView.MarkRead(category)));
            opts.Add(new FloatMenuOption(DispatchText.T("JBD.Menu.Settings", "Category settings"), DispatchView.OpenSettings, DispatchStyle.Gear, Color.white));
            Find.WindowStack.Add(new FloatMenu(opts));
        }

        /// <summary>
        /// Called by <see cref="DispatchView.OpenDrawer"/> when no other drawer is registered: opens the drawer (the name stays from the
        /// core worker's placeholder, which was a float menu).
        /// </summary>
        public static void PlaceholderMenu(string category) => DispatchDrawer.Toggle(category);
    }
}
