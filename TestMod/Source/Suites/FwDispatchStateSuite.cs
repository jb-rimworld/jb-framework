// SPDX-License-Identifier: MIT
// fw.dispatch.state: the engine's per-game state and the letter lifecycle after the review (REVIEW.json letters-*, messages-*, packaging-*):
// one sidecar file per game (not per world), records only for the letter they were written for, live floors on load, no empty file over a
// good one, release on quit; docked letters stay in the stack while unread (Archive culling, switch-off, classic column); repeats of a
// quiet message; the player's message mode for Low categories; over-budget and tagged message sources; the host fence counts failures
// in a row; worker-thread messages pass through. One game: jbmod JBFramework test fw.dispatch.state <label>.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Xml;
using HarmonyLib;
using JBDispatch;
using RimWorld;
using Verse;

namespace JBFramework.Testing
{
    internal sealed class FwDispatchStateSuite : KitTestSuite
    {
        public override string Name => "fw.dispatch.state";
        public override int MaxTicks => 6000;
        public override bool ExplicitOnly => true;

        public override IEnumerable<int> Run(TestContext t)
        {
            int red0 = t.Mark();
            var old = DispatchTestUtil.Fresh();
            var made = new List<Letter>();
            var k = Framework.Self;
            try
            {
                Messages.Clear();
                SidecarIdentity(t, made);
                yield return 1;
                RecordsBelongToTheirLetter(t, made);
                yield return 1;
                ArchiveCulling(t, made);
                yield return 1;
                SwitchOff(t, made, k);
                yield return 1;
                Classic(t, made);
                yield return 1;
                ToastsBehindManyItems(t, made);
                Trim(t);
                yield return 1;
                Repeats(t);
                ModeForLowCategories(t);
                Sources(t);
                yield return 1;
                Fence(t, k);
                WorkerThread(t);
                yield return 1;
                Release(t);
            }
            finally
            {
                k.Template.SetSection(KitDispatchHost.Section, true);
                if (k.Guard.IsPaused(KitDispatchHost.Section)) k.Guard.Resume(KitDispatchHost.Section);
                foreach (var l in made) if (Find.LetterStack.LettersListForReading.Contains(l)) Find.LetterStack.RemoveLetter(l);
                DispatchSettings.SwapForTests(old);
                DispatchTestApi.Rebuild();
                Messages.Clear();
            }
            yield return 1;
            t.CheckNoRedErrors(red0, "no red error of ours");
        }

        static Letter Send(List<Letter> made, string label, LetterDef def, string cat, DispatchTier? tier)
        {
            var l = DispatchTestUtil.Letter(label, def);
            if (cat != null) using (Dispatch.Tag(cat, "state", tier, null)) Find.LetterStack.ReceiveLetter(l);
            else Find.LetterStack.ReceiveLetter(l);
            made.Add(l);
            return l;
        }

        static bool InStack(Letter l) => Find.LetterStack.LettersListForReading.Contains(l);

        /// <summary>Writes the sidecar now, lets <paramref name="edit"/> change it on disk, then rebuilds from it.</summary>
        static void EditAndRebuild(Action<XmlDocument> edit)
        {
            DispatchSidecar.Write();
            string path = DispatchSidecar.CurrentPath();
            var doc = new XmlDocument();
            doc.Load(path);
            edit(doc);
            doc.Save(path);
            DispatchTestApi.Rebuild();
        }

        static XmlElement Record(XmlDocument doc, string kind, int id)
            => doc.SelectNodes("/JBDispatchState/items/i").Cast<XmlElement>().FirstOrDefault(e => e.GetAttribute("k") == kind && e.GetAttribute("id") == id.ToString());

