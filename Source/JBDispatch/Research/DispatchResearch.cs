// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using HarmonyLib;
using RimWorld;
using Verse;

namespace JBDispatch
{
    /// <summary>Result of a queue change.</summary>
    public enum DispatchResearchQueueResult
    {
        /// <summary>Added (with its missing prerequisites in front, when that setting is on).</summary>
        Added,
        /// <summary>Moved to the front of the queue.</summary>
        Moved,
        /// <summary>Removed.</summary>
        Removed,
        /// <summary>Already in the queue (nothing changed).</summary>
        AlreadyQueued,
        /// <summary>Is the running project.</summary>
        AlreadyCurrent,
        /// <summary>The queue would exceed its maximum length.</summary>
        Full,
        /// <summary>Cannot be queued (unknown, finished, no cost, a knowledge project) or the queue is off.</summary>
        Refused,
    }

    /// <summary>
    /// Research comfort (contract 3.6): no pausing "research finished" window (a Dispatch item instead, bundled when many projects finish
    /// together), a research queue that advances on the next game tick, an auto-pick for idle times, and deference to Research Whatever,
    /// VRPQ and Auto Close Research Popup. The queue lives in the sidecar file (<see cref="DispatchSidecar.Extra"/>), never in the save.
    /// </summary>
    public static class DispatchResearch
    {
        /// <summary>Sidecar key of the queue (comma separated defNames).</summary>
        public const string QueueKey = "research.queue";
        /// <summary>Sidecar key: "1" once Rimling's queue was imported.</summary>
        public const string ImportedKey = "research.rimlingImported";
        const string DigestKey = "research.digest";
        const string BundlePrefix = "research.done#";
        const string DigestPrefix = "research.digest#";

        static bool applied;

        // ============================================================================================================ public API
        /// <summary>The queued projects (defNames), next first. A copy; kept while the engine is off (<see cref="QueueActive"/> says whether it drives research).</summary>
        public static IReadOnlyList<string> Queue => new List<string>(Names());

        /// <summary>True when the queue works: switched on, the engine intercepts, and no queue or panel mod is active.</summary>
        public static bool QueueActive => DispatchEngine.Intercepting && DispatchResearchSettings.Queue && !DispatchResearchCompat.Current.QueueDeferred;

        /// <summary>Queues a project by defName (with its missing prerequisites in front when that setting is on). False when refused.</summary>
        public static bool Enqueue(string defName)
        {
            var r = Add(Resolve(defName), false);
            return r == DispatchResearchQueueResult.Added || r == DispatchResearchQueueResult.AlreadyQueued || r == DispatchResearchQueueResult.Moved;
        }

        /// <summary>Removes a project from the queue. False when it was not queued.</summary>
        public static bool Dequeue(string defName) => Remove(defName);

        /// <summary>Empties the queue (the running project is untouched).</summary>
        public static void ClearQueue() { if (Names().Count > 0) Store(new List<string>()); }

        /// <summary>One line for people and AI tools: the running project and the queue.</summary>
        public static string Describe()
        {
            var names = Names();
            var sb = new StringBuilder();
            var cur = Find.ResearchManager?.GetProject();
            sb.Append(cur != null ? cur.LabelCap.ToString() : "-");
            for (int i = 0; i < names.Count; i++) sb.Append(i == 0 ? "; next: " : ", ").Append(Resolve(names[i])?.LabelCap.ToString() ?? names[i]);
            return sb.ToString();
        }

        // ============================================================================================================ queue storage
        static string rawCache = ""; static List<string> listCache = new List<string>();

        internal static List<string> Names()
        {
            DispatchSidecar.Extra.TryGetValue(QueueKey, out var raw);
            raw = raw ?? "";
            if (!ReferenceEquals(raw, rawCache) && raw != rawCache)
            {
                rawCache = raw;
                listCache = raw.Length == 0 ? new List<string>() : raw.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            }
            return listCache;
        }

        static void Store(List<string> names)
        {
            string raw = string.Join(",", names);
            if (raw.Length == 0) DispatchSidecar.Extra.Remove(QueueKey); else DispatchSidecar.Extra[QueueKey] = raw;
            rawCache = raw; listCache = new List<string>(names);
            DispatchStore.Touch();
        }

