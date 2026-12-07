// SPDX-License-Identifier: MIT
// fw.shots: pictures for the Workshop pages (07.12.2026). TEST ONLY (JBFramework.Testing.dll): never part of a release package.
// Run, with real dependent mods next to the framework so the pages list real mods:
//   JB_UI_SHOTS=1 tools/jbmod RimWard test fw.shots <label> LuciferiumOverhaul BetterWorkbenchDefaults HospitalBedsGen2 DefinitelyNotDevMode
// Shots land in $S/jb_shots_<label>/ as ws_*.png (1920x1080 virtual screen, UI scale 1, game paused).
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using HarmonyLib;
using JBDispatch;
using RimWorld;
using UnityEngine;
using Verse;

namespace JBFramework.Testing
{
    internal sealed class FwShotsSuite : KitTestSuite
    {
        public override string Name => "fw.shots";
        public override bool ExplicitOnly => true;
        public override bool DrivenByFrames => true;
        public override int MaxFrames => 30000;

        static readonly Regex Slot = new Regex(@"(\.slot\d+|\s*\(_jb_\w+\))", RegexOptions.Compiled);

        /// <summary>The harness renames packageIds to .slotN and names its folders _jb_*: a player's log never shows that.</summary>
        static void CleanLog(KitMod k)
        {
            try
            {
                var f = k.Log.GetType().GetField("recent", BindingFlags.Instance | BindingFlags.NonPublic);
                var list = f?.GetValue(k.Log) as LinkedList<string>;
                if (list == null) return;
                for (var n = list.First; n != null;)
                {
                    var next = n.Next;
                    if (n.Value.IndexOf("Legacy/removed", StringComparison.Ordinal) >= 0) list.Remove(n); else n.Value = Slot.Replace(n.Value, "");
                    n = next;
                }
            }
            catch (Exception e) { Log.Warning("[JBTEST] clean log failed: " + e.Message); }
        }