        // ------------------------------------------------------------------------------------------------ two games on one seed
        static void SidecarIdentity(TestContext t, List<Letter> made)
        {
            var tm = Find.TickManager;
            string world = DispatchSidecar.WorldKey(), game = DispatchSidecar.GameKey(), fp = DispatchSidecar.GameFingerprint();
            t.Check(world != null && game != null && game.StartsWith(world + "_") && fp.Contains("start=") && fp.Contains("tile="), "file key = world key + game fingerprint (" + game + "; " + fp + ")");
            int start = tm.gameStartAbsTick;
            tm.gameStartAbsTick = start + 2500 * 24 * 15;   // another colony on the same seed (same world key), started a quadrum later
            string otherGame = DispatchSidecar.GameKey(), otherWorld = DispatchSidecar.WorldKey();
            tm.gameStartAbsTick = start;
            t.Check(otherWorld == world && otherGame != game, "a second game on the same seed has the same world key but its own file (" + otherGame + ")");

            // a file of another game (same world key and file name, other fingerprint inside) is ignored completely
            var u = Send(made, "State foreign check", LetterDefOf.PositiveEvent, "hospitality", DispatchTier.Low);
            DispatchSidecar.Extra["research.queue"] = "Electricity";
            EditAndRebuild(doc =>
            {
                var root = doc.DocumentElement;
                root.SetAttribute("game", "start=1;tile=2;scen=Someone else");
                var rec = Record(doc, "L", u.ID); rec?.SetAttribute("r", "1");
                var syn = doc.CreateElement("i"); syn.SetAttribute("k", "S"); syn.SetAttribute("sid", "s_foreign"); syn.SetAttribute("label", "Foreign synthetic"); syn.SetAttribute("tick", "1");
                syn.SetAttribute("c", "bank"); syn.SetAttribute("t", "2"); syn.SetAttribute("f", "4");
                doc.SelectSingleNode("/JBDispatchState/items").AppendChild(syn);
                var ex = doc.CreateElement("extra"); ex.SetAttribute("key", "research.queue"); ex.SetAttribute("value", "ForeignProject"); root.AppendChild(ex);
            });
            var ui = DispatchStore.ItemOf(u);
            t.Check(DispatchSidecar.LastRestore == "other game", "a file with another game's fingerprint is not used (" + DispatchSidecar.LastRestore + ")");
            t.Check(!DispatchSidecar.Extra.ContainsKey("research.queue"), "... its research queue does not come over");
            t.Check(!DispatchStore.All.Any(i => i.Label == "Foreign synthetic"), "... nor its synthetic items");
            t.Check(ui != null && !ui.Read && InStack(u), "... nor its read flags (" + ui + ")");

            // same fingerprint, but the records of letters that exist here by ID describe other letters: still someone else's file
            var extra = new List<Letter>();
            for (int i = 0; i < 3; i++) extra.Add(Send(made, "State same fp " + i, LetterDefOf.PositiveEvent, "events", DispatchTier.Low));
            EditAndRebuild(doc =>
            {
                foreach (var l in extra.Concat(new[] { u })) { var r = Record(doc, "L", l.ID); if (r != null) { r.SetAttribute("at", (l.arrivalTick + 777).ToString()); r.SetAttribute("r", "1"); } }
                var ex = doc.CreateElement("extra"); ex.SetAttribute("key", "research.queue"); ex.SetAttribute("value", "ForeignProject"); doc.DocumentElement.AppendChild(ex);
            });
            t.Check(DispatchSidecar.LastRestore == "other game" && !DispatchSidecar.Extra.ContainsKey("research.queue"), "same fingerprint, but most known IDs are other letters: the file is ignored (" + DispatchSidecar.LastRestore + ")");
            t.Check(extra.All(l => DispatchStore.ItemOf(l) != null && !DispatchStore.ItemOf(l).Read), "... and no read flag moved onto these letters");

            // our own file is used
            DispatchSidecar.Extra["research.queue"] = "Electricity";
            EditAndRebuild(doc => { });
            t.Check(DispatchSidecar.LastRestore == "used" && DispatchSidecar.Extra.TryGetValue("research.queue", out var q) && q == "Electricity", "this game's own file is used (" + DispatchSidecar.LastRestore + ")");
            DispatchSidecar.Extra.Remove("research.queue");
        }

