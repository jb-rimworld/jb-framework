// SPDX-License-Identifier: MIT
namespace JBDispatch
{
    /// <summary>
    /// Test seams (inert unless called; used by the framework suites fw.dispatch.*). Not for mods.
    /// </summary>
    public static class DispatchTestApi
    {
        /// <summary>Moves the engine clock forward (as if the game had run unpaused that long) and runs the frame update once.</summary>
        public static void AdvanceClock(float seconds)
        {
            DispatchStore.SetClockForTests(seconds);
            DispatchStore.Update();
        }

        /// <summary>Runs the per-frame update now (toasts, pruning).</summary>
        public static void UpdateNow() => DispatchStore.Update();

        /// <summary>Ends every attention phase now (to watch the next one start).</summary>
        public static void ClearAttention() => DispatchStore.ClearAttention();

        /// <summary>Pretends the last bundle pulse of every category happened <paramref name="seconds"/> real seconds earlier.</summary>
        public static void AgeMergePulse(float seconds) => DispatchStore.AgeMergePulse(seconds);

        /// <summary>Runs the 250-tick check now (auto focus, snooze expiry) as if the tick were <paramref name="tick"/>.</summary>
        public static void TickNow(int tick) => DispatchStore.Tick(tick - tick % 250);

        /// <summary>Forgets every item, burst, cooldown and cache of this session (the vanilla stack and Archive stay).</summary>
        public static void ResetSession()
        {
            DispatchStore.Clear();
            DispatchSounds.ResetCooldowns();
            DispatchClassifier.ResetCaches();
        }

        /// <summary>Sets manual focus mode.</summary>
        public static void SetFocus(bool on) => DispatchStore.SetFocus(on, false);

        /// <summary>Rebuilds the store from the LetterStack, the Archive and the sidecar file (what a load does).</summary>
        public static void Rebuild() => DispatchEngine.Rebuild();
    }
}
