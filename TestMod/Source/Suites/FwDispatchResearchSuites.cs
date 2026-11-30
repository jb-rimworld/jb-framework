// SPDX-License-Identifier: MIT
// fw.dispatch.research*: the research part of Dispatch (contract section 3.6 and 6 "research").
//   fw.dispatch.research       one game: no dialog, bundle of 12, queue/auto-pick on the next tick, deferral, Research Whatever messages, Rimling import
//   fw.dispatch.research.save  two phases (jbmod JBFramework twophase <label> fw.dispatch.research.save): the queue and the bundle survive save/load
//   fw.dispatch.research.tab   frames suite: the research tab with the queue panel (JB_UI_SHOTS=1 for pictures)
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using JBDispatch;
using RimWorld;
using UnityEngine;
using Verse;

namespace JBFramework.Testing
{
    internal static class DispatchResearchTestUtil
    {
        public static bool Startable(ResearchProjectDef d) => DispatchResearchTestApi.Queueable(d) && !d.IsFinished && d.CanStartNow;

        public static List<ResearchProjectDef> Startables(int n, params ResearchProjectDef[] except)
            => DefDatabase<ResearchProjectDef>.AllDefsListForReading.Where(d => Startable(d) && !except.Contains(d)).OrderBy(d => d.baseCost).ThenBy(d => d.defName).Take(n).ToList();

        public static List<DispatchItem> Bundles(string prefix = "research.done#")
            => DispatchStore.All.Where(i => i.BundleKey != null && i.BundleKey.StartsWith(prefix, StringComparison.Ordinal) && !i.Dismissed).ToList();

        public static int Dialogs() => Find.WindowStack.Windows.Count(w => w is Dialog_NodeTree);

        public static void CloseDialogs() { foreach (var w in Find.WindowStack.Windows.Where(w => w is Dialog_NodeTree).ToList()) Find.WindowStack.TryRemove(w, true); }

        public static void Clean()
        {
            DispatchSidecar.Extra.Remove(DispatchResearch.QueueKey);
            DispatchSidecar.Extra.Remove("research.digest");
            DispatchSidecar.Extra.Remove(DispatchResearch.ImportedKey);
            DispatchResearchTestApi.Reset();
            var rm = Find.ResearchManager;
            var cur = rm.GetProject();
            if (cur != null) rm.StopProject(cur);
            DispatchResearchTestApi.ClearStopped();   // Stop is remembered now; a test that cleans up did not mean it
        }
    }

    /// <summary>Stand-in for Rimling's game component (the import finds it by type name).</summary>
    public sealed class RimlingStubComp : GameComponent
    {
        public List<string> researchQueue = new List<string>();
        public RimlingStubComp(Game game) { }
    }

    internal sealed class FwDispatchResearchSuite : KitTestSuite
    {
        public override string Name => "fw.dispatch.research";
        public override int MaxTicks => 9000;
        public override bool ExplicitOnly => true;

