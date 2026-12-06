// SPDX-License-Identifier: MIT
// "No research needed unless you switch it on" for a mod's own buildings, terrain and recipes that point at research projects.
// Stateless, reversible def edits (no FinishProject, nothing written into saves): in TechLevel mode (the default) every def of the mod
// whose prerequisites are all at or below the colony's tech level loses them; in Research mode the original prerequisites are back.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace JBFramework
{
    /// <summary>How a mod's content is gated by research. The number is what the setting stores: 0 stays the default everywhere.</summary>
    public enum KitResearchMode
    {
        /// <summary>Default. Nothing needs research that fits the colony's tech level; higher content keeps its real vanilla projects.</summary>
        TechLevel = 0,
        /// <summary>The mod's content needs its vanilla research projects, exactly as the defs say.</summary>
        Research = 1,
    }

    /// <summary>
    /// One shared rule for "research is off by default": a mod calls <see cref="Register(KitRegistry)"/> once in its Register and
    /// everything else (setting, def edits, game start/load, setting changes, a tribe researching up) is done by the framework.
    /// <para>The setting is <c>&lt;shortid&gt;.researchMode</c> in the General page (<see cref="KitMod.Core"/>), an enum of
    /// <see cref="KitResearchMode"/>, never touched by a preset and never tied to difficulty.</para>
    /// <para>TechLevel mode: for each building, terrain and recipe of the mod (only those the include filter accepts) that has research
    /// prerequisites, the highest tech level of those projects is worked out (Spacer and above count as Industrial: no player faction
    /// is ever Spacer). When it is at or below <see cref="ColonyLevel"/>, the prerequisites are removed. Content above the colony
    /// level keeps its real projects, so a tribe still needs to research its way up. The edits go through <see cref="KitDefEdits"/>
    /// in the group "researchgate" and are undone exactly when the mode changes back.</para>
    /// </summary>
    public static class KitResearch
    {
        const string Group = "researchgate";

        sealed class Entry { public KitMod Kit; public Func<Def, bool> Include; public string Key; }

        static readonly List<Entry> entries = new List<Entry>();
        static bool hooked, defsReady;
        static TechLevel cachedLevel = TechLevel.Industrial;
        static Game cachedGame;
        static FieldInfo unlockedCache;
        static bool unlockedCacheLooked;
        /// <summary>Extra defs the test harness may feed through the same rule (stand-ins that are not in a DefDatabase).</summary>
        internal static readonly List<Def> TestDefs = new List<Def>();
        /// <summary>Test harness only: the colony level then comes from the player faction alone (a test game may already have industrial projects finished).</summary>
        internal static bool IgnoreFinishedProjects;

        /// <summary>
        /// Registers the research setting (<c>&lt;shortid&gt;.researchMode</c>, default <see cref="KitResearchMode.TechLevel"/>) in the
        /// General page and takes care of applying it: when defs are loaded, when a game starts or loads, when the setting changes and when
        /// the colony's tech level goes up. Covers every building, terrain and recipe of the mod. Returns the setting for further chaining.
        /// </summary>
        public static KitSetting Register(KitRegistry r) => Register(r, null);

        /// <summary>Like <see cref="Register(KitRegistry)"/>, limited to the defs <paramref name="include"/> accepts (null = all of the mod's defs).</summary>
        public static KitSetting Register(KitRegistry r, Func<Def, bool> include)
        {
            if (r == null) return null;
            var kit = r.Kit;
            string key = KeyOf(kit);
            var setting = r.Enum(KitMod.Core, key, KitResearchMode.TechLevel, "Research mode",
                "Tech level (default): nothing of this mod needs research; whatever fits your colony's tech level can be built right away. Content above your colony's level (for example industrial things in a tribe) still needs the real project until you research up. Research: the vanilla research projects are needed, exactly as before. Independent of presets and difficulty.")
                .InGroup("Research");
            lock (entries)
            {
                entries.RemoveAll(e => e.Kit == kit);
                entries.Add(new Entry { Kit = kit, Include = include, Key = key });
            }
            setting.OnChange(_ => Apply(kit));
            EnsureHooks();
            if (defsReady) Apply(kit);
            return setting;
        }

        /// <summary>The mode of the mod (this save's value when the mod keeps its values per save, else the template). TechLevel when the mod never registered the setting.</summary>
        public static KitResearchMode Mode(KitMod kit)
        {
            if (kit == null) return KitResearchMode.TechLevel;
            try
            {
                if (kit.SettingsReg.Find(KeyOf(kit)) == null) return KitResearchMode.TechLevel;
                return kit.GetInt(KeyOf(kit)) == (int)KitResearchMode.Research ? KitResearchMode.Research : KitResearchMode.TechLevel;
            }
            catch { return KitResearchMode.TechLevel; }
        }

        /// <summary>True when the mod is in <see cref="KitResearchMode.Research"/> mode (its content needs the vanilla projects).</summary>
        public static bool Required(KitMod kit) => Mode(kit) == KitResearchMode.Research;

        /// <summary>
        /// The colony's tech level: the higher of the player faction's tech level (Neolithic for a tribe, Industrial for the rest) and the
        /// highest tech level of any finished research project, so a tribe that researches an industrial project moves up. Industrial when
        /// no game is running. Cached; refreshed when a game starts or loads and when a project is finished.
        /// </summary>
        public static TechLevel ColonyLevel
        {
            get
            {
                Game g = null;
                try { g = Current.Game; } catch { }
                if (g == null) return TechLevel.Industrial;
                if (!ReferenceEquals(g, cachedGame)) Refresh();
                return cachedLevel;
            }
        }

        /// <summary>
        /// The tech level a def's research prerequisites stand for: the highest level among the projects, with Spacer and above counted
        /// as Industrial. <see cref="TechLevel.Undefined"/> when there are none.
        /// </summary>
        public static TechLevel DerivedLevel(IEnumerable<ResearchProjectDef> prerequisites)
        {
            var level = TechLevel.Undefined;
            if (prerequisites == null) return level;
            foreach (var p in prerequisites)
            {
                if (p == null) continue;
                var l = p.techLevel > TechLevel.Industrial ? TechLevel.Industrial : p.techLevel;
                if (l > level) level = l;
            }
            return level;
        }

        /// <summary>
        /// Applies the mod's mode to its defs now (idempotent): in TechLevel mode removes the prerequisites that fit the colony's level, in
        /// Research mode puts every original back. Returns how many defs were opened. Never throws.
        /// </summary>
        public static int Apply(KitMod kit)
        {
            if (kit == null || kit.Blocked) return 0;
            Func<Def, bool> include = null;
            lock (entries) { var e = entries.FirstOrDefault(x => x.Kit == kit); if (e != null) include = e.Include; }
            return kit.Run(KitMod.Core, "Research.Apply", () => ApplyInner(kit, include), 0);
        }

        // internal -------------------------------------------------------------------------------------------------------
        static string KeyOf(KitMod kit) => (kit.Info.ShortId ?? "mod").ToLowerInvariant() + ".researchMode";

        static void EnsureHooks()
        {
            if (hooked) return;
            hooked = true;
            KitHooks.DefsLoaded.Add(() => { defsReady = true; ApplyAll(); });
            KitHooks.GameInit.Add((k, newGame) => { bool mine; lock (entries) mine = entries.Any(e => e.Kit == k); if (mine) Apply(k); });
        }

        static void ApplyAll()
        {
            Entry[] snap; lock (entries) snap = entries.ToArray();
            foreach (var e in snap) Apply(e.Kit);
        }

        /// <summary>Works the colony's level out again (a game started or loaded, a project was finished).</summary>
        internal static void Refresh()
        {
            Game g = null;
            try { g = Current.Game; } catch { }
            var level = TechLevel.Industrial;
            if (g != null)
            {
                try
                {
                    level = Faction.OfPlayer?.def?.techLevel ?? TechLevel.Industrial;
                    if (!IgnoreFinishedProjects)
                        foreach (var p in DefDatabase<ResearchProjectDef>.AllDefsListForReading)
                            if (p.techLevel > level && p.IsFinished) level = p.techLevel;
                }
                catch { level = TechLevel.Industrial; }
            }
            cachedGame = g;
            cachedLevel = level;
        }

        /// <summary>A project was finished: when the colony's level went up, every registered mod is applied again.</summary>
        internal static void ProjectFinished()
        {
            if (entries.Count == 0) return;
            var before = cachedLevel; var gameBefore = cachedGame;
            Refresh();
            if (cachedLevel != before || !ReferenceEquals(gameBefore, cachedGame)) ApplyAll();
        }

        internal static IEnumerable<Def> OwnDefs(KitMod kit, Func<Def, bool> include)
        {
            var pack = kit.Content;
            foreach (var d in DefDatabase<ThingDef>.AllDefsListForReading) if (d.modContentPack == pack && (include == null || include(d))) yield return d;
            foreach (var d in DefDatabase<TerrainDef>.AllDefsListForReading) if (d.modContentPack == pack && (include == null || include(d))) yield return d;
            foreach (var d in DefDatabase<RecipeDef>.AllDefsListForReading) if (d.modContentPack == pack && (include == null || include(d))) yield return d;
            foreach (var d in TestDefs.ToArray()) if (d.modContentPack == pack && (include == null || include(d))) yield return d;
        }

        static int ApplyInner(KitMod kit, Func<Def, bool> include)
        {
            var ed = KitDefEdits.For(kit);
            ed.Restore(Group);
            int opened = 0;
            if (Mode(kit) == KitResearchMode.TechLevel && kit.Content != null)
            {
                var level = ColonyLevel;
                foreach (var def in OwnDefs(kit, include))
                {
                    var prereqs = Prerequisites(def);
                    if (prereqs.Count == 0 || DerivedLevel(prereqs) > level) continue;
                    bool any = false;
                    if (def is BuildableDef b && !b.researchPrerequisites.NullOrEmpty()) any |= ed.Set(def, "researchPrerequisites", null, Group);
                    if (def is RecipeDef r)
                    {
                        if (r.researchPrerequisite != null) any |= ed.Set(def, "researchPrerequisite", null, Group);
                        if (!r.researchPrerequisites.NullOrEmpty()) any |= ed.Set(def, "researchPrerequisites", null, Group);
                    }
                    if (any) opened++;
                }
            }
            ClearUnlockedCache();
            return opened;
        }

        static List<ResearchProjectDef> Prerequisites(Def def)
        {
            var list = new List<ResearchProjectDef>();
            if (def is BuildableDef b && b.researchPrerequisites != null) list.AddRange(b.researchPrerequisites.Where(p => p != null));
            if (def is RecipeDef r)
            {
                if (r.researchPrerequisite != null) list.Add(r.researchPrerequisite);
                if (r.researchPrerequisites != null) list.AddRange(r.researchPrerequisites.Where(p => p != null));
            }
            return list;
        }

        /// <summary>Vanilla's research tab caches what each project unlocks; forget it so the tab follows the edits (cosmetic).</summary>
        static void ClearUnlockedCache()
        {
            try
            {
                if (!unlockedCacheLooked) { unlockedCacheLooked = true; unlockedCache = typeof(ResearchProjectDef).GetField("cachedUnlockedDefs", BindingFlags.Instance | BindingFlags.NonPublic); }
                if (unlockedCache == null) return;
                foreach (var p in DefDatabase<ResearchProjectDef>.AllDefsListForReading) unlockedCache.SetValue(p, null);
            }
            catch { }
        }
    }

    /// <summary>A finished research project can lift a tribe to a higher tech level: the mods that use <see cref="KitResearch"/> are applied again.</summary>
    [HarmonyPatch(typeof(ResearchManager), nameof(ResearchManager.FinishProject))]
    internal static class KitPatch_ResearchFinish
    {
        [HarmonyPostfix]
        static void Postfix()
        {
            try { KitResearch.ProjectFinished(); }
            catch (Exception e) { try { Framework.Self?.Guard.Fail(KitMod.Core, "Research.Finished", e); } catch { } }
        }
    }
}