        internal static ResearchProjectDef Resolve(string defName) => string.IsNullOrEmpty(defName) ? null : DefDatabase<ResearchProjectDef>.GetNamedSilentFail(defName);

        /// <summary>A project the queue and the auto-pick may handle (bench research with a cost; Anomaly knowledge is studied, not queued).</summary>
        internal static bool Queueable(ResearchProjectDef d) => d != null && d.baseCost > 0f && d.knowledgeCategory == null;

        internal static bool CanStart(ResearchProjectDef d) => d != null && Queueable(d) && !d.IsFinished && d.CanStartNow;

        static IEnumerable<ResearchProjectDef> Prereqs(ResearchProjectDef d)
        {
            if (d.prerequisites != null) foreach (var p in d.prerequisites) if (p != null) yield return p;
            if (d.hiddenPrerequisites != null) foreach (var p in d.hiddenPrerequisites) if (p != null) yield return p;
        }

        static void Chain(ResearchProjectDef d, List<ResearchProjectDef> into, HashSet<ResearchProjectDef> seen, int depth)
        {
            if (d == null || depth > 24 || !seen.Add(d) || d.IsFinished) return;
            foreach (var p in Prereqs(d)) Chain(p, into, seen, depth + 1);
            if (Queueable(d)) into.Add(d);
        }

        /// <summary>Queues <paramref name="def"/> (at the front when <paramref name="front"/>), with its unfinished prerequisites in front of it when that setting is on.</summary>
        public static DispatchResearchQueueResult Add(ResearchProjectDef def, bool front)
        {
            if (!QueueActive) return DispatchResearchQueueResult.Refused;
            if (!Queueable(def) || def.IsFinished) return DispatchResearchQueueResult.Refused;
            var rm = Find.ResearchManager;
            if (rm != null && rm.IsCurrentProject(def)) return DispatchResearchQueueResult.AlreadyCurrent;
            var names = new List<string>(Names());
            var chain = new List<ResearchProjectDef>();
            if (DispatchResearchSettings.QueueWithPrereqs) Chain(def, chain, new HashSet<ResearchProjectDef>(), 0);
            else chain.Add(def);
            if (rm != null) chain.RemoveAll(p => rm.IsCurrentProject(p));
            if (!chain.Contains(def) && !names.Contains(def.defName)) return DispatchResearchQueueResult.Refused;
            var fresh = chain.Where(p => !names.Contains(p.defName)).Select(p => p.defName).ToList();
            if (fresh.Count == 0)
            {
                if (!front || names.IndexOf(def.defName) == 0) return DispatchResearchQueueResult.AlreadyQueued;
                names.Remove(def.defName); names.Insert(0, def.defName);
                Store(names);
                return DispatchResearchQueueResult.Moved;
            }
            if (names.Count + fresh.Count > DispatchResearchSettings.QueueMax) return DispatchResearchQueueResult.Full;
            if (front) names.InsertRange(0, fresh); else names.AddRange(fresh);
            Store(names);
            return DispatchResearchQueueResult.Added;
        }

        static bool Remove(string defName)
        {
            var names = new List<string>(Names());
            if (!names.Remove(defName)) return false;
            Store(names);
            return true;
        }

        /// <summary>Drops unknown, finished, unqueueable and duplicate entries and cuts the queue to its maximum. Returns how many entries went.</summary>
        internal static int Normalize()
        {
            var names = Names();
            if (names.Count == 0) return 0;
            var keep = new List<string>(names.Count);
            foreach (var n in names)
            {
                var d = Resolve(n);
                if (d == null || d.IsFinished || !Queueable(d) || keep.Contains(n)) continue;
                keep.Add(n);
            }
            int max = DispatchResearchSettings.QueueMax;
            if (keep.Count > max) keep.RemoveRange(max, keep.Count - max);
            int dropped = names.Count - keep.Count;
            if (dropped > 0) { Store(keep); DispatchEngine.Info("Research queue: " + dropped + " entries dropped (finished, unknown or not queueable)."); }
            return dropped;
        }

        // ============================================================================================================ driver
        static bool pending; static int pendingTick; static Game gameSeen; static bool importChecked;

