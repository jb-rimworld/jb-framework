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

        /// <summary>The current filter: <see cref="All"/>, <see cref="Unread"/>, <see cref="ImportantOnly"/> or a category key.</summary>
        public string Filter = All;
        /// <summary>Search text (label and text, case-insensitive).</summary>
        public string Search = "";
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

        /// <summary>Docked left of the rail, from near the top of the screen down to the top of the time controls.</summary>
        public static Rect DockRect()
        {
            float w = Mathf.Min(Width, UI.screenWidth * 0.42f);
            float right = (DispatchRail.LastFrame >= 0 && DispatchRail.LastRailLeft > 0f ? DispatchRail.LastRailLeft : UI.screenWidth - DispatchRail.RightMargin - DispatchRail.PillW - 4f) - 10f;
            float bottom = DispatchRail.LastFrame >= 0 && DispatchRail.LastBaseY > 200f ? DispatchRail.LastBaseY : UI.screenHeight - 200f;
            bottom = Mathf.Min(bottom, UI.screenHeight - 40f);
            float top = 10f;
            return new Rect(right - w, top, w, Mathf.Max(240f, bottom - top));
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
        int listVersion = int.MinValue; string listFilter, listSearch;
        readonly List<DispatchItem> list = new List<DispatchItem>();
        readonly List<(string key, Texture2D icon, string label, int n)> chips = new List<(string, Texture2D, string, int)>();
        int chipsVersion = int.MinValue;
        int nAll, nUnread, nImportant;

        void Refresh()
        {
            int v = DispatchView.Version;
            if (v != chipsVersion)
            {
                chipsVersion = v;
                var items = DispatchView.Items(null);
                nAll = items.Count; nUnread = 0; nImportant = 0;
                var perCat = new Dictionary<string, int>();
                var unreadCat = new Dictionary<string, int>();
                foreach (var it in items)
                {
                    if (!it.Read) nUnread++;
                    if (it.Tier <= DispatchTier.Important) nImportant++;
                    perCat[it.Category] = (perCat.TryGetValue(it.Category, out int a) ? a : 0) + 1;
                    if (!it.Read) unreadCat[it.Category] = (unreadCat.TryGetValue(it.Category, out int b) ? b : 0) + 1;
                }
                chips.Clear();
                foreach (var c in DispatchCategories.All)
                    if (perCat.ContainsKey(c.Key) || c.Key == Filter)
                        chips.Add((c.Key, c.Icon, unreadCat.TryGetValue(c.Key, out int u) && u > 0 ? DispatchStyle.Count(u) : null, u));
            }
            if (v == listVersion && listFilter == Filter && listSearch == Search) return;
            listVersion = v; listFilter = Filter; listSearch = Search;
            list.Clear();
            string q = string.IsNullOrWhiteSpace(Search) ? null : Search.Trim();
            foreach (var it in DispatchView.Items(Filter == All || Filter == Unread || Filter == ImportantOnly ? null : Filter))
            {
                if (Filter == Unread && it.Read) continue;
                if (Filter == ImportantOnly && it.Tier > DispatchTier.Important) continue;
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

        /// <inheritdoc />
        public override void DoWindowContents(Rect inRect)
        {
            if (Current.ProgramState != ProgramState.Playing) { Close(false); return; }
            var dock = DockRect();
            if (Mathf.Abs(dock.x - windowRect.x) > 0.5f || Mathf.Abs(dock.height - windowRect.height) > 0.5f) windowRect = dock;
            Refresh();
            var acc = DispatchStyle.Accent;
            float w = inRect.width - 2f * Pad;
            float y = Pad;

            // ---- title row
            LastHeader = new Rect(Pad, y, w, 30f);
            DispatchStyle.Icon(new Rect(Pad, y + 3f, 24f, 24f), DispatchStyle.Logo, Color.white);
            string title = DispatchText.T("JBD.UI.Title", "Dispatch");
            DispatchStyle.Label(new Rect(Pad + 30f, y, 160f, 30f), title, Color.white, GameFont.Medium, TextAnchor.MiddleLeft);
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
            bx -= 30f;
            y += 36f;

            // ---- chips (wrap)
            y = DrawChips(y, w);

            // ---- search + mark all read
            string mark = DispatchText.T("JBD.UI.MarkAllRead", "Mark all read");
            string hist = DispatchText.T("JBD.UI.History", "History");
            float mw = DispatchStyle.ButtonWidth(mark, GameFont.Tiny), hw = DispatchStyle.ButtonWidth(hist, GameFont.Tiny);
            var sr = new Rect(Pad, y, w - mw - hw - 10f, 26f);
            Search = SearchField(sr, Search);
            if (DispatchStyle.Button(new Rect(sr.xMax + 5f, y, mw, 26f), mark, GameFont.Tiny))
            {
                DispatchView.MarkRead(Filter == All || Filter == Unread || Filter == ImportantOnly ? null : Filter);
                SoundDefOf.Click.PlayOneShotOnCamera();
            }
            var hr = new Rect(sr.xMax + 10f + mw, y, hw, 26f);
            if (DispatchStyle.Button(hr, hist, GameFont.Tiny))
                DispatchHistoryWindow.Open(Filter == All || Filter == Unread || Filter == ImportantOnly ? null : Filter);
            if (Mouse.IsOver(hr)) TooltipHandler.TipRegion(hr, DispatchText.T("JBD.UI.HistoryTip", "Full history (big window with filters)"));
            y += 32f;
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

        float DrawChips(float y, float w)
        {
            float x = Pad, h = 26f, gap = 5f;
            void Place(float cw) { if (x + cw > Pad + w + 0.5f && x > Pad) { x = Pad; y += h + gap; } }
            string a = DispatchText.T("JBD.UI.ChipAll", "All") + " " + nAll;
            string u = DispatchText.T("JBD.UI.ChipUnread", "Unread") + " " + nUnread;
            string im = DispatchText.T("JBD.UI.ChipImportant", "Important") + " " + nImportant;
            foreach (var (key, label) in new[] { (All, a), (Unread, u), (ImportantOnly, im) })
            {
                float cw = DispatchStyle.ChipWidth(null, label);
                Place(cw);
                if (DispatchStyle.Chip(new Rect(x, y, cw, h), null, label, Filter == key, null)) { Filter = key; scroll = Vector2.zero; }
                x += cw + gap;
            }
            foreach (var c in chips)
            {
                float cw = DispatchStyle.ChipWidth(c.icon, c.label);
                Place(cw);
                var cat = DispatchCategories.Get(c.key);
                if (DispatchStyle.Chip(new Rect(x, y, cw, h), c.icon, c.label, Filter == c.key, cat?.Label + (c.n > 0 ? ": " + DispatchText.T("JBD.UI.NUnread", "{0} unread", c.n) : "")))
                { Filter = Filter == c.key ? All : c.key; scroll = Vector2.zero; }
                x += cw + gap;
            }
            return y + h + 8f;
        }

        internal static string SearchField(Rect r, string value)
        {
            DispatchStyle.Rounded(r, new Color(0f, 0f, 0f, 0.35f), 5f);
            var ir = new Rect(r.x + 4f, r.y, r.width - 4f, r.height);
            string nv = Widgets.TextField(ir, value ?? "");
            if (string.IsNullOrEmpty(nv) && Event.current.type == EventType.Repaint)
                DispatchStyle.Label(new Rect(ir.x + 6f, r.y, ir.width - 30f, r.height), DispatchText.T("JBD.UI.Search", "Search…"), DispatchStyle.TextFaint, GameFont.Small, TextAnchor.MiddleLeft);
            if (!string.IsNullOrEmpty(nv))
            {
                if (DispatchStyle.IconButton(new Rect(r.xMax - 22f, r.y + (r.height - 16f) / 2f, 16f, 16f), DispatchStyle.Close, DispatchStyle.TextFaint, null)) nv = "";
            }
            return nv;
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
                for (int i = it.Children.Count - 1; i >= 0; i--)
                {
                    var c = it.Children[i];
                    var row = new Rect(r.x + 12f, y, w, 22f);
                    if (Mouse.IsOver(row)) DispatchStyle.Box(row, DispatchStyle.RowHover);
                    DispatchStyle.Label(new Rect(row.x + 2f, row.y, 70f, 22f), DispatchText.Ago(c.Tick), DispatchStyle.TextFaint, GameFont.Tiny, TextAnchor.MiddleLeft);
                    bool cj = c.Targets != null && c.Targets.IsValid;
                    DispatchStyle.Label(new Rect(row.x + 74f, row.y, row.width - 74f - (cj ? 24f : 0f), 22f), DispatchStyle.Fit(c.Label, row.width - 78f - (cj ? 24f : 0f), GameFont.Small), DispatchStyle.TextDim, GameFont.Small, TextAnchor.MiddleLeft);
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
