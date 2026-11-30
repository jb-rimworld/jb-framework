// SPDX-License-Identifier: MIT
// fw.dispatch.ui: the Dispatch UI of contract section 4 (rail, hover card, drawer, history window, settings page in both hosts) on real
// virtual screens of 1280x720 and 1920x1080, driven by frames with real (injected) mouse moves, clicks and keys. With JB_UI_SHOTS it leaves
// dispatch_ui_<part>_<size>.png. Run: jbmod JBFramework test fw.dispatch.ui,kit.window <label>.
using System;
using System.Collections.Generic;
using System.Linq;
using JBDispatch;
using RimWorld;
using UnityEngine;
using Verse;

namespace JBFramework.Testing
{
    /// <summary>The standalone host's settings window as RimWorld draws it (vanilla Dialog_ModSettings: 900x700, title, close button).</summary>
    internal sealed class DispatchSettingsProbeWindow : Window
    {
        public Rect Content; public int Frames;
        public DispatchSettingsProbeWindow() { forcePause = false; absorbInputAroundWindow = false; closeOnClickedOutside = false; doCloseButton = true; }
        public override Vector2 InitialSize => new Vector2(900f, 700f);
        public override void DoWindowContents(Rect inRect)
        {
            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(0f, 0f, inRect.width, 35f), "Dispatch");
            Text.Font = GameFont.Small;
            Content = new Rect(0f, 40f, inRect.width, inRect.height - 40f - CloseButSize.y);
            DispatchSettingsUi.Draw(Content);
            Frames++;
            if (Event.current.type == EventType.Repaint && Frames > 2 && Probe == null) Probe = MeasurePrimitives();
        }