        // ------------------------------------------------------------------------------------------------ older save, other branch
        static void RecordsBelongToTheirLetter(TestContext t, List<Letter> made)
        {
            var quiet = Send(made, "State quiet", LetterDefOf.PositiveEvent, "hospitality", DispatchTier.Low);
            var raid = Send(made, "State raid", LetterDefOf.ThreatBig, null, null);
            // a newer save / another branch gave the same IDs to other letters: read, docked, muted
            EditAndRebuild(doc =>
            {
                foreach (var l in new[] { quiet, raid })
                {
                    var r = Record(doc, "L", l.ID);
                    r.SetAttribute("at", (l.arrivalTick + 1234).ToString()); r.SetAttribute("r", "1"); r.SetAttribute("d", "1"); r.SetAttribute("t", "4"); r.SetAttribute("f", "4");
                }
            });
            var qi = DispatchStore.ItemOf(quiet); var ri = DispatchStore.ItemOf(raid);
            t.Check(DispatchSidecar.LastStaleRecords >= 2, "records of other letters with the same ID are dropped (" + DispatchSidecar.LastStaleRecords + ")");
            t.Check(qi != null && !qi.Read && InStack(quiet), "an older save does not inherit another letter's read flag (" + qi + ")");
            t.Check(ri != null && !ri.Docked && !ri.Read && ri.Tier <= DispatchTier.Important && DispatchView.Lane().Any(e => e.Letter == raid), "a raid letter is not hidden or muted by a stale record (" + ri + ")");

            // a record of the very same letter that says "muted, docked": the live floor still wins
            EditAndRebuild(doc => { var r = Record(doc, "L", raid.ID); r.SetAttribute("d", "1"); r.SetAttribute("t", "4"); r.SetAttribute("f", "4"); });
            ri = DispatchStore.ItemOf(raid);
            t.Check(DispatchSidecar.LastStaleRecords == 0 && ri != null && !ri.Docked && ri.Tier <= DispatchTier.Important, "a matching record cannot make a raid letter quieter than its floor (" + ri + ")");

            // a matching record carries the read flag (and the category the live classifier cannot know without a stack walk)
            EditAndRebuild(doc => { var r = Record(doc, "L", quiet.ID); r.SetAttribute("r", "1"); r.SetAttribute("c", "hospitality"); r.SetAttribute("kind", "hospitality/PositiveEvent/vanilla/state"); r.SetAttribute("t", "3"); });
            qi = DispatchStore.ItemOf(quiet);
            DispatchTestApi.UpdateNow();
            t.Check(qi != null && qi.Read && qi.Category == "hospitality" && !InStack(quiet), "the same letter's read flag and category come back; read, it leaves the stack (" + qi + ")");
            Find.LetterStack.RemoveLetter(raid);
        }

        // ------------------------------------------------------------------------------------------------ Archive culling at 200
        static void ArchiveCulling(TestContext t, List<Letter> made)
        {
            var keep = Send(made, "State keep me", LetterDefOf.PositiveEvent, "hospitality", DispatchTier.Low);
            var ki = DispatchStore.ItemOf(keep);
            t.Check(ki != null && ki.Docked && !ki.Read && InStack(keep), "an unread Low letter docks and stays in the stack");
            for (int i = 0; i < 260; i++) Find.Archive.Add(new Message("State archive filler " + i, MessageTypeDefOf.NeutralEvent));
            int cullable = Find.Archive.ArchivablesListForReading.Count(a => !Find.Archive.IsPinned(a) && a.CanCullArchivedNow);
            t.Check(cullable <= Archive.MaxNonPinnedArchivables && Find.Archive.Contains(keep), "after 260 more Archive entries (cullable " + cullable + ") the unread docked letter is still archived");
            DispatchSidecar.Write();   // a save
            DispatchTestApi.Rebuild();
            ki = DispatchStore.ItemOf(keep);
            t.Check(ki != null && !ki.Read && ki.Docked && InStack(keep), "... and after a rebuild it is still there, unread (" + ki + ")");
        }