        public override IEnumerable<int> Run(TestContext t)
        {
            int red0 = t.Mark();
            bool suppressed = KitFirstStartCard.Suppressed;
            KitFirstStartCard.Suppressed = true;
            var fw = Framework.Self;
            var oldPage = fw?.Window.PageId;
            // a clean rail: no leftovers of other tests in the corner
            try
            {
                Find.TickManager.CurTimeSpeed = TimeSpeed.Paused;
                using (KitUiTest.AtScreenHeight(1080))
                {
                    foreach (var y in KitUiTest.Frames(6)) yield return y;
                    // test-only cosmetics: the harness' .slotN packageIds are never seen by a player
                    foreach (var k in Framework.AllContexts())
                    {
                        try
                        {
                            var bf = typeof(KitMod).GetField("<PackageId>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
                            bf?.SetValue(k, Slot.Replace(k.PackageId, ""));
                        }
                        catch (Exception e) { Log.Warning("[JBTEST] packageId: " + e.Message); }
                    }
                    // plausible colonist names for the pictures
                    var pn = new[] { new NameTriple("Mara", "Mara", "Voss"), new NameTriple("Joss", "Joss", "Hale"), new NameTriple("Elin", "Elin", "Brandt"), new NameTriple("Tomas", "Tomas", "Reyes") };
                    int pi = 0;
                    foreach (var p in Find.CurrentMap.mapPawns.FreeColonists.ToList()) p.Name = pn[pi++ % pn.Length];
                    var calib = new List<string>();
                    foreach (var y in KitUiInput.Calibrate(calib)) yield return y;
                    var away = new Vector2(60f, 200f);   // empty ground far from the windows: the mouse-over readout stays short and under the caption strip
                    if (KitUiInput.Available) KitUiInput.MoveTo(away);
                    foreach (var y in KitUiTest.Frames(4)) yield return y;
                    t.Note("virtual screen " + UI.screenWidth + "x" + UI.screenHeight + ", UI scale " + Prefs.UIScale);
                    t.Note("mods using the framework: " + string.Join(" | ", Framework.Mods.Select(m => m.Info.ShortId + " " + m.Info.Version)));

                    // ---- vanilla mod settings entry list
                    var opts = new List<FloatMenuOption>();
                    foreach (var m in LoadedModManager.ModHandles.OrderBy(x => x.SettingsCategory() ?? ""))
                    {
                        string cat = m.SettingsCategory();
                        if (string.IsNullOrEmpty(cat)) continue;
                        if (cat.IndexOf("Testing", StringComparison.OrdinalIgnoreCase) >= 0 || cat.IndexOf("probe", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        var mod = m;
                        opts.Add(new FloatMenuOption(cat, () => { }));
                    }
                    t.Note("mod settings entries: " + string.Join(" | ", opts.Select(o => o.Label)));
                    var optw = new Dialog_Options();
                    optw.forcePause = false; Find.WindowStack.Add(optw); t.KeepOpen(optw);
                    foreach (var y in KitUiTest.Frames(5)) yield return y;
                    if (KitUiInput.Available) KitUiInput.MoveTo(away);
                    foreach (var y in KitUiTest.Frames(4)) yield return y;
                    // the "Mod options" tab of vanilla's Options window lists every mod that has settings
                    var ocat = DefDatabase<OptionCategoryDef>.AllDefsListForReading.FirstOrDefault(c => c.defName.IndexOf("Mod", StringComparison.OrdinalIgnoreCase) >= 0);
                    t.Note("option categories: " + string.Join(", ", DefDatabase<OptionCategoryDef>.AllDefsListForReading.Select(c => c.defName)));
                    if (ocat != null) typeof(Dialog_Options).GetField("selectedCategory", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public).SetValue(optw, ocat);
                    foreach (var y in KitUiTest.Frames(5)) yield return y;
                    t.Shot("ws_modmenu");
                    foreach (var y in KitUiTest.Frames(2)) yield return y;
                    optw.Close(false);
                    if (KitUiInput.Available) KitUiInput.MoveTo(away);
                    foreach (var y in KitUiTest.Frames(3)) yield return y;

                    // ---- framework window, real mods
                    if (fw != null)
                    {
                        var dlg = KitUiTest.NoPause(new Dialog_ModSettings(fw.Mod));
                        Find.WindowStack.Add(dlg);
                        foreach (var y in KitUiTest.Frames(5)) yield return y;
                        foreach (var page in new[] { "overview", "page:mods", "general", "compat", "diagnosis" })
                        {
                            fw.Window.SelectPage(fw, page);
                            foreach (var k in Framework.AllContexts()) CleanLog(k);
                            foreach (var y in KitUiTest.Frames(4)) yield return y;
                            t.Shot("ws_fw_" + KitUiTest.Safe(page));
                            foreach (var y in KitUiTest.Frames(2)) yield return y;
                        }
                        fw.Window.SelectPage(fw, "overview");
                        dlg.Close(false);
                        foreach (var y in KitUiTest.Frames(2)) yield return y;
                    }

                    // ---- the research mode setting of a dependent mod
                    foreach (var k in Framework.Mods.Where(m => !m.IsFramework))
                    {
                        var dlg = KitUiTest.NoPause(new Dialog_ModSettings(k.Mod));
                        Find.WindowStack.Add(dlg);
                        foreach (var y in KitUiTest.Frames(5)) yield return y;
                        k.Window.EditTemplate = false;
                        k.Window.Search = "Research mode";
                        foreach (var y in KitUiTest.Frames(5)) yield return y;
                        bool hit = k.Window.Last.ContentH > 30f;
                        t.Note(k.Info.ShortId + ": search \"Research mode\" content height " + k.Window.Last.ContentH.ToString("0"));
                        if (hit) { t.Shot("ws_research_" + KitUiTest.Safe(k.Info.ShortId)); foreach (var y in KitUiTest.Frames(2)) yield return y; }
                        k.Window.Search = "";
                        dlg.Close(false);
                        foreach (var y in KitUiTest.Frames(2)) yield return y;
                    }
                }
            }
            finally
            {
                KitFirstStartCard.Suppressed = suppressed;
                if (fw != null && oldPage != null) fw.Window.SelectPage(fw, oldPage);
                Find.TickManager.CurTimeSpeed = TimeSpeed.Normal;
            }
            t.CheckNoRedErrors(red0, "no red error of ours");
        }
    }

    /// <summary>fw.shots.research: the research tab with the Dispatch queue, with plausible colonist names and no stray tooltip (07.12.2026).</summary>
    internal sealed class FwShotsResearchSuite : KitTestSuite
    {
        public override string Name => "fw.shots.research";
        public override bool ExplicitOnly => true;
        public override bool DrivenByFrames => true;
        public override int MaxFrames => 4000;

        public override IEnumerable<int> Run(TestContext t)
        {
            int red0 = t.Mark();
            var old = DispatchTestUtil.Fresh();
            DispatchResearchTestApi.SetCompat(_ => false, false);
            DispatchResearchTestUtil.Clean();
            bool suppressed = KitFirstStartCard.Suppressed;
            KitFirstStartCard.Suppressed = true;
            try
            {
                var names = new[] { new NameTriple("Mara", "Mara", "Voss"), new NameTriple("Joss", "Joss", "Hale"), new NameTriple("Elin", "Elin", "Brandt"), new NameTriple("Tomas", "Tomas", "Reyes") };
                int i = 0;
                foreach (var p in Find.CurrentMap.mapPawns.FreeColonists.ToList()) p.Name = names[i++ % names.Length];
                var s = DispatchResearchTestUtil.Startables(4);
                DispatchResearchSettings.QueueWithPrereqs = false;
                Find.TickManager.CurTimeSpeed = TimeSpeed.Paused;
                using (KitUiTest.AtScreenHeight(1080))
                {
                    foreach (var y in KitUiTest.Frames(6)) yield return y;
                    var calib = new List<string>();
                    foreach (var y in KitUiInput.Calibrate(calib)) yield return y;
                    if (KitUiInput.Available) KitUiInput.MoveTo(new Vector2(UI.screenWidth * 0.5f, UI.screenHeight * 0.2f));
                    Find.MainTabsRoot.SetCurrentTab(MainButtonDefOf.Research);
                    foreach (var y in KitUiTest.Frames(10)) yield return y;
                    DispatchResearchTestApi.TabClick(s[0], false);
                    DispatchResearchTestApi.TabClick(s[1], false);
                    DispatchResearchTestApi.TabClick(s[2], false);
                    DispatchResearchTestApi.TabClick(s[3], false);
                    if (KitUiInput.Available) KitUiInput.MoveTo(new Vector2(UI.screenWidth * 0.5f, UI.screenHeight * 0.2f));
                    foreach (var y in KitUiTest.Frames(14)) yield return y;
                    t.Shot("ws_research_tab");
                    foreach (var y in KitUiTest.Frames(2)) yield return y;
                    Find.MainTabsRoot.EscapeCurrentTab(false);
                }
            }
            finally
            {
                DispatchResearchTestUtil.Clean();
                DispatchResearchTestApi.SetCompat(null, null);
                DispatchSettings.SwapForTests(old);
                KitFirstStartCard.Suppressed = suppressed;
                Find.TickManager.CurTimeSpeed = TimeSpeed.Normal;
            }
            t.CheckNoRedErrors(red0, "no red error of ours");
        }
    }
}
