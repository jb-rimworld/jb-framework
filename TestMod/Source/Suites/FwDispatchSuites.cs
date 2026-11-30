// SPDX-License-Identifier: MIT
// fw.dispatch.*: the Dispatch engine (JBDispatch.dll, hosted by the framework; contract _Planung_Nachrichten/CONTRACT.md section 6).
// classify, letters, messages, latch, passthrough, perf: one game each (jbmod JBFramework test fw.dispatch.<name>).
// sidecar: two phases (jbmod JBFramework twophase <label> fw.dispatch.sidecar); offload: JB_DISPATCH_OFF=1 jbmod JBFramework load <save> --suites fw.dispatch.offload.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using HarmonyLib;
using JBDispatch;
using RimWorld;
using Verse;

namespace JBFramework.Testing
{
    internal static class DispatchTestUtil
    {
        /// <summary>Fresh default settings (Balanced) for the suite; returns the old ones.</summary>
        public static DispatchSettings Fresh()
        {
            var old = DispatchSettings.SwapForTests(new DispatchSettings());
            DispatchTestApi.ResetSession();
            return old;
        }

        public static DispatchItem NewestLetterItem(int countBefore)
        {
            var all = DispatchStore.All;
            for (int i = all.Count - 1; i >= countBefore && i >= 0; i--) if (all[i].Kind == DispatchItemKind.Letter) return all[i];
            return null;
        }

        public static List<DispatchItem> NewItems(int countBefore) => DispatchStore.All.Skip(countBefore).ToList();

        public static Letter Letter(string label, LetterDef def)
        {
            var l = LetterMaker.MakeLetter(label, "Dispatch test letter: " + label, def);
            return l;
        }

        public static string Describe(DispatchItem it) => it == null ? "(no item)" : it.Category + "/" + it.Tier + " [" + it.KindKey + "] step src=" + it.Source;

        /// <summary>Live vanilla messages whose text contains <paramref name="fragment"/>.</summary>
        public static int LiveWith(string fragment) => DispatchMessages.Live?.Count(m => m.text != null && m.text.Contains(fragment)) ?? -1;
    }

    /// <summary>fw.dispatch.classify: real vanilla incidents land in the right category and tier; floors hold; a mod source is found.</summary>
    internal sealed class FwDispatchClassifySuite : KitTestSuite
    {
        public override string Name => "fw.dispatch.classify";
        public override int MaxTicks => 6000;
        public override bool ExplicitOnly => true;

        public override IEnumerable<int> Run(TestContext t)
        {
            int red0 = t.Mark();
            var old = DispatchTestUtil.Fresh();
            try
            {
                t.Check(DispatchEngine.Started && DispatchEngine.Intercepting, "engine runs and intercepts (" + DispatchEngine.Owner + ")");
                var map = t.Map;
                // ---- incidents: real worker run where harmless, else the vanilla incident letter funnel with that incident def
                Expect(t, map, IncidentDefOf.TraderCaravanArrival, "trade", DispatchTier.Important, true);
                Expect(t, map, IncidentDefOf.OrbitalTraderArrival, "trade", DispatchTier.Important, false);
                Expect(t, map, IncidentDefOf.VisitorGroup, "trade", DispatchTier.Important, true);
                Expect(t, map, DefDatabase<IncidentDef>.GetNamedSilentFail("Aurora"), "events", DispatchTier.Normal, true);
                Expect(t, map, IncidentDefOf.WandererJoin, "colonists", DispatchTier.Important, true);
                Expect(t, map, IncidentDefOf.RaidEnemy, "threats", DispatchTier.Critical, false, LetterDefOf.ThreatBig);
                Expect(t, map, IncidentDefOf.ToxicFallout, "threats", DispatchTier.Important, false, LetterDefOf.ThreatSmall);
                yield return 1;

                // ---- quest offer
                int n0 = DispatchStore.All.Count;
                var q = Quest.MakeRaw();
                q.name = "Dispatch test quest";
                Find.QuestManager.Add(q);
                QuestUtility.SendLetterQuestAvailable(q);
                var qi = DispatchTestUtil.NewestLetterItem(n0);
                t.Check(qi != null && qi.Category == "quests" && qi.Tier <= DispatchTier.Important, "quest offer: quests, Important or louder (" + DispatchTestUtil.Describe(qi) + ")");
                if (qi?.Letter != null) Find.LetterStack.RemoveLetter(qi.Letter);
                Find.QuestManager.Remove(q);

                // ---- death of a colonist
                n0 = DispatchStore.All.Count;
                var pawn = PawnGenerator.GeneratePawn(PawnKindDefOf.Colonist, Faction.OfPlayer);
                GenSpawn.Spawn(pawn, t.FreeCellNearCenter(), map);
                pawn.Kill(null);
                var di = DispatchStore.All.Skip(n0).FirstOrDefault(i => i.Kind == DispatchItemKind.Letter && i.Letter?.def == LetterDefOf.Death);
                t.Check(di != null && di.Category == "deaths" && di.Tier <= DispatchTier.Important, "colonist death: deaths, Important or louder (" + DispatchTestUtil.Describe(di) + ")");
                pawn.Corpse?.Destroy();
                yield return 1;

                // ---- floors: the player cannot set them lower
                var s = DispatchSettings.Current;
                s.Rule("threats").tier = (int)DispatchTier.Muted;
                s.Rule("deaths").tier = (int)DispatchTier.Muted;
                s.Rule("events").tier = (int)DispatchTier.Muted;
                n0 = DispatchStore.All.Count;
                var raid = DispatchTestUtil.Letter("Floor raid", LetterDefOf.ThreatBig);
                Find.LetterStack.ReceiveLetter(raid);
                var ri = DispatchStore.ItemOf(raid);
                t.Check(ri != null && ri.Tier <= DispatchTier.Important, "ThreatBig with threats set to Muted stays Important or louder (" + DispatchTestUtil.Describe(ri) + ")");
                var timed = DispatchTestUtil.Letter("Floor timeout", LetterDefOf.NeutralEvent);
                ((LetterWithTimeout)timed).StartTimeout(60000);
                using (Dispatch.Tag("events", "floor.timeout"))
                    Find.LetterStack.ReceiveLetter(timed);
                var ti = DispatchStore.ItemOf(timed);
                t.Check(ti != null && ti.Tier <= DispatchTier.Important && ti.Floor == DispatchTier.Important, "a letter with an active timeout is at least Important even in a muted category (" + DispatchTestUtil.Describe(ti) + ")");
                t.Check(Find.LetterStack.LettersListForReading.Contains(timed), "the timed letter stays in the stack");
                var kindTier = DispatchView.SetKindTier(ti?.KindKey, DispatchTier.Muted, ti?.Floor ?? DispatchTier.Important);
                t.Check(kindTier == DispatchTier.Important, "the bell cannot set a timed kind below Important (" + kindTier + ")");
                t.Check(DispatchView.UndoTierChange(), "tier change can be undone");
                foreach (var l in new[] { raid, timed }) if (Find.LetterStack.LettersListForReading.Contains(l)) Find.LetterStack.RemoveLetter(l);
                s.categories.Clear();

                // ---- a letter from a mod (this test assembly): source and "mods"
                n0 = DispatchStore.All.Count;
                var own = DispatchTestUtil.Letter("Mod letter", LetterDefOf.NeutralEvent);
                Find.LetterStack.ReceiveLetter(own);
                var oi = DispatchStore.ItemOf(own);
                t.Check(oi != null && oi.Category == "mods" && oi.Source != null && oi.Source.StartsWith("juliusberger.jbframework.testing"),
                    "a letter sent from the test assembly is a mod letter with source juliusberger.jbframework.testing (" + DispatchTestUtil.Describe(oi) + ")");
                t.Check(oi != null && oi.KindKey == "mods/NeutralEvent/" + oi.Source, "kind key category/def/source (" + oi?.KindKey + ")");
                // a vanilla-looking letter sent inside a tag scope belongs to the tag
                var tagged = DispatchTestUtil.Letter("Tagged letter", LetterDefOf.NeutralEvent);
                using (Dispatch.Tag("hospitality", "guest.left")) Find.LetterStack.ReceiveLetter(tagged);
                var gi = DispatchStore.ItemOf(tagged);
                t.Check(gi != null && gi.Category == "hospitality" && gi.KindKey.EndsWith("/guest.left"), "a tagged letter takes the tag's category and kind (" + DispatchTestUtil.Describe(gi) + ")");
                // our built-in table maps packageIds
                t.Check(DispatchClassifier.OurMods.TryGetValue("juliusberger00.hearthharbor", out var hh) && hh == "hospitality", "table: Hearth & Harbor → hospitality");
                t.Check(DispatchCategories.All.Count >= 16 && DispatchCategories.Get("threats").IconPath == "JBDispatch/Categories/threats", "16 built-in categories with icon paths JBDispatch/Categories/<key>");
                int icons = DispatchCategories.All.Count(c => c.BuiltIn && ContentFinder<UnityEngine.Texture2D>.Get(c.IconPath, false) != null);
                t.Check(icons == DispatchCategories.All.Count(c => c.BuiltIn), "every built-in category icon resolves (" + icons + ")");
                int sounds = DispatchSounds.All.Count(n => DefDatabase<SoundDef>.GetNamedSilentFail(n) != null);
                t.Check(sounds == 4, "the four ping SoundDefs exist (" + sounds + ")");
                foreach (var l in new[] { own, tagged }) if (Find.LetterStack.LettersListForReading.Contains(l)) Find.LetterStack.RemoveLetter(l);
            }
            finally { DispatchSettings.SwapForTests(old); }
            t.CheckNoRedErrors(red0, "no red error of ours");
        }