        // ------------------------------------------------------------------------------------------------ switch off / guard pause
        static void SwitchOff(TestContext t, List<Letter> made, KitMod k)
        {
            var a = Send(made, "State off A", LetterDefOf.PositiveEvent, "events", null);
            DispatchTestApi.AdvanceClock(DispatchSettings.Current.toastSeconds + 1f);
            var b = Send(made, "State off B", LetterDefOf.PositiveEvent, "hospitality", DispatchTier.Low);
            var c = Send(made, "State off C (read)", LetterDefOf.PositiveEvent, "hospitality", DispatchTier.Low);
            DispatchView.MarkRead(DispatchStore.ItemOf(c));
            t.Check(DispatchStore.ItemOf(a).Docked && DispatchStore.ItemOf(b).Docked && !InStack(c), "two unread letters docked, the read one left the stack");
            k.Template.SetSection(KitDispatchHost.Section, false);
            t.Check(!DispatchEngine.Intercepting && InStack(a) && InStack(b), "section off: both unread letters are in the vanilla column at once");
            k.Template.SetSection(KitDispatchHost.Section, true);
            DispatchTestApi.UpdateNow();
            var ai = DispatchStore.ItemOf(a);
            t.Check(ai != null && ai.Docked && !ai.Read && InStack(a), "back on: they dock again, unread (" + ai + ")");
            // the guard's pause is the same pass-through
            t.ExpectRedError("dispatch-state-guard");
            for (int i = 0; i < 3; i++) k.Guard.Fail(KitDispatchHost.Section, "Dispatch.StateTest", new InvalidOperationException("dispatch-state-guard"));
            t.Check(k.Guard.IsPaused(KitDispatchHost.Section) && InStack(a) && InStack(b), "guard pause: the unread letters are in the vanilla column");
            var guardLetter = Find.LetterStack.LettersListForReading.LastOrDefault(l => DispatchStore.ItemOf(l) == null);
            if (guardLetter != null) Find.LetterStack.RemoveLetter(guardLetter);
            k.Guard.Resume(KitDispatchHost.Section);
        }

        // ------------------------------------------------------------------------------------------------ classic letter column
        static void Classic(TestContext t, List<Letter> made)
        {
            var target = AccessTools.Method(typeof(LetterStack), "LettersOnGUI", new[] { typeof(float) });
            var info = Harmony.GetPatchInfo(target);
            t.Check(info != null && info.Postfixes.Any(p => p.owner == DispatchEngine.HarmonyId), "LettersOnGUI has the postfix that draws the Dispatch button above the classic column");
            DispatchSettings.Current.classicRail = true;
            DispatchSettings.MarkDirty();
            var n = Send(made, "State classic normal", LetterDefOf.PositiveEvent, "events", null);
            var l = Send(made, "State classic low", LetterDefOf.PositiveEvent, "hospitality", DispatchTier.Low);
            DispatchTestApi.AdvanceClock(DispatchSettings.Current.toastSeconds * 2f);
            var ni = DispatchStore.ItemOf(n); var li = DispatchStore.ItemOf(l);
            t.Check(ni != null && !ni.Docked && !ni.Toasting && InStack(n), "classic: a Normal letter stays a visible tile (no toast, no docking) (" + ni + ")");
            t.Check(li != null && !li.Docked && InStack(l) && DispatchView.Lane().Any(e => e.Letter == l), "classic: a Low letter stays a visible tile too");
            DispatchSettings.Current.classicRail = false;
            DispatchSettings.MarkDirty();
            DispatchTestApi.UpdateNow();
            t.Check(ni.Docked && li.Docked && InStack(n) && InStack(l) && !ni.Read, "classic off: the quiet letters dock (unread, hidden in the stack)");
        }

        // ------------------------------------------------------------------------------------------------ toasts and trimming
        static void ToastsBehindManyItems(TestContext t, List<Letter> made)
        {
            var n = Send(made, "State toast", LetterDefOf.PositiveEvent, "events", null);
            var ni = DispatchStore.ItemOf(n);
            DispatchSettings.Current.Rule("bank").mode = (int)DispatchMessageMode.Badge;
            using (Dispatch.Tag("bank", "state.flood")) for (int i = 0; i < 90; i++) Messages.Message(new Message("State flood line " + i, MessageTypeDefOf.PositiveEvent), false);
            DispatchSettings.Current.categories.Remove("bank");
            t.Check(DispatchTestApi.ToastingCount >= 1 && ni.Toasting, "a toasting letter with 90 newer items is on the toast list");
            DispatchTestApi.AdvanceClock(DispatchSettings.Current.toastSeconds + 1f);
            t.Check(ni.Docked && !ni.Toasting, "... and docks when its time is up (" + ni + ")");
        }