        /// <summary>Bytes the engine allocates for 10 calls of each drawing primitive (diagnosis for the rail's allocation check).</summary>
        public static string Probe;
        static string MeasurePrimitives()
        {
            var r = new Rect(-2000f, -2000f, 60f, 26f);   // off the window: measured, never seen
            var tex = DispatchStyle.Ui("pill");
            long M(Action a) { a(); long b = GC.GetAllocatedBytesForCurrentThread(); for (int i = 0; i < 10; i++) a(); return GC.GetAllocatedBytesForCurrentThread() - b; }
            return "DrawTexture " + M(() => GUI.DrawTexture(r, tex))
                + ", DrawTextureWithTexCoords " + M(() => GUI.DrawTextureWithTexCoords(r, tex, new Rect(0f, 0f, 0.5f, 0.5f)))
                + ", Widgets.Label " + M(() => Widgets.Label(r, "12"))
                + ", Text.Font set " + M(() => { Text.Font = GameFont.Tiny; Text.Font = GameFont.Small; })
                + ", Text.Anchor set " + M(() => { Text.Anchor = TextAnchor.MiddleCenter; Text.Anchor = TextAnchor.UpperLeft; })
                + ", GUI.color set " + M(() => { GUI.color = Color.red; GUI.color = Color.white; })
                + ", Mouse.IsOver " + M(() => Mouse.IsOver(r))
                + ", Style.Rounded " + M(() => DispatchStyle.Rounded(r, Color.white, 8f))
                + ", Style.Label " + M(() => DispatchStyle.Label(r, "12", Color.white, GameFont.Tiny, TextAnchor.MiddleCenter))
                + ", Style.Icon " + M(() => DispatchStyle.Icon(r, tex, Color.white))
                + ", View.Tiles " + M(() => DispatchView.Tiles())
                + ", View.Focus " + M(() => { bool f = DispatchView.Focus; })
                + ", Accent " + M(() => { var c = DispatchStyle.Accent; })
                + ", Drawer.IsShown " + M(() => { bool b = DispatchDrawer.IsShown; });
        }
    }

    /// <summary>fw.dispatch.ui: rail (3 pinned letters + 6 category tiles), hover card, drawer, history, settings at 1280x720 and 1920x1080.</summary>
    internal sealed class FwDispatchUiSuite : KitTestSuite
    {
        public override string Name => "fw.dispatch.ui";
        public override bool ExplicitOnly => true;
        public override bool DrivenByFrames => true;
        public override int MaxFrames => 30000;

        static IEnumerable<int> Wait(float seconds)
        {
            float until = Time.realtimeSinceStartup + seconds;
            for (int f = 0; f < 2000 && Time.realtimeSinceStartup < until; f++) foreach (var y in KitUiTest.Frames(1)) yield return y;
        }

        static bool Inside(Rect r, float slack = 0.5f) => r.width > 0f && r.x >= -slack && r.y >= -slack && r.xMax <= UI.screenWidth + slack && r.yMax <= UI.screenHeight + slack;

        readonly List<Letter> made = new List<Letter>();
        DispatchItem bundle, letterItem;

        void Build()
        {
            foreach (var l in Find.LetterStack.LettersListForReading.ToList()) Find.LetterStack.RemoveLetter(l);
            var map = Find.CurrentMap;
            var pawns = map?.mapPawns.FreeColonists.ToList() ?? new List<Pawn>();
            Pawn P(int i) => pawns.Count > 0 ? pawns[i % pawns.Count] : null;
            LookTargets T(int i) => P(i) != null ? new LookTargets(P(i)) : null;
            Letter Send(string cat, string label, string text, LetterDef def, DispatchTier? tier, LookTargets t)
            {
                var l = LetterMaker.MakeLetter(label, text, def, t);
                using (Dispatch.Tag(cat, "ui." + label.GetHashCode().ToString("x"), tier, null)) Find.LetterStack.ReceiveLetter(l);
                made.Add(l);
                return l;
            }
            void Rep(string cat, string label, string text, DispatchTier tier, LookTargets t) => Dispatch.Report(cat, "ui." + label.GetHashCode().ToString("x"), null, label, text, t, tier);
            // pinned lane: three loud letters
            Send("quests", "Quest: The lost tortoise", "A wandering trader asks you to find his tortoise. He swears it is fast.", LetterDefOf.PositiveEvent, DispatchTier.Important, null);
            Send("trade", "Trader caravan arrives", "A caravan from the Iron Union wants to trade. They have steel, silver and opinions.", LetterDefOf.NeutralEvent, DispatchTier.Important, T(0));
            Send("threats", "Raid: Pirate gang", "A gang of eleven pirates is coming from the east. They look hungry.", LetterDefOf.ThreatBig, null, T(1));
            // quiet ones that dock (Normal toasts first, Low docks at once)
            letterItem = DispatchStore.ItemOf(Send("hospitality", "Guests arrived: 4 travellers", "Four travellers took rooms 2, 3 and 5. One of them asked for a quieter room. There is no quieter room.", LetterDefOf.PositiveEvent, DispatchTier.Normal, T(2)));
            Rep("hospitality", "A guest left a 5-star review", "\"The bed was a bed. The food was food. Five stars.\"", DispatchTier.Normal, null);
            Rep("hospitality", "Room 3 needs cleaning", "Someone spilled something. Nobody admits what.", DispatchTier.Low, null);
            Rep("bank", "Silverline: interest paid", "Your savings earned 42 silver this quarter. Do not spend it all at once.", DispatchTier.Low, null);
            Rep("bank", "Silverline: loan instalment due", "The next instalment of 300 silver is due in 3 days.", DispatchTier.Low, null);
            Rep("hospital", "RimWard: surgery succeeded", "Hetty's appendix is out. Hetty is not happy about it, but alive.", DispatchTier.Low, T(0));
            Rep("hospital", "RimWard: patient discharged", "Bob walks again. Mostly straight.", DispatchTier.Low, T(1));
            Rep("devil", "Devil's Creator finished 50 steel", "The creator hums contentedly. That is probably fine.", DispatchTier.Low, null);
            Rep("events", "Aurora", "Beautiful lights in the sky. Your colonists feel a little better.", DispatchTier.Normal, null);
            Rep("events", "Solar flare ended", "Electronics work again. The cook pretends he noticed.", DispatchTier.Normal, null);
            Rep("devil", "Devil's Prison Floor: a prisoner gave up", "Resistance zero. The floor takes the credit.", DispatchTier.Low, null);
            Rep("bank", "Silverline: card payment", "Hetty paid 12 silver for a sandwich. Card fees apply.", DispatchTier.Low, null);
            Rep("hospital", "RimWard: bed 2 is free again", "Somebody fixed the sheets. Nobody asked who.", DispatchTier.Low, null);
            Rep("hospitality", "Guest checked out", "Room 5 is free. Somebody took the towels.", DispatchTier.Low, null);
            Rep("research", "Your researchers found an ancient book", "It is about cooking. They are disappointed.", DispatchTier.Low, null);
            Rep("events", "A herd of muffalo passes", "Big, hairy and not interested in you.", DispatchTier.Low, null);
            // a research bundle of 14 projects
            string[] projects = { "Electricity", "Batteries", "Solar panels", "Microelectronics", "Hydroponics", "Gunsmithing", "Machining", "Smithing",
                "Stonecutting", "Complex furniture", "Air conditioning", "Nutrient paste", "Refrigeration", "Geothermal power" };
            foreach (var p in projects) bundle = Dispatch.Report("research", "done", "research.done.ui", "Research finished: " + p, "Your researchers finished " + p + ".", null, DispatchTier.Normal);
            DispatchStore.Relabel(bundle, "Research: 14 projects finished", "Fourteen projects in one go. Somebody pressed the dev button, didn't they?");
            // the suite is a test mod: give every item the source a player would see (the gallery shots must not name the harness)
            foreach (var it in DispatchStore.All.ToList())
            {
                switch (it.Category)
                {
                    case "hospitality": DispatchTestApi.SetSource(it, "juliusberger00.hearthharbor", "Hearth & Harbor"); break;
                    case "bank": DispatchTestApi.SetSource(it, "juliusberger00.silverline", "Silverline"); break;
                    case "hospital": DispatchTestApi.SetSource(it, "juliusberger.rimward", "RimWard"); break;
                    case "devil": DispatchTestApi.SetSource(it, "juliusberger00.definitelynotdevmode", "Definitely Not Dev Mode"); break;
                    default: DispatchTestApi.SetSource(it, DispatchClassifier.Vanilla, "RimWorld"); break;
                }
            }
            // let the Normal ones toast out and dock (engine clock)
            DispatchTestApi.AdvanceClock(DispatchSettings.Current.toastSeconds + 5f);
        }

        public override IEnumerable<int> Run(TestContext t)
        {
            int red0 = t.Mark();
            var old = DispatchTestUtil.Fresh();
            bool suppressed = KitFirstStartCard.Suppressed;
            KitFirstStartCard.Suppressed = true;
            var k = Framework.Self;
            var oldPage = k?.Window.PageId;
            var calib = new List<string>();
            try
            {
                Build();
                Find.TickManager.CurTimeSpeed = TimeSpeed.Paused;
                foreach (var y in Wait(1.4f)) yield return y;   // vanilla's arrival animation
                t.Check(DispatchView.Tiles().Count == 6, "6 category tiles (" + string.Join(", ", DispatchView.Tiles().Select(x => x.Key + "=" + x.Unread)) + ")");
                t.Check(DispatchStore.All.Count(i => !i.Dismissed) >= 20, "20 items or more for the rail (" + DispatchStore.All.Count + ")");
                t.Check(bundle != null && bundle.Count == 14, "the research bundle holds 14 entries (" + bundle?.Count + ")");

                t.Check(DispatchUi.CommonPrefix(bundle?.Children) == "Research finished: " && DispatchUi.ChildLabel(bundle.Children[0], "Research finished: ") == "Electricity",
                    "a bundle's rows drop the shared prefix (\"" + DispatchUi.CommonPrefix(bundle?.Children) + "\")");
                t.Check(!DispatchUi.ChildTimesDiffer(bundle), "the bundle's rows hide their time when it equals the header's");

                // 1080 and 720 virtual screens (720 = UI scale 1.5 on the 1080 test screen); 600 = a small 1067x600 virtual screen (UI scale 1.8; geometry only)
                foreach (int height in new[] { 1080, 720, 600 })
                {
                    using (KitUiTest.AtScreenHeight(height))
                    {
                        foreach (var y in KitUiTest.Frames(4)) yield return y;
                        bool small = height < 720;
                        string tag = height == 720 ? "1280x720" : height == 1080 ? "1920x1080" : "1067x600";
                        t.Note(tag + ": virtual screen " + UI.screenWidth + "x" + UI.screenHeight + ", UI scale " + Prefs.UIScale.ToString("0.##"));
                        calib.Clear();
                        foreach (var y in KitUiInput.Calibrate(calib)) yield return y;
                        foreach (var c in calib) t.Note(tag + ": " + c);
                        bool input = KitUiInput.Available;
                        var away = new Vector2(UI.screenWidth * 0.4f, UI.screenHeight * 0.45f);
                        if (input) KitUiInput.MoveTo(away);
                        foreach (var y in Wait(2.3f)) yield return y;   // attention phases end

                        // ---- rail
                        t.Check(DispatchRail.LastFrame >= Time.frameCount - 3, tag + ": the rail draws");
                        if (!small)
                        {
                            t.Check(DispatchRail.LastLetters == 3, tag + ": pinned lane shows the 3 letters (" + DispatchRail.LastLetters + ")");
                            t.Check(DispatchRail.LastPills == 6, tag + ": the tray shows all 6 category pills (" + DispatchRail.LastPills + ")");
                        }
                        else t.Note(tag + ": lane " + DispatchRail.LastLetters + " letters, " + DispatchRail.LastPills + " pills");
                        var pillRects = DispatchView.Tiles().Select(x => DispatchRail.PillRect(x.Key)).ToList();
                        float laneTop = DispatchRail.LastRailRect.yMax;
                        t.Check(pillRects.All(r => Inside(r) && r.yMax <= laneTop + 0.5f && r.yMax <= DispatchRail.LastBaseY), tag + ": pills inside the screen, above the pinned lane and the time controls");
                        bool overlap = false;
                        for (int i = 0; i < pillRects.Count; i++) for (int j = i + 1; j < pillRects.Count; j++) if (pillRects[i].Overlaps(pillRects[j])) overlap = true;
                        t.Check(!overlap, tag + ": pills do not overlap");
                        t.Check(Inside(DispatchRail.ButtonRect) && DispatchRail.ButtonRect.yMax <= pillRects.Min(r => r.y) + 0.5f, tag + ": the Dispatch button sits above the tray " + KitUiTest.R(DispatchRail.ButtonRect));
                        float alerts = Find.Alerts?.AlertsHeight ?? 0f;
                        t.Check(Math.Abs(Find.LetterStack.LastTopY - DispatchRail.LastTop) < 0.5f && DispatchRail.LastTop >= alerts - 0.5f,
                            tag + ": lastTopYInt = rail top " + DispatchRail.LastTop.ToString("0") + ", alerts (" + alerts.ToString("0") + " px) stack above it");
                        double best = double.MaxValue; long allocMax = 0;
                        for (int f = 0; f < 20; f++) { foreach (var y in KitUiTest.Frames(1)) yield return y; best = Math.Min(best, DispatchRail.LastRepaintMs); allocMax = Math.Max(allocMax, DispatchRail.LastTrayAllocBytes); }
                        t.Note($"{tag}: rail repaint best {best:F3} ms with {DispatchStore.All.Count} items, tray+button allocate {allocMax} bytes per repaint");
                        t.Check(best < 0.3, $"{tag}: the rail draws in under 0.3 ms ({best:F3} ms)");
                        t.Check(allocMax == 0, $"{tag}: the tray and button allocate nothing per frame ({allocMax} bytes)");
                        t.Shot("dispatch_ui_rail_" + tag);
                        foreach (var y in KitUiTest.Frames(2)) yield return y;
                        var ab = DispatchRail.LastAbsorbRect;
                        t.Check(pillRects.Where(r => r.width > 0f).All(r => ab.Contains(new Vector2(r.x - 2f, r.center.y)) && ab.Contains(new Vector2(r.center.x, r.yMax + 2f))) && ab.Contains(DispatchRail.ButtonRect.center),
                            tag + ": tray padding, pill gaps and the button lie in the click-absorbing rect " + KitUiTest.R(ab));
                        t.Check(DispatchRail.LastLaneRect.height <= 0f || DispatchRail.LastLaneRect.y >= ab.yMax - 0.5f, tag + ": the absorbing rect ends above the pinned lane (letters keep their clicks)");

                        // ---- attention phase (new item): glow + bounce, then calm
                        if (height == 1080)
                        {
                            Dispatch.Report("hospitality", "ui.refund", null, "Guest wants a refund", "The guest in room 3 says the bed was too soft. It is a sleeping spot on the floor.", null, DispatchTier.Normal);
                            foreach (var y in Wait(0.45f)) yield return y;
                            var tile = DispatchView.Tiles().FirstOrDefault(x => x.Key == "hospitality");
                            t.Check(tile != null && tile.Attention, "attention phase right after a new item docks");
                            t.Shot("dispatch_ui_attention_" + tag);
                            foreach (var y in Wait(2.2f)) yield return y;
                            t.Check(tile != null && !DispatchView.Tiles().First(x => x.Key == "hospitality").Attention, "calm again after 2 s");
                        }

                        // ---- hover card (real mouse)
                        if (input)
                        {
                            var pr = DispatchRail.PillRect("hospitality");
                            KitUiInput.MoveTo(pr.center);
                            bool shown = false;
                            for (int f = 0; f < 120 && !shown; f++) { foreach (var y in KitUiTest.Frames(1)) yield return y; shown = DispatchRail.HoverCardOpen; }
                            t.Check(shown && DispatchRail.HoverCategory == "hospitality", tag + ": hovering a pill opens its card");
                            var cr = DispatchRail.HoverCardRect;
                            t.Check(Inside(cr) && cr.xMax <= DispatchRail.LastRailLeft + 0.5f, tag + ": the card " + KitUiTest.R(cr) + " lies inside the screen, left of the rail");
                            t.Check(!cr.Overlaps(DispatchRail.LastLaneRect), tag + ": the card keeps clear of the pinned lane and its labels");
                            foreach (var y in KitUiTest.Frames(3)) yield return y;
                            t.Shot("dispatch_ui_hover_" + tag);
                            foreach (var y in KitUiTest.Frames(2)) yield return y;
                            // moving onto the card keeps it open
                            KitUiInput.MoveTo(new Vector2(cr.center.x, cr.y + 20f));
                            foreach (var y in Wait(0.5f)) yield return y;
                            t.Check(DispatchRail.HoverCardOpen, tag + ": the card stays while the mouse is on it");
                            KitUiInput.MoveTo(away);
                            foreach (var y in Wait(0.6f)) yield return y;
                            t.Check(!DispatchRail.HoverCardOpen, tag + ": the card closes when the mouse leaves");

                            // a real left click into the tray's padding next to a pill falls through to nothing: the selection stays
                            var pawn = Find.CurrentMap?.mapPawns.FreeColonists.FirstOrDefault();
                            if (pawn != null)
                            {
                                Find.Selector.ClearSelection(); Find.Selector.Select(pawn, false, false);
                                var gp = DispatchRail.PillRect("bank");
                                foreach (var y in KitUiInput.Click(new Vector2(gp.x - 2f, gp.center.y))) yield return y;
                                t.Check(Find.Selector.IsSelected(pawn) && !DispatchDrawer.IsShown, tag + ": a click into the tray padding does not reach the map (the colonist stays selected)");
                                Find.Selector.ClearSelection();
                            }

                            // a real click on a pill opens the drawer on that category, a second click closes it
                            foreach (var y in KitUiInput.Click(DispatchRail.PillRect("bank").center)) yield return y;
                            t.Check(DispatchDrawer.Instance?.Filter == "bank", tag + ": a click on the bank pill opens the drawer on bank (" + (DispatchDrawer.Instance?.Filter ?? "closed") + ")");
                            foreach (var y in KitUiInput.Click(DispatchRail.PillRect("hospital").center)) yield return y;
                            t.Check(DispatchDrawer.Instance?.Filter == "hospital", tag + ": a click on another pill switches the drawer (" + (DispatchDrawer.Instance?.Filter ?? "closed") + ")");
                            foreach (var y in KitUiInput.Press("Escape")) yield return y;
                            t.Check(!DispatchDrawer.IsShown, tag + ": Escape closes the drawer");
                            KitUiInput.MoveTo(away);
                        }
                        else t.Note(tag + ": no input injector (" + KitUiInput.Problem + "): hover and click checks skipped");

                        // ---- drawer with an expanded letter card and an expanded bundle
                        var d = DispatchDrawer.Open(null);
                        d.SetExpanded(bundle, true);
                        d.SetExpanded(letterItem, true);
                        foreach (var y in KitUiTest.Frames(4)) yield return y;
                        var wr = d.windowRect;
                        t.Check(Inside(wr) && wr.xMax <= DispatchRail.LastRailLeft + 0.5f && wr.yMax <= DispatchRail.LastBaseY + 0.5f,
                            tag + ": drawer " + KitUiTest.R(wr) + " docks left of the rail (left edge " + DispatchRail.LastRailLeft.ToString("0") + ") and above the time controls (" + DispatchRail.LastBaseY.ToString("0") + ")");
                        if (!small) t.Check(Math.Abs(wr.width - Mathf.Min(DispatchDrawer.Width, UI.screenWidth * 0.42f)) < 1f, tag + ": drawer about 360 px wide (" + wr.width.ToString("0") + ")");
                        var lane = DispatchRail.LastLaneRect;
                        t.Check(lane.height > 0f && !wr.Overlaps(lane) && (wr.yMax <= lane.y - DispatchDrawer.LaneGap + 0.5f || wr.xMax <= lane.x - 9.5f),
                            tag + ": the drawer " + KitUiTest.R(wr) + " keeps clear of the pinned lane and its labels " + KitUiTest.R(lane));
                        float alertsH = Find.Alerts?.AlertsHeight ?? 0f;
                        var alertCol = new Rect(UI.screenWidth - Alert.Width, DispatchRail.LastTop - alertsH, Alert.Width, alertsH);
                        if (alertsH > 0f) t.Check(!wr.Overlaps(alertCol), tag + ": the drawer keeps clear of the alerts column " + KitUiTest.R(alertCol));
                        else t.Note(tag + ": no alerts showing; the drawer's right edge " + wr.xMax.ToString("0") + " vs alerts column at " + (UI.screenWidth - Alert.Width).ToString("0"));
                        t.Check(DispatchRail.ButtonTotal == d.UnreadCount, tag + ": the Dispatch button (" + DispatchRail.ButtonTotal + ") and the drawer's Unread chip (" + d.UnreadCount + ") agree");
                        t.Check(DispatchDrawer.LastCards >= 10, tag + ": drawer lists the items (" + DispatchDrawer.LastCards + " cards)");
                        t.Check(!d.forcePause && !d.absorbInputAroundWindow, tag + ": the drawer neither pauses nor blocks the map");
                        t.Shot("dispatch_ui_drawer_" + tag);
                        foreach (var y in KitUiTest.Frames(2)) yield return y;
                        if (input && height == 1080)
                        {
                            // the search field takes the keyboard: no pause toggle or speed change while typing, Escape leaves the field first
                            d.FocusSearch();
                            foreach (var y in KitUiTest.Frames(3)) yield return y;
                            t.Check(d.SearchFocused && Find.WindowStack.AnySearchWidgetFocused, "the drawer's search is a vanilla quick search (Find.WindowStack.AnySearchWidgetFocused)");
                            bool paused = Find.TickManager.Paused; var speed = Find.TickManager.CurTimeSpeed;
                            foreach (var key in new[] { "Space", "Digit3", "KeyR" })
                            {
                                bool down = false;
                                try { KitUiInput.KeyDown(key); down = true; } catch (Exception e) { t.Note("key " + key + " not injectable: " + (e.InnerException ?? e).Message); }
                                if (!down) continue;
                                foreach (var y in KitUiTest.Frames(2)) yield return y;
                                try { KitUiInput.KeyUp(key); } catch { }
                                foreach (var y in KitUiTest.Frames(3)) yield return y;
                            }
                            t.Check(Find.TickManager.Paused == paused && Find.TickManager.CurTimeSpeed == speed, "typing space and 3 into the search neither unpauses nor changes the speed (" + Find.TickManager.CurTimeSpeed + ")");
                            t.Note("search text after the keys: \"" + d.Search + "\"");
                            foreach (var y in KitUiInput.Press("Escape")) yield return y;
                            t.Check(!d.SearchFocused && DispatchDrawer.IsShown, "the first Escape only leaves the search field");
                            d.Search = "";
                            foreach (var y in KitUiInput.Press("Escape")) yield return y;
                            t.Check(!DispatchDrawer.IsShown, "the second Escape closes the drawer");
                            Find.TickManager.CurTimeSpeed = TimeSpeed.Paused;
                            d = DispatchDrawer.Open(null);
                            d.SetExpanded(bundle, true);
                            foreach (var y in KitUiTest.Frames(3)) yield return y;
                        }
                        if (height == 1080)
                        {
                            // the bell with its undo toast, on a filtered drawer
                            d.Filter = "hospitality";
                            foreach (var y in KitUiTest.Frames(3)) yield return y;
                            t.Check(d.Category == "hospitality" && d.Status == DispatchDrawer.All, "a pill filter shows as one category chip in the header");
                            t.Shot("dispatch_ui_drawer_category_" + tag);
                            var target = DispatchView.Items("hospitality").FirstOrDefault(i => i.Floor > DispatchTier.Important);
                            var before = target?.Tier;
                            DispatchUi.Bell(target);
                            foreach (var y in KitUiTest.Frames(4)) yield return y;
                            t.Check(DispatchUndo.Active, "the bell shows the undo toast");
                            t.Shot("dispatch_ui_drawer_bell_" + tag);
                            foreach (var y in KitUiTest.Frames(2)) yield return y;
                            DispatchView.UndoTierChange();
                            foreach (var y in KitUiTest.Frames(2)) yield return y;
                            t.Check(target != null && target.Tier == before, "undo puts the tier back (" + before + " → " + target?.Tier + ")");
                            DispatchUndo.Hide();
                            d.Filter = DispatchDrawer.All;
                        }
                        d.Close(false);
                        foreach (var y in KitUiTest.Frames(2)) yield return y;
                        if (small) continue;

                        // ---- history window
                        var h = DispatchHistoryWindow.Open(null);
                        h.Selected = bundle;
                        foreach (var y in KitUiTest.Frames(4)) yield return y;
                        var hr = h.windowRect;
                        t.Check(Inside(hr), tag + ": history window " + KitUiTest.R(hr) + " inside the screen");
                        t.Check(h.resizeable && !h.forcePause, tag + ": history is resizable and does not pause");
                        t.Check(h.CommonSearchWidget != null, tag + ": the history's search is a vanilla quick search too");
                        t.Check(!h.doCloseX && h.LastFilters.xMax <= hr.width && h.LastFilters.y >= 0f, tag + ": the close button sits inside the header row " + KitUiTest.R(h.LastFilters));
                        t.Check(h.LastSide.xMax <= h.LastList.x + 0.5f && h.LastList.xMax <= h.LastDetail.x + 0.5f && h.LastDetail.xMax <= hr.width, tag + ": three panes side by side " + KitUiTest.R(h.LastSide) + " " + KitUiTest.R(h.LastList) + " " + KitUiTest.R(h.LastDetail));
                        t.Shot("dispatch_ui_history_" + tag);
                        foreach (var y in KitUiTest.Frames(2)) yield return y;
                        h.Selection = null; h.UnreadOnly = true; h.TierMax = (int)DispatchTier.Normal; h.Search = "guest";
                        foreach (var y in KitUiTest.Frames(3)) yield return y;
                        t.Check(h.IsOpen, tag + ": filters (unread, tier, text) draw");
                        h.Close(false);
                        foreach (var y in KitUiTest.Frames(2)) yield return y;

                        // ---- settings: framework page and the standalone's vanilla window
                        if (k != null)
                        {
                            var dlg = KitUiTest.NoPause(new Dialog_ModSettings(k.Mod));
                            Find.WindowStack.Add(dlg);
                            k.Window.SelectPage(k, "page:dispatch");
                            foreach (var y in KitUiTest.Frames(4)) yield return y;
                            t.Check(k.Window.Last.Page == "page:dispatch" && DispatchSettingsUi.LastCategoryRows == DispatchCategories.All.Count, tag + ": framework page draws the category table (" + DispatchSettingsUi.LastCategoryRows + " rows, width " + DispatchSettingsUi.LastWidth.ToString("0") + ")");
                            t.Shot("dispatch_ui_settings_fw_" + tag);
                            foreach (var y in KitUiTest.Frames(2)) yield return y;
                            dlg.Close(false);
                            foreach (var y in KitUiTest.Frames(2)) yield return y;
                        }
                        // two rules for single kinds, then the lower part of the page
                        var bankItem = DispatchView.Items("bank").FirstOrDefault();
                        var evItem = DispatchView.Items("events").FirstOrDefault();
                        if (bankItem != null) DispatchView.SetKindTier(bankItem, DispatchTier.Muted);
                        if (evItem != null) DispatchView.SetKindTier(evItem, DispatchTier.Low);
                        var probe = new DispatchSettingsProbeWindow();
                        Find.WindowStack.Add(probe);
                        foreach (var y in KitUiTest.Frames(4)) yield return y;
                        t.Check(probe.Frames > 0 && DispatchSettingsUi.LastCategoryRows == DispatchCategories.All.Count && DispatchSettingsUi.LastWidth <= probe.Content.width + 0.5f,
                            tag + ": standalone settings window draws (" + probe.Frames + " frames, width " + DispatchSettingsUi.LastWidth.ToString("0") + ")");
                        if (DispatchSettingsProbeWindow.Probe != null) { t.Note("engine allocation per 10 calls: " + DispatchSettingsProbeWindow.Probe); DispatchSettingsProbeWindow.Probe = null; }
                        t.Shot("dispatch_ui_settings_alone_" + tag);
                        foreach (var y in KitUiTest.Frames(2)) yield return y;
                        DispatchSettingsUi.ScrollTo(DispatchSettingsUi.SectionY("kinds") - 10f);
                        foreach (var y in KitUiTest.Frames(3)) yield return y;
                        t.Check(DispatchSettings.Current.kinds.Count >= 2, tag + ": the page lists the rules for single kinds (" + DispatchSettings.Current.kinds.Count + ")");
                        t.Shot("dispatch_ui_settings_rules_" + tag);
                        foreach (var y in KitUiTest.Frames(2)) yield return y;
                        DispatchSettingsUi.ScrollTo(DispatchSettingsUi.SectionY("sound") + 40f);   // the last sound options and the research section: every checkbox in one column
                        foreach (var y in KitUiTest.Frames(3)) yield return y;
                        t.Check(DispatchSettingsUi.SectionY("research") > DispatchSettingsUi.SectionY("sound") && DispatchSettingsUi.SectionY("compat") > DispatchSettingsUi.SectionY("research"),
                            tag + ": the research section is registered between sounds and compatibility (y " + DispatchSettingsUi.SectionY("research").ToString("0") + ")");
                        t.Shot("dispatch_ui_settings_research_" + tag);
                        foreach (var y in KitUiTest.Frames(2)) yield return y;
                        DispatchSettingsUi.ScrollTo(0f);
                        if (bankItem != null) DispatchView.ResetKindTier(bankItem.KindKey);
                        if (evItem != null) DispatchView.ResetKindTier(evItem.KindKey);
                        probe.Close(false);
                        foreach (var y in KitUiTest.Frames(2)) yield return y;
                    }
                }
            }
            finally
            {
                foreach (var w in Find.WindowStack.Windows.Where(x => x is DispatchDrawer || x is DispatchHistoryWindow || x is DispatchSettingsProbeWindow).ToList()) w.Close(false);
                foreach (var l in made) if (Find.LetterStack.LettersListForReading.Contains(l)) Find.LetterStack.RemoveLetter(l);
                DispatchSettings.SwapForTests(old);
                KitFirstStartCard.Suppressed = suppressed;
                if (k != null && oldPage != null) k.Window.SelectPage(k, oldPage);
                Find.TickManager.CurTimeSpeed = TimeSpeed.Normal;
            }
            foreach (var y in KitUiTest.Frames(2)) yield return y;
            t.CheckNoRedErrors(red0, "no red error of ours");
            if (KitUiTest.ShotDir != null) t.Note(KitUiTest.Shots + " screenshots");
        }
    }
}