        static void Expect(TestContext t, Map map, IncidentDef def, string cat, DispatchTier tier, bool runWorker, LetterDef letterDef = null)
        {
            if (def == null) { t.Note("incident def missing, skipped"); return; }
            int n0 = DispatchStore.All.Count;
            string how = "worker";
            if (runWorker)
            {
                try
                {
                    var parms = StorytellerUtility.DefaultParmsNow(def.category, map);
                    parms.forced = true;
                    def.Worker.TryExecute(parms);
                }
                catch (Exception e) { t.Note(def.defName + " worker threw: " + e.Message); }
            }
            var it = DispatchTestUtil.NewestLetterItem(n0);
            if (it == null)
            {
                how = "letter funnel";
                var parms = new IncidentParms { target = map, faction = Find.FactionManager.RandomNonHostileFaction() };
                IncidentWorker.SendIncidentLetter(def.LabelCap, "Dispatch test: " + def.defName, letterDef ?? def.letterDef ?? LetterDefOf.PositiveEvent, parms, LookTargets.Invalid, def);
                it = DispatchTestUtil.NewestLetterItem(n0);
            }
            t.Check(it != null && it.Category == cat && it.Tier == tier, def.defName + " (" + how + "): " + cat + "/" + tier + " (" + DispatchTestUtil.Describe(it) + ")");
            if (it?.Letter != null && Find.LetterStack.LettersListForReading.Contains(it.Letter)) Find.LetterStack.RemoveLetter(it.Letter);
        }
    }

    /// <summary>fw.dispatch.letters: toast then dock, plain letters leave the stack (Archive keeps them), others hide, Critical stays, pauses.</summary>
    internal sealed class FwDispatchLettersSuite : KitTestSuite
    {
        public override string Name => "fw.dispatch.letters";
        public override int MaxTicks => 6000;
        public override bool ExplicitOnly => true;