        static void Trim(TestContext t)
        {
            int unreadLetters = DispatchStore.All.Count(i => i.Kind == DispatchItemKind.Letter && !i.Read && i.InStack);
            int left = DispatchTestApi.Trim(unreadLetters + 5);
            int msgs = DispatchStore.All.Count(i => i.Kind != DispatchItemKind.Letter);
            t.Check(DispatchStore.All.Count(i => i.Kind == DispatchItemKind.Letter && !i.Read && i.InStack) == unreadLetters, "trim never drops unread letters in the stack");
            t.Check(msgs <= 5 + left, "trim drops unread messages and synthetic items when the player never reads (" + msgs + " left, " + left + " undroppable)");
        }

        // ------------------------------------------------------------------------------------------------ messages
        static void Repeats(TestContext t)
        {
            DispatchSettings.Current.Rule("bank").mode = (int)DispatchMessageMode.Badge;
            int before = DispatchStore.All.Count, archived = Find.Archive.ArchivablesListForReading.Count, dropped0 = DispatchMessages.RepeatsDropped;
            using (Dispatch.Tag("bank", "state.repeat"))
                for (int i = 0; i < 5; i++) Messages.Message("State repeated bank line", MessageTypeDefOf.PositiveEvent, true);
            int added = DispatchStore.All.Count - before;
            t.Check(added == 1 && DispatchMessages.RepeatsDropped - dropped0 == 4, "5 identical badge messages: 1 item, 4 repeats dropped (" + added + ")");
            t.Check(Find.Archive.ArchivablesListForReading.Count(a => a is Message m && m.text == "State repeated bank line") == 1, "... and 1 Archive entry");
            DispatchSettings.Current.Rule("bank").mode = (int)DispatchMessageMode.Fold;
            Messages.Clear();
            using (Dispatch.Tag("bank", "state.fold"))
            {
                Messages.Message("State fold A", MessageTypeDefOf.PositiveEvent, false);
                Messages.Message("State fold B", MessageTypeDefOf.PositiveEvent, false);
                Messages.Message("State fold A", MessageTypeDefOf.PositiveEvent, false);
                Messages.Message("State fold A", MessageTypeDefOf.PositiveEvent, false);
            }
            var line = DispatchMessages.BurstLine("bank");
            t.Check(line != null && line.text.Contains("2") && !line.text.Contains("4"), "Fold counts only new lines, not repeats (" + line?.text + ")");
            DispatchSettings.Current.categories.Remove("bank");
        }

        static void ModeForLowCategories(TestContext t)
        {
            var c = new DispatchClass { Category = "bank", Tier = DispatchTier.Low, BaseTier = DispatchTier.Low };
            t.Check(DispatchMessages.ModeFor(c) == DispatchMessageMode.Badge, "a Low category without a player choice is badge only");
            DispatchSettings.Current.Rule("bank").mode = (int)DispatchMessageMode.Show;
            t.Check(DispatchMessages.ModeFor(c) == DispatchMessageMode.Show, "the player's mode Show for a Low category is used");
            DispatchTestApi.SetFocus(true);
            t.Check(DispatchMessages.ModeFor(c) == DispatchMessageMode.Badge, "focus mode still makes it badge only");
            DispatchTestApi.SetFocus(false);
            DispatchSettings.Current.categories.Remove("bank");
        }

        static void Sources(TestContext t)
        {
            Messages.Clear();
            DispatchClassifier.ResetCaches();
            Message tagged;
            using (Dispatch.Tag("hospitality", "state.src")) Messages.Message(tagged = new Message("State tagged source line", MessageTypeDefOf.PositiveEvent), false);
            var ti = DispatchStore.All.LastOrDefault(i => i.Message == tagged);
            t.Check(ti != null && ti.Category == "hospitality" && ti.Source != null && ti.Source.StartsWith("juliusberger.jbframework.testing"),
                "a tagged message keeps the tag's category and gets its real source (" + DispatchTestUtil.Describe(ti) + ")");
            // over the walk budget, a burst of the same def takes the source walked a moment ago instead of "unknown"
            Message first, over;
            Messages.Message(first = new Message("State budget first line", MessageTypeDefOf.NeutralEvent), false);
            DispatchClassifier.SpendWalkBudgetForTests();
            int inferred = DispatchClassifier.BudgetInferred;
            Messages.Message(over = new Message("State budget other words entirely", MessageTypeDefOf.NeutralEvent), false);
            var fi = DispatchStore.All.LastOrDefault(i => i.Message == first); var oi = DispatchStore.All.LastOrDefault(i => i.Message == over);
            t.Check(oi != null && fi != null && oi.Source == fi.Source && oi.Source != DispatchClassifier.Unknown && oi.Category == fi.Category && DispatchClassifier.BudgetInferred > inferred,
                "over the walk budget: same source and category as the walked message (" + DispatchTestUtil.Describe(oi) + ")");
            DispatchClassifier.ResetCaches();
            Messages.Clear();
        }

