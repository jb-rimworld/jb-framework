// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace JBDispatch
{
    /// <summary>
    /// The full history window (contract 4.3): non-pausing, resizable, three panes: sidebar (All, Unread, categories, a "Mods" group per
    /// source mod), list and detail. Filters: unread, tier, mod (sidebar) and text.
    /// </summary>
    public sealed class DispatchHistoryWindow : Window
    {
        /// <summary>Sidebar selection: null = all, ":unread", a category key, or "mod:&lt;packageId&gt;".</summary>
        public string Selection;
        readonly QuickSearchWidget search = new QuickSearchWidget();
        /// <summary>Text filter. The field is a vanilla quick search: while it has focus, game hotkeys and camera keys stay quiet, and Escape leaves the field before it closes the window.</summary>
        public string Search { get => search.filter.Text ?? ""; set => search.filter.Text = value ?? ""; }
        /// <inheritdoc />
        public override QuickSearchWidget CommonSearchWidget => search;
        /// <summary>The search field has keyboard focus.</summary>
        public bool SearchFocused => search.CurrentlyFocused();
        /// <summary>Gives the search field keyboard focus.</summary>
        public void FocusSearch() => search.Focus();
        /// <summary>Only unread items.</summary>
        public bool UnreadOnly;
        /// <summary>Tier filter: -1 = all, else the highest tier number shown (0 = Critical only, 1 = Important and louder …).</summary>
        public int TierMax = -1;
        /// <summary>The item shown in the detail pane.</summary>
        public DispatchItem Selected;
        Vector2 sideScroll, listScroll, detailScroll;

        /// <summary>A history window on <paramref name="category"/> (null = all).</summary>
        public DispatchHistoryWindow(string category)
        {
            Selection = category;
            forcePause = false;
            preventCameraMotion = false;
            absorbInputAroundWindow = false;
            closeOnClickedOutside = false;
            closeOnCancel = true;
            doCloseX = false;   // our own close button sits in the header row
            doCloseButton = false;
            draggable = true;
            resizeable = true;
            onlyOneOfTypeAllowed = true;
            soundAppear = SoundDefOf.TabOpen;
            soundClose = SoundDefOf.TabClose;
            optionalTitle = null;
        }

        /// <summary>Opens the window (or brings the open one to <paramref name="category"/>).</summary>
        public static DispatchHistoryWindow Open(string category)
        {
            var w = Find.WindowStack.WindowOfType<DispatchHistoryWindow>();
            if (w == null) { w = new DispatchHistoryWindow(category); Find.WindowStack.Add(w); }
            else { w.Selection = category; Find.WindowStack.Notify_ClickedInsideWindow(w); }
            return w;
        }

        /// <inheritdoc />
        public override Vector2 InitialSize => new Vector2(Mathf.Min(1060f, UI.screenWidth - 60f), Mathf.Min(700f, UI.screenHeight - 80f));

        /// <inheritdoc />
        protected override float Margin => 14f;

        /// <summary>Panes of the last draw (window coordinates), for tests.</summary>
        public Rect LastSide, LastList, LastDetail, LastFilters;

        // ============================================================================================================ header layout
        const float CloseW = 26f;
        struct Head { public Rect Close, Tier, Unread, Search; public string TierLabel, UnreadLabel; }

        Head Layout(float width)
        {
            var h = new Head();
            h.Close = new Rect(width - CloseW, 3f, CloseW, CloseW);
            float fx = h.Close.x - 10f;
            h.TierLabel = TierMax < 0 ? DispatchText.T("JBD.UI.AllTiers", "All tiers") : DispatchText.T("JBD.UI.TierAndLouder", "{0} and louder", DispatchText.Tier((DispatchTier)TierMax));
            float tw = Mathf.Max(130f, DispatchStyle.ButtonWidth(h.TierLabel, GameFont.Small));
            fx -= tw;
            h.Tier = new Rect(fx, 2f, tw, 28f);
            fx -= 8f;
            h.UnreadLabel = DispatchText.T("JBD.UI.UnreadOnly", "Unread only");
            float uw = DispatchStyle.ButtonWidth(h.UnreadLabel, GameFont.Small) + 16f;
            fx -= uw;
            h.Unread = new Rect(fx, 4f, uw, 24f);
            fx -= 10f;
            float sw = Mathf.Clamp(fx - 310f, 120f, 260f);
            fx -= sw;
            h.Search = new Rect(fx, 4f, sw, 24f);
            return h;
        }

        /// <inheritdoc />
        protected override Rect QuickSearchWidgetRect(Rect winRect, Rect inRect)
        {
            var r = Layout(inRect.width).Search;
            return new Rect(inRect.x + r.x, inRect.y + r.y, r.width, r.height);
        }

        // ============================================================================================================ cache
        int cacheVersion = int.MinValue; string cSel, cSearch; bool cUnread; int cTier;
        readonly List<DispatchItem> list = new List<DispatchItem>();
        int sideVersion = int.MinValue;
        readonly List<(string key, Texture2D icon, string label, int n, int unread, bool header)> side = new List<(string, Texture2D, string, int, int, bool)>();

        void Refresh()
        {
            int v = DispatchView.Version;
            if (v != sideVersion)
            {
                sideVersion = v;
                side.Clear();
                var all = DispatchView.Items(null);
                int unread = all.Count(i => !i.Read);
                side.Add((null, DispatchStyle.Logo, DispatchText.T("JBD.UI.ChipAll", "All"), all.Count, unread, false));
                side.Add((DispatchDrawer.Unread, null, DispatchText.T("JBD.UI.ChipUnread", "Unread"), unread, unread, false));
                side.Add(("#cats", null, DispatchText.T("JBD.UI.Categories", "Categories"), 0, 0, true));
                foreach (var c in DispatchCategories.All)
                {
                    int n = 0, u = 0;
                    foreach (var it in all) if (it.Category == c.Key) { n++; if (!it.Read) u++; }
                    if (n > 0 || c.Key == Selection) side.Add((c.Key, c.Icon, c.Label, n, u, false));
                }
                var mods = all.Where(i => i.Source != null && i.Source != DispatchClassifier.Vanilla && i.Source != "unknown")
                    .GroupBy(i => i.Source).Select(g => (g.Key, g.First().SourceName ?? g.Key, g.Count(), g.Count(i => !i.Read))).OrderBy(x => x.Item2).ToList();
                if (mods.Count > 0)
                {
                    side.Add(("#mods", null, DispatchText.T("JBD.UI.Mods", "Mods"), 0, 0, true));
                    var modIcon = DispatchCategories.Get("mods")?.Icon;
                    foreach (var m in mods) side.Add(("mod:" + m.Item1, modIcon, m.Item2, m.Item3, m.Item4, false));
                }
            }
            if (v == cacheVersion && cSel == Selection && cSearch == Search && cUnread == UnreadOnly && cTier == TierMax) return;
            cacheVersion = v; cSel = Selection; cSearch = Search; cUnread = UnreadOnly; cTier = TierMax;
            list.Clear();
            string q = string.IsNullOrWhiteSpace(Search) ? null : Search.Trim();
            string modFilter = Selection != null && Selection.StartsWith("mod:") ? Selection.Substring(4) : null;
            string cat = Selection == null || Selection == DispatchDrawer.Unread || modFilter != null ? null : Selection;
            foreach (var it in DispatchView.Items(cat))
            {
                if ((UnreadOnly || Selection == DispatchDrawer.Unread) && it.Read) continue;
                if (modFilter != null && it.Source != modFilter) continue;
                if (TierMax >= 0 && (int)it.Tier > TierMax) continue;
                if (q != null && !DispatchDrawer.Matches(it, q)) continue;
                list.Add(it);
            }
            if (Selected != null && !list.Contains(Selected) && Selected.Dismissed) Selected = null;
        }

        // ============================================================================================================ draw
        /// <inheritdoc />
        public override void DoWindowContents(Rect inRect)
        {
            if (Current.ProgramState != ProgramState.Playing) { Close(false); return; }
            Refresh();
            // title + filters + close, all in one header row
            var head = Layout(inRect.width);
            DispatchStyle.Icon(new Rect(0f, 2f, 28f, 28f), DispatchStyle.Logo, Color.white);
            DispatchStyle.Label(new Rect(36f, 0f, Mathf.Max(60f, head.Search.x - 46f), 32f), DispatchStyle.Fit(DispatchText.T("JBD.UI.HistoryTitle", "Dispatch: history"), Mathf.Max(60f, head.Search.x - 46f), GameFont.Medium), Color.white, GameFont.Medium, TextAnchor.MiddleLeft);
            if (DispatchStyle.IconButton(head.Close.ContractedBy(3f), DispatchStyle.Close, DispatchStyle.TextDim, DispatchText.T("JBD.UI.CloseTip", "Close (Escape)"))) { Close(); return; }
            if (DispatchStyle.Button(head.Tier, head.TierLabel, GameFont.Small)) TierFilterMenu();
            bool un = UnreadOnly;
            Widgets.CheckboxLabeled(head.Unread, head.UnreadLabel, ref un);
            UnreadOnly = un;
            if (string.IsNullOrEmpty(Search) && !search.CurrentlyFocused() && Event.current.type == EventType.Repaint)
                DispatchStyle.Label(new Rect(head.Search.x + 30f, head.Search.y, head.Search.width - 34f, head.Search.height), DispatchText.T("JBD.UI.Search", "Search…"), DispatchStyle.TextFaint, GameFont.Small, TextAnchor.MiddleLeft);
            LastFilters = new Rect(head.Search.x, 0f, head.Close.xMax - head.Search.x, 32f);
            float top = 40f;
            float bottom = inRect.height;
            if (DispatchUndo.Active) { DispatchUndo.Draw(new Rect(0f, inRect.height - 36f, Mathf.Min(520f, inRect.width), 36f)); bottom -= 42f; }

            float sideW = Mathf.Clamp(inRect.width * 0.2f, 170f, 230f);
            float rest = inRect.width - sideW - 16f;
            float listW = Mathf.Clamp(rest * 0.45f, 250f, 440f);
            var sideR = new Rect(0f, top, sideW, bottom - top);
            var listR = new Rect(sideW + 8f, top, listW, bottom - top);
            var detR = new Rect(listR.xMax + 8f, top, inRect.width - listR.xMax - 8f, bottom - top);
            LastSide = sideR; LastList = listR; LastDetail = detR;
            Widgets.DrawMenuSection(sideR);
            Widgets.DrawMenuSection(listR);
            Widgets.DrawMenuSection(detR);
            DrawSide(sideR.ContractedBy(4f));
            DrawList(listR.ContractedBy(4f));
            DrawDetail(detR.ContractedBy(10f));
        }

        void TierFilterMenu()
        {
            var opts = new List<FloatMenuOption> { new FloatMenuOption(DispatchText.T("JBD.UI.AllTiers", "All tiers"), () => TierMax = -1) };
            foreach (DispatchTier t in Enum.GetValues(typeof(DispatchTier)))
            {
                var tier = t;
                opts.Add(new FloatMenuOption(tier == DispatchTier.Muted ? DispatchText.T("JBD.UI.AllTiers", "All tiers") + " (" + DispatchText.Tier(tier) + ")" : DispatchText.T("JBD.UI.TierAndLouder", "{0} and louder", DispatchText.Tier(tier)),
                    () => TierMax = tier == DispatchTier.Muted ? -1 : (int)tier, DispatchStyle.Badge, DispatchStyle.TierColor(tier)));
            }
            Find.WindowStack.Add(new FloatMenu(opts));
        }

        void DrawSide(Rect r)
        {
            float rowH = 28f, headH = 26f;
            float total = 0f; foreach (var s in side) total += s.header ? headH : rowH;
            var view = new Rect(0f, 0f, r.width - (total > r.height ? 16f : 0f), total);
            Widgets.BeginScrollView(r, ref sideScroll, view);
            float y = 0f;
            try
            {
                foreach (var s in side)
                {
                    if (s.header)
                    {
                        DispatchStyle.Label(new Rect(6f, y + 6f, view.width - 12f, 20f), s.label.ToUpperInvariant(), DispatchStyle.TextFaint, GameFont.Tiny, TextAnchor.MiddleLeft);
                        y += headH; continue;
                    }
                    var row = new Rect(0f, y, view.width, rowH);
                    bool sel = Selection == s.key;
                    bool over = Mouse.IsOver(row);
                    if (sel) DispatchStyle.Rounded(row, DispatchStyle.RowSelected, 4f);
                    else if (over) DispatchStyle.Rounded(row, DispatchStyle.RowHover, 4f);
                    if (sel) DispatchStyle.Box(new Rect(row.x, row.y + 5f, 3f, row.height - 10f), DispatchStyle.Accent);
                    if (s.icon != null) DispatchStyle.Icon(new Rect(row.x + 8f, row.y + 5f, 18f, 18f), s.icon, sel || over ? Color.white : DispatchStyle.TextDim);
                    else if (s.key == DispatchDrawer.Unread) DispatchStyle.Rounded(new Rect(row.x + 12f, row.y + 9f, 10f, 10f), DispatchStyle.Accent, 5f);   // a crisp dot, not a scaled texture
                    // one unread badge when everything is unread, "5 of 12" only when they differ, the plain total when all is read
                    bool badge = s.unread > 0 && s.unread == s.n;
                    string cnt = badge ? DispatchStyle.Count(s.unread) : s.unread > 0 ? DispatchText.T("JBD.UI.NofM", "{0} of {1}", s.unread, s.n) : s.n.ToString();
                    var of = Text.Font; Text.Font = GameFont.Tiny; float cw = Text.CalcSize(cnt).x + (badge ? 12f : 4f); Text.Font = of;
                    if (badge) cw = Mathf.Max(cw, 20f);
                    string fit = DispatchStyle.Fit(s.label, row.width - 44f - cw, GameFont.Small);
                    DispatchStyle.Label(new Rect(row.x + 32f, row.y, row.width - 40f - cw, rowH), fit, sel ? Color.white : new Color(0.86f, 0.86f, 0.88f), GameFont.Small, TextAnchor.MiddleLeft);
                    if (badge)
                    {
                        var b = new Rect(row.xMax - cw - 6f, row.y + (rowH - 18f) / 2f, cw, 18f);
                        DispatchStyle.Rounded(b, new Color(DispatchStyle.Accent.r, DispatchStyle.Accent.g, DispatchStyle.Accent.b, 0.55f), 9f);
                        DispatchStyle.Label(b, cnt, Color.white, GameFont.Tiny, TextAnchor.MiddleCenter);
                    }
                    else DispatchStyle.Label(new Rect(row.xMax - cw - 6f, row.y, cw, rowH), cnt, s.unread > 0 ? Color.white : DispatchStyle.TextFaint, GameFont.Tiny, TextAnchor.MiddleRight);
                    if (fit != s.label && over) TooltipHandler.TipRegion(row, s.label);
                    if (Widgets.ButtonInvisible(row)) { Selection = s.key; listScroll = Vector2.zero; SoundDefOf.Click.PlayOneShotOnCamera(); }
                    y += rowH;
                }
            }
            finally { Widgets.EndScrollView(); }
        }

        void DrawList(Rect r)
        {
            const float rowH = 40f;
            if (list.Count == 0)
            {
                DispatchStyle.Label(new Rect(r.x, r.y + 20f, r.width, 30f), DispatchText.T("JBD.Rail.Empty", "Nothing here. Enjoy it while it lasts."), DispatchStyle.TextDim, GameFont.Small, TextAnchor.MiddleCenter);
                return;
            }
            var view = new Rect(0f, 0f, r.width - 16f, list.Count * rowH);
            Widgets.BeginScrollView(r, ref listScroll, view);
            try
            {
                int first = Mathf.Max(0, Mathf.FloorToInt(listScroll.y / rowH) - 1);
                int last = Mathf.Min(list.Count - 1, Mathf.CeilToInt((listScroll.y + r.height) / rowH) + 1);
                for (int i = first; i <= last; i++)
                {
                    var it = list[i];
                    var row = new Rect(0f, i * rowH, view.width, rowH - 2f);
                    bool sel = Selected == it, over = Mouse.IsOver(row);
                    if (sel) DispatchStyle.Rounded(row, DispatchStyle.RowSelected, 4f);
                    else if (over) DispatchStyle.Rounded(row, DispatchStyle.RowHover, 4f);
                    if (!it.Read) DispatchStyle.Box(new Rect(row.x + 1f, row.y + 6f, 3f, row.height - 12f), DispatchStyle.TierColor(it.Tier));
                    var ir = new Rect(row.x + 10f, row.y + 9f, 20f, 20f);
                    DispatchStyle.Icon(ir, it.Icon, it.Read ? DispatchStyle.TextDim : Color.white);
                    if (it.Tier <= DispatchTier.Important) DispatchStyle.Dot(new Rect(ir.xMax - 5f, ir.y - 2f, 8f, 8f), it.Tier);
                    float tx = row.x + 38f, tw = row.width - 44f - (it.Pinned ? 18f : 0f);
                    string title = DispatchStyle.Fit(it.Label, tw, GameFont.Small);
                    if (it.Read) DispatchStyle.Label(new Rect(tx, row.y + 2f, tw, 22f), title, new Color(0.84f, 0.84f, 0.86f), GameFont.Small, TextAnchor.MiddleLeft);
                    else DispatchStyle.Strong(new Rect(tx, row.y + 2f, tw, 22f), title, Color.white, GameFont.Small, TextAnchor.MiddleLeft);
                    DispatchStyle.Label(new Rect(tx, row.y + 21f, tw, 16f), DispatchUi.Meta(it), DispatchStyle.TextFaint, GameFont.Tiny, TextAnchor.MiddleLeft);
                    if (it.Pinned) DispatchStyle.Icon(new Rect(row.xMax - 20f, row.y + 4f, 14f, 14f), DispatchStyle.Pin, DispatchStyle.Accent);
                    if (Widgets.ButtonInvisible(row, false))
                    {
                        Selected = it; detailScroll = Vector2.zero;
                        if (!it.Read) DispatchView.MarkRead(it);
                        SoundDefOf.Click.PlayOneShotOnCamera();
                    }
                }
            }
            finally { Widgets.EndScrollView(); }
        }

        string detailText; int detailFor = -1, detailVersion = int.MinValue; float detailTextH, detailTextW;

        void DrawDetail(Rect r)
        {
            var it = Selected;
            if (it == null)
            {
                DispatchStyle.Icon(new Rect(r.center.x - 32f, r.y + r.height * 0.3f, 64f, 64f), DispatchStyle.Logo, new Color(1f, 1f, 1f, 0.15f));
                DispatchStyle.Label(new Rect(r.x, r.y + r.height * 0.3f + 72f, r.width, 30f), DispatchText.T("JBD.UI.PickOne", "Pick something on the left."), DispatchStyle.TextFaint, GameFont.Small, TextAnchor.MiddleCenter);
                return;
            }
            if (detailFor != it.Id || detailVersion != DispatchView.Version || Mathf.Abs(detailTextW - r.width) > 0.5f)
            {
                detailFor = it.Id; detailVersion = DispatchView.Version; detailTextW = r.width;
                detailText = DispatchUi.Body(it);
                var of = Text.Font; Text.Font = GameFont.Small;
                detailTextH = detailText.Length > 0 ? Text.CalcHeight(detailText, r.width - 16f) : 0f;
                Text.Font = of;
            }
            // header: big icon, title, facts
            var cat = DispatchCategories.GetOrOther(it.Category);
            DispatchStyle.Icon(new Rect(r.x, r.y, 40f, 40f), it.Icon, Color.white);
            float hx = r.x + 50f, hw = r.width - 50f;
            var of2 = Text.Font; Text.Font = GameFont.Medium;
            float th = Mathf.Min(64f, Text.CalcHeight(it.Label, hw));
            Text.Font = of2;
            var oc = GUI.color; Text.Font = GameFont.Medium; Widgets.Label(new Rect(hx, r.y - 2f, hw, th), it.Label); Text.Font = GameFont.Small; GUI.color = oc;
            float y = r.y + Mathf.Max(44f, th + 2f);
            // fact chips: tier (clickable), category, source, time
            float x = r.x;
            string tierText = DispatchText.Tier(it.Tier);
            float tcw = DispatchStyle.ChipWidth(DispatchStyle.Bell, tierText);
            var tr = new Rect(x, y, tcw, 24f);
            DispatchStyle.Rounded(tr, new Color(DispatchStyle.TierColor(it.Tier).r, DispatchStyle.TierColor(it.Tier).g, DispatchStyle.TierColor(it.Tier).b, Mouse.IsOver(tr) ? 0.45f : 0.28f), 12f);
            DispatchStyle.Icon(new Rect(x + 7f, y + 4f, 16f, 16f), DispatchStyle.Bell, Color.white);
            DispatchStyle.Label(new Rect(x + 26f, y, tcw - 28f, 24f), tierText, Color.white, GameFont.Small, TextAnchor.MiddleLeft);
            if (Mouse.IsOver(tr)) TooltipHandler.TipRegion(tr, DispatchUi.BellTip(it) + "\n" + DispatchText.T("JBD.UI.TierMenuTip", "Click: choose."));
            if (Widgets.ButtonInvisible(tr)) DispatchUi.TierMenu(it);
            x += tcw + 6f;
            string facts = cat.Label + "  ·  " + DispatchUi.SourceName(it.Source) + "  ·  " + DispatchText.Ago(it.Tick) + (it.Count > 1 ? "  ·  x" + it.Count : "");
            DispatchStyle.Label(new Rect(x + 4f, y, r.xMax - x - 4f, 24f), DispatchStyle.Fit(facts, r.xMax - x - 8f, GameFont.Small), DispatchStyle.TextDim, GameFont.Small, TextAnchor.MiddleLeft);
            y += 32f;
            // actions
            float ax = r.x, bh = 28f;
            string ol = DispatchUi.OpenLabel(it);
            float ow = DispatchStyle.ButtonWidth(ol, GameFont.Small);
            if (DispatchUi.NeedsAnswer(it)) DispatchStyle.Rounded(new Rect(ax - 2f, y - 2f, ow + 4f, bh + 4f), new Color(DispatchStyle.Important.r, DispatchStyle.Important.g, DispatchStyle.Important.b, 0.55f), 4f);
            if (DispatchStyle.Button(new Rect(ax, y, ow, bh), ol, GameFont.Small)) DispatchUi.Open(it);
            ax += ow + 6f;
            if (it.Targets != null && it.Targets.IsValid)
            {
                string jl = DispatchText.T("JBD.UI.Jump", "Jump");
                float jw = DispatchStyle.ButtonWidth(jl, GameFont.Small);
                if (DispatchStyle.Button(new Rect(ax, y, jw, bh), jl, GameFont.Small)) DispatchUi.Jump(it, null);
                ax += jw + 6f;
            }
            string pl = it.Pinned ? DispatchText.T("JBD.UI.Unpin", "Unpin") : DispatchText.T("JBD.UI.Pin", "Pin");
            float pw = DispatchStyle.ButtonWidth(pl, GameFont.Small);
            if (DispatchStyle.Button(new Rect(ax, y, pw, bh), pl, GameFont.Small)) DispatchView.Pin(it, !it.Pinned);
            ax += pw + 6f;
            string rl = it.Read ? DispatchText.T("JBD.UI.MarkUnread", "Mark unread") : DispatchText.T("JBD.UI.MarkRead", "Mark read");
            float rw = DispatchStyle.ButtonWidth(rl, GameFont.Small);
            if (ax + rw <= r.xMax && DispatchStyle.Button(new Rect(ax, y, rw, bh), rl, GameFont.Small)) DispatchView.MarkRead(it, !it.Read);
            ax += rw + 6f;
            string dl = DispatchText.T("JBD.UI.Dismiss", "Dismiss");
            float dw = DispatchStyle.ButtonWidth(dl, GameFont.Small);
            if (ax + dw <= r.xMax && DispatchStyle.Button(new Rect(ax, y, dw, bh), dl, GameFont.Small)) { DispatchView.Dismiss(it); Selected = null; return; }
            y += bh + 10f;
            DispatchStyle.Box(new Rect(r.x, y, r.width, 1f), DispatchStyle.Line);
            y += 8f;

            // body + bundle entries (scroll)
            var children = it.Children != null && it.Children.Count > 1 ? it.Children : null;
            float ch = children != null ? 28f + children.Count * 24f : 0f;
            var outR = new Rect(r.x, y, r.width, r.yMax - y);
            var view = new Rect(0f, 0f, outR.width - 16f, detailTextH + ch + 10f);
            Widgets.BeginScrollView(outR, ref detailScroll, view);
            try
            {
                float vy = 0f;
                if (detailText.Length > 0)
                {
                    var oc2 = GUI.color; GUI.color = new Color(0.9f, 0.9f, 0.92f);
                    Widgets.Label(new Rect(0f, 0f, view.width, detailTextH), detailText);
                    GUI.color = oc2;
                    vy = detailTextH + 10f;
                }
                if (children != null)
                {
                    DispatchStyle.Label(new Rect(0f, vy, view.width, 24f), DispatchText.T("JBD.UI.Entries", "{0} entries", children.Count).ToUpperInvariant(), DispatchStyle.TextFaint, GameFont.Tiny, TextAnchor.MiddleLeft);
                    vy += 26f;
                    string prefix = DispatchUi.CommonPrefix(children);
                    bool times = DispatchUi.ChildTimesDiffer(it);
                    float lx = times ? 96f : 4f;
                    for (int i = children.Count - 1; i >= 0; i--)
                    {
                        var c = children[i];
                        var row = new Rect(0f, vy, view.width, 24f);
                        if (Mouse.IsOver(row)) DispatchStyle.Box(row, DispatchStyle.RowHover);
                        if (times) DispatchStyle.Label(new Rect(4f, vy, 90f, 24f), DispatchText.Ago(c.Tick), DispatchStyle.TextFaint, GameFont.Tiny, TextAnchor.MiddleLeft);
                        bool cj = c.Targets != null && c.Targets.IsValid;
                        DispatchStyle.Label(new Rect(lx, vy, view.width - lx - (cj ? 26f : 0f), 24f), DispatchStyle.Fit(DispatchUi.ChildLabel(c, prefix), view.width - lx - 30f, GameFont.Small), new Color(0.88f, 0.88f, 0.9f), GameFont.Small, TextAnchor.MiddleLeft);
                        if (cj && DispatchStyle.IconButton(new Rect(view.width - 22f, vy + 4f, 16f, 16f), DispatchStyle.Jump, DispatchStyle.TextFaint, DispatchText.T("JBD.UI.JumpTip", "Jump there")))
                            CameraJumper.TryJumpAndSelect(c.Targets.PrimaryTarget);
                        vy += 24f;
                    }
                }
            }
            finally { Widgets.EndScrollView(); }
        }
    }
}
