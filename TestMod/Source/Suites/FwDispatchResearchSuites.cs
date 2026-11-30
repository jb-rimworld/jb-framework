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
                var expected = DefDatabase<ResearchProjectDef>.AllDefsListForReading.Where(DispatchResearchTestUtil.Startable)
                    .OrderBy(d => d.CostApparent - d.ProgressApparent).ThenBy(d => d.defName).FirstOrDefault();
                yield return 2;
                t.Check(expected != null && rm.GetProject() == expected, "auto-pick took the cheapest remaining (" + expected?.defName + " vs " + rm.GetProject()?.defName + ")");
                var cheapest = DispatchResearchTestApi.PickAuto(DefDatabase<ResearchProjectDef>.AllDefsListForReading, DispatchResearchPick.Cheapest);
                t.Check(cheapest != null && DefDatabase<ResearchProjectDef>.AllDefsListForReading.Where(DispatchResearchTestUtil.Startable).All(d => d.CostApparent >= cheapest.CostApparent - 1e-3f), "Cheapest rule picks the lowest total cost (" + cheapest?.defName + ")");
                DispatchResearchTestUtil.Clean();
                DispatchResearchSettings.AutoPick = false;
                rm.FinishProject(DispatchResearchTestUtil.Startables(1).First(), true, null, true);
                yield return 2;
                t.Check(rm.GetProject() == null, "auto-pick off: nothing is started");
                DispatchResearchSettings.AutoPick = true;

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
                t.Check(vq.QueueDeferred && !vq.AutoPickDeferred, "VRPQ: queue deferred, auto-pick stays");
                t.Check(DispatchResearchCompat.Evaluate(id => id == "notfood.researchpal", false).QueueDeferred, "ResearchPal: queue deferred");
                t.Check(DispatchResearchCompat.Evaluate(_ => false, true).QueueDeferred, "a replaced tab window class defers the queue");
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
                    int letters0 = Find.LetterStack.LettersListForReading.Count;
                    for (int i = 0; i < 3; i++) rm.FinishProject(DispatchResearchTestUtil.Startables(1).First(), true, null, true);
                    var b3 = DispatchResearchTestUtil.Bundles();
                    t.Check(b3.Count == 1 && b3[0].Count == 3, "with a second mod sending a letter per project: still one bundle of 3 (" + b3.Count + ")");
                    var strays = DispatchStore.All.Where(i => i.Kind == DispatchItemKind.Letter && i.Category == "research" && !i.Dismissed).ToList();
                    t.Check(strays.Count == 0 && Find.LetterStack.LettersListForReading.Count <= letters0, "the duplicate letters were adopted (" + strays.Count + " left, stack " + Find.LetterStack.LettersListForReading.Count + " vs " + letters0 + ")");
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

        static void FakeAutoCloseLetter(ResearchProjectDef __0, bool __1)
        {
            if (!__1) return;
            string label = "ResearchFinished".Translate(__0.LabelCap).Resolve();
            Find.LetterStack.ReceiveLetter(label, label + "\n\n" + __0.description, LetterDefOf.PositiveEvent);
        }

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
                var queue = q.Take(2).Select(d => d.defName).ToList();
                var more = DispatchResearchTestUtil.Startables(1, q.ToArray());
                if (more.Count > 0) queue.Add(more[0].defName);
                foreach (var n in queue) DispatchResearch.Enqueue(n);
                var names = DispatchResearch.Queue.ToList();
                t.Check(names.Count >= 2, "phase 1: queue has entries (" + string.Join(",", names) + ")");
                var b = DispatchResearchTestUtil.Bundles();
                t.Check(b.Count == 1 && b[0].Count == 3, "phase 1: one bundle of 3");
                t.SaveGame(SaveName);
                string key = DispatchSidecar.WorldKey();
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
            bool headRan = rm.GetProject()?.defName == expect[0] && now.SequenceEqual(expect.Skip(1));   // the loaded queue is alive: its head may have started already
            t.Check(now.SequenceEqual(expect) || headRan, "the queue came back: " + string.Join(",", now) + " (expected " + string.Join(",", expect) + ", current " + rm.GetProject()?.defName + ")");
            var b2 = DispatchResearchTestUtil.Bundles();
            t.Check(b2.Count == 1 && b2[0].Count == 3 && b2[0].Children.Count == 3, "the research bundle came back with 3 entries");
            string rws = GenFilePaths.FilePathForSavedGame(t.LoadedSave);
            string text = File.Exists(rws) ? File.ReadAllText(rws) : null;
            t.Check(text != null && text.IndexOf("JBDispatch", StringComparison.OrdinalIgnoreCase) < 0, "nothing of JBDispatch is in the .rws");
            // the loaded queue is alive: nothing running, the 250-tick fallback starts its head
            DispatchResearchTestApi.SetCompat(_ => false, false);
            var cur2 = rm.GetProject(); if (cur2 != null) rm.StopProject(cur2);
            var before = DispatchResearch.Queue.ToList();
            yield return 260;
            t.Check(rm.GetProject() != null && (before.Count == 0 || rm.GetProject().defName == before[0]), "after the load the queue starts by itself (" + rm.GetProject()?.defName + ")");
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
                DispatchResearchTestApi.SetCompat(null, null);
                DispatchResearchTestUtil.Clean();
                DispatchSettings.SwapForTests(old);
            }
            t.CheckNoRedErrors(red0, "no red error of ours");
        }
    }
}