        /// <summary>The engine part that runs the queue and the auto-pick; called every game tick through <see cref="Dispatch.OnTick"/>.</summary>
        internal static void OnTick(int tick)
        {
            if (!DispatchEngine.Intercepting || Current.Game == null) return;
            if (gameSeen != Current.Game) { gameSeen = Current.Game; importChecked = false; pending = false; bundleKey = null; lastTick = 0; rawCache = "\u0001"; }
            if (!importChecked) { importChecked = true; try { ImportRimling(); } catch (Exception e) { DispatchEngine.Fail("Research.Import", e); } }
            FlushDigest(tick, false);
            if (!((pending && tick > pendingTick) || tick % 250 == 0)) return;
            pending = false;
            Advance();
        }

        /// <summary>Starts the next queued project, or auto-picks, when nothing is being researched. Never called inside FinishProject.</summary>
        internal static void Advance()
        {
            var rm = Find.ResearchManager;
            if (rm == null || Current.ProgramState != ProgramState.Playing || LongEventHandler.AnyEventNowOrWaiting) return;
            if (rm.GetProject() != null) return;
            var compat = DispatchResearchCompat.Current;
            if (DispatchResearchSettings.Queue && !compat.QueueDeferred)
            {
                Normalize();
                foreach (var name in new List<string>(Names()))
                {
                    var d = Resolve(name);
                    if (d == null) continue;
                    if (CanStart(d)) { Remove(name); rm.SetCurrentProject(d); return; }
                    var pre = Startable(d, 0);
                    if (pre != null) { rm.SetCurrentProject(pre); return; }
                }
            }
            if (DispatchResearchSettings.AutoPick && !compat.AutoPickDeferred)
            {
                var pick = PickAuto(DefDatabase<ResearchProjectDef>.AllDefsListForReading, DispatchResearchSettings.Strategy);
                if (pick != null) rm.SetCurrentProject(pick);
            }
        }

        static ResearchProjectDef Startable(ResearchProjectDef d, int depth)
        {
            if (depth > 6) return null;
            foreach (var p in Prereqs(d))
            {
                if (p.IsFinished) continue;
                if (CanStart(p)) return p;
                var r = Startable(p, depth + 1);
                if (r != null) return r;
            }
            return null;
        }

        /// <summary>The project the auto-pick would start among <paramref name="all"/> (null = none startable).</summary>
        public static ResearchProjectDef PickAuto(IEnumerable<ResearchProjectDef> all, DispatchResearchPick strategy)
        {
            ResearchProjectDef best = null; float bestKey = 0f; int n = 0;
            foreach (var d in all)
            {
                if (!CanStart(d)) continue;
                n++;
                if (strategy == DispatchResearchPick.Random)
                {
                    if (Rand.RangeInclusive(1, n) == 1) best = d;   // reservoir sampling
                    continue;
                }
                float key = strategy == DispatchResearchPick.Cheapest ? d.CostApparent : d.CostApparent - d.ProgressApparent;
                if (best == null || key < bestKey - 1e-4f || (Math.Abs(key - bestKey) <= 1e-4f && string.CompareOrdinal(d.defName, best.defName) < 0)) { best = d; bestKey = key; }
            }
            return best;
        }

        // ============================================================================================================ Rimling import
        internal static string RimlingTypeName = "Rimling.Core.GameComponent_Rimling";

        static void ImportRimling()
        {
            if (DispatchSidecar.Extra.TryGetValue(ImportedKey, out var done) && done == "1") return;
            if (!DispatchResearchCompat.Current.RimlingImportAllowed) return;   // Rimling still runs its own queue: import the day it drops it
            var type = GenTypes.GetTypeInAnyAssembly(RimlingTypeName);
            if (type == null) return;
            var comp = Current.Game.GetComponent(type);
            if (comp == null) return;
            var field = type.GetField("researchQueue", BindingFlags.Public | BindingFlags.Instance);
            var list = field?.GetValue(comp) as List<string>;
            DispatchSidecar.Extra[ImportedKey] = "1";
            if (list == null || list.Count == 0) return;
            var names = new List<string>(Names());
            int max = DispatchResearchSettings.QueueMax, added = 0;
            foreach (var n in list)
            {
                var d = Resolve(n);
                if (d == null || d.IsFinished || !Queueable(d) || names.Contains(d.defName) || names.Count >= max) continue;
                names.Add(d.defName); added++;
            }
            if (added > 0) Store(names);
            DispatchEngine.Info("Research queue: imported " + added + " of " + list.Count + " queued projects from Rimling (read only, once).");
        }

