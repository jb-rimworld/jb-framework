// SPDX-License-Identifier: MIT
// Removal preparation: the steps a section's "Prepare removal" usually needs (take the mod's things, hediffs, bills and designations
// out of the running save), as reusable building blocks, plus a way to add steps to a section from anywhere.
using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace JBFramework
{
    /// <summary>
    /// Building blocks for a section's removal preparation (the "Prepare removal" button of the Diagnosis page). Each step works on the
    /// running game, writes one report line and never throws (errors become report lines). Use them in the
    /// <c>prepareRemoval</c> callback of <see cref="KitSection.WithRemoval"/>, or add them to a section with <see cref="AddStep"/>.
    /// </summary>
    public static class KitRemoval
    {
        /// <summary>
        /// Adds a step to section <paramref name="sectionId"/>'s removal preparation (after the steps registered before). Returns false
        /// when the mod has no such section.
        /// </summary>
        public static bool AddStep(KitMod k, string sectionId, Action<List<string>> step)
        {
            var s = k?.Sections.Find(sectionId);
            if (s == null || step == null) return false;
            var before = s.PrepareRemoval;
            s.PrepareRemoval = before == null ? step : (Action<List<string>>)(report => { before(report); step(report); });
            return true;
        }

        /// <summary>
        /// Removes every thing of the matching defs from all maps: spawned things, minified ones, blueprints and frames of them, things
        /// held in containers (graves, vats, transporters, carried things, caravan cargo), and items in pawn inventories, equipment and
        /// apparel. Pawns are never removed here. Buildings drop their cost like a deconstruction (the overload with refund = false does not).
        /// </summary>
        public static void RemoveThings(Func<ThingDef, bool> which, List<string> report) => RemoveThings(which, report, true);

        /// <summary>Like <see cref="RemoveThings(Func{ThingDef, bool}, List{string})"/>; <paramref name="refund"/> false = no deconstruction refund.</summary>
        public static void RemoveThings(Func<ThingDef, bool> which, List<string> report, bool refund)
        {
            if (which == null) return;
            Step(report, "things", () =>
            {
                int n = 0;
                foreach (var map in Find.Maps.ToList())
                {
                    foreach (var t in map.listerThings.AllThings.ToList())
                    {
                        if (t.Destroyed) continue;
                        bool hit = Matches(t.def, which)
                                   || (t is MinifiedThing mt && mt.InnerThing != null && Matches(mt.InnerThing.def, which))
                                   || (t.def.entityDefToBuild is ThingDef built && Matches(built, which));
                        if (!hit) continue;
                        if (refund && t.def.category == ThingCategory.Building && t.Spawned) t.Destroy(DestroyMode.Deconstruct);
                        else t.Destroy(DestroyMode.Vanish);
                        n++;
                    }
                }
                // things held inside containers anywhere (shelves' contents are spawned; graves, vats, transporters, carried things,
                // caravans' cargo are not): every holder of every map and every caravan, recursively
                var held = new List<Thing>();
                foreach (var map in Find.Maps.ToList()) { var l = new List<Thing>(); ThingOwnerUtility.GetAllThingsRecursively(map, l, true); held.AddRange(l); }
                foreach (var c in Find.WorldObjects.Caravans.ToList()) { var l = new List<Thing>(); ThingOwnerUtility.GetAllThingsRecursively(c, l, true); held.AddRange(l); }
                // trader stock that lives in the save: other factions' settlements (generated once a caravan or a trade request looked at
                // them) and orbital trade ships passing a map. A tradeable thing of the mod sits there unspawned and, without this, names
                // the mod's def in the save (integration run 25.11.2026: 17 Hospital Beds Gen 2 beds in settlement stock)
                foreach (var wo in Find.WorldObjects.AllWorldObjects.ToList())
                {
                    if (wo is Caravan) continue;
                    // a settlement's stock is not among its child holders: ask the trader tracker itself
                    if (wo is Settlement st && st.trader != null)
                        try { var l = new List<Thing>(); ThingOwnerUtility.GetAllThingsRecursively(st.trader, l, true); held.AddRange(l); } catch { }
                    if (wo is IThingHolder h)
                        try { var l = new List<Thing>(); ThingOwnerUtility.GetAllThingsRecursively(h, l, true); held.AddRange(l); } catch { }
                }
                foreach (var map in Find.Maps.ToList())
                    foreach (var ship in map.passingShipManager?.passingShips?.OfType<IThingHolder>().ToList() ?? new List<IThingHolder>())
                    {
                        try { var l = new List<Thing>(); ThingOwnerUtility.GetAllThingsRecursively(ship, l, true); held.AddRange(l); } catch { }
                    }
                foreach (var h in held.Distinct().ToList())
                {
                    if (h == null || h.Destroyed || h.Spawned || h is Pawn) continue;
                    if (!Matches(h.def, which) && !(h is MinifiedThing hm && hm.InnerThing != null && Matches(hm.InnerThing.def, which))) continue;
                    // the inner thing of a packed (minified) thing: take the whole package, never leave an empty one behind (it logs
                    // "MinifiedThing with null InnerThing" on its next tick; HBG2 request 4)
                    var t = h.ParentHolder is MinifiedThing pkg ? (Thing)pkg : h;
                    if (t.Destroyed) continue;
                    if (t.Spawned) { t.Destroy(DestroyMode.Vanish); n++; continue; }
                    try { t.holdingOwner?.Remove(t); } catch { }
                    if (!t.Destroyed) t.Destroy(DestroyMode.Vanish);
                    n++;
                }
                foreach (var p in AllPawns())
                {
                    foreach (var t in p.inventory?.innerContainer?.ToList() ?? new List<Thing>())
                        if (!t.Destroyed && (Matches(t.def, which) || (t is MinifiedThing im && im.InnerThing != null && Matches(im.InnerThing.def, which))))
                        { try { t.holdingOwner?.Remove(t); } catch { } if (!t.Destroyed) t.Destroy(DestroyMode.Vanish); n++; }
                    foreach (var t in p.equipment?.AllEquipmentListForReading?.ToList() ?? new List<ThingWithComps>())
                        if (Matches(t.def, which)) { p.equipment.Remove(t); t.Destroy(DestroyMode.Vanish); n++; }
                    foreach (var t in p.apparel?.WornApparel?.ToList() ?? new List<Apparel>())
                        if (Matches(t.def, which)) { p.apparel.Remove(t); t.Destroy(DestroyMode.Vanish); n++; }
                    // a pawn remembers the def of the last bed it slept in (Pawn_MindState.lastBedDefSleptIn, saved as a def name)
                    if (p.mindState?.lastBedDefSleptIn != null && Matches(p.mindState.lastBedDefSleptIn, which)) p.mindState.lastBedDefSleptIn = null;
                }
                return KitText.K("Removal.Things", "{0} things removed", n);
            });
            RemoveFromFilters(which, report);
        }

        /// <summary>
        /// Takes the matching defs out of every thing filter a save keeps: apparel, food and reading policies, storage zones, storage
        /// groups, storage buildings and comps, and bill ingredient filters (on buildings and pawns). A filter saves its allowed defs by name, so a
        /// stockpile that allows "all buildings" names every minifiable building of the mod and loading the save without the mod logs
        /// "Could not load reference" errors. <see cref="RemoveThings(Func{ThingDef, bool}, List{string})"/> calls it (API level 3).
        /// </summary>
        public static void RemoveFromFilters(Func<ThingDef, bool> which, List<string> report)
        {
            if (which == null || Current.Game == null) return;
            Step(report, "filters", () =>
            {
                var filters = new HashSet<ThingFilter>();
                void Add(ThingFilter f) { if (f != null) filters.Add(f); }
                foreach (var p in Current.Game.outfitDatabase?.AllOutfits ?? new List<ApparelPolicy>()) Add(p?.filter);
                foreach (var fp in Current.Game.foodRestrictionDatabase?.AllFoodRestrictions ?? new List<FoodPolicy>()) Add(fp?.filter);
                foreach (var rp in Current.Game.readingPolicyDatabase?.AllReadingPolicies ?? new List<ReadingPolicy>()) { Add(rp?.defFilter); Add(rp?.effectFilter); }
                foreach (var map in Find.Maps)
                {
                    foreach (var z in map.zoneManager.AllZones) if (z is IStoreSettingsParent sp) Add(sp.GetStoreSettings()?.filter);
                    foreach (var g in map.storageGroups?.StorageGroupsForReading ?? new List<StorageGroup>()) Add(g.GetStoreSettings()?.filter);
                    foreach (var t in map.listerThings.AllThings)
                    {
                        if (t is IStoreSettingsParent sp) Add(sp.GetStoreSettings()?.filter);
                        if (t is ThingWithComps tw) foreach (var c in tw.AllComps) if (c is IStoreSettingsParent cp) Add(cp.GetStoreSettings()?.filter);
                        if (t is IBillGiver bg && bg.BillStack != null) foreach (var b in bg.BillStack.Bills) Add(b?.ingredientFilter);
                    }
                    foreach (var p in map.mapPawns.AllPawns) if (p.BillStack != null) foreach (var b in p.BillStack.Bills) Add(b?.ingredientFilter);
                }
                var defs = DefDatabase<ThingDef>.AllDefsListForReading.Where(d => Matches(d, which)).ToList();
                int n = 0;
                foreach (var f in filters)
                    foreach (var d in defs)
                        if (f.Allows(d)) { f.SetAllow(d, false); n++; }
                return KitText.K("Removal.Filters", "{0} filter entries cleared", n);
            });
        }

        /// <summary>Removes the matching hediffs from every pawn (maps, caravans, world pawns).</summary>
        public static void RemoveHediffs(Func<HediffDef, bool> which, List<string> report)
        {
            if (which == null) return;
            Step(report, "hediffs", () =>
            {
                int n = 0;
                foreach (var p in AllPawns())
                {
                    var hs = p.health?.hediffSet?.hediffs;
                    if (hs == null) continue;
                    foreach (var h in hs.Where(h => h?.def != null && which(h.def)).ToList()) { p.health.RemoveHediff(h); n++; }
                }
                return KitText.K("Removal.Hediffs", "{0} health conditions removed", n);
            });
        }

        /// <summary>Removes the matching genes (xenogenes and endogenes) from every pawn (Biotech; nothing without it).</summary>
        public static void RemoveGenes(Func<GeneDef, bool> which, List<string> report)
        {
            if (which == null) return;
            Step(report, "genes", () =>
            {
                int n = 0;
                foreach (var p in AllPawns())
                {
                    var g = p.genes;
                    if (g == null) continue;
                    foreach (var gene in g.GenesListForReading.Where(x => x?.def != null && which(x.def)).ToList()) { g.RemoveGene(gene); n++; }
                }
                return KitText.K("Removal.Genes", "{0} genes removed", n);
            });
        }

        /// <summary>Removes the matching memories (mood thoughts) from every pawn; situational thoughts of a missing def simply stop.</summary>
        public static void RemoveThoughts(Func<ThoughtDef, bool> which, List<string> report)
        {
            if (which == null) return;
            Step(report, "thoughts", () =>
            {
                int n = 0;
                foreach (var p in AllPawns())
                {
                    var mem = p.needs?.mood?.thoughts?.memories;
                    if (mem == null) continue;
                    foreach (var th in mem.Memories.Where(x => x?.def != null && which(x.def)).ToList()) { mem.RemoveMemory(th); n++; }
                }
                return KitText.K("Removal.Thoughts", "{0} memories removed", n);
            });
        }

        /// <summary>Deletes the bills of the matching recipes from every workbench on every map.</summary>
        public static void RemoveBills(Func<RecipeDef, bool> which, List<string> report)
        {
            if (which == null) return;
            Step(report, "bills", () =>
            {
                int n = 0;
                foreach (var map in Find.Maps.ToList())
                    foreach (var giver in map.listerThings.ThingsInGroup(ThingRequestGroup.PotentialBillGiver).OfType<IBillGiver>().ToList())
                    {
                        var stack = giver.BillStack;
                        if (stack == null) continue;
                        foreach (var b in stack.Bills.Where(b => b?.recipe != null && which(b.recipe)).ToList()) { stack.Delete(b); n++; }
                    }
                return KitText.K("Removal.Bills", "{0} bills deleted", n);
            });
        }

        /// <summary>Removes the matching designations from every map.</summary>
        public static void RemoveDesignations(Func<DesignationDef, bool> which, List<string> report)
        {
            if (which == null) return;
            Step(report, "designations", () =>
            {
                int n = 0;
                foreach (var map in Find.Maps.ToList())
                {
                    var dm = map.designationManager;
                    foreach (var d in dm.AllDesignations.Where(d => d?.def != null && which(d.def)).ToList()) { dm.RemoveDesignation(d); n++; }
                }
                return KitText.K("Removal.Designations", "{0} designations removed", n);
            });
        }

        /// <summary>
        /// Takes the matching Game-, World- and MapComponents out of the running game (the mod's own component classes, e.g.
        /// <c>t =&gt; t.Assembly == typeof(MyMod).Assembly</c>) and keeps them out of every save for the rest of the session, so the next
        /// save loads without the mod and without "Could not find class". Move their data first (or accept losing it); the framework's own
        /// components are never matched.
        /// </summary>
        public static void RemoveComponents(Func<Type, bool> which, List<string> report)
        {
            if (which == null) return;
            Step(report, "components", () =>
            {
                var hit = new List<Type>();
                void Scan<T>(IEnumerable<T> list) where T : class
                {
                    foreach (var c in list ?? Enumerable.Empty<T>())
                    {
                        var t = c?.GetType();
                        if (t == null || t.Assembly == typeof(KitRemoval).Assembly || hit.Contains(t)) continue;
                        bool m; try { m = which(t); } catch { m = false; }
                        if (m) hit.Add(t);
                    }
                }
                Scan(Current.Game.components);
                if (Find.World != null) Scan(Find.World.components);
                foreach (var map in Find.Maps) Scan(map.components);
                foreach (var t in hit) KitComponentStrip.Add(t);
                var dropped = KitComponentStrip.DropNow().Where(n => hit.Any(t => t.FullName == n)).ToList();
                return KitText.K("Removal.Components", "{0} components removed ({1})", dropped.Count, string.Join(", ", hit.Select(t => t.Name)));
            });
        }

        // internal -------------------------------------------------------------------------------------------------------
        static bool Matches(ThingDef d, Func<ThingDef, bool> which)
        {
            try { return d != null && which(d); } catch { return false; }
        }

        static void Step(List<string> report, string what, Func<string> body)
        {
            if (Current.Game == null) { report?.Add(KitText.K("Removal.NoGame", "No game running: nothing to remove ({0}).", what)); return; }
            try { report?.Add(body()); }
            catch (Exception e) { report?.Add("Error (" + what + "): " + e.Message); }
        }

        static IEnumerable<Pawn> AllPawns()
        {
            var seen = new HashSet<Pawn>();
            foreach (var map in Find.Maps) foreach (var p in map.mapPawns.AllPawns) if (p != null && seen.Add(p)) yield return p;
            foreach (var c in Find.WorldObjects.Caravans) foreach (var p in c.PawnsListForReading) if (p != null && seen.Add(p)) yield return p;
            foreach (var p in Find.WorldPawns.AllPawnsAliveOrDead) if (p != null && seen.Add(p)) yield return p;
        }
    }
}
