// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace JBDispatch
{
    /// <summary>
    /// Start, latch and patch set of the engine. Exactly one engine per game: the first <see cref="Start"/> claims the AppDomain key
    /// <see cref="LatchKey"/> (shared by every copy of JBDispatch.dll), later calls log one info line and return false. Patches are applied
    /// explicitly with Harmony id <see cref="HarmonyId"/> (no [HarmonyPatch] attributes anywhere in this assembly).
    /// </summary>
    public static class DispatchEngine
    {
        /// <summary>Harmony id of every engine patch.</summary>
        public const string HarmonyId = "juliusberger.dispatch";
        /// <summary>AppDomain data key of the start latch (value: who started the engine).</summary>
        public const string LatchKey = "JBDispatch.v1.owner";

        static readonly object LatchLock = string.Intern(LatchKey);
        static Harmony harmony;
        static readonly List<string> failures = new List<string>();
        static readonly List<MethodBase> patched = new List<MethodBase>();
        static readonly HashSet<string> failedSites = new HashSet<string>();
        static AccessTools.FieldRef<Message, int> messageId;

        /// <summary>The host that started the engine (null before).</summary>
        public static IDispatchHost Host { get; private set; }
        /// <summary>Who started the engine ("framework", "standalone …"), or null.</summary>
        public static string Owner { get; private set; }
        /// <summary>The engine is running in this AppDomain (this copy started it).</summary>
        public static bool Started { get; private set; }
        /// <summary>Patches that could not be applied ("Target: reason").</summary>
        public static IReadOnlyList<string> Failures => failures;
        /// <summary>The game methods the engine patched.</summary>
        public static IReadOnlyList<MethodBase> PatchedMethods => patched;

        /// <summary>Started and the host has it on: items are recorded (also with the Vanilla preset).</summary>
        public static bool Observing
        {
            get
            {
                if (!Started || testOff) return false;
                try { return Host.IsEnabled; } catch { return false; }
            }
        }

        /// <summary>Observing and not the Vanilla preset: the engine changes what the player sees.</summary>
        public static bool Intercepting => Observing && DispatchSettings.Current.preset != DispatchPreset.Vanilla;

        /// <summary>
        /// Starts the engine with <paramref name="host"/>. Returns false (and logs one info line through that host) when another copy or
        /// another host already started it in this game.
        /// </summary>
        public static bool Start(IDispatchHost host, string who)
        {
            if (host == null) return false;
            var d = AppDomain.CurrentDomain;
            lock (LatchLock)
            {
                object owner = d.GetData(LatchKey);
                if (owner != null)
                {
                    try { host.Log(DispatchLogLevel.Info, "Dispatch engine already running (started by " + owner + "); this start (" + who + ") does nothing."); } catch { }
                    return false;
                }
                d.SetData(LatchKey, who ?? "?");
            }
            Host = host; Owner = who; Started = true;
            try { DispatchSettings.Load(); } catch (Exception e) { Fail("Settings.Load", e); }
            ApplyPatches();
            Info("Dispatch engine started by " + who + " (" + patched.Count + " patches" + (failures.Count > 0 ? ", " + failures.Count + " failed" : "") + ").");
            return true;
        }

        // ============================================================================================================ patches
        static void ApplyPatches()
        {
            harmony = new Harmony(HarmonyId);
            DispatchLetters.Prepare();
            bool msgOk = DispatchMessages.Prepare();
            try { messageId = AccessTools.FieldRefAccess<Message, int>("ID"); } catch { messageId = null; }

            Patch("LetterStack.ReceiveLetter", AccessTools.Method(typeof(LetterStack), "ReceiveLetter", new[] { typeof(Letter), typeof(string), typeof(int), typeof(bool) }),
                prefix: M(typeof(P_ReceiveLetter), "Prefix"), postfix: M(typeof(P_ReceiveLetter), "Postfix"));
            Patch("LetterStack.RemoveLetter", AccessTools.Method(typeof(LetterStack), "RemoveLetter", new[] { typeof(Letter) }), postfix: M(typeof(P_RemoveLetter), "Postfix"));
            Patch("LetterStack.LettersOnGUI", AccessTools.Method(typeof(LetterStack), "LettersOnGUI", new[] { typeof(float) }),
                prefix: M(typeof(P_LettersOnGUI), "Prefix"), postfix: M(typeof(P_LettersOnGUI), "Postfix"));
            Patch("LetterStack.LetterStackUpdate", AccessTools.Method(typeof(LetterStack), "LetterStackUpdate"), postfix: M(typeof(P_Update), "Postfix"));
            Patch("LetterStack.LetterStackTick", AccessTools.Method(typeof(LetterStack), "LetterStackTick"), postfix: M(typeof(P_Tick), "Postfix"));
            if (msgOk)
                Patch("Messages.Message", AccessTools.Method(typeof(Messages), "Message", new[] { typeof(Message), typeof(bool) }),
                    prefix: M(typeof(P_Message), "Prefix"), postfix: M(typeof(P_Message), "Postfix"), finalizer: M(typeof(P_Message), "Finalizer"));
            else failures.Add("Messages.Message: liveMessages or AcceptsMessage not found (messages stay vanilla)");
            Patch("IncidentWorker.TryExecute", AccessTools.Method(typeof(IncidentWorker), "TryExecute", new[] { typeof(IncidentParms) }),
                prefix: M(typeof(P_TryExecute), "Prefix"), finalizer: M(typeof(P_TryExecute), "Finalizer"));
            Patch("IncidentWorker.SendIncidentLetter", AccessTools.Method(typeof(IncidentWorker), "SendIncidentLetter"),
                prefix: M(typeof(P_SendIncidentLetter), "Prefix"), finalizer: M(typeof(P_SendIncidentLetter), "Finalizer"));
            Patch("GameDataSaveLoader.SaveGame", AccessTools.Method(typeof(GameDataSaveLoader), "SaveGame", new[] { typeof(string) }), postfix: M(typeof(P_Save), "Postfix"));
            Patch("GenScene.GoToMainMenu", AccessTools.Method(typeof(GenScene), "GoToMainMenu"), prefix: M(typeof(P_MainMenu), "Prefix"));
            Patch("Game.Dispose", AccessTools.Method(typeof(Game), "Dispose"), prefix: M(typeof(P_GameDispose), "Prefix"), postfix: M(typeof(P_GameDispose), "Postfix"));
            Patch("Game.FinalizeInit", AccessTools.Method(typeof(Game), "FinalizeInit"), postfix: M(typeof(P_FinalizeInit), "Postfix"));
            DispatchResearch.Apply(Patch);   // research part (contract 3.6): Research/DispatchResearch.cs
        }

        static HarmonyMethod M(Type t, string name)
        {
            var m = AccessTools.Method(t, name);
            return m == null ? null : new HarmonyMethod(m);
        }

        static void Patch(string label, MethodBase target, HarmonyMethod prefix = null, HarmonyMethod postfix = null, HarmonyMethod finalizer = null)
        {
            if (target == null) { failures.Add(label + ": not found in this RimWorld version"); return; }
            try { harmony.Patch(target, prefix: prefix, postfix: postfix, finalizer: finalizer); patched.Add(target); }
            catch (Exception e) { failures.Add(label + ": " + e.GetType().Name + ": " + e.Message); Warn("Patch " + label + " failed: " + e); }
        }

        // ============================================================================================================ host helpers
        /// <summary>Message.ID (private in vanilla).</summary>
        public static int MessageId(Message m)
        {
            if (m == null) return 0;
            try { return messageId != null ? messageId(m) : m.GetHashCode(); } catch { return 0; }
        }

        internal static void Info(string text) { try { Host?.Log(DispatchLogLevel.Info, text); } catch { } }
        internal static void Warn(string text) { try { Host?.Log(DispatchLogLevel.Warn, text); } catch { } }
        internal static void Fail(string site, Exception e)
        {
            if (site != null) failedSites.Add(site);
            try { if (Host != null) Host.Fail(site, e); else Log.Error("[Dispatch] " + site + ": " + e); } catch { }
        }

        /// <summary>
        /// A guarded site ran without an error. Only a site that failed before is reported to the host (which then resets its count, so
        /// only failures in a row pause the engine); for every other site this is one HashSet count check.
        /// </summary>
        internal static void Ok(string site)
        {
            if (failedSites.Count == 0 || site == null || !failedSites.Remove(site)) return;
            try { Host?.Ok(site); } catch { }
        }

        /// <summary>Lines for the host's diagnosis report.</summary>
        public static IEnumerable<string> DiagnosisLines()
        {
            yield return "Dispatch engine: " + (Started ? "running (started by " + Owner + ")" : "not started here")
                + ", observing " + Observing + ", intercepting " + Intercepting + ", preset " + DispatchSettings.Current.preset;
            yield return "Patches: " + patched.Count + (failures.Count > 0 ? ", failed: " + string.Join("; ", failures) : "");
            if (Current.Game != null)
            {
                var all = DispatchStore.All;
                yield return "Items: " + all.Count + ", unread " + DispatchStore.Unread(null) + ", focus " + DispatchStore.FocusActive
                    + ", stack walks " + DispatchClassifier.WalksTotal + ", pings " + DispatchSounds.Played + " (skipped " + DispatchSounds.Skipped + ")";
                foreach (var g in all.GroupBy(i => i.Category).OrderByDescending(g => g.Count()))
                    yield return "  " + g.Key + ": " + g.Count() + " items, " + g.Count(i => !i.Read && i.Tier != DispatchTier.Muted) + " unread";
            }
        }

        // ============================================================================================================ game hooks
        /// <summary>
        /// The host switched the feature on or off (section switch, guard pause). Off needs no clean-up for letters: Dispatch never takes an
        /// unread letter out of the vanilla stack (docked letters are only hidden from drawing), so the vanilla column shows every unread
        /// letter again at once; only letters the player read in Dispatch (and muted ones, which are history only) left the stack.
        /// </summary>
        public static void OnSwitched(bool on)
        {
            if (!Started || Current.Game == null || Current.ProgramState != ProgramState.Playing) return;
            try
            {
                if (on) Rebuild();
                else DispatchSidecar.Write();
            }
            catch (Exception e) { Fail("OnSwitched", e); }
        }

        /// <summary>Rebuilds the items of the running game from the LetterStack, the Archive and the sidecar file.</summary>
        public static void Rebuild()
        {
            if (Current.Game == null) return;
            DispatchStore.Clear();
            DispatchSidecar.Restore();
        }

        static bool testOff;
        /// <summary>Tests: makes the engine a pass-through (as if the host switched it off) without touching the host. Returns the old value.</summary>
        public static bool SetTestOff(bool off) { bool old = testOff; testOff = off; DispatchStore.Touch(); return old; }

        // ============================================================================================================ patch classes
        static class P_ReceiveLetter
        {
            static void Prefix(Letter __0, int __2, ref bool __3, out DispatchLetters.State __state)
            {
                __state = null;
                if (!UnityData.IsInMainThread) return;   // never touch the engine's state from another thread
                try { DispatchLetters.Prefix(__0, __2, ref __3, ref __state); Ok("ReceiveLetter.Prefix"); }
                catch (Exception e) { __state = null; Fail("ReceiveLetter.Prefix", e); }
            }
            static void Postfix(Letter __0, DispatchLetters.State __state)
            {
                if (__state == null) return;
                try { DispatchLetters.Postfix(__0, __state); Ok("ReceiveLetter.Postfix"); }
                catch (Exception e) { Fail("ReceiveLetter.Postfix", e); }
            }
        }

        static class P_RemoveLetter
        {
            static void Postfix(Letter __0)
            {
                if (!UnityData.IsInMainThread) return;
                try { DispatchLetters.Removed(__0); Ok("RemoveLetter.Postfix"); } catch (Exception e) { Fail("RemoveLetter.Postfix", e); }
            }
        }

        static class P_LettersOnGUI
        {
            static bool Prefix(LetterStack __instance, float __0)
            {
                if (!DispatchEngine.Intercepting || DispatchSettings.Current.classicRail) return true;
                try { bool drew = DispatchRail.Draw(__instance, __0); Ok("Rail.Draw"); return !drew; }
                catch (Exception e) { Fail("Rail.Draw", e); return true; }
            }
            // classic letter column: vanilla drew the letters; the Dispatch button sits above them (the drawer's entry point)
            static void Postfix(LetterStack __instance, float __0)
            {
                if (!DispatchSettings.Current.classicRail || !DispatchEngine.Intercepting) return;
                try { DispatchRail.DrawClassicButton(__instance, __0); Ok("Rail.ClassicButton"); }
                catch (Exception e) { Fail("Rail.ClassicButton", e); }
            }
        }

        static class P_Update
        {
            static void Postfix()
            {
                DispatchSettings.Update();
                if (!DispatchEngine.Observing) return;
                try { DispatchStore.Update(); Ok("Store.Update"); } catch (Exception e) { Fail("Store.Update", e); }
            }
        }

        static class P_Tick
        {
            static void Postfix()
            {
                if (!DispatchEngine.Observing) return;
                try
                {
                    int t = Find.TickManager.TicksGame;
                    DispatchStore.Tick(t);
                    Dispatch.RunTickHooks(t);
                    Ok("Store.Tick");
                }
                catch (Exception e) { Fail("Store.Tick", e); }
            }
        }

        static class P_Message
        {
            // messages from worker threads (async long events, threading mods) pass through untouched: the engine's state is main thread only
            static bool Prefix(Message __0, bool __1, out IDisposable __state)
            {
                __state = null;
                if (!UnityData.IsInMainThread) return true;
                __state = DispatchResearch.MessagePrefix(__0);   // research part: tags Research Whatever's messages (the scope lives in __state)
                try { bool r = DispatchMessages.Prefix(__0, __1); Ok("Message.Prefix"); return r; }
                catch (Exception e) { Fail("Message.Prefix", e); return true; }
            }
            static void Postfix(IDisposable __state)
            {
                if (!UnityData.IsInMainThread) return;
                DispatchResearch.MessagePostfix(__state);
                if (!DispatchEngine.Intercepting) return;
                try { DispatchMessages.Postfix(); Ok("Message.Postfix"); } catch (Exception e) { Fail("Message.Postfix", e); }
            }
            static Exception Finalizer(Exception __exception, IDisposable __state)
            {
                DispatchResearch.MessageFinalizer(__state);   // the scope must not outlive a call that threw
                return __exception;
            }
        }

        static class P_TryExecute
        {
            static void Prefix(IncidentWorker __instance, out IncidentDef __state)
            {
                __state = DispatchIncidentContext.Current;
                DispatchIncidentContext.Current = __instance?.def;
            }
            static Exception Finalizer(Exception __exception, IncidentDef __state)
            {
                DispatchIncidentContext.Current = __state;
                return __exception;
            }
        }

        static class P_SendIncidentLetter
        {
            static void Prefix(IncidentDef __5, out IncidentDef __state)
            {
                __state = DispatchIncidentContext.Current;
                if (__5 != null) DispatchIncidentContext.Current = __5;
            }
            static Exception Finalizer(Exception __exception, IncidentDef __state)
            {
                DispatchIncidentContext.Current = __state;
                return __exception;
            }
        }

        static class P_Save
        {
            static void Postfix()
            {
                if (!DispatchEngine.Observing) return;
                WriteSidecar("Sidecar.Write");
            }
        }

        // A file that cannot be written (locked or synced Config folder, antivirus) is a warning and is retried on the next save; it never
        // counts towards the error fence. Anything else is a real failure.
        static void WriteSidecar(string site)
        {
            try { DispatchSidecar.Write(); Ok(site); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Warn("The Dispatch file beside the save could not be written (" + e.GetType().Name + ": " + e.Message + "); trying again on the next save.");
            }
            catch (Exception e) { Fail(site, e); }
        }

        static class P_MainMenu
        {
            static void Prefix()
            {
                var g = Current.Game;
                if (g == null) return;
                if (DispatchEngine.Observing) WriteSidecar("Sidecar.WriteOnQuit");
                try { DispatchStore.Release(g); }
                catch (Exception e) { Warn("Releasing the old game's state failed: " + e.Message); }
            }
        }

        // Game.Dispose (quit to the menu, or loading another save from inside the game): write the file once more (a no-op when the
        // quit already wrote and released it), then let go of the old game's letters, messages and pawns at once
        static class P_GameDispose
        {
            static void Prefix(Game __instance)
            {
                if (DispatchEngine.Observing && __instance != null && __instance == Current.Game && Current.ProgramState == ProgramState.Playing)
                    WriteSidecar("Sidecar.WriteOnQuit");
            }
            static void Postfix(Game __instance)
            {
                try { DispatchStore.Release(__instance); }
                catch (Exception e) { Warn("Releasing the old game's state failed: " + e.Message); }
            }
        }

        static class P_FinalizeInit
        {
            static void Postfix()
            {
                if (!DispatchEngine.Observing) return;
                try { Rebuild(); Ok("Rebuild"); } catch (Exception e) { Fail("Rebuild", e); }
            }
        }
    }
}
