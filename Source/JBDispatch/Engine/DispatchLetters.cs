// SPDX-License-Identifier: MIT
using System;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.Sound;

namespace JBDispatch
{
    /// <summary>
    /// Letters (contract 3.2): the prefix of LetterStack.ReceiveLetter(Letter, string, int, bool) classifies and silences, the postfix
    /// registers the item, undoes an automatic pause or slowdown below Important (never touching Prefs) and starts the toast or docks.
    /// A letter is never swallowed before ReceiveLetter, and Dispatch creates no letter types or defs of its own.
    /// </summary>
    public static class DispatchLetters
    {
        /// <summary>What the prefix hands to the postfix.</summary>
        public sealed class State
        {
            internal DispatchClass Class;
            internal TimeSpeed SpeedBefore;
            internal int SlowUntilBefore;
            internal bool Intercept;
        }

        static AccessTools.FieldRef<TimeSlower, int> slowUntil;

        internal static void Prepare()
        {
            try { slowUntil = AccessTools.FieldRefAccess<TimeSlower, int>("forceNormalSpeedUntil"); } catch { slowUntil = null; }
        }

        internal static void Prefix(Letter let, int delayTicks, ref bool playSound, ref State state)
        {
            state = null;
            if (!DispatchEngine.Observing || let == null || delayTicks > 0 || Current.Game == null) return;
            if (!let.CanShowInLetterStack) return;
            DispatchStore.EnsureGame();
            var c = DispatchClassifier.Classify(let, true);
            var tm = Find.TickManager;
            state = new State
            {
                Class = c, SpeedBefore = tm.CurTimeSpeed, SlowUntilBefore = slowUntil != null && tm.slower != null ? slowUntil(tm.slower) : 0,
                Intercept = DispatchEngine.Intercepting,
            };
            if (!state.Intercept) return;
            if (c.Tier >= DispatchTier.Normal) playSound = false;   // the category ping (with cooldown) replaces the vanilla sound
        }

        internal static void Postfix(Letter let, State state)
        {
            if (state == null || let == null) return;
            if (!Find.LetterStack.LettersListForReading.Contains(let)) return;   // another mod skipped vanilla; nothing arrived
            var c = state.Class;
            var it = DispatchStore.AddLetter(let, c);
            if (it == null) return;
            if (!state.Intercept) { it.Read = c.Tier == DispatchTier.Muted; return; }
            var tm = Find.TickManager;
            var rule = DispatchSettings.Current.RuleOrNull(c.Category);
            bool quiet = c.Tier >= DispatchTier.Normal || (rule != null && !rule.pause);
            if (quiet)
            {
                // undo the automatic pause only when the game ran before the letter came; never touch Prefs
                if (state.SpeedBefore != TimeSpeed.Paused && tm.CurTimeSpeed == TimeSpeed.Paused) tm.CurTimeSpeed = state.SpeedBefore;
                if (slowUntil != null && tm.slower != null && slowUntil(tm.slower) != state.SlowUntilBefore) slowUntil(tm.slower) = state.SlowUntilBefore;
            }
            if (c.Tier <= DispatchTier.Important) return;   // pinned lane, vanilla tile
            if (DispatchSettings.Current.classicRail)
            {
                // classic letter column: every letter stays a visible vanilla tile (no toast, no docking); Dispatch keeps the sound and
                // the pause quiet and records it, and its button above the column opens the drawer
                if (c.Tier == DispatchTier.Normal && !DispatchStore.FocusActive && !DispatchStore.IsSnoozed(c.Category)) DispatchSounds.Ping(c.Category, c.Tier);
                return;
            }
            if (c.Tier == DispatchTier.Muted) it.Read = true;
            bool focus = DispatchStore.FocusActive;
            if (c.Tier == DispatchTier.Normal && !focus && !DispatchStore.IsSnoozed(c.Category))
            {
                DispatchStore.StartToast(it, DispatchSettings.Current.toastSeconds);
                DispatchSounds.Ping(c.Category, c.Tier);
            }
            else DispatchStore.Dock(it, false);
        }

        /// <summary>RemoveLetter postfix.</summary>
        internal static void Removed(Letter let)
        {
            if (!DispatchEngine.Observing) return;
            DispatchStore.OnLetterRemoved(let);
        }
    }
}