        public override IEnumerable<int> Run(TestContext t)
        {
            int red0 = t.Mark();
            var old = DispatchTestUtil.Fresh();
            var prefsPause = Prefs.AutomaticPauseMode;
            var tm = Find.TickManager;
            try
            {
                float toast = DispatchSettings.Current.toastSeconds;
                // ---- Normal: toast, then dock; plain → out of the stack, still archived
                var normal = DispatchTestUtil.Letter("Normal letter", LetterDefOf.PositiveEvent);
                using (Dispatch.Tag("events", "test.normal")) Find.LetterStack.ReceiveLetter(normal);
                var ni = DispatchStore.ItemOf(normal);
                t.Check(ni != null && ni.Tier == DispatchTier.Normal, "the letter is Normal (" + DispatchTestUtil.Describe(ni) + ")");
                t.Check(ni != null && ni.Toasting && ni.ToastRemaining > toast - 1f, "it toasts (" + ni?.ToastRemaining + " s left)");
                t.Check(DispatchView.Lane().Any(e => e.Letter == normal && e.Toast), "it is in the pinned lane as a toast");
                t.Check(Find.LetterStack.LettersListForReading.Contains(normal), "it is in the stack while it toasts");
                DispatchTestApi.AdvanceClock(toast * 0.5f);
                t.Check(ni != null && ni.Toasting, "half way: still toasting");
                DispatchTestApi.AdvanceClock(toast * 0.5f + 1f);
                t.Check(ni != null && ni.Docked && !ni.Toasting, "after the toast time it docks");
                t.Check(Find.LetterStack.LettersListForReading.Contains(normal) && ni.Hidden, "an unread docked letter stays in the stack, hidden (never culled, back at once when Dispatch is off)");
                t.Check(Find.Archive.Contains(normal), "... and is in the Archive");
                t.Check(ni != null && !ni.Read && ni.CountsOnBadge, "... and counts on its tile's badge");
                var tile = DispatchView.Tiles().FirstOrDefault(x => x.Key == "events");
                t.Check(tile != null && tile.Unread >= 1, "the events tile shows it (" + tile?.Unread + ")");
                t.Check(!DispatchView.Lane().Any(e => e.Letter == normal), "it left the pinned lane");

                // ---- paused time does not count
                var normal2 = DispatchTestUtil.Letter("Normal letter 2", LetterDefOf.PositiveEvent);
                using (Dispatch.Tag("events", "test.normal")) Find.LetterStack.ReceiveLetter(normal2);
                var n2 = DispatchStore.ItemOf(normal2);
                float before = n2?.ToastRemaining ?? 0f;
                tm.CurTimeSpeed = TimeSpeed.Paused;
                DispatchTestApi.UpdateNow();
                t.Check(n2 != null && Math.Abs(n2.ToastRemaining - before) < 0.3f, "a paused frame does not eat toast time");
                tm.CurTimeSpeed = TimeSpeed.Normal;

                // ---- Low: docks at once, no toast
                var low = DispatchTestUtil.Letter("Low letter", LetterDefOf.PositiveEvent);
                using (Dispatch.Tag("events", "test.low", DispatchTier.Low, null)) Find.LetterStack.ReceiveLetter(low);
                var li = DispatchStore.ItemOf(low);
                t.Check(li != null && li.Docked && !li.Toasting && li.Hidden && Find.LetterStack.LettersListForReading.Contains(low) && Find.Archive.Contains(low), "Low: docks at once, hidden in the stack, archived");
                // ---- Muted: history only
                var muted = DispatchTestUtil.Letter("Muted letter", LetterDefOf.PositiveEvent);
                using (Dispatch.Tag("events", "test.muted", DispatchTier.Muted, null)) Find.LetterStack.ReceiveLetter(muted);
                var mi = DispatchStore.ItemOf(muted);
                t.Check(mi != null && mi.Docked && !mi.CountsOnBadge, "Muted: docked without a badge");
                t.Check(!Find.LetterStack.LettersListForReading.Contains(muted) && Find.Archive.Contains(muted), "Muted (read at once): a plain letter leaves the stack, the Archive keeps it");

                // ---- non-plain Normal letter (a quest letter): stays in the stack, hidden
                var q = Quest.MakeRaw(); q.name = "Dispatch hidden"; Find.QuestManager.Add(q);
                var np = DispatchTestUtil.Letter("Quest note", LetterDefOf.NeutralEvent);
                ((ChoiceLetter)np).quest = q;
                using (Dispatch.Tag("events", "test.nonplain", DispatchTier.Normal, null)) Find.LetterStack.ReceiveLetter(np);
                var npi = DispatchStore.ItemOf(np);
                t.Check(npi != null && !npi.Plain, "a letter with a quest is not plain");
                DispatchTestApi.AdvanceClock(toast + 1f);
                t.Check(npi != null && npi.Docked && npi.Hidden && Find.LetterStack.LettersListForReading.Contains(np), "a non-plain letter docks but stays in the stack, hidden");
                t.Check(!DispatchView.Lane().Any(e => e.Letter == np), "... and is not drawn in the lane");

                // ---- Critical stays
                var crit = DispatchTestUtil.Letter("Critical letter", LetterDefOf.ThreatBig);
                Find.LetterStack.ReceiveLetter(crit);
                var ci = DispatchStore.ItemOf(crit);
                DispatchTestApi.AdvanceClock(toast * 3f);
                t.Check(ci != null && ci.Tier == DispatchTier.Critical && !ci.Docked && Find.LetterStack.LettersListForReading.Contains(crit), "a Critical letter stays in the stack and the lane");
                t.Check(DispatchView.Lane().Any(e => e.Letter == crit && !e.Toast), "... drawn as a vanilla tile");

                // ---- pause: a Normal letter does not pause; unpause only when the game ran before
                Prefs.AutomaticPauseMode = AutomaticPauseMode.AnyLetter;
                tm.CurTimeSpeed = TimeSpeed.Normal;
                var p1 = DispatchTestUtil.Letter("No pause", LetterDefOf.PositiveEvent);
                using (Dispatch.Tag("events", "test.pause")) Find.LetterStack.ReceiveLetter(p1);
                t.Check(tm.CurTimeSpeed == TimeSpeed.Normal, "with 'pause on any letter' a Normal letter does not pause (" + tm.CurTimeSpeed + ")");
                t.Check(Prefs.AutomaticPauseMode == AutomaticPauseMode.AnyLetter, "Prefs untouched");
                tm.CurTimeSpeed = TimeSpeed.Paused;
                var p2 = DispatchTestUtil.Letter("Stay paused", LetterDefOf.PositiveEvent);
                using (Dispatch.Tag("events", "test.pause")) Find.LetterStack.ReceiveLetter(p2);
                t.Check(tm.CurTimeSpeed == TimeSpeed.Paused, "a game paused before stays paused");
                tm.CurTimeSpeed = TimeSpeed.Normal;
                var p3 = DispatchTestUtil.Letter("Important pauses", LetterDefOf.NeutralEvent);
                using (Dispatch.Tag("trade", "test.pause")) Find.LetterStack.ReceiveLetter(p3);
                t.Check(tm.CurTimeSpeed == TimeSpeed.Paused, "an Important letter still pauses like vanilla");
                tm.CurTimeSpeed = TimeSpeed.Normal;
                Prefs.AutomaticPauseMode = AutomaticPauseMode.Never;
                tm.slower.SignalForceNormalSpeedShort();
                tm.CurTimeSpeed = TimeSpeed.Normal;

                // ---- dismissal sync: a lane letter removed by vanilla code is read; RemoveLetter of a docked hidden one keeps it unread? (it is gone)
                Find.LetterStack.RemoveLetter(crit);
                t.Check(ci != null && ci.Read && !ci.InStack, "a lane letter removed from the stack (right click, other mods) is read");
                Find.LetterStack.RemoveLetter(np);
                DispatchTestApi.UpdateNow();
                t.Check(npi != null && !npi.InStack, "a hidden letter removed by another mod is in sync");
                // view actions
                DispatchView.MarkRead("events");
                t.Check(DispatchView.Tiles().All(x => x.Key != "events" || x.Unread == 0), "MarkRead(category) clears the badge");
                t.Check(!Find.LetterStack.LettersListForReading.Contains(normal) && !Find.LetterStack.LettersListForReading.Contains(low) && Find.Archive.Contains(normal),
                    "read docked plain letters leave the stack (the Archive keeps them)");
                DispatchView.MarkRead(li, false);
                t.Check(!li.Read && li.InStack && Find.LetterStack.LettersListForReading.Contains(low), "marked unread again: back in the stack, hidden");
                DispatchView.MarkRead(li);
                t.Check(li.Read && !Find.LetterStack.LettersListForReading.Contains(low), "... and out again when read");
                DispatchView.Pin(ni, true);
                t.Check(ni.Pinned && Find.Archive.IsPinned(normal), "Pin is the vanilla Archive pin");
                DispatchView.Pin(ni, false);
                DispatchView.Dismiss(ni);
                t.Check(!DispatchView.Items(null).Contains(ni) && Find.Archive.Contains(normal), "Dismiss hides the item, the Archive keeps the letter");
                // report bundles (research worker's API)
                var b1 = Dispatch.Report("research", "finished", "test.bundle", "Project A", "", null, DispatchTier.Normal);
                var b2 = Dispatch.Report("research", "finished", "test.bundle", "Project B", "", null, DispatchTier.Normal);
                DispatchStore.Relabel(b2, "Research: 2 projects finished", null);
                t.Check(b1 != null && b1 == b2 && b2.Count == 2 && b2.Children.Count == 2 && b2.Label.StartsWith("Research: 2"), "Report bundles by key (count 2, two children)");
                foreach (var l in new[] { normal2, p1, p2, p3 }) if (Find.LetterStack.LettersListForReading.Contains(l)) Find.LetterStack.RemoveLetter(l);
                Find.QuestManager.Remove(q);
            }
            finally
            {
                Prefs.AutomaticPauseMode = prefsPause;
                DispatchSettings.SwapForTests(old);
            }
            yield return 1;
            t.CheckNoRedErrors(red0, "no red error of ours");
        }
    }