        // ============================================================================================================ finished projects
        sealed class FinishState
        {
            public bool Outer, Real;
            public IDisposable Scope;
            public int Tick;
        }

        [ThreadStatic] static int depth;
        [ThreadStatic] static bool ctxReal;
        [ThreadStatic] static List<string> ctxLabels;

        static string bundleKey; static int lastTick;

        static void FinishPrefix(ResearchProjectDef proj, ref bool doDialog, out FinishState state)
        {
            state = null;
            if (!DispatchEngine.Intercepting || Current.Game == null || Current.ProgramState != ProgramState.Playing || proj == null) return;
            var s = new FinishState { Outer = depth == 0, Tick = Find.TickManager.TicksGame };
            if (s.Outer) ctxReal = doDialog;
            s.Real = ctxReal;
            if (s.Real && DispatchResearchSettings.Popup != DispatchResearchPopup.Vanilla && !DispatchResearchCompat.Current.PopupLeftAlone) doDialog = false;
            if (s.Outer && s.Real)
            {
                if (ctxLabels == null) ctxLabels = new List<string>(); else ctxLabels.Clear();
                s.Scope = Dispatch.Tag("research", "finished");
            }
            depth++;
            state = s;
        }

        static void FinishPostfix(ResearchProjectDef proj, FinishState s)
        {
            if (s == null) return;
            if (s.Real) ReportFinished(proj, s.Tick);
            if (s.Outer)
            {
                if (s.Real) DropDuplicateLetters(s.Tick);
                pending = true; pendingTick = s.Tick;
            }
        }

        static void FinishFinalizer(FinishState s)
        {
            if (s == null) return;
            depth = Math.Max(0, depth - 1);
            if (s.Outer) { try { s.Scope?.Dispose(); } catch { } ctxReal = false; }
        }

        static string FinishedLabel(ResearchProjectDef proj) => "ResearchFinished".Translate(proj.LabelCap).Resolve();

        static string NextLine()
        {
            if (!QueueActive) return "";
            var names = Names();
            if (names.Count == 0) return "";
            var d = Resolve(names[0]);
            return d == null ? "" : "\n\n" + DispatchText.T("JBD.Research.Next", "Next in the research queue: {0}", d.LabelCap.Resolve());
        }

        static void ReportFinished(ResearchProjectDef proj, int now)
        {
            string label = FinishedLabel(proj);
            ctxLabels?.Add(label);
            var popup = DispatchResearchSettings.Popup;
            var tier = popup == DispatchResearchPopup.Notification ? DispatchTier.Normal : DispatchTier.Muted;
            string text = label + "\n\n" + proj.description;
            switch (DispatchResearchSettings.Bundle)
            {
                case DispatchResearchBundle.Off:
                    {
                        var it = Dispatch.Report("research", "finished", null, label, text + NextLine(), null, tier);
                        if (it != null) DispatchSounds.Ping("research", it.Tier);
                        break;
                    }
                case DispatchResearchBundle.Digest:
                    AddDigest(proj, now);
                    break;
                default:
                    {
                        string key = SmartKey(now);
                        var it = Dispatch.Report("research", "finished", key, label, text + NextLine(), null, tier);
                        if (it == null) break;
                        lastTick = now;
                        if (it.Count > 1) Relabel(it);
                        else DispatchSounds.Ping("research", it.Tier);
                        break;
                    }
            }
        }

        static string SmartKey(int now)
        {
            if (bundleKey == null)
            {
                // after a load or a new game object: continue the newest research bundle of the store, if any
                var all = DispatchStore.All;
                for (int i = all.Count - 1; i >= 0; i--)
                    if (all[i].BundleKey != null && all[i].BundleKey.StartsWith(BundlePrefix, StringComparison.Ordinal)) { bundleKey = all[i].BundleKey; lastTick = all[i].Tick; break; }
            }
            if (bundleKey == null || now - lastTick > DispatchResearchSettings.BundleWindow || now < lastTick)
            {
                bundleKey = BundlePrefix + now;
                lastTick = now;
            }
            return bundleKey;
        }

