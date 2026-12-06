// SPDX-License-Identifier: MIT
// fw.research: KitResearch (Source/JBFramework/Shared/KitResearch.cs, API level 5) on stand-in defs owned by sample A.
using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace JBFramework.Testing
{
    /// <summary>
    /// fw.research (explicit; jbmod &lt;fw&gt; fw research: samples A and B, two phases). Phase 1 (new game): (a) TechLevel mode in an Industrial colony opens
    /// industrial, medieval and spacer-derived stand-ins (and a recipe) and leaves a def without prerequisites alone; (b) Research mode
    /// gives every original prerequisite back; (c) a Neolithic colony keeps what is above its level, and finishing an industrial project
    /// (the Harmony postfix, no explicit Apply) lifts it; (d) two mods editing the same field do not undo each other; (f) toggling ten
    /// times leaves the ledger stable; (e) the value is per save: set, saved. Phase 2 (that save loaded): the mode came back and the
    /// stand-ins are gated again.
    /// </summary>
    internal sealed class FwResearchSuite : KitTestSuite
    {
        public override string Name => "fw.research";
        public override int MaxTicks => 20000;
        public override bool ExplicitOnly => true;
        public override bool KeepsLoadedGame => true;
        const string Save = "jb_fw_research";
        const string Key = "ksa.researchMode";

        static ResearchProjectDef First(Func<ResearchProjectDef, bool> f) => DefDatabase<ResearchProjectDef>.AllDefsListForReading.Where(f).OrderBy(p => p.defName).FirstOrDefault();

        static TerrainDef Terrain(KitMod k, string name, params ResearchProjectDef[] prereqs)
        {
            var d = new TerrainDef { defName = "KSA_Research_" + name, modContentPack = k.Content };
            if (prereqs.Length > 0) d.researchPrerequisites = prereqs.ToList();
            KitResearch.TestDefs.Add(d);
            return d;
        }

        static bool SameList(List<ResearchProjectDef> a, params ResearchProjectDef[] b) => a != null && a.Count == b.Length && a.SequenceEqual(b);

        public override IEnumerable<int> Run(TestContext t)
        {
            var a = FwUtil.A; var b = FwUtil.B;
            t.Check(a != null && b != null, "both samples are loaded");
            if (a == null || b == null) yield break;
            var key = a.SettingsReg.Find(Key);
            t.Check(key != null && key.SectionId == KitMod.Core && key.Kind == KitSettingKind.Enum && Math.Abs(key.Default) < 0.01f, "sample A registered " + Key + " in the General page, default TechLevel (0)");
            t.Check(!a.Presets.All.Any(p => a.Presets.Changes(p, a.Template).Any(x => x.Contains("researchMode"))), "no preset of A touches the research setting");
            if (key == null) yield break;

            TerrainDef plain = Terrain(a, "Plain"), medieval = null, industrial = null, spacer = null;
            var neo = First(p => p.techLevel == TechLevel.Neolithic && !p.IsFinished);
            var med = First(p => p.techLevel == TechLevel.Medieval && !p.IsFinished);
            var ind = First(p => p.techLevel == TechLevel.Industrial && !p.IsFinished && p.prerequisites.NullOrEmpty());
            var spa = First(p => p.techLevel == TechLevel.Spacer && !p.IsFinished);
            t.Note("projects: neolithic " + neo?.defName + ", medieval " + med?.defName + ", industrial " + ind?.defName + ", spacer " + spa?.defName);
            t.Check(med != null && ind != null && spa != null, "the game has unfinished medieval, industrial and spacer projects");
            if (med == null || ind == null || spa == null) yield break;
            medieval = Terrain(a, "Medieval", med); industrial = Terrain(a, "Industrial", ind); spacer = Terrain(a, "Spacer", spa);
            var both = Terrain(a, "Both", med, ind);
            var recipe = new RecipeDef { defName = "KSA_Research_Recipe", modContentPack = a.Content, researchPrerequisite = ind };
            KitResearch.TestDefs.Add(recipe);
            var strangers = new TerrainDef { defName = "KSA_Research_Foreign", modContentPack = b.Content, researchPrerequisites = new List<ResearchProjectDef> { ind } };
            KitResearch.TestDefs.Add(strangers);   // another mod's def: never touched

            var factionDef = Faction.OfPlayer.def; var origLevel = factionDef.techLevel;
            int mark = t.Mark();
            if (SaveLoadKit.LoadedSave != null) { foreach (var y in Phase2(t, a, medieval, industrial, ind)) yield return y; yield break; }
            try
            {
                // ---------------------------------------------------------------- (a) TechLevel mode, Industrial colony
                factionDef.techLevel = TechLevel.Industrial; KitResearch.Refresh();
                t.Check(KitResearch.ColonyLevel >= TechLevel.Industrial, "colony level in this game: " + KitResearch.ColonyLevel);
                t.Check(KitResearch.Mode(a) == KitResearchMode.TechLevel && !KitResearch.Required(a), "default mode is TechLevel");
                int n = KitResearch.Apply(a);
                t.Check(plain.researchPrerequisites.NullOrEmpty(), "a def without prerequisites stays without");
                t.Check(medieval.researchPrerequisites.NullOrEmpty() && medieval.IsResearchFinished, "medieval stand-in open in an Industrial colony");
                t.Check(industrial.researchPrerequisites.NullOrEmpty() && industrial.IsResearchFinished, "industrial stand-in open");
                t.Check(spacer.researchPrerequisites.NullOrEmpty() && spacer.IsResearchFinished, "spacer-derived stand-in open (Spacer counts as Industrial)");
                t.Check(both.researchPrerequisites.NullOrEmpty(), "a def with two prerequisites opens");
                t.Check(recipe.researchPrerequisite == null, "recipe prerequisite removed");
                t.Check(!strangers.researchPrerequisites.NullOrEmpty(), "another mod's def is not touched");
                t.Check(n == 5, "Apply returned the number of opened defs (" + n + ", expected 5)");
                t.Check(KitDefEdits.For(a).Count == 5 + 0 && KitDefEdits.For(a).IsEdited(industrial, "researchPrerequisites"), "five edits in the ledger of A");
                t.Check(KitResearch.DerivedLevel(new[] { spa, med }) == TechLevel.Industrial && KitResearch.DerivedLevel(new[] { med }) == TechLevel.Medieval && KitResearch.DerivedLevel(null) == TechLevel.Undefined, "DerivedLevel: max, Spacer capped to Industrial, none = Undefined");

                // ---------------------------------------------------------------- (b) Research mode
                a.Set(Key, (float)(int)KitResearchMode.Research); a.FlushChanges();
                t.Check(KitResearch.Required(a), "mode switched to Research");
                t.Check(SameList(medieval.researchPrerequisites, med) && !medieval.IsResearchFinished, "medieval prerequisites are back, not finished");
                t.Check(SameList(industrial.researchPrerequisites, ind) && SameList(spacer.researchPrerequisites, spa) && SameList(both.researchPrerequisites, med, ind), "industrial, spacer and double prerequisites are back");
                t.Check(recipe.researchPrerequisite == ind, "recipe prerequisite is back");
                t.Check(KitDefEdits.For(a).Count == 0, "no edit left in the ledger");
                a.Set(Key, (float)(int)KitResearchMode.TechLevel); a.FlushChanges();
                t.Check(industrial.researchPrerequisites.NullOrEmpty() && KitDefEdits.For(a).Count == 5, "back to TechLevel: open again");

                // ---------------------------------------------------------------- (c) Neolithic colony and researching up
                var finishedHigh = DefDatabase<ResearchProjectDef>.AllDefsListForReading.Where(p => p.techLevel > TechLevel.Neolithic && p.IsFinished).Select(p => p.defName + "(" + p.techLevel + ")").ToList();
                t.Note("finished above Neolithic in this game: " + (finishedHigh.Count == 0 ? "none" : string.Join(", ", finishedHigh)));
                factionDef.techLevel = TechLevel.Neolithic; KitResearch.IgnoreFinishedProjects = true; KitResearch.Refresh();
                t.Check(KitResearch.ColonyLevel == TechLevel.Neolithic, "tribe: colony level is Neolithic (faction only)");
                KitResearch.Apply(a);
                t.Check(SameList(medieval.researchPrerequisites, med) && SameList(industrial.researchPrerequisites, ind) && SameList(spacer.researchPrerequisites, spa) && SameList(both.researchPrerequisites, med, ind),
                    "tribe: medieval, industrial and spacer content keep their real projects");
                t.Check(plain.researchPrerequisites.NullOrEmpty() && recipe.researchPrerequisite == ind, "tribe: no prerequisites stays without; the recipe keeps its project");
                // the Harmony postfix: finishing a project re-evaluates the level (here the finished projects count again) and applies at once
                KitResearch.IgnoreFinishedProjects = false;
                Find.ResearchManager.FinishProject(ind);
                t.Check(KitResearch.ColonyLevel >= TechLevel.Industrial, "a finished industrial project lifts the colony level (" + KitResearch.ColonyLevel + ")");
                t.Check(industrial.researchPrerequisites.NullOrEmpty() && medieval.researchPrerequisites.NullOrEmpty() && spacer.researchPrerequisites.NullOrEmpty() && recipe.researchPrerequisite == null,
                    "the stand-ins opened by the FinishProject postfix, without an explicit Apply");
                factionDef.techLevel = TechLevel.Industrial; KitResearch.Refresh(); KitResearch.Apply(a);

                // ---------------------------------------------------------------- (d) two mods edit the same def
                var ledgerB = KitDefEdits.For(b);
                var live = new List<ResearchProjectDef> { spa };
                t.Check(industrial.researchPrerequisites.NullOrEmpty(), "A has opened the industrial stand-in");
                ledgerB.Set(industrial, "researchPrerequisites", live, "b-test");
                t.Check(ReferenceEquals(industrial.researchPrerequisites, live), "B's later edit is live");
                a.Set(Key, (float)(int)KitResearchMode.Research); a.FlushChanges();
                t.Check(ReferenceEquals(industrial.researchPrerequisites, live), "A switching to Research does not undo B's edit");
                ledgerB.Restore("b-test");
                t.Check(SameList(industrial.researchPrerequisites, ind), "when B restores, the original is back (A is in Research mode)");
                a.Set(Key, (float)(int)KitResearchMode.TechLevel); a.FlushChanges();

                // ---------------------------------------------------------------- (f) toggling
                int before = KitDefEdits.For(a).Count;
                for (int i = 0; i < 10; i++)
                {
                    a.Set(Key, (float)(int)((i % 2 == 0) ? KitResearchMode.Research : KitResearchMode.TechLevel)); a.FlushChanges();
                }
                t.Check(KitDefEdits.For(a).Count == before && industrial.researchPrerequisites.NullOrEmpty(), "ten toggles leave the ledger as it was (" + before + " edits)");
                t.Check(a.Template.Get(Key) < 0.5f, "the template (new games) still says TechLevel");

                // ---------------------------------------------------------------- (e) per save: set Research in this save, save the game
                a.Set(Key, (float)(int)KitResearchMode.Research); a.FlushChanges();
                t.Check(SameList(industrial.researchPrerequisites, ind), "Research mode set for this save");
            }
            finally { factionDef.techLevel = origLevel; KitResearch.IgnoreFinishedProjects = false; }
            t.CheckNoRedErrors(mark, "no red error of ours");
            t.SaveGame(Save);
            yield break;
        }

        IEnumerable<int> Phase2(TestContext t, KitMod a, TerrainDef medieval, TerrainDef industrial, ResearchProjectDef ind)
        {
            t.CheckSaveFingerprint();
            t.Check(KitResearch.Mode(a) == KitResearchMode.Research, "the per-save mode (Research) came back");
            KitResearch.Apply(a);
            t.Check(SameList(industrial.researchPrerequisites, ind), "Research mode after the load: the stand-in is gated");
            a.Set(Key, (float)(int)KitResearchMode.TechLevel); a.FlushChanges();
            t.Check(industrial.researchPrerequisites.NullOrEmpty(), "switching to TechLevel opens it");
            yield break;
        }
    }
}