        public override IEnumerable<int> Run(TestContext t)
        {
            int red0 = t.Mark();
            var old = DispatchTestUtil.Fresh();
            DispatchResearchTestApi.SetCompat(_ => false, false);
            var rm = Find.ResearchManager;
            try
            {
                DispatchResearchTestUtil.Clean();
                t.Check(DispatchEngine.Intercepting, "engine intercepts");
                t.Check(DispatchResearchSettings.Popup == DispatchResearchPopup.Notification && DispatchResearchSettings.Bundle == DispatchResearchBundle.Smart
                    && DispatchResearchSettings.Started == DispatchResearchStarted.Fold && DispatchResearchSettings.Queue && DispatchResearchSettings.AutoPick, "defaults: popup Notification, bundle Smart, started Fold, queue on, auto-pick on");

                // ------------------------------------------------------------------------------ 12 projects in one tick
                int dlg0 = DispatchResearchTestUtil.Dialogs();
                int finishedBefore = DefDatabase<ResearchProjectDef>.AllDefsListForReading.Count(d => d.IsFinished);
                int made = 0;
                for (int i = 0; i < 12; i++)
                {
                    var d = DispatchResearchTestUtil.Startables(1).FirstOrDefault();
                    if (d == null) break;
                    rm.FinishProject(d, true, null, true);
                    made++;
                }
                t.Check(made == 12, "12 projects finished by cheat in one tick (" + made + ")");
                t.Check(DispatchResearchTestUtil.Dialogs() == dlg0, "no research dialog appeared (" + DispatchResearchTestUtil.Dialogs() + ")");
                var bundles = DispatchResearchTestUtil.Bundles();
                t.Check(bundles.Count == 1 && bundles[0].Count == 12 && bundles[0].Children.Count == 12, "one bundle item with count 12 (" + bundles.Count + " bundles, count " + (bundles.Count > 0 ? bundles[0].Count : -1) + ")");
                t.Check(bundles.Count == 1 && bundles[0].Category == "research" && bundles[0].Label.Contains("12"), "the bundle is in category research and labelled with the count (" + (bundles.Count > 0 ? bundles[0].Label : "") + ")");
                t.Check(DispatchResearchTestApi.ContextDepth == 0, "the FinishProject context is closed (depth " + DispatchResearchTestApi.ContextDepth + ")");
                t.Check(DefDatabase<ResearchProjectDef>.AllDefsListForReading.Count(d => d.IsFinished) >= finishedBefore + 12, "the projects are finished");
                t.CheckNoRedErrors(red0, "no red error (recursion, nested finish)");
                // a prerequisite chain finished by one cheat call is one burst too
                var chainTop = DefDatabase<ResearchProjectDef>.AllDefsListForReading.Where(d => !d.IsFinished && DispatchResearchTestApi.Queueable(d) && d.prerequisites != null && d.prerequisites.Count(p => !p.IsFinished) >= 1 && d.prerequisites.All(p => p.prerequisites == null || p.prerequisites.All(q => q.IsFinished) || true)).OrderBy(d => d.baseCost).FirstOrDefault();
                if (chainTop != null)
                {
                    int unfinished = ChainSize(chainTop);
                    rm.FinishProject(chainTop, true, null, true);
                    var b2 = DispatchResearchTestUtil.Bundles();
                    t.Check(b2.Count == 1 && b2[0].Count == 12 + unfinished, "a chain of " + unfinished + " unfinished projects joined the same bundle (count " + (b2.Count > 0 ? b2[0].Count : -1) + ")");
                }
                // silent callers (debug button, scenario start) are not bundled
                int countBefore = DispatchResearchTestUtil.Bundles().Sum(b => b.Count);
                var silent = DispatchResearchTestUtil.Startables(1).FirstOrDefault();
                if (silent != null) rm.FinishProject(silent);
                t.Check(DispatchResearchTestUtil.Bundles().Sum(b => b.Count) == countBefore, "FinishProject without dialog is not reported");
                yield return 2;

                // ------------------------------------------------------------------------------ queue advances on the next tick
                DispatchResearchTestUtil.Clean();
                var two = DispatchResearchTestUtil.Startables(3);
                if (two.Count < 3) { t.Check(false, "need 3 startable projects"); yield break; }
                DispatchResearchSettings.QueueWithPrereqs = false;
                t.Check(DispatchResearch.Enqueue(two[0].defName) && DispatchResearch.Enqueue(two[1].defName), "two projects queued");
                t.Check(DispatchResearch.Queue.SequenceEqual(new[] { two[0].defName, two[1].defName }), "queue order " + string.Join(",", DispatchResearch.Queue));
                rm.FinishProject(two[2], true, null, true);
                t.Check(rm.GetProject() == null, "right after FinishProject nothing was started (no synchronous advance)");
                t.Check(DispatchResearchTestApi.Pending, "the driver waits for the next tick");
                yield return 2;
                t.Check(rm.GetProject() == two[0], "next tick: the queue head is the current project (" + rm.GetProject()?.defName + ")");
                t.Check(DispatchResearch.Queue.SequenceEqual(new[] { two[1].defName }), "started entries leave the queue");
                rm.FinishProject(two[0], true, null, true);
                yield return 2;
                t.Check(rm.GetProject() == two[1] && DispatchResearch.Queue.Count == 0, "and the next one after that (" + rm.GetProject()?.defName + ")");

                // prerequisites are queued visibly, in order; the queue has a maximum
                DispatchResearchTestUtil.Clean();
                DispatchResearchSettings.QueueWithPrereqs = true;
                var deep = DefDatabase<ResearchProjectDef>.AllDefsListForReading.Where(d => !d.IsFinished && DispatchResearchTestApi.Queueable(d) && ChainSize(d) >= 2 && ChainSize(d) <= 6 && ChainQueueable(d)).OrderBy(d => ChainSize(d)).FirstOrDefault();
                if (deep != null)
                {
                    int n = ChainSize(deep);
                    t.Check(DispatchResearch.Enqueue(deep.defName), "a project with open prerequisites can be queued");
                    var q = DispatchResearch.Queue;
                    t.Check(q.Count == n && q[q.Count - 1] == deep.defName, "queue holds its " + (n - 1) + " prerequisites in front (" + string.Join(",", q) + ")");
                    var order = q.Select(n => DefDatabase<ResearchProjectDef>.GetNamed(n)).ToList();
                    bool ordered = true;
                    for (int i = 0; i < order.Count; i++) foreach (var p in order[i].prerequisites ?? new List<ResearchProjectDef>()) { int j = order.IndexOf(p); if (j > i) ordered = false; }
                    t.Check(ordered, "every prerequisite comes before its dependents");
                    DispatchResearchSettings.QueueMax = 1;
                    DispatchResearch.ClearQueue();
                    t.Check(DispatchResearchTestApi.Queueable(deep) && DispatchResearch.Add(deep, false) == DispatchResearchQueueResult.Full, "a chain longer than the maximum is refused (Full)");
                    DispatchResearchSettings.QueueMax = 10;
                    DispatchResearch.ClearQueue();
                }
                else t.Note("no project with a 2..6 chain found");
                var first = DispatchResearchTestUtil.Startables(2);
                DispatchResearch.Enqueue(first[0].defName); DispatchResearch.Enqueue(first[1].defName);
                t.Check(DispatchResearch.Add(first[1], true) == DispatchResearchQueueResult.Moved && DispatchResearch.Queue[0] == first[1].defName, "ctrl-click moves a project to the front");
                t.Check(DispatchResearch.Dequeue(first[0].defName) && !DispatchResearch.Queue.Contains(first[0].defName), "dequeue works");
                var anomaly = DefDatabase<ResearchProjectDef>.AllDefsListForReading.FirstOrDefault(d => d.knowledgeCategory != null);
                if (anomaly != null) t.Check(!DispatchResearch.Enqueue(anomaly.defName), "an Anomaly knowledge project is never queued");
                DispatchResearchTestUtil.Clean();

                // ------------------------------------------------------------------------------ auto-pick: cheapest remaining
                DispatchResearchSettings.AutoPick = true;
                var trigger = DispatchResearchTestUtil.Startables(1).First();
                rm.FinishProject(trigger, true, null, true);
                var expected = DefDatabase<ResearchProjectDef>.AllDefsListForReading.Where(DispatchResearchTestApi.AutoStartable)
                    .OrderBy(d => d.CostApparent - d.ProgressApparent).ThenBy(d => d.defName).FirstOrDefault();
                yield return 2;
                t.Check(expected != null && rm.GetProject() == expected, "auto-pick took the cheapest remaining (" + expected?.defName + " vs " + rm.GetProject()?.defName + ")");
                var cheapest = DispatchResearchTestApi.PickAuto(DefDatabase<ResearchProjectDef>.AllDefsListForReading, DispatchResearchPick.Cheapest);
                t.Check(cheapest != null && DefDatabase<ResearchProjectDef>.AllDefsListForReading.Where(DispatchResearchTestApi.AutoStartable).All(d => d.CostApparent >= cheapest.CostApparent - 1e-3f), "Cheapest rule picks the lowest total cost (" + cheapest?.defName + ")");
                DispatchResearchTestUtil.Clean();
                DispatchResearchSettings.AutoPick = false;
                rm.FinishProject(DispatchResearchTestUtil.Startables(1).First(), true, null, true);
                yield return 2;
                t.Check(rm.GetProject() == null, "auto-pick off: nothing is started");
                DispatchResearchSettings.AutoPick = true;

                // ------------------------------------------------------------------------------ the player's Stop stands (research-1)
                {
                    DispatchResearchTestUtil.Clean();
                    DispatchResearchSettings.AutoPick = true; DispatchResearchSettings.QueueWithPrereqs = false;
                    var st = DispatchResearchTestUtil.Startables(4);
                    DispatchResearch.Enqueue(st[0].defName);
                    rm.SetCurrentProject(st[1]);
                    rm.StopProject(st[1]);
                    t.Check(DispatchResearchTestApi.Stopped && rm.GetProject() == null, "Stop is remembered");
                    yield return 260;
                    t.Check(rm.GetProject() == null && DispatchResearch.Queue.Count == 1, "the 250-tick fallback respects the Stop (queue and auto-pick stay off) (" + rm.GetProject()?.defName + ")");
                    rm.FinishProject(st[2], true, null, true);
                    yield return 2;
                    t.Check(rm.GetProject() == null, "a project finishing elsewhere does not end the Stop");
                    DispatchResearchTestApi.Resume();
                    yield return 2;
                    t.Check(!DispatchResearchTestApi.Stopped && rm.GetProject() == st[0], "Resume starts the queue head (" + rm.GetProject()?.defName + ")");
                    rm.StopProject(st[0]);
                    rm.SetCurrentProject(st[3]);
                    t.Check(!DispatchResearchTestApi.Stopped && rm.GetProject() == st[3], "starting a project ends the Stop");
                    rm.StopProject(st[3]);
                    DispatchResearchSettings.AutoPick = false; DispatchResearchSettings.AutoPick = true;
                    t.Check(!DispatchResearchTestApi.Stopped, "switching the auto-pick back on ends the Stop");
                    // the fallback only drives the queue: with an empty queue and no finish it never picks anything by itself
                    DispatchResearchTestUtil.Clean();
                    yield return 260;
                    t.Check(rm.GetProject() == null, "the 250-tick fallback never auto-picks (" + rm.GetProject()?.defName + ")");
                    DispatchResearchTestApi.SetCompat(id => id == "a3i.mods.vrpq", false);
                    rm.FinishProject(DispatchResearchTestUtil.Startables(1).First(), true, null, true);
                    yield return 2;
                    t.Check(rm.GetProject() == null, "VRPQ active: no auto-pick after a finish either");
                    DispatchResearchTestApi.SetCompat(_ => false, false);
                    DispatchResearchTestUtil.Clean();
                }

                // ------------------------------------------------------------------------------ the auto-pick honours what vanilla checks (research-2)
                {
                    var cand = DispatchResearchTestUtil.Startables(1).First();
                    t.Check(DispatchResearchTestApi.AutoStartable(cand), "a plain startable project is a candidate");
                    var hide0 = cand.hideWhen; bool bt0 = Find.Storyteller.difficulty.allowBigThreats;
                    try
                    {
                        cand.hideWhen = new DifficultyConditionConfig { bigThreatsDisabled = true };
                        Find.Storyteller.difficulty.allowBigThreats = false;
                        t.Check(!DispatchResearchTestApi.AutoStartable(cand) && DispatchResearchTestApi.PickAuto(new[] { cand }, DispatchResearchPick.Cheapest) == null, "a project hidden at this difficulty is not picked");
                    }
                    finally { cand.hideWhen = hide0; Find.Storyteller.difficulty.allowBigThreats = bt0; }
                    var unbuildable = DefDatabase<ResearchProjectDef>.AllDefsListForReading.FirstOrDefault(d => DispatchResearchTestUtil.Startable(d) && DispatchResearchTestApi.HasMissingMemes(d));
                    if (unbuildable != null) t.Check(!DispatchResearchTestApi.AutoStartable(unbuildable) && DispatchResearchTestApi.PickAuto(new[] { unbuildable }, DispatchResearchPick.Cheapest) == null, "a project whose unlocks the ideoligion cannot build is not picked (" + unbuildable.defName + ")");
                    else t.Note("no startable project with missing memes in this colony (Ideology " + ModsConfig.IdeologyActive + ")");
                    // a pick says what it started
                    DispatchTestApi.ResetSession(); DispatchResearchTestApi.Reset();
                    DispatchResearchTestUtil.Clean();
                    DispatchResearchSettings.AutoPick = true;
                    rm.FinishProject(DispatchResearchTestUtil.Startables(1).First(), true, null, true);
                    yield return 2;
                    var picked = rm.GetProject();
                    var said = DispatchStore.All.FirstOrDefault(i => i.Category == "research" && i.KindKey.EndsWith("/autostarted"));
                    t.Check(picked != null && said != null && said.Text.Contains(picked.LabelCap.Resolve()) && said.Tier == DispatchTier.Low, "an auto-pick leaves a (quiet) item naming the project (" + DispatchTestUtil.Describe(said) + ")");
                    DispatchResearchTestUtil.Clean();
                }

                // ------------------------------------------------------------------------------ a growing bundle pulses its tile at most every 30 s
                {
                    DispatchTestApi.ClearAttention();
                    var pb = Dispatch.Report("research", "pulse", "test.pulse", "pulse 1", "pulse 1", null, DispatchTier.Normal);
                    float now0 = UnityEngine.Time.realtimeSinceStartup;
                    t.Check(DispatchStore.AttentionUntil("research") > now0, "a new bundle starts the attention phase");
                    DispatchTestApi.ClearAttention();
                    Dispatch.Report("research", "pulse", "test.pulse", "pulse 2", "pulse 2", null, DispatchTier.Normal);
                    t.Check(pb.Count == 2 && DispatchStore.AttentionUntil("research") <= now0, "a merge within 30 s does not pulse again");
                    DispatchTestApi.AgeMergePulse(31f);
                    Dispatch.Report("research", "pulse", "test.pulse", "pulse 3", "pulse 3", null, DispatchTier.Normal);
                    t.Check(pb.Count == 3 && DispatchStore.AttentionUntil("research") > now0, "a merge after 30 s pulses once more");
                    DispatchTestApi.ClearAttention();
                    Dispatch.Report("research", "pulse", "test.pulse", "pulse 4", "pulse 4", null, DispatchTier.Normal);
                    t.Check(pb.Count == 4 && DispatchStore.AttentionUntil("research") <= now0, "and then not again right away");
                    DispatchView.Dismiss(pb);
                    DispatchTestApi.ClearAttention();
                }

                // ------------------------------------------------------------------------------ deferral (stubbed packageIds)
                var none = DispatchResearchCompat.Evaluate(_ => false, false);
                t.Check(!none.QueueDeferred && !none.AutoPickDeferred && !none.PopupLeftAlone, "no other mod: nothing deferred");
                var rw = DispatchResearchCompat.Evaluate(id => id == "avilmask.researchwhatever", false);
                t.Check(rw.AutoPickDeferred && !rw.QueueDeferred && !rw.PopupLeftAlone, "Research Whatever: auto-pick deferred, queue stays");
                var vq = DispatchResearchCompat.Evaluate(id => id == "a3i.mods.vrpq", false);
                t.Check(vq.QueueDeferred && vq.AutoPickDeferred, "VRPQ: queue and auto-pick deferred (its queue head would race ours)");
                var pal = DispatchResearchCompat.Evaluate(id => id == "notfood.researchpal", false);
                t.Check(pal.QueueDeferred && pal.AutoPickDeferred, "ResearchPal: queue and auto-pick deferred");
                var tabRep = DispatchResearchCompat.Evaluate(_ => false, true);
                t.Check(tabRep.QueueDeferred && tabRep.AutoPickDeferred, "a replaced tab window class defers the queue and the auto-pick");
                var ac = DispatchResearchCompat.Evaluate(id => id == "amro.autocloseresearchpopup", false);
                t.Check(ac.PopupLeftAlone && !ac.QueueDeferred, "Auto Close Research Popup: the dialog flag is left alone");
                var all = DispatchResearchCompat.Evaluate(_ => true, false);
                t.Check(all.QueueDeferred && all.AutoPickDeferred && all.PopupLeftAlone, "everything active: all three defer");
                var rimOn = DispatchResearchCompat.Evaluate(id => id == "juliusberger00.rimling", false, true, true);
                t.Check(rimOn.QueueDeferred && rimOn.AutoPickDeferred && !rimOn.RimlingImportAllowed && rimOn.QueueReason == "Rimling", "Rimling's assist on: queue and auto-pick defer, no import");
                var rimPick = DispatchResearchCompat.Evaluate(id => id == "juliusberger00.rimling", false, true, false);
                t.Check(rimPick.QueueDeferred && rimPick.AutoPickDeferred && rimPick.RimlingImportAllowed, "Rimling auto-pick only: still defer, its queue may be imported");
                var rimOff = DispatchResearchCompat.Evaluate(id => id == "juliusberger00.rimling", false, false, false);
                t.Check(!rimOff.QueueDeferred && !rimOff.AutoPickDeferred && rimOff.RimlingImportAllowed, "Rimling's assist off: Dispatch drives, import allowed");

                // Research Whatever active: the auto-pick does not start anything, the queue still does
                DispatchResearchTestUtil.Clean();
                DispatchResearchTestApi.SetCompat(id => id == "avilmask.researchwhatever", false);
                DispatchResearchTestApi.AdvanceNow();
                t.Check(rm.GetProject() == null, "Research Whatever active: no auto-pick");
                var qd = DispatchResearchTestUtil.Startables(1).First();
                DispatchResearchSettings.QueueWithPrereqs = false;
                DispatchResearch.Enqueue(qd.defName);
                DispatchResearchTestApi.AdvanceNow();
                t.Check(rm.GetProject() == qd, "Research Whatever active: the queue still drives");
                DispatchResearchTestUtil.Clean();
                // VRPQ active: queue refused and not driven
                DispatchResearchTestApi.SetCompat(id => id == "a3i.mods.vrpq", false);
                t.Check(!DispatchResearch.QueueActive && !DispatchResearch.Enqueue(qd.defName), "VRPQ active: the queue is inactive and refuses entries");
                DispatchResearchTestApi.SetCompat(_ => false, false);
                // Auto Close active: the dialog flag is untouched, so vanilla's dialog still comes (the real mod would have removed it)
                DispatchResearchTestApi.SetCompat(id => id == "amro.autocloseresearchpopup", false);
                int d1 = DispatchResearchTestUtil.Dialogs();
                rm.FinishProject(DispatchResearchTestUtil.Startables(1).First(), true, null, true);
                t.Check(DispatchResearchTestUtil.Dialogs() == d1 + 1, "Auto Close active: Dispatch does not touch doCompletionDialog");
                DispatchResearchTestUtil.CloseDialogs();
                DispatchResearchTestApi.SetCompat(_ => false, false);
                DispatchResearchTestUtil.Clean();
                yield return 1;

                // ------------------------------------------------------------------------------ bundle modes
                DispatchTestApi.ResetSession();
                DispatchResearchSettings.BundleWindow = DispatchResearchSettings.WindowMin;   // 300 ticks
                rm.FinishProject(DispatchResearchTestUtil.Startables(1).First(), true, null, true);
                var one = DispatchResearchTestUtil.Bundles();
                t.Check(one.Count == 1 && one[0].Count == 1 && one[0].Label.Length > 0, "a single project: an item with its own label (" + (one.Count > 0 ? one[0].Label : "") + ")");
                yield return 330;
                rm.FinishProject(DispatchResearchTestUtil.Startables(1).First(), true, null, true);
                t.Check(DispatchResearchTestUtil.Bundles().Count == 2, "after the merge window a new bundle starts (" + DispatchResearchTestUtil.Bundles().Count + ")");
                DispatchResearchSettings.BundleWindow = 2500;
                // a read bundle is closed: the next project starts a new one
                var open = DispatchResearchTestUtil.Bundles().Last();
                DispatchView.MarkRead(open);
                rm.FinishProject(DispatchResearchTestUtil.Startables(1).First(), true, null, true);
                t.Check(DispatchResearchTestUtil.Bundles().Count == 3, "a read bundle is not extended");
                DispatchTestApi.ResetSession(); DispatchResearchTestApi.Reset();
                DispatchResearchSettings.Bundle = DispatchResearchBundle.Off;
                for (int i = 0; i < 3; i++) rm.FinishProject(DispatchResearchTestUtil.Startables(1).First(), true, null, true);
                var offItems = DispatchStore.All.Where(i => i.Category == "research" && i.Kind == DispatchItemKind.Synthetic).ToList();
                t.Check(offItems.Count == 3 && offItems.All(i => i.Count == 1), "bundle Off: one item per project (" + offItems.Count + ")");
                DispatchTestApi.ResetSession(); DispatchResearchTestApi.Reset();
                DispatchResearchSettings.Bundle = DispatchResearchBundle.Digest;
                for (int i = 0; i < 3; i++) rm.FinishProject(DispatchResearchTestUtil.Startables(1).First(), true, null, true);
                t.Check(!DispatchStore.All.Any(i => i.Category == "research"), "Digest: no item while projects keep coming");
                DispatchResearchTestApi.FlushDigest();
                var dig = DispatchStore.All.Where(i => i.Category == "research").ToList();
                t.Check(dig.Count == 1 && dig[0].Count == 3, "Digest: one summary of 3 afterwards (" + dig.Count + ")");
                DispatchResearchSettings.Bundle = DispatchResearchBundle.Smart;
                DispatchResearchSettings.Popup = DispatchResearchPopup.Silent;
                DispatchTestApi.ResetSession(); DispatchResearchTestApi.Reset();
                rm.FinishProject(DispatchResearchTestUtil.Startables(1).First(), true, null, true);
                var sil = DispatchStore.All.Where(i => i.Category == "research").ToList();
                t.Check(sil.Count == 1 && sil[0].Tier == DispatchTier.Muted && sil[0].Read && DispatchResearchTestUtil.Dialogs() == d1, "popup Silent: history only, no dialog");
                DispatchResearchSettings.Popup = DispatchResearchPopup.Vanilla;
                int dv = DispatchResearchTestUtil.Dialogs();
                rm.FinishProject(DispatchResearchTestUtil.Startables(1).First(), true, null, true);
                t.Check(DispatchResearchTestUtil.Dialogs() == dv + 1, "popup Vanilla: the vanilla window stays");
                DispatchResearchTestUtil.CloseDialogs();
                DispatchResearchSettings.Popup = DispatchResearchPopup.Notification;
                t.Check(DispatchResearchTestUtil.Dialogs() == d1, "no dialog is left open");

                // ------------------------------------------------------------------------------ duplicate letters (Auto Close, Rimling) are adopted
                DispatchTestApi.ResetSession(); DispatchResearchTestApi.Reset();
                var h = new Harmony("jb.test.dispatch.research.acrp");
                try
                {
                    h.Patch(AccessTools.Method(typeof(ResearchManager), "FinishProject"), postfix: new HarmonyMethod(typeof(FwDispatchResearchSuite), nameof(FakeAutoCloseLetter)));
                    h.Patch(AccessTools.Method(typeof(ResearchManager), "FinishProject"), postfix: new HarmonyMethod(typeof(FwDispatchResearchSuite), nameof(FakeStoryLetter)));
                    int letters0 = Find.LetterStack.LettersListForReading.Count;
                    for (int i = 0; i < 3; i++) rm.FinishProject(DispatchResearchTestUtil.Startables(1).First(), true, null, true);
                    var b3 = DispatchResearchTestUtil.Bundles();
                    t.Check(b3.Count == 1 && b3[0].Count == 3, "with a second mod sending a letter per project: still one bundle of 3 (" + b3.Count + ")");
                    var strays = DispatchStore.All.Where(i => i.Kind == DispatchItemKind.Letter && i.Category == "research" && !i.Dismissed).ToList();
                    t.Check(strays.Count == 0 && Find.LetterStack.LettersListForReading.Count <= letters0 + 3, "the duplicate letters were adopted (" + strays.Count + " left, stack " + Find.LetterStack.LettersListForReading.Count + " vs " + letters0 + ")");
                    // research-4: a letter that something else sends while a project finishes keeps its own classification and stays
                    var story = DispatchStore.All.Where(i => i.Label != null && i.Label.Contains("JBR story letter")).ToList();

                    t.Check(story.Count == 3 && story.All(i => i.Category != "research" && !i.Dismissed), "letters sent while a project finishes are not forced into Research (" + story.Count + " letters, categories " + string.Join(",", story.Select(i => i.Category).Distinct()) + ")");
                    foreach (var l in Find.LetterStack.LettersListForReading.Where(l => l.Label == "JBR story letter").ToList()) Find.LetterStack.RemoveLetter(l);
                }
                finally { h.UnpatchAll(h.Id); }

                // ------------------------------------------------------------------------------ Research Whatever "started" messages
                DispatchTestApi.ResetSession(); DispatchResearchTestApi.Reset();
                DispatchResearchTestApi.SetResearchWhateverTemplates("{0} has started a new research: {1}", "{0} has nothing left to research");
                int arch0 = Find.Archive.ArchivablesListForReading.Count;
                for (int i = 0; i < 6; i++)
                    Messages.Message(new Message("Colonist" + i + " has started a new research: Project" + i, MessageTypeDefOf.PositiveEvent), true);
                var started = DispatchStore.All.Where(i => i.Category == "research" && i.KindKey.EndsWith("/started")).ToList();
                t.Check(started.Count == 6, "the 6 messages are classified research/started (" + started.Count + ")");
                t.Check(DispatchTestUtil.LiveWith("started a new research") == 1, "folded into one live line (" + DispatchTestUtil.LiveWith("started a new research") + ")");
                t.Check(Find.Archive.ArchivablesListForReading.Count >= arch0 + 6, "all 6 are in the Archive");
                DispatchResearchSettings.Started = DispatchResearchStarted.Hide;
                int live0 = DispatchTestUtil.LiveWith("hidden research");
                Messages.Message(new Message("Zed has started a new research: Hidden research", MessageTypeDefOf.PositiveEvent), true);
                var hid = DispatchStore.All.LastOrDefault(i => i.Text.Contains("Hidden research"));
                t.Check(hid != null && hid.Tier == DispatchTier.Muted && hid.Read && DispatchTestUtil.LiveWith("Hidden research") == live0, "Hide: history only, no live line (" + DispatchTestUtil.Describe(hid) + ")");
                DispatchResearchSettings.Started = DispatchResearchStarted.Vanilla;
                Messages.Message(new Message("Yan has started a new research: Plain one", MessageTypeDefOf.PositiveEvent), true);
                var van = DispatchStore.All.LastOrDefault(i => i.Text.Contains("Plain one"));
                t.Check(van != null && !van.KindKey.EndsWith("/started"), "Leave them: not touched (" + DispatchTestUtil.Describe(van) + ")");
                DispatchResearchSettings.Started = DispatchResearchStarted.Fold;
                var rx = DispatchResearchCompat.FromTemplate("{1} hat {0} begonnen (neu)");
                t.Check(rx.IsMatch("Anna hat X.Y begonnen (neu)") && !rx.IsMatch("Anna hat begonnen"), "the template regex copes with order and special characters");

                // ------------------------------------------------------------------------------ messages-9: the started-message tag cannot leak when the call throws
                {
                    DispatchResearchTestApi.SetResearchWhateverTemplates("{0} has started a new research: {1}", "{0} has nothing left to research");
                    var hm = new Harmony("jb.test.dispatch.research.msgthrow");
                    try
                    {
                        hm.Patch(AccessTools.Method(typeof(Messages), "Message", new[] { typeof(Message), typeof(bool) }), postfix: new HarmonyMethod(typeof(FwDispatchResearchSuite), nameof(ThrowingPostfix)) { priority = Priority.First });
                        bool threw = false;
                        try { Messages.Message(new Message("Ann has started a new research: Boom", MessageTypeDefOf.PositiveEvent), true); }
                        catch (Exception) { threw = true; }
                        t.Check(threw, "control: the test patch made Messages.Message throw");
                        t.Check(DispatchTagScope.Current == null, "the tag scope was closed although the call threw (" + DispatchTagScope.Current?.Category + ")");
                    }
                    finally { hm.UnpatchAll(hm.Id); }
                    t.CheckNoRedErrors(red0, "no red error of ours (Dispatch fenced the thrown exception)");
                }

                // ------------------------------------------------------------------------------ research-7: Research Whatever's own notify mode
                {
                    DispatchResearchTestApi.SetCompat(id => id == "avilmask.researchwhatever", false);
                    try
                    {
                        DispatchTestApi.ResetSession(); DispatchResearchTestApi.Reset();
                        int dd = DispatchResearchTestUtil.Dialogs();
                        DispatchResearchTestApi.SetResearchWhateverMode("mute");
                        rm.FinishProject(DispatchResearchTestUtil.Startables(1).First(), true, null, true);
                        var mu = DispatchStore.All.Where(i => i.Category == "research" && i.Kind != DispatchItemKind.Letter).ToList();
                        t.Check(mu.Count == 1 && mu[0].Tier == DispatchTier.Muted && mu[0].Read && DispatchResearchTestUtil.Bundles().Count == 0, "RW mute: one quiet history line, no bundle (" + mu.Count + ")");
                        t.Check(DispatchResearchTestUtil.Dialogs() == dd + 1, "RW mute: Dispatch leaves the dialog flag to Research Whatever (here nobody clears it, so vanilla's window shows)");
                        DispatchResearchTestUtil.CloseDialogs();
                        DispatchTestApi.ResetSession(); DispatchResearchTestApi.Reset();
                        DispatchResearchTestApi.SetResearchWhateverMode("letter");
                        rm.FinishProject(DispatchResearchTestUtil.Startables(1).First(), true, null, true);
                        t.Check(!DispatchStore.All.Any(i => i.Category == "research" && i.Kind == DispatchItemKind.Synthetic), "RW letter mode: Dispatch adds nothing of its own (Research Whatever's letter stands)");
                        DispatchResearchTestUtil.CloseDialogs();
                        DispatchTestApi.ResetSession(); DispatchResearchTestApi.Reset();
                        DispatchResearchTestApi.SetResearchWhateverMode("notice");
                        rm.FinishProject(DispatchResearchTestUtil.Startables(1).First(), true, null, true);
                        t.Check(!DispatchStore.All.Any(i => i.Category == "research" && i.Kind == DispatchItemKind.Synthetic), "RW notice mode: Dispatch adds nothing of its own");
                        DispatchResearchTestUtil.CloseDialogs();
                        DispatchTestApi.ResetSession(); DispatchResearchTestApi.Reset();
                        DispatchResearchTestApi.SetResearchWhateverMode("default");
                        rm.FinishProject(DispatchResearchTestUtil.Startables(1).First(), true, null, true);
                        t.Check(DispatchResearchTestUtil.Bundles().Count == 1 && DispatchResearchTestUtil.Dialogs() == dd, "RW default mode: Dispatch bundles and drops the dialog as usual");
                    }
                    finally { DispatchResearchTestApi.SetResearchWhateverMode(null); DispatchResearchTestApi.SetCompat(_ => false, false); DispatchResearchTestUtil.CloseDialogs(); }
                }

                // ------------------------------------------------------------------------------ research-8: a pending digest is not lost when the engine stops intercepting
                {
                    DispatchTestApi.ResetSession(); DispatchResearchTestApi.Reset();
                    DispatchResearchSettings.Bundle = DispatchResearchBundle.Digest;
                    rm.FinishProject(DispatchResearchTestUtil.Startables(1).First(), true, null, true);
                    t.Check(DispatchSidecar.Extra.ContainsKey("research.digest") && !DispatchStore.All.Any(i => i.Category == "research"), "Digest: pending, nothing shown yet");
                    bool off0 = DispatchEngine.SetTestOff(true);
                    DispatchResearchTestApi.FlushDigest();
                    t.Check(DispatchSidecar.Extra.ContainsKey("research.digest"), "engine off: a failed report keeps the digest");
                    DispatchEngine.SetTestOff(off0);
                    var preset0 = DispatchSettings.Current.preset;
                    DispatchSettings.Current.preset = DispatchPreset.Vanilla;
                    yield return 3;
                    t.Check(!DispatchSidecar.Extra.ContainsKey("research.digest") && DispatchStore.All.Any(i => i.Category == "research"), "switching to the Vanilla preset flushed the digest");
                    DispatchSettings.Current.preset = preset0;
                    DispatchResearchSettings.Bundle = DispatchResearchBundle.Smart;
                    DispatchTestApi.ResetSession(); DispatchResearchTestApi.Reset();
                }

                // ------------------------------------------------------------------------------ Rimling import (once, read only)
                DispatchResearchTestUtil.Clean();
                var stub = Current.Game.GetComponent<RimlingStubComp>();
                bool added = stub == null;
                if (added) stub = new RimlingStubComp(Current.Game);
                stub.researchQueue.Clear();
                var rs = DispatchResearchTestUtil.Startables(2);
                var fin = DefDatabase<ResearchProjectDef>.AllDefsListForReading.First(d => d.IsFinished && d.baseCost > 0f);
                stub.researchQueue.AddRange(new[] { rs[0].defName, "NoSuchProjectEver", fin.defName, rs[1].defName, rs[0].defName });
                if (added) Current.Game.components.Add(stub);
                DispatchResearchTestApi.SetRimlingTypeName(typeof(RimlingStubComp).FullName);
                try
                {
                    DispatchResearchTestApi.RunRimlingImport();
                    t.Check(DispatchResearch.Queue.SequenceEqual(new[] { rs[0].defName, rs[1].defName }), "Rimling queue imported without unknown, finished and duplicate entries (" + string.Join(",", DispatchResearch.Queue) + ")");
                    t.Check(DispatchSidecar.Extra.TryGetValue(DispatchResearch.ImportedKey, out var fl) && fl == "1", "the imported flag is set");
                    t.Check(stub.researchQueue.Count == 5, "Rimling's list is never written to");
                    DispatchResearch.ClearQueue();
                    // while Rimling still runs its own queue nothing is imported; the day it drops it, the import runs once
                    DispatchResearchTestApi.SetRimlingAssist(true, true);
                    DispatchResearchTestApi.RunRimlingImport();
                    t.Check(DispatchResearch.Queue.Count == 0 && !DispatchSidecar.Extra.ContainsKey(DispatchResearch.ImportedKey), "Rimling's queue on: no import, flag not set");
                    DispatchResearchTestApi.AdvanceNow();
                    t.Check(!DispatchResearch.QueueActive, "Rimling's assist on: the queue driver is off");
                    DispatchResearchTestApi.SetRimlingAssist(false, false);
                    DispatchResearchTestApi.RunRimlingImport();
                    t.Check(DispatchResearch.Queue.Count == 2, "Rimling's queue off: imported once");
                    DispatchResearch.ClearQueue();
                }
                finally
                {
                    if (added) Current.Game.components.Remove(stub);
                    DispatchResearchTestApi.SetRimlingTypeName(null);
                    DispatchResearchTestApi.SetRimlingAssist(null, null);
                }
            }
            finally
            {
                DispatchResearchTestApi.SetCompat(null, null);
                DispatchResearchTestUtil.CloseDialogs();
                DispatchResearchTestUtil.Clean();
                DispatchSettings.SwapForTests(old);
            }
            t.CheckNoRedErrors(red0, "no red error of ours");
        }

