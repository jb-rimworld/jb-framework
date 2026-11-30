// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace JBDispatch
{
    /// <summary>
    /// The drawer (contract 4.2), Dispatch's primary UI: about 360 px wide, docked directly left of the rail, non-pausing; Escape or a
    /// click outside closes it (setting). Header with chips (All, Unread, Important, categories), search, mark all read, focus, gear,
    /// full history. Cards newest first; a click expands one inline (full text, entries of a bundle, open/answer, jump, pin, unread);
    /// on hover a bell cycles the tier of the kind with an undo toast.
    /// </summary>
    public sealed class DispatchDrawer : Window
    {
        /// <summary>Filter "all items".</summary>
        public const string All = "*";
        /// <summary>Filter "unread items".</summary>
        public const string Unread = ":unread";
        /// <summary>Filter "Critical and Important".</summary>
        public const string ImportantOnly = ":important";
        /// <summary>Preferred width.</summary>
        public const float Width = 360f;

        string category;               // null = every category
        string status = All;           // All, Unread or ImportantOnly (combines with the category)

        /// <summary>
        /// The current filter: a category key when the drawer shows one category (the status chips then filter inside it), else
        /// <see cref="All"/>, <see cref="Unread"/> or <see cref="ImportantOnly"/>. Setting a category resets the status to All.
        /// </summary>
        public string Filter
        {
            get => category ?? status;
            set
            {
                if (string.IsNullOrEmpty(value) || value == All) { category = null; status = All; }
                else if (value == Unread || value == ImportantOnly) { category = null; status = value; }
                else { category = value; status = All; }
            }
        }
        /// <summary>The category the drawer shows, or null for all.</summary>
        public string Category => category;
        /// <summary>The status chip: <see cref="All"/>, <see cref="Unread"/> or <see cref="ImportantOnly"/>.</summary>
        public string Status { get => status; set => status = value == Unread || value == ImportantOnly ? value : All; }

        readonly QuickSearchWidget search = new QuickSearchWidget();
        /// <summary>Search text (label, source and text, case-insensitive). The field is a vanilla quick search: while it has focus, game hotkeys and camera keys stay quiet, and Escape leaves the field before it closes the drawer.</summary>
        public string Search { get => search.filter.Text ?? ""; set => search.filter.Text = value ?? ""; }
        /// <inheritdoc />
        public override QuickSearchWidget CommonSearchWidget => search;
        /// <summary>The search field has keyboard focus.</summary>
        public bool SearchFocused => search.CurrentlyFocused();
        /// <summary>Gives the search field keyboard focus (tests, and a click into it).</summary>
        public void FocusSearch() => search.Focus();
        readonly HashSet<int> expanded = new HashSet<int>();
        Vector2 scroll;
        static int closedFrame = -10; static string closedFilter;

        /// <summary>The open drawer, or null.</summary>
        public static DispatchDrawer Instance => Find.WindowStack?.WindowOfType<DispatchDrawer>();
        /// <summary>Is the drawer open?</summary>
        public static bool IsShown { get { try { return Find.WindowStack != null && Find.WindowStack.IsOpen<DispatchDrawer>(); } catch { return false; } } }

        /// <summary>A new drawer filtered to <paramref name="filter"/>.</summary>
        public DispatchDrawer(string filter)
        {
            Filter = string.IsNullOrEmpty(filter) ? All : filter;
            layer = WindowLayer.GameUI;
            forcePause = false;
            preventCameraMotion = false;
            absorbInputAroundWindow = false;
            closeOnClickedOutside = false;      // handled in Notify_ClickOutsideWindow (clicks on the rail must not close it)
            closeOnCancel = true;
            closeOnAccept = false;
            doCloseX = false;
            doCloseButton = false;
            draggable = false;
            resizeable = false;
            onlyOneOfTypeAllowed = true;
            focusWhenOpened = false;
            soundAppear = SoundDefOf.TabOpen;
            soundClose = SoundDefOf.TabClose;
            drawShadow = true;
        }

        /// <summary>
        /// Opens the drawer on <paramref name="category"/> (null = all); when it is already open on that filter it closes, when open on another
        /// filter it switches. This is what the rail's clicks call.
        /// </summary>
        public static void Toggle(string category)
        {
            string f = string.IsNullOrEmpty(category) ? All : category;
            var d = Instance;
            if (d != null)
            {
                if (d.Filter == f) { d.Close(); return; }
                d.Filter = f; d.scroll = Vector2.zero;
                return;
            }
            if (closedFrame >= Time.frameCount - 1 && closedFilter == f) return;   // the same click closed it a moment ago
            Find.WindowStack.Add(new DispatchDrawer(f));
        }

        /// <summary>Opens (or switches) the drawer without toggling.</summary>
        public static DispatchDrawer Open(string category)
        {
            string f = string.IsNullOrEmpty(category) ? All : category;
            var d = Instance;
            if (d == null) { d = new DispatchDrawer(f); Find.WindowStack.Add(d); }
            else d.Filter = f;
            return d;
        }

        /// <summary>Expands or collapses a card (tests and tutorials).</summary>
        public void SetExpanded(DispatchItem it, bool on) { if (it == null) return; if (on) expanded.Add(it.Id); else expanded.Remove(it.Id); }

        /// <inheritdoc />
        protected override float Margin => 0f;

        /// <inheritdoc />
        public override Vector2 InitialSize => DockRect().size;

        /// <summary>Gap the drawer keeps above the pinned lane (its tiles and their text labels).</summary>
        public const float LaneGap = 24f;
        /// <summary>The drawer ends above the pinned lane while it keeps at least this height; below that it moves left of the lane's labels.</summary>
        public const float MinHeight = 320f;

        /// <summary>
        /// Docked left of the rail, from near the top of the screen down to the top of the time controls; it never covers the pinned
        /// lane, its text labels or the vanilla alerts column: it ends <see cref="LaneGap"/> above the lane (or, on a short screen, moves
        /// left of the lane's widest label) and stays left of the alerts while any alert shows.
        /// </summary>
        public static Rect DockRect()
        {
            bool rail = DispatchRail.LastFrame >= 0;
            float right = (rail && DispatchRail.LastRailLeft > 0f ? DispatchRail.LastRailLeft : UI.screenWidth - DispatchRail.RightMargin - DispatchRail.PillW - 4f) - 10f;
            float bottom = rail && DispatchRail.LastBaseY > 200f ? DispatchRail.LastBaseY : UI.screenHeight - 200f;
            bottom = Mathf.Min(bottom, UI.screenHeight - 40f);
            float top = 10f;
            float alerts = 0f;
            try { alerts = Find.Alerts?.AlertsHeight ?? 0f; } catch { }
            if (alerts > 0f) right = Mathf.Min(right, UI.screenWidth - Alert.Width - 10f);
            var lane = rail ? DispatchRail.LastLaneRect : default;
            if (lane.height > 0f)
            {
                float above = lane.y - LaneGap;
                if (above - top >= MinHeight) bottom = Mathf.Min(bottom, above);
                else right = Mathf.Min(right, lane.x - 10f);
            }
            float w = Mathf.Min(Width, UI.screenWidth * 0.42f, right - 8f);
            return new Rect(right - w, top, w, Mathf.Max(200f, bottom - top));
        }

        /// <inheritdoc />
        protected override void SetInitialSizeAndPosition() { windowRect = DockRect(); }

        /// <inheritdoc />
        public override void Notify_ResolutionChanged() { windowRect = DockRect(); }

        /// <inheritdoc />
        public override void Notify_ClickOutsideWindow()
        {
            base.Notify_ClickOutsideWindow();
            if (!DispatchSettings.Current.drawerClosesOnClickOutside) return;
            var m = UI.MousePositionOnUIInverted;
            if (DispatchRail.LastRailRect.Contains(m) || DispatchRail.ButtonRect.Contains(m)) return;   // the rail switches the filter
            Close();
        }

        /// <inheritdoc />
        public override void PostClose() { base.PostClose(); closedFrame = Time.frameCount; closedFilter = Filter; }

        /// <summary>Last layout (for tests): header, chips, list, footer in window coordinates.</summary>
        public static Rect LastList, LastHeader;
        /// <summary>Number of cards in the last drawn list.</summary>
        public static int LastCards;

        // ============================================================================================================ cache
        int listVersion = int.MinValue; string listCat, listStatus, listSearch;
        readonly List<DispatchItem> list = new List<DispatchItem>();
        int countVersion = int.MinValue; string countCat;
        int nAll, nUnread, nImportant;
        /// <summary>The "Unread" chip's number in the last draw (inside the chosen category, if any).</summary>
        public int UnreadCount => nUnread;
        string chipAll, chipUnread, chipImportant;

        void Refresh()
        {
            int v = DispatchView.Version;
            if (v != countVersion || countCat != category)
            {
                countVersion = v; countCat = category;
                var items = DispatchView.Items(category);
                nAll = items.Count; nUnread = 0; nImportant = 0;
                foreach (var it in items)
                {
                    if (!it.Read) nUnread++;
                    if (it.Tier <= DispatchTier.Important) nImportant++;
                }
                chipAll = DispatchText.T("JBD.UI.ChipAll", "All") + " " + nAll;
                chipUnread = DispatchText.T("JBD.UI.ChipUnread", "Unread") + " " + nUnread;
                chipImportant = DispatchText.T("JBD.UI.ChipImportant", "Important") + " " + nImportant;
            }
            string sq = Search;
            if (v == listVersion && listCat == category && listStatus == status && listSearch == sq) return;
            listVersion = v; listCat = category; listStatus = status; listSearch = sq;
            list.Clear();
            string q = string.IsNullOrWhiteSpace(sq) ? null : sq.Trim();
            foreach (var it in DispatchView.Items(category))
            {
                if (status == Unread && it.Read) continue;
                if (status == ImportantOnly && it.Tier > DispatchTier.Important) continue;
                if (q != null && !Matches(it, q)) continue;
                list.Add(it);
            }
        }

        internal static bool Matches(DispatchItem it, string q)
        {
            if (it.Label.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if ((it.SourceName ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            string t; try { t = it.Text; } catch { t = null; }
            if (t != null && t.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (it.Children != null) foreach (var c in it.Children) if ((c.Label ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        // ============================================================================================================ draw
        const float Pad = 10f;
        const float CardH = 44f;
        const float TitleH = 30f, ChipRowY = Pad + 36f, ChipH = 26f, SearchY = ChipRowY + ChipH + 8f, SearchH = 26f;

        /// <summary>The search field's rect in window coordinates (the window draws the quick search widget there, before the contents).</summary>
        Rect SearchRect(float width)
        {
            float w = width - 2f * Pad;
            float mw = DispatchStyle.ButtonWidth(DispatchText.T("JBD.UI.MarkAllRead", "Mark all read"), GameFont.Tiny);
            float hw = DispatchStyle.ButtonWidth(DispatchText.T("JBD.UI.History", "History"), GameFont.Tiny);
            return new Rect(Pad, SearchY, w - mw - hw - 10f, SearchH);
        }

        /// <inheritdoc />
        protected override Rect QuickSearchWidgetRect(Rect winRect, Rect inRect) => SearchRect(winRect.width);

        /// <inheritdoc />
        public override void DoWindowContents(Rect inRect)
        {
            if (Current.ProgramState != ProgramState.Playing) { Close(false); return; }
            var dock = DockRect();
            if (Mathf.Abs(dock.x - windowRect.x) > 0.5f || Mathf.Abs(dock.y - windowRect.y) > 0.5f || Mathf.Abs(dock.width - windowRect.width) > 0.5f || Mathf.Abs(dock.height - windowRect.height) > 0.5f) windowRect = dock;
            Refresh();
            var acc = DispatchStyle.Accent;
            float w = inRect.width - 2f * Pad;
            float y = Pad;

            // ---- title row: logo, title (or the category chip when the drawer shows one category), focus, gear, close
            LastHeader = new Rect(Pad, y, w, TitleH);
            float bx = inRect.width - Pad - 24f;
            if (DispatchStyle.IconButton(new Rect(bx, y + 3f, 24f, 24f), DispatchStyle.Close, DispatchStyle.TextDim, DispatchText.T("JBD.UI.CloseTip", "Close (Escape)"))) { Close(); return; }
            bx -= 30f;
            if (DispatchStyle.IconButton(new Rect(bx, y + 3f, 24f, 24f), DispatchStyle.Gear, DispatchStyle.TextDim, DispatchText.T("JBD.UI.SettingsTip", "Settings"))) DispatchView.OpenSettings();
            bx -= 30f;
            bool focus = DispatchView.Focus;
            string ftip = focus
                ? (DispatchView.FocusAuto ? DispatchText.T("JBD.UI.FocusAutoTip", "Focus mode is on by itself: a major threat is on this map. Only Critical and Important get through.")
                                          : DispatchText.T("JBD.UI.FocusOnTip2", "Focus mode is on: only Critical and Important get through. Click: off."))
                : DispatchText.T("JBD.UI.FocusOffTip", "Focus mode: only Critical and Important get through, the rest waits quietly. Click: on.");
            if (focus) DispatchStyle.Rounded(new Rect(bx - 2f, y + 1f, 28f, 28f), new Color(acc.r, acc.g, acc.b, 0.25f), 6f);
            if (DispatchStyle.IconButton(new Rect(bx, y + 3f, 24f, 24f), DispatchStyle.Focus, focus ? acc : DispatchStyle.TextDim, ftip)) DispatchView.ToggleFocus();
            float titleRight = bx - 8f;
            DispatchStyle.Icon(new Rect(Pad, y + 3f, 24f, 24f), DispatchStyle.Logo, Color.white);
            var cat = category != null ? DispatchCategories.Get(category) : null;
            if (category != null)
            {
                // the active category as one removable chip (the rail filters by category; no chip rows here)
                string cl = cat?.Label ?? category;
                float maxW = titleRight - (Pad + 30f);
                float cw = Mathf.Min(maxW, DispatchStyle.ChipWidth(cat?.Icon, cl) + 22f);
                var cr = new Rect(Pad + 30f, y + 2f, cw, ChipH);
                DispatchStyle.Rounded(cr, new Color(acc.r, acc.g, acc.b, Mouse.IsOver(cr) ? 0.38f : 0.26f), ChipH / 2f);
                float ix = cr.x + 8f;
                if (cat?.Icon != null) { DispatchStyle.Icon(new Rect(ix, cr.y + 4f, 18f, 18f), cat.Icon, Color.white); ix += 22f; }
                DispatchStyle.Label(new Rect(ix, cr.y, cr.xMax - ix - 22f, ChipH), DispatchStyle.Fit(cl, cr.xMax - ix - 22f, GameFont.Small), Color.white, GameFont.Small, TextAnchor.MiddleLeft);
                DispatchStyle.Icon(new Rect(cr.xMax - 20f, cr.y + 6f, 14f, 14f), DispatchStyle.Close, Color.white);
                if (Mouse.IsOver(cr)) TooltipHandler.TipRegion(cr, DispatchText.T("JBD.UI.ClearCategoryTip", "Showing only {0}. Click: show every category.", cl));
                if (Widgets.ButtonInvisible(cr)) { category = null; scroll = Vector2.zero; SoundDefOf.Click.PlayOneShotOnCamera(); }
            }
            else DispatchStyle.Label(new Rect(Pad + 30f, y, titleRight - Pad - 30f, TitleH), DispatchText.T("JBD.UI.Title", "Dispatch"), Color.white, GameFont.Medium, TextAnchor.MiddleLeft);

            // ---- one status row: All, Unread, Important (inside the category, if one is chosen)
            y = ChipRowY;
            float x = Pad;
            foreach (var (key, label) in new[] { (All, chipAll), (Unread, chipUnread), (ImportantOnly, chipImportant) })
            {
                float cw = DispatchStyle.ChipWidth(null, label);
                if (DispatchStyle.Chip(new Rect(x, y, cw, ChipH), null, label, status == key, null)) { status = key; scroll = Vector2.zero; }
                x += cw + 5f;
            }

            // ---- search (drawn by the window as a vanilla quick search) + mark all read + history
            var sr = SearchRect(inRect.width);
            y = sr.y;
            if (string.IsNullOrEmpty(Search) && !search.CurrentlyFocused() && Event.current.type == EventType.Repaint)
                DispatchStyle.Label(new Rect(sr.x + 30f, sr.y, sr.width - 34f, sr.height), DispatchText.T("JBD.UI.Search", "Search…"), DispatchStyle.TextFaint, GameFont.Small, TextAnchor.MiddleLeft);
            string mark = DispatchText.T("JBD.UI.MarkAllRead", "Mark all read");
            string hist = DispatchText.T("JBD.UI.History", "History");
            float mw = DispatchStyle.ButtonWidth(mark, GameFont.Tiny), hw = DispatchStyle.ButtonWidth(hist, GameFont.Tiny);
            if (DispatchStyle.Button(new Rect(sr.xMax + 5f, y, mw, SearchH), mark, GameFont.Tiny))
            {
                DispatchView.MarkRead(category);
                SoundDefOf.Click.PlayOneShotOnCamera();
            }
            var hr = new Rect(sr.xMax + 10f + mw, y, hw, SearchH);
            if (DispatchStyle.Button(hr, hist, GameFont.Tiny)) DispatchHistoryWindow.Open(category);
            if (Mouse.IsOver(hr)) TooltipHandler.TipRegion(hr, DispatchText.T("JBD.UI.HistoryTip", "Full history (big window with filters)"));
            y += SearchH + 6f;
            DispatchStyle.Box(new Rect(Pad, y, w, 1f), DispatchStyle.Line);
            y += 4f;

            // ---- footer: undo toast or focus line
            float footer = 0f;
            bool toast = DispatchUndo.Active;
            if (toast) footer = 40f;
            else if (focus && DispatchStore.FocusNewCount > 0) footer = 28f;
            var listRect = new Rect(Pad - 4f, y, w + 8f, inRect.height - y - Pad - footer);
            LastList = listRect;
            DrawList(listRect);
            if (toast) DispatchUndo.Draw(new Rect(Pad, inRect.height - Pad - 36f, w, 36f));
            else if (footer > 0f)
                DispatchStyle.Label(new Rect(Pad, inRect.height - Pad - 24f, w, 24f), DispatchText.T("JBD.UI.FocusWaiting", "Focus mode: {0} new wait quietly.", DispatchStore.FocusNewCount), acc, GameFont.Tiny, TextAnchor.MiddleLeft);
        }

        readonly Dictionary<int, (float w, int v, float h)> heights = new Dictionary<int, (float, int, float)>();

        float HeightOf(DispatchItem it, float w)
        {
            if (!expanded.Contains(it.Id)) return CardH;
            int v = DispatchView.Version;
            if (heights.TryGetValue(it.Id, out var c) && Mathf.Abs(c.w - w) < 0.5f && c.v == v) return c.h;
            float h = CardH;
            string body = DispatchUi.Body(it);
            if (body.Length > 0)
            {
                var of = Text.Font; Text.Font = GameFont.Small;
                h += Text.CalcHeight(body, w - 24f) + 6f;
                Text.Font = of;
            }
            if (it.Children != null && it.Children.Count > 1) h += 6f + it.Children.Count * 22f;
            h += 36f;
            heights[it.Id] = (w, v, h);
            return h;
        }

        void DrawList(Rect outR)
        {
            float vw = outR.width - 16f;
            float total = 0f;
            for (int i = 0; i < list.Count; i++) total += HeightOf(list[i], vw) + 4f;
            LastCards = list.Count;
            if (list.Count == 0)
            {
                float cy = outR.y + Mathf.Min(80f, outR.height / 4f);
                DispatchStyle.Icon(new Rect(outR.center.x - 24f, cy, 48f, 48f), DispatchStyle.Logo, new Color(1f, 1f, 1f, 0.18f));
                string e = string.IsNullOrWhiteSpace(Search) ? DispatchText.T("JBD.Rail.Empty", "Nothing here. Enjoy it while it lasts.") : DispatchText.T("JBD.UI.NoMatch", "Nothing matches \"{0}\".", Search.Trim());
                var of = Text.Font; var oa = Text.Anchor; Text.Font = GameFont.Small; Text.Anchor = TextAnchor.UpperCenter;
                GUI.color = DispatchStyle.TextDim;
                Widgets.Label(new Rect(outR.x + 20f, cy + 58f, outR.width - 40f, 60f), e);
                GUI.color = Color.white; Text.Font = of; Text.Anchor = oa;
                return;
            }
            var view = new Rect(0f, 0f, vw, total);
            Widgets.BeginScrollView(outR, ref scroll, view);
            float y = 0f;
            float top = scroll.y - 10f, bottom = scroll.y + outR.height + 10f;
            try
            {
                for (int i = 0; i < list.Count; i++)
                {
                    var it = list[i];
                    float h = HeightOf(it, vw);
                    if (y + h >= top && y <= bottom) DrawCard(new Rect(0f, y, vw, h), it);
                    y += h + 4f;
                }
            }
            finally { Widgets.EndScrollView(); }
        }

        void DrawCard(Rect r, DispatchItem it)
        {
            bool open = expanded.Contains(it.Id);
            bool over = Mouse.IsOver(r);
            var tc = DispatchStyle.TierColor(it.Tier);
            DispatchStyle.Rounded(r, open ? new Color(1f, 1f, 1f, 0.075f) : over ? new Color(1f, 1f, 1f, 0.06f) : new Color(1f, 1f, 1f, 0.03f), 5f);
            if (!it.Read) DispatchStyle.Rounded(new Rect(r.x, r.y + 4f, 3f, r.height - 8f), tc, 1.5f);
            var head = new Rect(r.x, r.y, r.width, CardH);
            // icon with a tier mark
            var ir = new Rect(r.x + 10f, r.y + 11f, 22f, 22f);
            DispatchStyle.Icon(ir, it.Icon, it.Read ? DispatchStyle.TextDim : Color.white);
            if (it.Tier <= DispatchTier.Important) DispatchStyle.Dot(new Rect(ir.xMax - 6f, ir.y - 2f, 9f, 9f), it.Tier);
            // buttons on the right: [bell (hover)] [jump] [x]
            float bx = r.xMax - 26f;
            bool canJump = it.Targets != null && it.Targets.IsValid;
            bool hit = false;
            if (DispatchStyle.IconButton(new Rect(bx, r.y + 12f, 20f, 20f), DispatchStyle.Close, DispatchStyle.TextFaint, DispatchText.T("JBD.UI.DismissTip", "Dismiss (the vanilla History keeps letters)")))
            { DispatchView.Dismiss(it); hit = true; }
            bx -= 24f;
            if (canJump)
            {
                if (DispatchStyle.IconButton(new Rect(bx, r.y + 12f, 20f, 20f), DispatchStyle.Jump, DispatchStyle.TextDim, DispatchText.T("JBD.UI.JumpTip", "Jump there")))
                { DispatchUi.Jump(it, this); hit = true; }
                bx -= 24f;
            }
            if (over || open)
            {
                if (DispatchStyle.IconButton(new Rect(bx, r.y + 12f, 20f, 20f), DispatchStyle.Bell, DispatchStyle.TierColor(it.Tier), DispatchUi.BellTip(it)))
                { DispatchUi.Bell(it); hit = true; }
                bx -= 24f;
            }
            if (it.Pinned) { DispatchStyle.Icon(new Rect(bx + 2f, r.y + 14f, 16f, 16f), DispatchStyle.Pin, DispatchStyle.Accent); bx -= 20f; }
            float tx = ir.xMax + 9f, tw = bx - tx + 2f;
            string title = DispatchStyle.Fit(it.Label, tw, GameFont.Small);
            if (it.Read) DispatchStyle.Label(new Rect(tx, r.y + 4f, tw, 22f), title, new Color(0.84f, 0.84f, 0.86f), GameFont.Small, TextAnchor.MiddleLeft);
            else DispatchStyle.Strong(new Rect(tx, r.y + 4f, tw, 22f), title, Color.white, GameFont.Small, TextAnchor.MiddleLeft);
            DispatchStyle.Label(new Rect(tx, r.y + 24f, tw, 16f), DispatchUi.Meta(it), DispatchStyle.TextFaint, GameFont.Tiny, TextAnchor.MiddleLeft);
            if (!hit && Widgets.ButtonInvisible(head, false))
            {
                if (open) expanded.Remove(it.Id); else { expanded.Add(it.Id); if (!it.Read) DispatchView.MarkRead(it); }
                SoundDefOf.Click.PlayOneShotOnCamera();
            }
            if (over && !open) TooltipHandler.TipRegion(head, DispatchText.T("JBD.UI.CardTip", "Click: details. Bell: how loud this kind is."));
            if (!open) return;

            // ---- expanded part
            float y = r.y + CardH;
            float w = r.width - 24f;
            string body = DispatchUi.Body(it);
            if (body.Length > 0)
            {
                float h = DispatchStyle.Paragraph(r.x + 12f, y, w, body, new Color(0.88f, 0.88f, 0.90f), GameFont.Small);
                y += h + 6f;
            }
            if (it.Children != null && it.Children.Count > 1)
            {
                DispatchStyle.Box(new Rect(r.x + 12f, y + 2f, w, 1f), DispatchStyle.Line);
                y += 6f;
                string prefix = DispatchUi.CommonPrefix(it.Children);
                bool times = DispatchUi.ChildTimesDiffer(it);
                float lx = times ? 74f : 4f;
                for (int i = it.Children.Count - 1; i >= 0; i--)
                {
                    var c = it.Children[i];
                    var row = new Rect(r.x + 12f, y, w, 22f);
                    if (Mouse.IsOver(row)) DispatchStyle.Box(row, DispatchStyle.RowHover);
                    if (times) DispatchStyle.Label(new Rect(row.x + 2f, row.y, 70f, 22f), DispatchText.Ago(c.Tick), DispatchStyle.TextFaint, GameFont.Tiny, TextAnchor.MiddleLeft);
                    bool cj = c.Targets != null && c.Targets.IsValid;
                    float lw = row.width - lx - (cj ? 24f : 0f);
                    string cl = DispatchUi.ChildLabel(c, prefix);
                    string fit = DispatchStyle.Fit(cl, lw - 4f, GameFont.Small);
                    DispatchStyle.Label(new Rect(row.x + lx, row.y, lw, 22f), fit, DispatchStyle.TextDim, GameFont.Small, TextAnchor.MiddleLeft);
                    if (!ReferenceEquals(fit, cl) && fit != cl && Mouse.IsOver(row)) TooltipHandler.TipRegion(row, c.Label);
                    if (cj && DispatchStyle.IconButton(new Rect(row.xMax - 20f, row.y + 3f, 16f, 16f), DispatchStyle.Jump, DispatchStyle.TextFaint, DispatchText.T("JBD.UI.JumpTip", "Jump there")))
                    {
                        Map before = Find.CurrentMap; bool world = RimWorld.Planet.WorldRendererUtility.WorldSelected;
                        CameraJumper.TryJumpAndSelect(c.Targets.PrimaryTarget);
                        if ((Find.CurrentMap != before || RimWorld.Planet.WorldRendererUtility.WorldSelected != world) && DispatchSettings.Current.drawerClosesOnJump) Close(false);
                    }
                    y += 22f;
                }
            }
            // action row
            float ax = r.x + 12f, ay = r.yMax - 32f, bh = 24f;
            string ol = DispatchUi.OpenLabel(it);
            bool answer = DispatchUi.NeedsAnswer(it);
            float ow = DispatchStyle.ButtonWidth(ol, GameFont.Tiny);
            if (answer) DispatchStyle.Rounded(new Rect(ax - 2f, ay - 2f, ow + 4f, bh + 4f), new Color(DispatchStyle.Important.r, DispatchStyle.Important.g, DispatchStyle.Important.b, 0.55f), 4f);
            if (DispatchStyle.Button(new Rect(ax, ay, ow, bh), ol, GameFont.Tiny)) DispatchUi.Open(it);
            ax += ow + 6f;
            if (canJump)
            {
                string jl = DispatchText.T("JBD.UI.Jump", "Jump");
                float jw = DispatchStyle.ButtonWidth(jl, GameFont.Tiny);
                if (DispatchStyle.Button(new Rect(ax, ay, jw, bh), jl, GameFont.Tiny)) DispatchUi.Jump(it, this);
                ax += jw + 6f;
            }
            string pl = it.Pinned ? DispatchText.T("JBD.UI.Unpin", "Unpin") : DispatchText.T("JBD.UI.Pin", "Pin");
            float pw = DispatchStyle.ButtonWidth(pl, GameFont.Tiny);
            if (DispatchStyle.Button(new Rect(ax, ay, pw, bh), pl, GameFont.Tiny)) DispatchView.Pin(it, !it.Pinned);
            if (Mouse.IsOver(new Rect(ax, ay, pw, bh))) TooltipHandler.TipRegion(new Rect(ax, ay, pw, bh), DispatchText.T("JBD.UI.PinTip", "Pinned items stay in the vanilla History (Archive) for good."));
            ax += pw + 6f;
            string ul = DispatchText.T("JBD.UI.MarkUnread", "Mark unread");
            float uw = DispatchStyle.ButtonWidth(ul, GameFont.Tiny);
            if (ax + uw <= r.xMax - 8f && DispatchStyle.Button(new Rect(ax, ay, uw, bh), ul, GameFont.Tiny)) { DispatchView.MarkRead(it, false); expanded.Remove(it.Id); }
        }
    }
}