        static void Relabel(DispatchItem it)
        {
            var ch = it.Children;
            if (ch == null) return;
            var sb = new StringBuilder();
            int shown = 0;
            for (int i = ch.Count - 1; i >= 0 && shown < 40; i--, shown++) sb.Append("- ").Append(ch[i].Label).Append('\n');
            if (ch.Count > shown) sb.Append(DispatchText.T("JBD.Research.More", "... and {0} more", ch.Count - shown));
            DispatchStore.Relabel(it, DispatchText.T("JBD.Research.Bundle", "Research: {0} projects finished", ch.Count), sb.ToString().TrimEnd());
        }

        // ---- digest: no item until a quiet window passed (kept in the sidecar so a save in between loses nothing)
        static void AddDigest(ResearchProjectDef proj, int now)
        {
            DispatchSidecar.Extra.TryGetValue(DigestKey, out var raw);
            string list = "";
            if (!string.IsNullOrEmpty(raw)) { int bar = raw.IndexOf('|'); if (bar >= 0) list = raw.Substring(bar + 1); }
            list = list.Length == 0 ? proj.defName : list + "," + proj.defName;
            DispatchSidecar.Extra[DigestKey] = now.ToString(CultureInfo.InvariantCulture) + "|" + list;
        }

        static void FlushDigest(int tick, bool force)
        {
            if (!DispatchSidecar.Extra.TryGetValue(DigestKey, out var raw) || string.IsNullOrEmpty(raw)) return;
            int bar = raw.IndexOf('|');
            if (bar < 0 || !int.TryParse(raw.Substring(0, bar), NumberStyles.Integer, CultureInfo.InvariantCulture, out int last)) { DispatchSidecar.Extra.Remove(DigestKey); return; }
            if (!force && tick - last < DispatchResearchSettings.BundleWindow && tick >= last) return;
            DispatchSidecar.Extra.Remove(DigestKey);
            var defs = raw.Substring(bar + 1).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(Resolve).Where(d => d != null).ToList();
            if (defs.Count == 0) return;
            var tier = DispatchResearchSettings.Popup == DispatchResearchPopup.Notification ? DispatchTier.Normal : DispatchTier.Muted;
            string key = DigestPrefix + tick;
            DispatchItem it = null;
            foreach (var d in defs) it = Dispatch.Report("research", "finished", key, FinishedLabel(d), FinishedLabel(d) + "\n\n" + d.description, null, tier) ?? it;
            if (it == null) return;
            if (it.Count > 1) Relabel(it);
            else DispatchStore.Relabel(it, null, it.Text + NextLine());
            DispatchSounds.Ping("research", it.Tier);
        }

        /// <summary>Tests: flushes a pending digest now.</summary>
        internal static void FlushDigestNow() => FlushDigest(Find.TickManager?.TicksGame ?? 0, true);

        /// <summary>
        /// Letters that Auto Close Research Popup, Rimling or Research Whatever's letter mode made for the very same projects: the bundle
        /// item replaces them (they leave the stack and the badge; the Archive keeps them). Story letters (discoveredLetter) stay.
        /// </summary>
        static void DropDuplicateLetters(int startTick)
        {
            var labels = ctxLabels;
            if (labels == null || labels.Count == 0) return;
            var all = DispatchStore.All;
            for (int i = all.Count - 1, seen = 0; i >= 0 && seen < 96; i--, seen++)
            {
                var it = all[i];
                if (it.Kind != DispatchItemKind.Letter || it.Letter == null || it.Dismissed || it.Category != "research" || it.Tick < startTick) continue;
                string l = it.Label;
                if (!labels.Contains(l)) continue;
                try
                {
                    if (it.InStack && Find.LetterStack.LettersListForReading.Contains(it.Letter)) Find.LetterStack.RemoveLetter(it.Letter);
                }
                catch (Exception e) { DispatchEngine.Fail("Research.DropLetter", e); }
                it.Read = true; it.Dismissed = true;
                DispatchStore.Touch();
            }
        }