        // (Dispatch clears doCompletionDialog first, so a postfix cannot read it: these fakes send their letter for every finished project)
        static void FakeAutoCloseLetter(ResearchProjectDef __0)
        {
            string label = "ResearchFinished".Translate(__0.LabelCap).Resolve();
            Find.LetterStack.ReceiveLetter(label, label + "\n\n" + __0.description, LetterDefOf.PositiveEvent);
        }

        static void FakeStoryLetter()
        {
            Find.LetterStack.ReceiveLetter("JBR story letter", "Something else that reacts to a finished project.", LetterDefOf.PositiveEvent);
        }

        static void ThrowingPostfix() => throw new InvalidOperationException("JBR test: Messages.Message throws");

        static int ChainSize(ResearchProjectDef d)
        {
            var seen = new HashSet<ResearchProjectDef>();
            void Walk(ResearchProjectDef x, int depth)
            {
                if (x == null || x.IsFinished || depth > 24 || !seen.Add(x)) return;
                foreach (var p in x.prerequisites ?? new List<ResearchProjectDef>()) Walk(p, depth + 1);
                foreach (var p in x.hiddenPrerequisites ?? new List<ResearchProjectDef>()) Walk(p, depth + 1);
            }
            Walk(d, 0);
            return seen.Count;
        }

