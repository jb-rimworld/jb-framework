// SPDX-License-Identifier: MIT
// fw.dispatch.clip: records the Dispatch clip for the Workshop (07.12.2026): a screenshot of every frame plus its time, into the screenshot
// folder (JB_UI_SHOTS): clip_NNNNN.png and clip_times.txt (seconds since the first frame, one line per frame). tools: ffmpeg concat.
// TEST ONLY (JBFramework.Testing.dll). Run: JB_UI_SHOTS=1 tools/jbmod JBFramework test fw.dispatch.clip <label>
// The toast time is set to 3 s (the slider's lowest value, a real setting) so that a letter docks within the clip.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using JBDispatch;
using RimWorld;
using UnityEngine;
using Verse;

namespace JBFramework.Testing
{
    internal sealed class FwDispatchClipSuite : KitTestSuite
    {
        public override string Name => "fw.dispatch.clip";
        public override bool ExplicitOnly => true;
        public override bool DrivenByFrames => true;
        public override int MaxFrames => 60000;

        string dir; int n; float t0 = -1f; readonly StringBuilder times = new StringBuilder();
        readonly List<Letter> made = new List<Letter>();

        void Grab()
        {
            if (dir == null) return;
            float now = Time.realtimeSinceStartup;
            if (t0 < 0f) t0 = now;
            try { ScreenCapture.CaptureScreenshot(Path.Combine(dir, "clip_" + n.ToString("00000") + ".png")); } catch (Exception e) { Log.Warning("[JBTEST] clip grab: " + e.Message); }
            times.Append((now - t0).ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
            n++;
        }

        readonly StringBuilder marks = new StringBuilder();
        void Mark(string name) { marks.Append((t0 < 0f ? 0f : Time.realtimeSinceStartup - t0).ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)).Append(' ').Append(name).Append('\n'); }

        /// <summary>Records frames for <paramref name="seconds"/> of wall time.</summary>
        IEnumerable<int> Rec(float seconds)
        {
            float until = Time.realtimeSinceStartup + seconds;
            for (int f = 0; f < 4000 && Time.realtimeSinceStartup < until; f++)
            {
                Grab();
                foreach (var y in KitUiTest.Frames(1)) yield return y;
            }
        }

        static void Source(DispatchItem it, string cat)
        {
            switch (cat)
            {
                case "hospitality": DispatchTestApi.SetSource(it, "juliusberger00.hearthharbor", "Hearth & Harbor"); break;
                case "bank": DispatchTestApi.SetSource(it, "juliusberger00.silverline", "Silverline"); break;
                case "hospital": DispatchTestApi.SetSource(it, "juliusberger.rimward", "RimWard"); break;
                case "devil": DispatchTestApi.SetSource(it, "juliusberger00.definitelynotdevmode", "Definitely Not Dev Mode"); break;
                default: DispatchTestApi.SetSource(it, DispatchClassifier.Vanilla, "RimWorld"); break;
            }
        }