        // ------------------------------------------------------------------------------------------------ fence, threads
        static void Fence(TestContext t, KitMod k)
        {
            var host = new StandaloneHost(null);
            t.ExpectRedError("dispatch-fence-test");
            host.Fail("Fence", new InvalidOperationException("dispatch-fence-test"));
            host.Fail("Fence", new InvalidOperationException("dispatch-fence-test"));
            host.Ok("Fence");
            host.Fail("Fence", new InvalidOperationException("dispatch-fence-test"));
            host.Fail("Fence", new InvalidOperationException("dispatch-fence-test"));
            t.Check(!host.Paused, "standalone host: 2 errors, a success, 2 errors: not paused (only errors in a row count)");
            host.Fail("Fence", new InvalidOperationException("dispatch-fence-test"));
            t.Check(host.Paused, "... the third in a row pauses");
            var pauseLetter = Find.LetterStack.LettersListForReading.LastOrDefault();
            if (pauseLetter != null && pauseLetter.Label.ToString().Contains("Dispatch")) Find.LetterStack.RemoveLetter(pauseLetter);

            t.ExpectRedError("dispatch-fence-fw");
            k.Guard.Fail(KitDispatchHost.Section, "Dispatch.Fence", new InvalidOperationException("dispatch-fence-fw"));
            k.Guard.Fail(KitDispatchHost.Section, "Dispatch.Fence", new InvalidOperationException("dispatch-fence-fw"));
            KitDispatchHost.Instance.Ok("Fence");
            k.Guard.Fail(KitDispatchHost.Section, "Dispatch.Fence", new InvalidOperationException("dispatch-fence-fw"));
            t.Check(!k.Guard.IsPaused(KitDispatchHost.Section) && DispatchEngine.Intercepting, "framework host: a success in between resets the count (not paused)");
            k.Guard.Resume(KitDispatchHost.Section);
        }

        static void WorkerThread(TestContext t)
        {
            Messages.Clear();
            int before = DispatchStore.All.Count;
            Exception err = null;
            var th = new Thread(() =>
            {
                try { using (Dispatch.Tag("bank", "state.thread")) Messages.Message(new Message("State worker thread line", MessageTypeDefOf.NeutralEvent), false); }
                catch (Exception e) { err = e; }
            });
            th.Start();
            th.Join(5000);
            t.Check(err == null && DispatchStore.All.Count == before, "a message from a worker thread passes through untouched (" + (err?.Message ?? "no error") + ")");
            Messages.Clear();
        }

        // ------------------------------------------------------------------------------------------------ release on quit
        static void Release(TestContext t)
        {
            DispatchSidecar.Write();
            string path = DispatchSidecar.CurrentPath();
            long size = File.Exists(path) ? new FileInfo(path).Length : -1;
            int writes = DispatchSidecar.Writes;
            DispatchTestApi.ReleaseGame();
            t.Check(DispatchStore.All.Count == 0 && !DispatchTestApi.BuiltForCurrentGame && DispatchView.Items(null).Count == 0, "quit: the store lets go of every item, letter and message");
            DispatchSidecar.Write();
            t.Check(DispatchSidecar.Writes == writes && File.Exists(path) && new FileInfo(path).Length == size, "a write without a rebuilt state does not touch the good file");
            DispatchTestApi.UpdateNow();
            t.Check(DispatchStore.All.Count == 0, "frames after the quit do not bind the released game again");
            DispatchTestApi.Rebuild();
            t.Check(DispatchTestApi.BuiltForCurrentGame && DispatchStore.All.Count > 0, "a rebuild brings the state back (" + DispatchStore.All.Count + " items)");
        }
    }
}
