// SPDX-License-Identifier: MIT
using System;

namespace JBDispatch
{
    /// <summary>Test seams of the research part (inert unless called; used by the framework suite fw.dispatch.research). Not for mods.</summary>
    public static class DispatchResearchTestApi
    {
        /// <summary>Replaces the "is this packageId active" test and the tab check (null = the real ones).</summary>
        public static void SetCompat(Func<string, bool> isActive, bool? tabReplaced) => DispatchResearchCompat.SetStub(isActive, tabReplaced);

        /// <summary>Replaces the detection of Rimling's research assist (null, null = the real one by reflection).</summary>
        public static void SetRimlingAssist(bool? assist, bool? queue) => DispatchResearchCompat.SetRimlingStub(assist, queue);

        /// <summary>Sets the Research Whatever message templates ("{0} has started a new research: {1}") instead of the Keyed texts.</summary>
        public static void SetResearchWhateverTemplates(string started, string idle) => DispatchResearchCompat.SetTemplates(started, idle);

        /// <summary>Forgets the cached queue, bundle and import state (a new test starts clean).</summary>
        public static void Reset() => DispatchResearch.ResetForTests();

        /// <summary>Runs the queue/auto-pick step now (what the tick hook does on the tick after a finish).</summary>
        public static void AdvanceNow() => DispatchResearch.Advance();

        /// <summary>Flushes a pending Digest summary now.</summary>
        public static void FlushDigest() => DispatchResearch.FlushDigestNow();

        /// <summary>The driver is waiting to advance on the next tick.</summary>
        public static bool Pending => DispatchResearch.Pending;

        /// <summary>Nesting depth of FinishProject calls the engine is inside (0 outside).</summary>
        public static int ContextDepth => DispatchResearch.ContextDepth;

        /// <summary>Changes the type name of Rimling's game component for the one-time import (default Rimling.Core.GameComponent_Rimling).</summary>
        public static void SetRimlingTypeName(string name) => DispatchResearch.RimlingTypeName = name ?? "Rimling.Core.GameComponent_Rimling";

        /// <summary>Clears the "imported" flag and runs the import now. Returns the queue afterwards.</summary>
        public static void RunRimlingImport() { DispatchSidecar.Extra.Remove(DispatchResearch.ImportedKey); DispatchResearch.RunImportNow(); }

        /// <summary>The auto-pick over the given projects.</summary>
        public static Verse.ResearchProjectDef PickAuto(System.Collections.Generic.IEnumerable<Verse.ResearchProjectDef> all, DispatchResearchPick s) => DispatchResearch.PickAuto(all, s);

        /// <summary>The queue helpers' rule for "queueable".</summary>
        public static bool Queueable(Verse.ResearchProjectDef d) => DispatchResearch.Queueable(d);

        /// <summary>Handles a queue click as the research tab does.</summary>
        public static void TabClick(Verse.ResearchProjectDef d, bool front) => DispatchResearchUi.Handle(d, front);
    }
}