        static bool ChainQueueable(ResearchProjectDef d)
        {
            var seen = new HashSet<ResearchProjectDef>(); bool ok = true;
            void Walk(ResearchProjectDef x, int depth)
            {
                if (x == null || x.IsFinished || depth > 24 || !seen.Add(x)) return;
                if (!DispatchResearchTestApi.Queueable(x)) ok = false;
                foreach (var p in x.prerequisites ?? new List<ResearchProjectDef>()) Walk(p, depth + 1);
                foreach (var p in x.hiddenPrerequisites ?? new List<ResearchProjectDef>()) Walk(p, depth + 1);
            }
            Walk(d, 0);
            return ok;
        }
    }


    internal sealed class FwDispatchResearchSaveSuite : KitTestSuite
    {
        public override string Name => "fw.dispatch.research.save";
        public override int MaxTicks => 4000;
        public override bool ExplicitOnly => true;
        public override bool KeepsLoadedGame => true;
        const string SaveName = "jb_dispatch_research";

        public override IEnumerable<int> Run(TestContext t)
        {
            int red0 = t.Mark();
            var rm = Find.ResearchManager;
            string expectPath = Path.Combine(GenFilePaths.SavedGamesFolderPath, "jbdispatch_research_expect.txt");
            if (t.Phase == 1)
            {
                DispatchTestApi.ResetSession();
                DispatchResearchTestApi.SetCompat(_ => false, false);
                DispatchResearchTestUtil.Clean();
                DispatchResearchSettings.QueueWithPrereqs = false;
                DispatchResearchSettings.AutoPick = false;
                var q = DispatchResearchTestUtil.Startables(5);
                for (int i = 2; i < 5; i++) rm.FinishProject(q[i], true, null, true);   // a bundle of 3
                yield return 2;
                var cur = rm.GetProject(); if (cur != null) rm.StopProject(cur);
                rm.SetCurrentProject(q[0]); rm.StopProject(q[0]);   // the player's Stop: it must survive the save and the load
                t.Check(DispatchResearchTestApi.Stopped, "phase 1: the Stop is remembered");
                var queue = q.Take(2).Select(d => d.defName).ToList();
                var more = DispatchResearchTestUtil.Startables(1, q.ToArray());
                if (more.Count > 0) queue.Add(more[0].defName);
                foreach (var n in queue) DispatchResearch.Enqueue(n);
                var names = DispatchResearch.Queue.ToList();
                t.Check(names.Count >= 2, "phase 1: queue has entries (" + string.Join(",", names) + ")");
                var b = DispatchResearchTestUtil.Bundles();
                t.Check(b.Count == 1 && b[0].Count == 3, "phase 1: one bundle of 3");
                t.SaveGame(SaveName);
                string key = DispatchSidecar.GameKey();   // the file is per game: <worldKey>_<fingerprint hash>
                try
                {
                    File.Copy(DispatchSidecar.LastPath, Path.Combine(GenFilePaths.SavedGamesFolderPath, FwDispatchSidecarSuite.CarryPrefix + key + ".xml"), true);
                    File.WriteAllText(expectPath, string.Join(",", names));
                }
                catch (Exception e) { t.Check(false, "carry the sidecar: " + e.Message); }
                t.CheckNoRedErrors(red0, "no red error of ours");
                yield break;
            }
            // ------------------------------------------------------------------------------ phase 2
            var expect = File.ReadAllText(expectPath).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            t.Check(DispatchSidecar.Reads > 0, "the sidecar was read after the load");
            var now = DispatchResearch.Queue.ToList();
            t.Check(now.SequenceEqual(expect), "the queue came back: " + string.Join(",", now) + " (expected " + string.Join(",", expect) + ", current " + rm.GetProject()?.defName + ")");
            t.Check(DispatchResearchTestApi.Stopped, "the player's Stop came back with the load");
            var b2 = DispatchResearchTestUtil.Bundles();
            t.Check(b2.Count == 1 && b2[0].Count == 3 && b2[0].Children.Count == 3, "the research bundle came back with 3 entries");
            string rws = GenFilePaths.FilePathForSavedGame(t.LoadedSave);
            string text = File.Exists(rws) ? File.ReadAllText(rws) : null;
            t.Check(text != null && text.IndexOf("JBDispatch", StringComparison.OrdinalIgnoreCase) < 0, "nothing of JBDispatch is in the .rws");
            // the loaded queue is alive, but the Stop holds: nothing starts by itself; Resume starts its head
            DispatchResearchTestApi.SetCompat(_ => false, false);
            var before = DispatchResearch.Queue.ToList();
            yield return 260;
            t.Check(rm.GetProject() == null && DispatchResearch.Queue.SequenceEqual(before), "after the load the Stop still holds (" + rm.GetProject()?.defName + ")");
            DispatchResearchTestApi.Resume();
            yield return 3;
            t.Check(rm.GetProject() != null && (before.Count == 0 || rm.GetProject().defName == before[0]), "Resume starts the loaded queue (" + rm.GetProject()?.defName + ")");
            DispatchResearchTestApi.SetCompat(null, null);
            t.CheckNoRedErrors(red0, "no red error of ours");
        }
    }