    /// <summary>fw.dispatch.messages: folding, feedback untouched, Important always shown and on top.</summary>
    internal sealed class FwDispatchMessagesSuite : KitTestSuite
    {
        public override string Name => "fw.dispatch.messages";
        public override int MaxTicks => 3000;
        public override bool ExplicitOnly => true;

        public override IEnumerable<int> Run(TestContext t)
        {
            int red0 = t.Mark();
            var old = DispatchTestUtil.Fresh();
            try
            {
                Messages.Clear();
                var sent = new List<Message>();
                using (Dispatch.Tag("hospitality", "guest.arrived"))
                    for (int i = 1; i <= 10; i++)
                    {
                        var m = new Message("Burst guest " + i + " arrived at the inn", MessageTypeDefOf.NeutralEvent);
                        sent.Add(m);
                        Messages.Message(m, true);
                    }
                var live = DispatchMessages.Live;
                int ours = live.Count(m => sent.Contains(m) || m == DispatchMessages.BurstLine("hospitality"));
                t.Check(ours == 1, "a burst of 10 gives 1 live line (" + ours + ", live " + live.Count + ")");
                var line = DispatchMessages.BurstLine("hospitality");
                t.Check(line != null && line.text.Contains("10") && line.text.Contains("Burst guest 10"), "the live line counts and names the latest (" + line?.text + ")");
                int archived = sent.Count(m => Find.Archive.Contains(m));
                t.Check(archived == 10, "all 10 originals are in the Archive (" + archived + ")");
                int items = DispatchStore.All.Count(i => i.Category == "hospitality" && i.Kind == DispatchItemKind.Message);
                t.Check(items == 10, "10 items in Dispatch (" + items + ")");
                t.Check(DispatchView.Tiles().Any(x => x.Key == "hospitality" && x.Unread == 9), "the 9 folded ones count on the tile");

                // feedback untouched
                int n0 = DispatchStore.All.Count;
                Messages.Message("Dispatch reject feedback", MessageTypeDefOf.RejectInput, false);
                Messages.Message("Dispatch caution feedback", MessageTypeDefOf.CautionInput, false);
                t.Check(DispatchTestUtil.LiveWith("Dispatch reject feedback") == 1 && DispatchTestUtil.LiveWith("Dispatch caution feedback") == 1, "RejectInput and CautionInput show like vanilla");
                t.Check(DispatchStore.All.Count == n0, "feedback is not recorded");

                // Important always shown, even in a muted category; and on top
                DispatchSettings.Current.Rule("hospitality").mode = (int)DispatchMessageMode.Mute;
                Message threat;
                using (Dispatch.Tag("hospitality", "test.threat")) Messages.Message(threat = new Message("Dispatch important threat", MessageTypeDefOf.ThreatSmall), true);
                t.Check(DispatchMessages.Live.Contains(threat), "an Important message shows in a muted category");
                using (Dispatch.Tag("events", "after")) for (int i = 0; i < 3; i++) Messages.Message(new Message("Dispatch later event " + i, MessageTypeDefOf.PositiveEvent), false);
                live = DispatchMessages.Live;
                t.Check(live.Count > 0 && live[live.Count - 1] == threat, "Important stays on top after later messages");
                // badge and mute
                Message badge, mute;
                DispatchSettings.Current.Rule("events").mode = (int)DispatchMessageMode.Badge;
                using (Dispatch.Tag("events", "badge")) Messages.Message(badge = new Message("Dispatch badge only", MessageTypeDefOf.PositiveEvent), true);
                t.Check(!DispatchMessages.Live.Contains(badge) && Find.Archive.Contains(badge) && DispatchStore.All.Any(i => i.Message == badge && !i.Read), "Badge: no live line, archived, unread item");
                using (Dispatch.Tag("hospitality", "mute")) Messages.Message(mute = new Message("Dispatch muted line", MessageTypeDefOf.PositiveEvent), true);
                t.Check(!DispatchMessages.Live.Contains(mute) && Find.Archive.Contains(mute) && DispatchStore.All.Any(i => i.Message == mute && i.Read), "Mute: no line, archived, read item");
                // focus: below Important = badge only
                DispatchSettings.Current.categories.Clear();
                DispatchTestApi.SetFocus(true);
                Message focusMsg;
                using (Dispatch.Tag("events", "focus")) Messages.Message(focusMsg = new Message("Dispatch focus line", MessageTypeDefOf.PositiveEvent), true);
                t.Check(!DispatchMessages.Live.Contains(focusMsg), "in focus mode a Normal message is badge only");
                DispatchTestApi.SetFocus(false);
                t.Check(DispatchTestUtil.LiveWith("While you were busy") == 1, "leaving focus shows one summary line");
                // a non-archived message becomes a synthetic item
                using (Dispatch.Tag("bank", "transfer")) Messages.Message(new Message("Dispatch bank transfer", MessageTypeDefOf.PositiveEvent), false);
                t.Check(DispatchStore.All.Any(i => i.Kind == DispatchItemKind.Synthetic && i.Category == "bank" && i.Label.Contains("bank transfer")), "a non-historical message is kept as a synthetic item");
            }
            finally { DispatchSettings.SwapForTests(old); }
            yield return 1;
            t.CheckNoRedErrors(red0, "no red error of ours");
        }
    }

