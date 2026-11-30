// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace JBDispatch
{
    /// <summary>
    /// Public API of the engine (contract 3.5), mirrored by JB Framework's KitDispatch. Every call is safe without a running engine:
    /// letters then stay vanilla letters.
    /// </summary>
    public static class Dispatch
    {
        /// <summary>
        /// Adds a category (another mod's): key, Keyed label key, icon texture path and default tier. First registration of a key wins;
        /// built-in keys cannot be replaced.
        /// </summary>
        public static void RegisterCategory(string key, string labelKey, string iconTexPath, DispatchTier defaultTier)
            => DispatchCategories.Register(key, labelKey, iconTexPath, defaultTier);

        /// <summary>
        /// A scope: every letter and message sent inside it belongs to <paramref name="category"/> with kind <paramref name="kind"/>
        /// (classification step 1). Dispose it (using) when done.
        /// </summary>
        public static IDisposable Tag(string category, string kind) => new DispatchTagScope(category, kind, null);

        /// <summary>A scope like <see cref="Tag(string, string)"/> that also sets the tier (floors still apply) and an optional bundle key.</summary>
        public static DispatchTagScope Tag(string category, string kind, DispatchTier? tier, string bundleKey)
            => new DispatchTagScope(category, kind, tier) { BundleKey = bundleKey };

        /// <summary>
        /// Sends a notification: a real vanilla letter (so it survives without Dispatch and lands in the History tab), tagged with
        /// <paramref name="category"/> and <paramref name="kind"/> and the given tier. Critical uses the ThreatSmall letter look, the
        /// rest the neutral one. Without a running engine it is simply a vanilla letter.
        /// </summary>
        public static void Send(string category, string kind, string label, string text, LookTargets targets, DispatchTier tier)
        {
            if (Current.Game == null || Find.LetterStack == null) return;
            var def = tier == DispatchTier.Critical ? LetterDefOf.ThreatSmall : LetterDefOf.NeutralEvent;
            using (Tag(category, kind, tier, null))
                Find.LetterStack.ReceiveLetter(label ?? "", text ?? "", def, targets ?? LookTargets.Invalid);
        }

        /// <summary>Unread items of a category (not muted, not dismissed). null = all categories. 0 without a running game.</summary>
        public static int Unread(string category)
        {
            if (Current.Game == null || !DispatchEngine.Observing) return 0;
            return DispatchStore.Unread(category);
        }

        /// <summary>True while the engine runs and changes what the player sees (not switched off, not the Vanilla preset).</summary>
        public static bool Active => DispatchEngine.Intercepting;

        // ------------------------------------------------------------------------------------------------- extension points
        /// <summary>
        /// A bundled report without a letter (research worker): see <see cref="DispatchStore.Report"/>. Returns null without a running game
        /// or engine.
        /// </summary>
        public static DispatchItem Report(string category, string kind, string bundleKey, string label, string text, LookTargets targets, DispatchTier tier)
        {
            if (Current.Game == null || !DispatchEngine.Observing) return null;
            return DispatchStore.Report(category, kind, bundleKey, label, text, targets, tier);
        }

        static readonly List<Action<int>> tickHooks = new List<Action<int>>();
        /// <summary>
        /// Runs <paramref name="hook"/> every game tick while the engine observes (after the letter stack ticked). For deferred work such
        /// as the research queue's "advance on the next tick". Exceptions are fenced per hook.
        /// </summary>
        public static void OnTick(Action<int> hook) { if (hook != null) lock (tickHooks) tickHooks.Add(hook); }

        internal static void RunTickHooks(int tick)
        {
            if (tickHooks.Count == 0) return;
            Action<int>[] hooks;
            lock (tickHooks) hooks = tickHooks.ToArray();
            foreach (var h in hooks)
            {
                try { h(tick); }
                catch (Exception e) { DispatchEngine.Fail("TickHook", e); }
            }
        }
    }
}