    internal sealed class ResearchSectionWindow : Window
    {
        public override Vector2 InitialSize => new Vector2(620f, 640f);
        public ResearchSectionWindow() { doCloseX = true; absorbInputAroundWindow = false; preventCameraMotion = false; forcePause = false; }
        public override void DoWindowContents(Rect inRect) => DispatchResearchUi.DrawSection(new Rect(0f, 0f, inRect.width, 0f));
    }

    internal sealed class FwDispatchResearchTabSuite : KitTestSuite
    {
        public override string Name => "fw.dispatch.research.tab";
        public override bool ExplicitOnly => true;
        public override bool DrivenByFrames => true;
        public override int MaxFrames => 2000;

        public override IEnumerable<int> Run(TestContext t)
        {
            int red0 = t.Mark();
            var old = DispatchTestUtil.Fresh();
            DispatchResearchTestApi.SetCompat(_ => false, false);
            DispatchResearchTestUtil.Clean();
            try
            {
                var pi = Harmony.GetPatchInfo(AccessTools.Method(typeof(MainTabWindow_Research), "DoWindowContents"));
                t.Check(pi != null && pi.Postfixes.Any(x => x.owner == DispatchEngine.HarmonyId), "the research tab is patched by the engine (failures: " + string.Join("; ", DispatchEngine.Failures) + ")");
                t.Check(MainButtonDefOf.Research.TabWindow?.GetType() == typeof(MainTabWindow_Research), "the tab window is the vanilla class (" + MainButtonDefOf.Research.TabWindow?.GetType() + ")");
                var s = DispatchResearchTestUtil.Startables(4);
                DispatchResearchSettings.QueueWithPrereqs = false;
                Find.TickManager.CurTimeSpeed = TimeSpeed.Paused;
                Find.MainTabsRoot.SetCurrentTab(MainButtonDefOf.Research);
                foreach (var y in t.Frames(12)) yield return y;
                t.Shot("research_tab_empty");
                foreach (var y in t.Frames(4)) yield return y;
                // the tab's own click path (what shift/ctrl-click calls): toggle, front, remove
                DispatchResearchTestApi.TabClick(s[0], false);
                DispatchResearchTestApi.TabClick(s[1], false);
                DispatchResearchTestApi.TabClick(s[2], false);
                DispatchResearchTestApi.TabClick(s[3], true);
                t.Check(DispatchResearch.Queue.SequenceEqual(new[] { s[3].defName, s[0].defName, s[1].defName, s[2].defName }), "shift adds, ctrl puts first (" + string.Join(",", DispatchResearch.Queue) + ")");
                DispatchResearchTestApi.TabClick(s[1], false);
                t.Check(!DispatchResearch.Queue.Contains(s[1].defName), "shift on a queued project removes it");
                foreach (var y in t.Frames(12)) yield return y;
                t.Shot("research_tab_queue");
                foreach (var y in t.Frames(4)) yield return y;
                // ------------------------------------------------------------------------------ real clicks with held modifier keys (research-5, research-6)
                if (!KitUiInput.Available) t.Note("no input injector (" + KitUiInput.Problem + "): the click checks are skipped");
                else
                {
                    DispatchResearchTestUtil.Clean();
                    DispatchResearchSettings.QueueWithPrereqs = false;
                    var nodes = new Dictionary<ResearchProjectDef, Rect>();
                    DispatchResearchTestApi.RecordNodes(nodes);
                    foreach (var y in t.Frames(6)) yield return y;
                    var tab = (MainTabWindow_Research)MainButtonDefOf.Research.TabWindow;
                    var selField = AccessTools.Field(typeof(MainTabWindow_Research), "selectedProject");
                    ResearchProjectDef Sel() => (ResearchProjectDef)selField.GetValue(tab);
                    var region = new Rect(UI.screenWidth * 0.32f, 90f, UI.screenWidth * 0.62f, UI.screenHeight - 200f);
                    var cands = nodes.Where(kv => region.Contains(kv.Value.center) && DispatchResearchTestApi.Queueable(kv.Key) && !kv.Key.IsFinished && !kv.Key.IsHidden && !DispatchResearchTestApi.HasMissingMemes(kv.Key))
                        .OrderBy(kv => kv.Value.x).ThenBy(kv => kv.Value.y).Select(kv => kv.Key).ToList();
                    t.Check(cands.Count >= 4, "the research tab shows at least 4 clickable project nodes (" + cands.Count + " of " + nodes.Count + ")");
                    if (cands.Count >= 4)
                    {
                        var A = cands[0]; var B = cands[1]; var C = cands[2]; var D = cands[3];
                        // selecting a project scrolls the tree: wait until the node stands still, then click its centre
                        IEnumerable<int> Settle(ResearchProjectDef p)
                        {
                            Rect last = Rect.zero; int same = 0;
                            for (int i = 0; i < 60 && same < 3; i++)
                            {
                                foreach (var y in t.Frames(1)) yield return y;
                                var r = nodes.TryGetValue(p, out var rr) ? rr : Rect.zero;
                                if (r == last) same++; else { same = 0; last = r; }
                            }
                        }
                        IEnumerable<int> ClickWith(string key, ResearchProjectDef p)
                        {
                            foreach (var y in Settle(p)) yield return y;
                            foreach (var y in ClickAt(key, nodes[p].center)) yield return y;
                        }
                        IEnumerable<int> ClickAt(string key, Vector2 at)
                        {
                            if (key != null) { KitUiInput.KeyDown(key); foreach (var y in t.Frames(2)) yield return y; }
                            foreach (var y in KitUiInput.Click(at)) yield return y;
                            if (key != null) { KitUiInput.KeyUp(key); foreach (var y in t.Frames(2)) yield return y; }
                        }
                        // a plain click selects (control: the node coordinates are right)
                        foreach (var y in ClickWith(null, B)) yield return y;
                        t.Check(Sel() == B && DispatchResearch.Queue.Count == 0, "plain click selects B and queues nothing (selected " + Sel()?.defName + ")");
                        // shift-click on another, unselected project queues THAT one (not the one selected before)
                        foreach (var y in ClickWith("ShiftLeft", A)) yield return y;
                        t.Check(DispatchResearch.Queue.SequenceEqual(new[] { A.defName }), "shift-click queues the clicked project, not the previous selection (" + string.Join(",", DispatchResearch.Queue) + ")");
                        // the project is selected now: shift-click again takes it out (toggle on an already selected node)
                        foreach (var y in ClickWith("ShiftLeft", A)) yield return y;
                        t.Check(DispatchResearch.Queue.Count == 0, "shift-click on the selected project toggles it out (" + string.Join(",", DispatchResearch.Queue) + ")");
                        foreach (var y in ClickWith("ShiftLeft", C)) yield return y;
                        foreach (var y in ClickWith("ShiftLeft", D)) yield return y;
                        foreach (var y in ClickWith("ControlLeft", B)) yield return y;
                        t.Check(DispatchResearch.Queue.SequenceEqual(new[] { B.defName, C.defName, D.defName }), "ctrl-click puts the project first (" + string.Join(",", DispatchResearch.Queue) + ")");
                        foreach (var y in ClickWith("MetaLeft", D)) yield return y;
                        t.Check(DispatchResearch.Queue.SequenceEqual(new[] { D.defName, B.defName, C.defName }), "cmd-click (macOS) puts the project first (" + string.Join(",", DispatchResearch.Queue) + ")");
                        // vanilla's missing-meme warning comes before such a project is queued
                        var memeNode = nodes.Where(kv => region.Contains(kv.Value.center) && DispatchResearchTestApi.Queueable(kv.Key) && !kv.Key.IsFinished && !kv.Key.IsHidden && DispatchResearchTestApi.HasMissingMemes(kv.Key)).Select(kv => kv.Key).FirstOrDefault();
                        if (memeNode == null) t.Note("no visible project with missing memes here");
                        else
                        {
                            var q1 = DispatchResearch.Queue.ToList();
                            foreach (var y in ClickWith("ShiftLeft", memeNode)) yield return y;
                            var box = Find.WindowStack.Windows.OfType<Dialog_MessageBox>().FirstOrDefault();
                            t.Check(box != null && DispatchResearch.Queue.SequenceEqual(q1), "shift-click on a project with missing memes asks first (dialog " + (box != null) + ", queue " + string.Join(",", DispatchResearch.Queue) + ")");
                            if (box != null) { box.buttonAAction?.Invoke(); Find.WindowStack.TryRemove(box, true); }
                            t.Check(DispatchResearch.Queue.Contains(memeNode.defName), "and confirming queues it");
                            DispatchResearch.Dequeue(memeNode.defName);
                        }
                        t.Check(DispatchTestUtil.LiveWith("Queued") == 0 && DispatchTestUtil.LiveWith("research queue") == 0, "no message is sent for queue clicks");
                        // a modifier click that hits nothing of the tree queues nothing: the sidebar, the chip's neighbourhood, a plain click
                        int q0 = DispatchResearch.Queue.Count;
                        foreach (var y in ClickAt("ShiftLeft", new Vector2(120f, UI.screenHeight * 0.5f))) yield return y;
                        foreach (var y in ClickWith(null, A)) yield return y;
                        t.Check(DispatchResearch.Queue.Count == q0, "a click in the sidebar or without a modifier does not queue (" + DispatchResearch.Queue.Count + " vs " + q0 + ")");
                        // the bottom-right node is clickable (no panel swallows it)
                        nodes.Clear();
                        foreach (var y in t.Frames(3)) yield return y;
                        var corner = nodes.Where(kv => region.Contains(kv.Value.center) && !kv.Key.IsHidden).OrderByDescending(kv => kv.Value.center.x + kv.Value.center.y).First();
                        foreach (var y in ClickWith(null, corner.Key)) yield return y;
                        t.Check(Sel() == corner.Key, "the node nearest the bottom-right corner can be selected (" + corner.Key.defName + ", selected " + Sel()?.defName + ")");
                        // the chip: always one line in the tab strip; its click opens a menu
                        var chip = DispatchResearchTestApi.ChipScreen;
                        t.Check(chip.width > 100f, "the queue chip is drawn in the tab strip (" + KitUiTest.R(chip) + ")");
                        int fm0 = Find.WindowStack.Windows.Count(w => w is FloatMenu);
                        DispatchResearchTestApi.OpenChipMenu();
                        t.Check(Find.WindowStack.Windows.Count(w => w is FloatMenu) == fm0 + 1, "the chip's menu opens");
                        foreach (var w in Find.WindowStack.Windows.Where(w => w is FloatMenu).ToList()) Find.WindowStack.TryRemove(w, true);
                        // Stop is visible: the chip says so
                        DispatchResearchTestApi.SetCompat(_ => false, false);
                        var cur = Find.ResearchManager.GetProject(); if (cur == null) { Find.ResearchManager.SetCurrentProject(A); cur = A; }
                        Find.ResearchManager.StopProject(cur);
                        foreach (var y in t.Frames(8)) yield return y;
                        t.Check(DispatchResearchTestApi.Stopped, "Stop is remembered while the tab is open");
                        t.Shot("research_tab_stopped");
                        foreach (var y in t.Frames(4)) yield return y;
                        DispatchResearchTestApi.ClearStopped();
                    }
                    DispatchResearchTestApi.RecordNodes(null);
                    DispatchResearchTestUtil.Clean();
                }

                // a replaced tab window class: the part steps aside, drawing is untouched
                DispatchResearchTestApi.SetCompat(_ => false, true);
                foreach (var y in t.Frames(12)) yield return y;
                t.Shot("research_tab_deferred");
                foreach (var y in t.Frames(4)) yield return y;
                t.Check(!DispatchResearch.QueueActive, "tab replaced: queue inactive");
                Find.MainTabsRoot.EscapeCurrentTab(false);

                // the settings section (what the settings page embeds): normal, then with Research Whatever and VRPQ active
                DispatchResearchTestApi.SetCompat(_ => false, false);
                var win = new ResearchSectionWindow();
                Find.WindowStack.Add(win); t.KeepOpen(win);
                foreach (var y in t.Frames(12)) yield return y;
                t.Shot("research_settings");
                foreach (var y in t.Frames(4)) yield return y;
                float h1 = DispatchResearchUi.SectionHeight(560f);
                DispatchResearchTestApi.SetCompat(id => id == "avilmask.researchwhatever" || id == "a3i.mods.vrpq" || id == "juliusberger00.rimling", false);
                foreach (var y in t.Frames(12)) yield return y;
                t.Shot("research_settings_deferred");
                foreach (var y in t.Frames(4)) yield return y;
                t.Check(h1 > 200f && DispatchResearchUi.SectionHeight(560f) > 150f, "the settings section reports a height (" + h1 + ")");
                win.Close();
            }
            finally
            {
                DispatchResearchTestApi.RecordNodes(null);
                foreach (var w in Find.WindowStack.Windows.Where(w => w is FloatMenu).ToList()) Find.WindowStack.TryRemove(w, true);
                DispatchResearchTestApi.SetCompat(null, null);
                DispatchResearchTestUtil.Clean();
                DispatchSettings.SwapForTests(old);
            }
            t.CheckNoRedErrors(red0, "no red error of ours");
        }
    }
}