        public override IEnumerable<int> Run(TestContext t)
        {
            dir = KitUiTest.ShotDir;
            if (dir == null) { t.Check(false, "JB_UI_SHOTS must be set"); yield break; }
            int red0 = t.Mark();
            var old = DispatchTestUtil.Fresh();
            DispatchSettings.Current.toastSeconds = 3f;
            bool suppressed = KitFirstStartCard.Suppressed;
            KitFirstStartCard.Suppressed = true;
            DispatchItem bundle = null, hosp = null;
            try
            {
                foreach (var l in Find.LetterStack.LettersListForReading.ToList()) Find.LetterStack.RemoveLetter(l);
                var pawns = Find.CurrentMap?.mapPawns.FreeColonists.ToList() ?? new List<Pawn>();
                LookTargets T(int i) => pawns.Count > 0 ? new LookTargets(pawns[i % pawns.Count]) : null;
                Letter Send(string cat, string label, string text, LetterDef def, DispatchTier? tier, LookTargets tg)
                {
                    var l = LetterMaker.MakeLetter(label, text, def, tg);
                    using (Dispatch.Tag(cat, "clip." + label.GetHashCode().ToString("x"), tier, null)) Find.LetterStack.ReceiveLetter(l);
                    made.Add(l);
                    var it = DispatchStore.ItemOf(l); if (it != null) Source(it, cat);
                    return l;
                }
                DispatchItem Rep(string cat, string label, string text, DispatchTier tier)
                {
                    var it = Dispatch.Report(cat, "clip." + label.GetHashCode().ToString("x"), null, label, text, null, tier);
                    Source(it, cat); return it;
                }
                Send("quests", "Quest: The lost tortoise", "A wandering trader asks you to find his tortoise. He swears it is fast.", LetterDefOf.PositiveEvent, DispatchTier.Important, null);
                Send("trade", "Trader caravan arrives", "A caravan from the Iron Union wants to trade. They have steel, silver and opinions.", LetterDefOf.NeutralEvent, DispatchTier.Important, T(0));
                Send("threats", "Raid: Pirate gang", "A gang of eleven pirates is coming from the east. They look hungry.", LetterDefOf.ThreatBig, null, T(1));
                Rep("events", "Aurora", "Beautiful lights in the sky. Your colonists feel a little better.", DispatchTier.Normal);
                Rep("events", "Solar flare ended", "Electronics work again. The cook pretends he noticed.", DispatchTier.Normal);
                Rep("bank", "Silverline: interest paid", "Your savings earned 42 silver this quarter. Do not spend it all at once.", DispatchTier.Low);
                Rep("bank", "Silverline: card payment", "Hetty paid 12 silver for a sandwich. Card fees apply.", DispatchTier.Low);
                Rep("hospital", "RimWard: surgery succeeded", "Hetty's appendix is out. Hetty is not happy about it, but alive.", DispatchTier.Low);
                Rep("hospital", "RimWard: patient discharged", "Bob walks again. Mostly straight.", DispatchTier.Low);
                DispatchTestApi.AdvanceClock(DispatchSettings.Current.toastSeconds + 5f);
                Find.TickManager.CurTimeSpeed = TimeSpeed.Normal;
                var calib = new List<string>();
                foreach (var y in KitUiInput.Calibrate(calib)) yield return y;
                var away = new Vector2(UI.screenWidth * 0.4f, UI.screenHeight * 0.45f);
                if (KitUiInput.Available) KitUiInput.MoveTo(away);
                using (KitUiTest.AtScreenHeight(1080))
                {
                    foreach (var y in KitUiTest.Frames(6)) yield return y;
                    Mark("idle");
                    foreach (var y in Rec(1.0f)) yield return y;                         // idle: three pinned letters, three pills

                    // a normal letter: toast in the lane, then it docks into its pill
                    Mark("letter");
                    var lt = Send("hospitality", "Guests arrived: 4 travellers", "Four travellers took rooms 2, 3 and 5. One of them asked for a quieter room. There is no quieter room.", LetterDefOf.PositiveEvent, DispatchTier.Normal, T(2));
                    hosp = DispatchStore.ItemOf(lt);
                    foreach (var y in Rec(4.6f)) yield return y;

                    // research finishing in a burst: one item, one count
                    Mark("research");
                    string[] projects = { "Electricity", "Batteries", "Solar panels", "Microelectronics", "Hydroponics" };
                    int c = 0;
                    foreach (var p in projects)
                    {
                        bundle = Dispatch.Report("research", "done", "research.done.clip", "Research finished: " + p, "Your researchers finished " + p + ".", null, DispatchTier.Normal);
                        c++;
                        DispatchStore.Relabel(bundle, "Research: " + c + " projects finished", "Five projects in a row. Somebody found the good coffee.");
                        Source(bundle, "research");
                        foreach (var y in Rec(0.45f)) yield return y;
                    }
                    foreach (var y in Rec(1.6f)) yield return y;

                    // hover, click: the drawer
                    Mark("hover");
                    if (KitUiInput.Available)
                    {
                        KitUiInput.MoveTo(DispatchRail.PillRect("research").center);
                        bool shown = false;
                        for (int f = 0; f < 200 && !shown; f++) { Grab(); foreach (var y in KitUiTest.Frames(1)) yield return y; shown = DispatchRail.HoverCardOpen; }
                        foreach (var y in Rec(1.2f)) yield return y;
                        KitUiInput.Down(); foreach (var y in KitUiTest.Frames(2)) yield return y; KitUiInput.Up();
                        for (int f = 0; f < 60 && !DispatchDrawer.IsShown; f++) { Grab(); foreach (var y in KitUiTest.Frames(1)) yield return y; }
                        KitUiInput.MoveTo(away);
                    }
                    else t.Check(false, "no input injector: " + KitUiInput.Problem);
                    Mark("drawer");
                    var d = DispatchDrawer.Open(null);
                    d.SetExpanded(bundle, true);
                    foreach (var y in Rec(2.2f)) yield return y;
                    Mark("filter");
                    d.SetExpanded(bundle, false);
                    d.Filter = "hospitality";
                    foreach (var y in Rec(1.0f)) yield return y;
                    var target = DispatchView.Items("hospitality").FirstOrDefault(i => i.Floor > DispatchTier.Important);
                    var before = target?.Tier;
                    Mark("bell");
                    DispatchUi.Bell(target);
                    foreach (var y in Rec(1.8f)) yield return y;
                    Mark("undo");
                    DispatchView.UndoTierChange();
                    DispatchUndo.Hide();
                    d.Filter = DispatchDrawer.All;
                    foreach (var y in Rec(0.5f)) yield return y;
                    d.Close(false);
                    foreach (var y in Rec(0.6f)) yield return y;

                    // the history window
                    Mark("history");
                    var h = DispatchHistoryWindow.Open(null);
                    h.Selected = bundle;
                    foreach (var y in Rec(2.6f)) yield return y;
                    Mark("end");
                    h.Close(false);
                    foreach (var y in Rec(0.4f)) yield return y;
                }
                t.Note(n + " frames recorded in " + (t0 < 0f ? 0f : Time.realtimeSinceStartup - t0).ToString("0.0") + " s");
            }
            finally
            {
                try { File.WriteAllText(Path.Combine(dir, "clip_times.txt"), times.ToString()); File.WriteAllText(Path.Combine(dir, "clip_marks.txt"), marks.ToString()); } catch { }
                foreach (var w in Find.WindowStack.Windows.Where(x => x is DispatchDrawer || x is DispatchHistoryWindow).ToList()) w.Close(false);
                foreach (var l in made) if (Find.LetterStack.LettersListForReading.Contains(l)) Find.LetterStack.RemoveLetter(l);
                DispatchSettings.SwapForTests(old);
                KitFirstStartCard.Suppressed = suppressed;
                Find.TickManager.CurTimeSpeed = TimeSpeed.Normal;
            }
            t.CheckNoRedErrors(red0, "no red error of ours");
        }
    }
}