    /// <summary>fw.dispatch.latch: one patch owner per target; a second Start is a no-op.</summary>
    internal sealed class FwDispatchLatchSuite : KitTestSuite
    {
        public override string Name => "fw.dispatch.latch";
        public override bool ExplicitOnly => true;

        public override IEnumerable<int> Run(TestContext t)
        {
            int red0 = t.Mark();
            t.Check(DispatchEngine.Started && DispatchEngine.Owner != null && DispatchEngine.Owner.StartsWith("framework"), "the framework started the engine (" + DispatchEngine.Owner + ")");
            t.Check(KitDispatchHost.StartedHere, "the framework host holds the latch");
            t.Check((AppDomain.CurrentDomain.GetData(DispatchEngine.LatchKey) as string) == DispatchEngine.Owner, "AppDomain latch " + DispatchEngine.LatchKey + " = owner");
            t.Check(DispatchEngine.Failures.Count == 0, "every patch applied (" + string.Join("; ", DispatchEngine.Failures) + ")");
            t.Check(DispatchEngine.PatchedMethods.Count >= 10, "patched methods: " + DispatchEngine.PatchedMethods.Count);
            Count(t, "before");
            bool second = DispatchEngine.Start(new StandaloneHost(null), "test second start");
            t.Check(!second, "a second Start returns false");
            t.Check(DispatchEngine.Owner.StartsWith("framework"), "the owner did not change");
            Count(t, "after a second Start");
            // the standalone Mod class inside the framework stays invisible and passive
            var mod = LoadedModManager.ModHandles.OfType<JBDispatchMod>().FirstOrDefault();
            t.Check(mod != null && mod.InFramework && mod.SettingsCategory() == "", "JBDispatchMod exists inside the framework pack, hosted: no settings entry");
            t.Check(JBDispatchMod.IsFrameworkPack(Framework.Self?.Content), "the framework's pack (slot id) is recognised as the framework");
            yield return 1;
            t.CheckNoRedErrors(red0, "no red error of ours");
        }

        static void Count(TestContext t, string when)
        {
            int bad = 0;
            foreach (var m in DispatchEngine.PatchedMethods)
            {
                var info = Harmony.GetPatchInfo(m);
                if (info == null) { bad++; t.Note(m.Name + ": no patch info"); continue; }
                int pre = info.Prefixes.Count(p => p.owner == DispatchEngine.HarmonyId), post = info.Postfixes.Count(p => p.owner == DispatchEngine.HarmonyId),
                    fin = info.Finalizers.Count(p => p.owner == DispatchEngine.HarmonyId), tr = info.Transpilers.Count(p => p.owner == DispatchEngine.HarmonyId);
                if (pre > 1 || post > 1 || fin > 1 || tr > 0 || pre + post + fin == 0) { bad++; t.Note(m.DeclaringType?.Name + "." + m.Name + ": " + pre + "/" + post + "/" + fin + "/" + tr); }
            }
            t.Check(bad == 0, "exactly one " + DispatchEngine.HarmonyId + " patch per kind and target, no transpiler (" + when + ")");
        }
    }

    /// <summary>fw.dispatch.passthrough: section off (and guard pause) → vanilla drawing, no interception; the guard's letter gets through natively.</summary>
    internal sealed class FwDispatchPassthroughSuite : KitTestSuite
    {
        public override string Name => "fw.dispatch.passthrough";
        public override int MaxTicks => 3000;
        public override bool ExplicitOnly => true;