        // ============================================================================================================ Research Whatever messages
        static IDisposable StartedPrefix(Message msg)
        {
            if (msg?.text == null || msg.text.Length > 400 || !DispatchEngine.Intercepting) return null;
            var mode = DispatchResearchSettings.Started;
            if (mode == DispatchResearchStarted.Vanilla) return null;
            if (!DispatchResearchCompat.IsResearchWhateverMessage(msg.text, out bool idle)) return null;
            return Dispatch.Tag("research", idle ? "idle" : "started", mode == DispatchResearchStarted.Hide ? DispatchTier.Muted : (DispatchTier?)null, null);
        }

        // ============================================================================================================ patches
        static class P_Finish
        {
            static void Prefix(ResearchProjectDef __0, ref bool __1, out FinishState __state)
            {
                __state = null;
                try { FinishPrefix(__0, ref __1, out __state); }
                catch (Exception e) { __state = null; DispatchEngine.Fail("Research.FinishPrefix", e); }
            }
            static void Postfix(ResearchProjectDef __0, FinishState __state)
            {
                if (__state == null) return;
                try { FinishPostfix(__0, __state); } catch (Exception e) { DispatchEngine.Fail("Research.FinishPostfix", e); }
            }
            static Exception Finalizer(Exception __exception, FinishState __state)
            {
                try { FinishFinalizer(__state); } catch { }
                return __exception;
            }
        }

        // The "started" messages are tagged from the engine's own Messages.Message patch (one patch per target): the core's prefix calls
        // MessagePrefix first, its postfix calls MessagePostfix (a postfix runs even when the prefix skipped vanilla).
        [ThreadStatic] static IDisposable startedScope;

        /// <summary>Called at the very start of the engine's Messages.Message prefix: opens a research tag for Research Whatever's messages.</summary>
        internal static void MessagePrefix(Message msg)
        {
            try
            {
                startedScope?.Dispose(); startedScope = null;
                startedScope = StartedPrefix(msg);
            }
            catch (Exception e) { DispatchEngine.Fail("Research.StartedPrefix", e); }
        }

        /// <summary>Called first in the engine's Messages.Message postfix: closes that tag.</summary>
        internal static void MessagePostfix()
        {
            if (startedScope == null) return;
            try { startedScope.Dispose(); } catch { }
            startedScope = null;
        }

        /// <summary>Applies the research patches (called once from <c>DispatchEngine.ApplyPatches</c>) and hooks the tick.</summary>
        internal static void Apply(Action<string, MethodBase, HarmonyMethod, HarmonyMethod, HarmonyMethod> patch)
        {
            if (applied) return;
            applied = true;
            HarmonyMethod M(Type t, string name, int? priority = null)
            {
                var m = AccessTools.Method(t, name);
                return m == null ? null : (priority.HasValue ? new HarmonyMethod(m) { priority = priority.Value } : new HarmonyMethod(m));
            }
            patch("ResearchManager.FinishProject", AccessTools.Method(typeof(ResearchManager), "FinishProject"),
                M(typeof(P_Finish), "Prefix", Priority.First), M(typeof(P_Finish), "Postfix", Priority.Last), M(typeof(P_Finish), "Finalizer"));
            patch("MainTabWindow_Research.DoWindowContents", AccessTools.Method(typeof(MainTabWindow_Research), "DoWindowContents", new[] { typeof(UnityEngine.Rect) }),
                M(typeof(DispatchResearchUi.P_Tab), "Prefix", Priority.First), M(typeof(DispatchResearchUi.P_Tab), "Postfix", Priority.Last), null);
            Dispatch.OnTick(OnTick);
        }

        // ============================================================================================================ tests
        internal static void ResetForTests()
        {
            pending = false; bundleKey = null; lastTick = 0; rawCache = "\u0001"; importChecked = false; gameSeen = Current.Game;
            depth = 0; ctxReal = false;
        }
        internal static void MarkImportChecked() { importChecked = true; gameSeen = Current.Game; }
        internal static void RunImportNow() => ImportRimling();
        internal static bool Pending => pending;
        internal static int ContextDepth => depth;
    }
}