        public override IEnumerable<int> Run(TestContext t)
        {
            int red0 = t.Mark();
            var old = DispatchTestUtil.Fresh();
            var k = Framework.Self;
            try
            {
                t.Check(DispatchEngine.Intercepting, "on at start");
                k.Template.SetSection(KitDispatchHost.Section, false);
                t.Check(!k.On(KitDispatchHost.Section) && !DispatchEngine.Observing && !DispatchEngine.Intercepting && !Dispatch.Active, "section off: engine neither observes nor intercepts");
                int n0 = DispatchStore.All.Count;
                var l = DispatchTestUtil.Letter("Off letter", LetterDefOf.PositiveEvent);
                using (Dispatch.Tag("events", "off")) Find.LetterStack.ReceiveLetter(l);
                DispatchTestApi.AdvanceClock(60f);
                t.Check(Find.LetterStack.LettersListForReading.Contains(l) && DispatchStore.ItemOf(l) == null && DispatchStore.All.Count == n0, "a letter stays a plain vanilla letter, nothing recorded");
                Messages.Clear();
                using (Dispatch.Tag("hospitality", "off")) for (int i = 0; i < 5; i++) Messages.Message(new Message("Off burst " + i, MessageTypeDefOf.NeutralEvent), false);
                t.Check(DispatchTestUtil.LiveWith("Off burst") == 5, "messages are not folded (" + DispatchTestUtil.LiveWith("Off burst") + " live)");
                t.Check(Dispatch.Unread(null) == 0, "Unread is 0 while off");
                Find.LetterStack.RemoveLetter(l);
                k.Template.SetSection(KitDispatchHost.Section, true);
                t.Check(DispatchEngine.Intercepting, "back on");

                // the Vanilla preset: observe (history) but change nothing
                DispatchSettings.Current.preset = DispatchPreset.Vanilla;
                var v = DispatchTestUtil.Letter("Vanilla preset letter", LetterDefOf.PositiveEvent);
                using (Dispatch.Tag("events", "vanilla")) Find.LetterStack.ReceiveLetter(v);
                DispatchTestApi.AdvanceClock(60f);
                var vi = DispatchStore.ItemOf(v);
                t.Check(DispatchEngine.Observing && !DispatchEngine.Intercepting && vi != null && !vi.Docked && Find.LetterStack.LettersListForReading.Contains(v), "Vanilla preset: recorded, but the letter stays in the stack and the lane");
                Find.LetterStack.RemoveLetter(v);
                DispatchSettings.Current.preset = DispatchPreset.Balanced;

                // guard pause: 3 failures pause the section, the guard's letter arrives natively
                t.ExpectRedError("dispatch-guard-test");
                for (int i = 0; i < 3; i++) k.Guard.Fail(KitDispatchHost.Section, "Dispatch.Test", new InvalidOperationException("dispatch-guard-test"));
                t.Check(k.Guard.IsPaused(KitDispatchHost.Section) && !DispatchEngine.Observing, "three failures pause the section: pass-through");
                var guardLetter = Find.LetterStack.LettersListForReading.LastOrDefault();
                t.Check(guardLetter != null && guardLetter.Label.ToString().Contains(k.Name) && DispatchStore.ItemOf(guardLetter) == null, "the pause letter is in the stack, untouched (" + guardLetter?.Label.ToString() + ")");
                if (guardLetter != null) Find.LetterStack.RemoveLetter(guardLetter);
                k.Guard.Resume(KitDispatchHost.Section);
                t.Check(DispatchEngine.Intercepting, "resumed");
            }
            finally
            {
                k.Template.SetSection(KitDispatchHost.Section, true);
                DispatchSettings.SwapForTests(old);
            }
            yield return 1;
            t.CheckNoRedErrors(red0, "no red error of ours");
        }
    }

    /// <summary>fw.dispatch.perf: 200 messages in one frame; the engine's share must stay under 5 ms.</summary>
    internal sealed class FwDispatchPerfSuite : KitTestSuite
    {
        public override string Name => "fw.dispatch.perf";
        public override int MaxTicks => 3000;
        public override bool ExplicitOnly => true;

        public override IEnumerable<int> Run(TestContext t)
        {
            int red0 = t.Mark();
            var old = DispatchTestUtil.Fresh();
            try
            {
                // warm up (JIT) with the engine on and off
                Burst("warm", 20, true); DispatchEngine.SetTestOff(true); Burst("warmoff", 20, true); DispatchEngine.SetTestOff(false);
                double best = double.MaxValue, bestOff = double.MaxValue, bestHist = double.MaxValue;
                for (int round = 0; round < 3; round++)
                {
                    DispatchTestApi.ResetSession();
                    best = Math.Min(best, Burst("on" + round, 200, false));
                    DispatchEngine.SetTestOff(true);
                    bestOff = Math.Min(bestOff, Burst("off" + round, 200, false));
                    DispatchEngine.SetTestOff(false);
                    DispatchTestApi.ResetSession();
                    bestHist = Math.Min(bestHist, Burst("hist" + round, 200, true));
                }
                t.Note($"200 messages, one frame: engine on {best:F2} ms, engine off (vanilla) {bestOff:F2} ms, on with Archive {bestHist:F2} ms; stack walks so far {DispatchClassifier.WalksTotal}");
                t.Check(best - bestOff < 5.0, $"the engine's share of 200 messages is under 5 ms ({best - bestOff:F2} ms)");
                t.Check(best < 5.0 + bestOff, "200 messages total within budget");
            }
            finally { DispatchEngine.SetTestOff(false); DispatchSettings.SwapForTests(old); Messages.Clear(); }
            yield return 1;
            t.CheckNoRedErrors(red0, "no red error of ours");
        }

        static readonly string[] Words = { "guest", "cart", "bill", "patient", "trader", "storm", "vault", "pit" };
        static double Burst(string tag, int n, bool historical)
        {
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < n; i++)
                Messages.Message(Words[i % Words.Length] + " " + tag + " number " + i + " did something", MessageTypeDefOf.NeutralEvent, historical);
            sw.Stop();
            return sw.Elapsed.TotalMilliseconds;
        }
    }

    /// <summary>
    /// fw.dispatch.rail (driven by frames): the placeholder rail of the core worker really draws in the map view: pinned lane, tray,
    /// button, lastTopYInt for the alerts, height budget, draw time with 20 items. JB_UI_SHOTS=1 leaves dispatch_rail_placeholder.png.
    /// </summary>
    internal sealed class FwDispatchRailSuite : KitTestSuite
    {
        public override string Name => "fw.dispatch.rail";
        public override bool ExplicitOnly => true;
        public override bool DrivenByFrames => true;
        public override int MaxFrames => 2000;

        public override IEnumerable<int> Run(TestContext t)
        {
            int red0 = t.Mark();
            var old = DispatchTestUtil.Fresh();
            var made = new List<Letter>();
            try
            {
                foreach (var l in Find.LetterStack.LettersListForReading.ToList()) Find.LetterStack.RemoveLetter(l);
                for (int i = 0; i < 3; i++)
                {
                    var l = DispatchTestUtil.Letter("Pinned " + (i + 1), i == 0 ? LetterDefOf.ThreatBig : LetterDefOf.NeutralEvent);
                    using (Dispatch.Tag(i == 0 ? "threats" : "trade", "rail")) Find.LetterStack.ReceiveLetter(l);
                    made.Add(l);
                }
                string[] cats = { "hospitality", "bank", "hospital", "devil", "healing", "research", "events", "mods" };
                int n = 0;
                foreach (var c in cats)
                    for (int i = 0; i < 2; i++, n++)
                    {
                        var l = DispatchTestUtil.Letter(c + " " + i, LetterDefOf.PositiveEvent);
                        using (Dispatch.Tag(c, "rail", DispatchTier.Low, null)) Find.LetterStack.ReceiveLetter(l);
                        made.Add(l);
                    }
                Find.TickManager.CurTimeSpeed = TimeSpeed.Paused;
                // wait until vanilla's 1 s arrival animation of the letters is over (real time)
                float until = UnityEngine.Time.time + 1.6f;
                for (int f = 0; f < 600 && UnityEngine.Time.time < until; f++) foreach (var y in t.Frames(1)) yield return y;
                double best = double.MaxValue, worst = 0;
                for (int f = 0; f < 20; f++) { foreach (var y in t.Frames(1)) yield return y; best = Math.Min(best, DispatchRail.LastRepaintMs); worst = Math.Max(worst, DispatchRail.LastRepaintMs); }
                t.Check(DispatchRail.LastLetters == 3, "the pinned lane draws the 3 letters (" + DispatchRail.LastLetters + ")");
                t.Check(DispatchRail.LastPills >= 6, "the tray draws the category pills (" + DispatchRail.LastPills + " of " + DispatchView.Tiles().Count + ")");
                t.Check(Math.Abs(Find.LetterStack.LastTopY - DispatchRail.LastTop) < 0.5f && DispatchRail.LastTop > 0f, "lastTopYInt is the rail's top (" + DispatchRail.LastTop + ")");
                float budget = Verse.UI.screenHeight * DispatchSettings.Current.railMaxHeight;
                t.Check(DispatchView.Tiles().Count == cats.Length, "one tile per category with unread items (" + DispatchView.Tiles().Count + ")");
                t.Note($"rail draw with {made.Count} letters/items: repaint best {best:F3} ms, worst {worst:F3} ms; rail top {DispatchRail.LastTop:F0}, screen {Verse.UI.screenHeight}, budget {budget:F0}");
                t.Check(best < 0.3, $"the rail draws in under 0.3 ms ({best:F3} ms)");
                t.Shot("dispatch_rail_placeholder");
                foreach (var y in t.Frames(2)) yield return y;
            }
            finally
            {
                foreach (var l in made) if (Find.LetterStack.LettersListForReading.Contains(l)) Find.LetterStack.RemoveLetter(l);
                DispatchSettings.SwapForTests(old);
                Find.TickManager.CurTimeSpeed = TimeSpeed.Normal;
            }
            t.CheckNoRedErrors(red0, "no red error of ours");
        }
    }

    /// <summary>
    /// fw.dispatch.sidecar (two phases: jbmod JBFramework twophase &lt;label&gt; fw.dispatch.sidecar). Phase 1 builds state and saves; the
    /// sidecar is copied into the Saves folder so jbmod carries it over (the fake HOME is new in phase 2), and
    /// <see cref="DispatchSidecarCarrier"/> puts it back before the load. Phase 2 checks the restored state and that the .rws has nothing of
    /// JBDispatch.
    /// </summary>
    internal sealed class FwDispatchSidecarSuite : KitTestSuite
    {
        public override string Name => "fw.dispatch.sidecar";
        public override int MaxTicks => 4000;
        public override bool ExplicitOnly => true;
        public override bool KeepsLoadedGame => true;
        internal const string SaveName = "jb_dispatch_sidecar";
        internal const string CarryPrefix = "jbdispatch_sidecar__";

        public override IEnumerable<int> Run(TestContext t)
        {
            int red0 = t.Mark();
            if (t.Phase == 1)
            {
                DispatchTestApi.ResetSession();
                var unread = DispatchTestUtil.Letter("Sidecar unread", LetterDefOf.PositiveEvent);
                using (Dispatch.Tag("hospitality", "sc.unread", DispatchTier.Low, null)) Find.LetterStack.ReceiveLetter(unread);
                var read = DispatchTestUtil.Letter("Sidecar read", LetterDefOf.PositiveEvent);
                using (Dispatch.Tag("hospitality", "sc.read", DispatchTier.Low, null)) Find.LetterStack.ReceiveLetter(read);
                DispatchView.MarkRead(DispatchStore.ItemOf(read));
                var lane = DispatchTestUtil.Letter("Sidecar lane", LetterDefOf.ThreatSmall);
                Find.LetterStack.ReceiveLetter(lane);
                Message badge;
                DispatchSettings.Current.Rule("bank").mode = (int)DispatchMessageMode.Badge;
                using (Dispatch.Tag("bank", "sc.badge")) Messages.Message(badge = new Message("Sidecar badge message", MessageTypeDefOf.PositiveEvent), true);
                using (Dispatch.Tag("bank", "sc.synthetic")) Messages.Message(new Message("Sidecar synthetic message", MessageTypeDefOf.PositiveEvent), false);
                DispatchSettings.Current.categories.Remove("bank");
                for (int i = 1; i <= 3; i++) Dispatch.Report("research", "finished", "sc.bundle", "Sidecar project " + i, "", null, DispatchTier.Normal);
                DispatchView.Snooze("devil", 60000);
                DispatchSidecar.Extra["research.queue"] = "Electricity,Batteries";
                DispatchSidecar.Extra["research.rimlingImported"] = "1";
                DispatchSidecar.Extra["research.stopped"] = "1";   // a Stop: the research driver leaves the loaded queue alone, so the raw round trip shows
                t.Check(DispatchStore.ItemOf(unread)?.Docked == true && DispatchStore.ItemOf(unread).Hidden && Find.LetterStack.LettersListForReading.Contains(unread), "phase 1: the unread Low letter docked, hidden in the stack");
                t.Check(!Find.LetterStack.LettersListForReading.Contains(read), "phase 1: the read Low letter left the stack");
                int writes = DispatchSidecar.Writes;
                t.SaveGame(SaveName);
                t.Check(DispatchSidecar.Writes > writes && File.Exists(DispatchSidecar.LastPath), "saving wrote the sidecar (" + DispatchSidecar.LastPath + ")");
                string key = DispatchSidecar.WorldKey();
                string gkey = DispatchSidecar.GameKey();
                t.Check(DispatchSidecar.LastPath != null && DispatchSidecar.LastPath.Contains(Path.Combine("Config", DispatchSidecar.FolderName)) && Path.GetFileName(DispatchSidecar.LastPath) == gkey + ".xml"
                    && gkey.StartsWith(key + "_"), "the sidecar lies in Config/JBDispatch/<worldKey>_<game>.xml (" + gkey + ")");
                key = gkey;
                try
                {
                    File.Copy(DispatchSidecar.LastPath, Path.Combine(GenFilePaths.SavedGamesFolderPath, CarryPrefix + key + ".xml"), true);
                    File.WriteAllText(Path.Combine(GenFilePaths.SavedGamesFolderPath, "jbdispatch_expect.txt"),
                        string.Join("\n", "unread=" + unread.ID, "read=" + read.ID, "lane=" + lane.ID, "badge=" + DispatchEngine.MessageId(badge)));
                }
                catch (Exception e) { t.Check(false, "carry the sidecar: " + e.Message); }
                yield return 1;
                t.CheckNoRedErrors(red0, "no red error of ours");
                yield break;
            }

            // ------------------------------------------------------------------------------------------------ phase 2
            var exp = new Dictionary<string, int>();
            try
            {
                foreach (var line in File.ReadAllLines(Path.Combine(GenFilePaths.SavedGamesFolderPath, "jbdispatch_expect.txt")))
                {
                    var p = line.Split('='); if (p.Length == 2 && int.TryParse(p[1], out int v)) exp[p[0]] = v;
                }
            }
            catch (Exception e) { t.Check(false, "expectations from phase 1: " + e.Message); }
            t.Check(DispatchSidecar.Reads > 0, "the sidecar was read after the load (" + DispatchSidecar.LastPath + ")");
            DispatchItem L(string k) => exp.TryGetValue(k, out int id) ? DispatchStore.All.FirstOrDefault(i => i.Kind == DispatchItemKind.Letter && i.LetterId == id) : null;
            var u = L("unread"); var r = L("read"); var ln = L("lane");
            t.Check(u != null && !u.Read && u.Docked && u.Hidden && u.Category == "hospitality", "the unread docked letter is unread again, in its category, hidden in the stack (" + u + ")");
            t.Check(DispatchSidecar.LastRestore == "used" && DispatchSidecar.LastStaleRecords == 0, "the file was this game's (" + DispatchSidecar.LastRestore + ", stale " + DispatchSidecar.LastStaleRecords + ")");
            t.Check(r != null && r.Read && r.Category == "hospitality", "the read letter is read (" + r + ")");
            t.Check(ln != null && !ln.Docked && Find.LetterStack.LettersListForReading.Contains(ln.Letter), "the lane letter is in the stack and the lane (" + ln + ")");
            var bm = exp.TryGetValue("badge", out int bid) ? DispatchStore.All.FirstOrDefault(i => i.Kind == DispatchItemKind.Message && i.MessageId == bid) : null;
            t.Check(bm != null && !bm.Read && bm.Category == "bank", "the unread badge message is unread (" + bm + ")");
            t.Check(DispatchStore.All.Any(i => i.Kind == DispatchItemKind.Synthetic && i.Label.Contains("Sidecar synthetic message")), "the non-archived message came back as a synthetic item");
            var bundle = DispatchStore.All.FirstOrDefault(i => i.BundleKey == "sc.bundle");
            t.Check(bundle != null && bundle.Count == 3 && bundle.Children.Count == 3 && bundle.Children[2].Label == "Sidecar project 3", "the research bundle came back with 3 children");
            t.Check(DispatchView.IsSnoozed("devil"), "the snooze came back");
            t.Check(DispatchSidecar.Extra.TryGetValue("research.queue", out var rq) && rq == "Electricity,Batteries" && DispatchSidecar.Extra.TryGetValue("research.rimlingImported", out var ri) && ri == "1"
                && DispatchSidecar.Extra.TryGetValue("research.stopped", out var rs) && rs == "1", "the research queue, the Stop and the Rimling flag came back (" + string.Join(";", DispatchSidecar.Extra.Select(kv => kv.Key + "=" + kv.Value)) + ")");
            string rws = GenFilePaths.FilePathForSavedGame(t.LoadedSave);
            string text = File.Exists(rws) ? File.ReadAllText(rws) : null;
            t.Check(text != null && text.IndexOf("JBDispatch", StringComparison.OrdinalIgnoreCase) < 0, "the save file has nothing of JBDispatch (" + (text?.Length ?? 0) + " chars)");
            yield return 1;
            t.CheckNoRedErrors(red0, "no red error of ours");
        }
    }

    /// <summary>
    /// fw.dispatch.offload (JB_DISPATCH_OFF=1 jbmod JBFramework load &lt;phase 1 save&gt; --suites fw.dispatch.offload): the section was switched
    /// off before the load (by <see cref="DispatchSidecarCarrier"/>): the load is clean and nothing is recorded.
    /// </summary>
    internal sealed class FwDispatchOffLoadSuite : KitTestSuite
    {
        public override string Name => "fw.dispatch.offload";
        public override bool ExplicitOnly => true;
        public override bool KeepsLoadedGame => true;

        public override IEnumerable<int> Run(TestContext t)
        {
            t.Check(t.LoadedSave != null, "a save was loaded (" + t.LoadedSave + ")");
            t.Check(!Framework.Self.On(KitDispatchHost.Section) && !DispatchEngine.Observing, "Dispatch is off");
            t.Check(DispatchStore.All.Count == 0, "nothing recorded (" + DispatchStore.All.Count + ")");
            t.Check(KitTestLog.Since(0, true).Count == 0, "no red error of ours since the game started");
            yield return 1;
            Framework.Self.Template.SetSection(KitDispatchHost.Section, true);
        }
    }

    /// <summary>Test-run helper (never in a release): puts a carried sidecar back before a load; switches Dispatch off on request.</summary>
    [StaticConstructorOnStartup]
    internal static class DispatchSidecarCarrier
    {
        static DispatchSidecarCarrier()
        {
            try
            {
                if (!KitTestEnv.Active) return;
                string saves = GenFilePaths.SavedGamesFolderPath;
                if (Directory.Exists(saves))
                    foreach (var f in Directory.GetFiles(saves, FwDispatchSidecarSuite.CarryPrefix + "*.xml"))
                    {
                        string key = Path.GetFileNameWithoutExtension(f).Substring(FwDispatchSidecarSuite.CarryPrefix.Length);
                        string dir = Path.Combine(GenFilePaths.ConfigFolderPath, DispatchSidecar.FolderName);
                        Directory.CreateDirectory(dir);
                        File.Copy(f, Path.Combine(dir, key + ".xml"), true);
                        Log.Message("[JBTEST] dispatch sidecar carried over: " + key);
                    }
                if (Environment.GetEnvironmentVariable("JB_DISPATCH_OFF") == "1")
                {
                    Framework.Self?.Template.SetSection(KitDispatchHost.Section, false);
                    Log.Message("[JBTEST] dispatch switched off for this run");
                }
            }
            catch (Exception e) { Log.Warning("[JBTEST] dispatch carrier: " + e.Message); }
        }
    }
}
