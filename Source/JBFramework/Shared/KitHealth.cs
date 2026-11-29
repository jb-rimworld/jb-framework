// SPDX-License-Identifier: MIT
// One shared answer to "may passive healing (a drug, a bed, a healing station) cure this hediff?": a classifier per HediffDef (cached), refined
// per hediff, with hard exclusions (anesthesia, addictions and tolerances, implants and added parts, pregnancy and other natural states,
// psylink and psycasting, gene, ritual and story states, life support of More Injuries: Organ Failure, everything that is not bad) and a
// cure that behaves like vanilla's healer mech serum. No Harmony, no saved state; soft references to other mods by type name only.
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using RimWorld;
using Verse;

namespace JBFramework
{
    /// <summary>
    /// What a hediff is for healing purposes (<see cref="KitHealth.Kind(HediffDef)"/>). Exclusive: one kind per def, refined per hediff by
    /// <see cref="KitHealth.Kind(Hediff)"/> (a permanent injury is a <see cref="Scar"/>, a hidden or protected one <see cref="Excluded"/>).
    /// </summary>
    public enum KitHealKind
    {
        /// <summary>Not a condition: not bad (anesthesia, highs, buffs, implants, pregnancy, psylink, ...) or a vanilla hediff of no known
        /// shape. Never cured.</summary>
        None = 0,
        /// <summary>A bad hediff that passive healing must never cure: addictions, tolerances, added parts, sterilisation, natural and story
        /// states, psycasting states, life support, hidden or undiagnosed hediffs, hediffs a mod protected (<see cref="KitHealInfo"/>,
        /// <see cref="KitHealth.AddSkip"/>).</summary>
        Excluded = 1,
        /// <summary>A wound (<c>Hediff_Injury</c>) that is not permanent.</summary>
        Injury = 2,
        /// <summary>A permanent injury (scar, old wound).</summary>
        Scar = 3,
        /// <summary>A chronic condition (<c>def.chronic</c>) or one that only surgery removes (a recipe with <c>removesHediff</c>).</summary>
        Chronic = 4,
        /// <summary>An illness with an immunity race (flu, plague, malaria, sleeping sickness, wound infection, mechanites, toxic buildup...).</summary>
        Disease = 5,
        /// <summary>An infection without immunity that only tending ends: gut worms, muscle parasites and modded hediffs of that shape.
        /// Their severity never moves, so a cure is a removal (<see cref="KitHealth.Chance"/>), never a severity drain.</summary>
        Parasite = 6,
        /// <summary>An emergency, organ or toxic condition: heart attack, blood loss, heatstroke, hypothermia, lung rot, chemical damage,
        /// cirrhosis, trauma savant, modded conditions of no known shape.</summary>
        Acute = 7,
        /// <summary>A self-limiting condition: it disappears on its own or its severity falls by itself (shocks, comas, sickness after a
        /// resurrection or cryptosleep, dirt in the eyes, ...). Drug side effects are Temporary too, see <see cref="KitHealth.IsSubstance"/>.</summary>
        Temporary = 8,
        /// <summary>A hediff whose severity another mod recomputes from other hediffs (More Injuries' linked conditions): heal the cause.</summary>
        Derived = 9,
    }

    /// <summary>
    /// What a caller is willing to cure (<see cref="KitHealth.IsCurable(Hediff, KitHealMask)"/>): one bit per <see cref="KitHealKind"/> and two gates.
    /// <see cref="KitHealKind.Derived"/> counts as <see cref="Acute"/>.
    /// </summary>
    [Flags]
    public enum KitHealMask
    {
        /// <summary>Nothing.</summary>
        None = 0,
        /// <summary><see cref="KitHealKind.Injury"/>.</summary>
        Injury = 1,
        /// <summary><see cref="KitHealKind.Scar"/>.</summary>
        Scar = 2,
        /// <summary><see cref="KitHealKind.Chronic"/>.</summary>
        Chronic = 4,
        /// <summary><see cref="KitHealKind.Disease"/>.</summary>
        Disease = 8,
        /// <summary><see cref="KitHealKind.Parasite"/>.</summary>
        Parasite = 16,
        /// <summary><see cref="KitHealKind.Acute"/> (and <see cref="KitHealKind.Derived"/>).</summary>
        Acute = 32,
        /// <summary><see cref="KitHealKind.Temporary"/> (except drug side effects, see <see cref="Substances"/>).</summary>
        Temporary = 64,
        /// <summary>Gate for hediffs of non-official mods whose kind was guessed (Acute, Temporary, Derived): without this bit they are left
        /// alone even when their kind bit is set. Modded Injury, Scar, Chronic, Disease and Parasite hediffs (recognised by their structure)
        /// need only their kind bit.</summary>
        Modded = 128,
        /// <summary>Gate for drug and food side effects (overdose, food poisoning, hangover, More Injuries' *Buildup): cured only with this
        /// bit (their kind bit is not needed). Addictions and tolerances are never cured.</summary>
        Substances = 256,
        /// <summary>Every bit.</summary>
        All = 0x1FF,
    }

    /// <summary>
    /// Optional marker on a HediffDef (<c>&lt;modExtensions&gt;&lt;li Class="JBFramework.KitHealInfo"&gt;&lt;never&gt;true&lt;/never&gt;&lt;/li&gt;</c>):
    /// <see cref="never"/> = never cured by passive healing; <see cref="kind"/> = classify as that kind (None = not set). Wins over every rule.
    /// </summary>
    public sealed class KitHealInfo : DefModExtension
    {
        /// <summary>Never cure this hediff (its kind becomes <see cref="KitHealKind.None"/>).</summary>
        public bool never;
        /// <summary>Force this kind (<see cref="KitHealKind.None"/> = not set, the rules decide).</summary>
        public KitHealKind kind;
    }

    /// <summary>
    /// Shared healing rules for drugs, beds and healing stations: <see cref="Kind(HediffDef)"/> classifies, <see cref="IsCurable(Hediff, KitHealMask)"/>
    /// filters, <see cref="Cure"/> removes like vanilla's healer mech serum (both eyes of a cataract), <see cref="Priority"/> ranks "worst
    /// first", <see cref="Chance"/> turns a pass of ticks into a stateless cure chance for hediffs whose severity never moves. Per-def results
    /// are cached; every call is cheap and never throws.
    /// </summary>
    public static class KitHealth
    {
        // ---------------------------------------------------------------------------------------------------------- public surface

        /// <summary>The kind of a def (cached; null = <see cref="KitHealKind.None"/>). Per hediff, use <see cref="Kind(Hediff)"/>.</summary>
        public static KitHealKind Kind(HediffDef def)
        {
            if (def == null) return KitHealKind.None;
            return Entry(def).kind;
        }

        /// <summary>
        /// The kind of one hediff: the def's kind, <see cref="KitHealKind.Scar"/> for a permanent injury, and <see cref="KitHealKind.Excluded"/>
        /// for a hidden hediff, a regrowing limb, one the Diagnostics part of Even More Injuries has not diagnosed yet (or marked "no passive
        /// cure") and one an <see cref="AddSkip"/> callback protects.
        /// </summary>
        public static KitHealKind Kind(Hediff h) => KindOf(h, out _);

        /// <summary>True when the def comes from a mod that is not RimWorld or an official expansion.</summary>
        public static bool IsModded(HediffDef def) => def?.modContentPack != null && !def.modContentPack.IsOfficialMod;

        /// <summary>True for drug and food side effects (overdose, food poisoning, hangover, More Injuries' *Buildup, a bad hediff an
        /// ingestible gives): kind <see cref="KitHealKind.Temporary"/>, cured only with <see cref="KitHealMask.Substances"/>.</summary>
        public static bool IsSubstance(HediffDef def) => def != null && Entry(def).substance;

        /// <summary>True when passive healing that accepts <paramref name="mask"/> may cure <paramref name="h"/> (flesh pawn, kind in the mask,
        /// gates <see cref="KitHealMask.Modded"/> and <see cref="KitHealMask.Substances"/>).</summary>
        public static bool IsCurable(Hediff h, KitHealMask mask) => IsCurable(h, mask, out _);

        /// <summary><see cref="IsCurable(Hediff, KitHealMask)"/> with the reason when not (for tooltips and diagnosis; null when curable).</summary>
        public static bool IsCurable(Hediff h, KitHealMask mask, out string whyNot)
        {
            whyNot = null;
            try
            {
                if (h?.def == null || h.pawn == null) { whyNot = "no hediff"; return false; }
                var race = h.pawn.RaceProps;
                if (race == null || !race.IsFlesh) { whyNot = "not a flesh pawn"; return false; }
                var k = KindOf(h, out var reason);
                if (k == KitHealKind.None) { whyNot = "not a condition (" + reason + ")"; return false; }
                if (k == KitHealKind.Excluded) { whyNot = "excluded (" + reason + ")"; return false; }
                var e = Entry(h.def);
                if (e.substance)
                {
                    if ((mask & KitHealMask.Substances) == 0) { whyNot = "drug or food side effect (Substances not set)"; return false; }
                    return true;
                }
                if (IsModded(h.def) && (k == KitHealKind.Acute || k == KitHealKind.Temporary || k == KitHealKind.Derived) && (mask & KitHealMask.Modded) == 0)
                { whyNot = "modded " + k + " condition (Modded not set)"; return false; }
                if ((mask & MaskOf(k)) == 0) { whyNot = k + " not in the mask"; return false; }
                return true;
            }
            catch (Exception ex) { Warn(h?.def, "IsCurable", ex); whyNot = "error"; return false; }
        }

        /// <summary>
        /// Removes <paramref name="h"/> like vanilla's healer mech serum (<c>HealthUtility.Cure</c>: a def with <c>cureAllAtOnceIfCuredByItem</c>
        /// goes from every part at once). Refuses kinds <see cref="KitHealKind.None"/> and <see cref="KitHealKind.Excluded"/> (anesthesia,
        /// addictions, implants, ... can never be removed through it). True when the hediff is gone afterwards. Never throws.
        /// </summary>
        public static bool Cure(Hediff h)
        {
            if (h?.def == null || h.pawn?.health?.hediffSet == null) return false;
            try
            {
                var set = h.pawn.health.hediffSet;
                if (!set.hediffs.Contains(h)) return false;
                var k = Kind(h);
                if (k == KitHealKind.None || k == KitHealKind.Excluded) return false;
                if (k == KitHealKind.Derived) h.pawn.health.RemoveHediff(h);
                else HealthUtility.Cure(h);
                return !set.hediffs.Contains(h);
            }
            catch (Exception ex) { Warn(h.def, "Cure", ex); return false; }
        }

        /// <summary>
        /// Cures every hediff of <paramref name="p"/> that <see cref="IsCurable(Hediff, KitHealMask)"/> accepts and whose kind is in
        /// <paramref name="only"/> (null = any kind): wounds first, then worst first (<see cref="Priority"/>), linked (Derived) hediffs last.
        /// Adds each cured hediff to <paramref name="cured"/> (may be null) and returns their number. Derived hediffs are removed but not
        /// counted or listed (they come back while their cause lasts).
        /// </summary>
        public static int CureAll(Pawn p, KitHealMask mask, KitHealKind[] only, List<Hediff> cured)
        {
            var hs = p?.health?.hediffSet?.hediffs;
            if (hs == null || hs.Count == 0) return 0;
            int n = 0;
            try
            {
                List<(Hediff h, KitHealKind k, float pr)> pick = null;
                for (int i = 0; i < hs.Count; i++)
                {
                    var h = hs[i];
                    if (!IsCurable(h, mask)) continue;
                    var k = Kind(h);
                    if (only != null && Array.IndexOf(only, k) < 0) continue;
                    (pick ?? (pick = new List<(Hediff, KitHealKind, float)>())).Add((h, k, Priority(h)));
                }
                if (pick == null) return 0;
                int Rank(KitHealKind k) => k == KitHealKind.Injury || k == KitHealKind.Scar ? 0 : k == KitHealKind.Derived ? 2 : 1;
                pick.Sort((a, b) => { int c = Rank(a.k).CompareTo(Rank(b.k)); return c != 0 ? c : b.pr.CompareTo(a.pr); });
                foreach (var (h, k, _) in pick)
                {
                    if (!hs.Contains(h)) continue;   // a cure-all-at-once sibling already went
                    if (!Cure(h) || k == KitHealKind.Derived) continue;
                    n++;
                    cured?.Add(h);
                }
            }
            catch (Exception ex) { Warn(null, "CureAll", ex); }
            return n;
        }

        /// <summary>
        /// Rank for "worst first" (higher = sooner): life-threatening Acute 3, other Acute 2.5, Disease and Parasite 2, Chronic 1, Injury 0.75,
        /// Scar 0.5, Temporary 0.25 (None and Excluded 0), plus 0.3 on a consciousness or sight part and up to 0.2 for how close the hediff is
        /// to its lethal (or maximum) severity.
        /// </summary>
        public static float Priority(Hediff h)
        {
            if (h?.def == null) return 0f;
            try
            {
                var k = Kind(h);
                float b;
                switch (k)
                {
                    case KitHealKind.Acute: b = LifeThreatening(h) ? 3f : 2.5f; break;
                    case KitHealKind.Derived: b = 2.4f; break;
                    case KitHealKind.Disease: case KitHealKind.Parasite: b = 2f; break;
                    case KitHealKind.Chronic: b = 1f; break;
                    case KitHealKind.Injury: b = 0.75f; break;
                    case KitHealKind.Scar: b = 0.5f; break;
                    case KitHealKind.Temporary: b = 0.25f; break;
                    default: return 0f;
                }
                var tags = h.Part?.def?.tags;
                if (tags != null && (tags.Contains(BodyPartTagDefOf.ConsciousnessSource) || tags.Contains(BodyPartTagDefOf.SightSource))) b += 0.3f;
                float top = h.def.lethalSeverity > 0f ? h.def.lethalSeverity : (h.def.maxSeverity < 1e6f ? h.def.maxSeverity : 1f);
                if (top > 0f) b += 0.2f * Math.Max(0f, Math.Min(1f, h.Severity / top));
                return b;
            }
            catch (Exception ex) { Warn(h.def, "Priority", ex); return 0f; }
        }

        /// <summary>Stateless cure chance of one pass that covers <paramref name="ticks"/> when a cure takes <paramref name="meanTicks"/> on
        /// average: <c>1 - exp(-ticks / meanTicks)</c> (0 for no ticks, 1 for a mean of 0 or less). Save-safe: no timer per hediff.</summary>
        public static float Chance(float ticks, float meanTicks)
        {
            if (!(ticks > 0f)) return 0f;
            if (!(meanTicks > 0f)) return 1f;
            return (float)(1.0 - Math.Exp(-ticks / (double)meanTicks));
        }

        /// <summary>
        /// Adds a "never cure this hediff" rule (instance level, e.g. a ritual mark the pawn's ideology values). A callback that throws counts
        /// as "skip". False when <paramref name="skip"/> is null or already added.
        /// </summary>
        public static bool AddSkip(Func<Hediff, bool> skip)
        {
            if (skip == null) return false;
            lock (Skips)
            {
                if (Skips.Contains(skip)) return false;
                Skips.Add(skip);
                skipArray = Skips.ToArray();
                return true;
            }
        }

        /// <summary>Every loaded HediffDef of def kind <paramref name="k"/> (diagnosis, tests, a mod's "serious conditions" set).</summary>
        public static IReadOnlyCollection<HediffDef> DefsOfKind(KitHealKind k)
        {
            try
            {
                var all = DefDatabase<HediffDef>.AllDefsListForReading;
                if (kindLists == null || kindListsCount != all.Count)
                {
                    var lists = new Dictionary<KitHealKind, List<HediffDef>>();
                    foreach (KitHealKind x in Enum.GetValues(typeof(KitHealKind))) lists[x] = new List<HediffDef>();
                    foreach (var d in all) lists[Kind(d)].Add(d);
                    kindLists = lists.ToDictionary(kv => kv.Key, kv => (IReadOnlyCollection<HediffDef>)new ReadOnlyCollection<HediffDef>(kv.Value));
                    kindListsCount = all.Count;
                }
                return kindLists.TryGetValue(k, out var l) ? l : Empty;
            }
            catch (Exception ex) { Warn(null, "DefsOfKind", ex); return Empty; }
        }

        // ---------------------------------------------------------------------------------------------------------- internals

        internal struct DefEntry { public KitHealKind kind; public bool substance; public string reason; }

        static readonly Dictionary<HediffDef, DefEntry> cache = new Dictionary<HediffDef, DefEntry>();
        static readonly List<Func<Hediff, bool>> Skips = new List<Func<Hediff, bool>>();
        static Func<Hediff, bool>[] skipArray = new Func<Hediff, bool>[0];
        static Dictionary<KitHealKind, IReadOnlyCollection<HediffDef>> kindLists;
        static int kindListsCount = -1;
        static readonly IReadOnlyCollection<HediffDef> Empty = new ReadOnlyCollection<HediffDef>(new List<HediffDef>());
        static readonly HashSet<string> warned = new HashSet<string>();

        // def sets built once from other defs (after the defs are loaded)
        static HashSet<HediffDef> drugHediffs, ingestedHediffs, surgeryRemoved;
        static bool typesResolved;
        static Type diagnosableType, noPassiveCureType, lhmRegrowType, loRegrowType;
        static System.Reflection.PropertyInfo diagnosableKnown;

        /// <summary>Classes (and their subclasses) passive healing never touches.</summary>
        static readonly HashSet<string> ExcludedClasses = new HashSet<string>
        {
            "Hediff_AddedPart", "Hediff_Implant", "Hediff_Level", "Hediff_Psylink", "Hediff_Mechlink", "Hediff_MissingPart",
            "Hediff_Pregnant", "Hediff_Labor", "Hediff_LaborPushing", "Hediff_Deathrest", "Hediff_DeathrestEffect", "Hediff_DeathRefusal",
            "Hediff_PsychicBond", "Hediff_PsychicBondTorn", "Hediff_PsychicLove", "Hediff_ShardHolder", "Hediff_BandNode", "Hediff_VatLearning",
            "Hediff_RapidRegeneration", "Hediff_Addiction", "Hediff_ChemicalDependency", "Hediff_HemogenCraving", "Hediff_High",
            "Hediff_MetalhorrorImplant", "Hediff_Shambler", "Hediff_Inhumanized",
        };

        /// <summary>Natural, gene, ritual, psycasting, treatment and developer states by defName.</summary>
        static readonly HashSet<string> ExcludedNames = new HashSet<string>
        {
            "Anesthetic", "Scarification",
            // pregnancy and birth (Biotech)
            "MorningSickness", "PregnancyMood", "PostpartumExhaustion", "Lactating", "OvumExtracted", "Stillborn",
            // genes and xenogerms (Biotech)
            "DeathrestExhaustion", "InterruptedDeathrest", "XenogermReplicating", "XenogermLossShock", "XenogerminationComa",
            "RegenerationComa", "BloodfeederMark", "GeneticDrugNeed", "HemogenCraving",
            // psycasting (Royalty)
            "PsychicEntropy", "PsychicSuppression",
            // treatments of More Injuries / More Injuries: Organ Failure
            "TourniquetApplied", "TourniquetQuicklyRemoved", "MIFB_SupportLineDislodgement",
        };

        /// <summary>Drug and food side effects by defName.</summary>
        static readonly HashSet<string> SubstanceNames = new HashSet<string> { "DrugOverdose", "FoodPoisoning", "BioStarvation", "Hangover" };

        /// <summary>Emergency, organ and toxic conditions of no structural marker (LO's and HBG2's curated lists merged).</summary>
        static readonly HashSet<string> AcuteNames = new HashSet<string>
        { "ChemicalDamageSevere", "ChemicalDamageModerate", "Cirrhosis", "TraumaSavant", "Scaria", "BloodLoss", "HeartAttack", "Malnutrition", "PorcupineQuill" };

        const string AnomalyId = "ludeon.rimworld.anomaly";

        internal static DefEntry Entry(HediffDef def)
        {
            lock (cache)
            {
                if (cache.TryGetValue(def, out var e)) return e;
            }
            DefEntry r;
            try { r = Classify(def); }
            catch (Exception ex) { Warn(def, "Kind", ex); r = new DefEntry { kind = KitHealKind.None, reason = "error" }; }
            if (setsReady) lock (cache) cache[def] = r;   // results that needed the def sets are cached only once they exist
            return r;
        }

        /// <summary>The rule that decided a def's kind (diagnosis and tests).</summary>
        internal static string Reason(HediffDef def) => def == null ? "null" : Entry(def).reason;

        /// <summary>Forget every cached result (tests; defs are static after loading).</summary>
        internal static void ClearCache() { lock (cache) cache.Clear(); kindLists = null; drugHediffs = ingestedHediffs = surgeryRemoved = null; setsReady = false; }

        static bool setsReady;

        static void EnsureSets()
        {
            if (setsReady) return;
            if (DefDatabase<ThingDef>.DefCount == 0 || DefDatabase<HediffDef>.DefCount == 0) return;   // too early: rules without the sets
            var drug = new HashSet<HediffDef>();
            foreach (var c in DefDatabase<ChemicalDef>.AllDefsListForReading)
            {
                if (c.addictionHediff != null) drug.Add(c.addictionHediff);
                if (c.toleranceHediff != null) drug.Add(c.toleranceHediff);
            }
            var ingested = new HashSet<HediffDef>();
            foreach (var t in DefDatabase<ThingDef>.AllDefsListForReading)
            {
                var doers = t.ingestible?.outcomeDoers;
                if (doers == null) continue;
                foreach (var d in doers) if (d is IngestionOutcomeDoer_GiveHediff g && g.hediffDef != null) ingested.Add(g.hediffDef);
            }
            var surg = new HashSet<HediffDef>();
            foreach (var rd in DefDatabase<RecipeDef>.AllDefsListForReading) if (rd.removesHediff != null) surg.Add(rd.removesHediff);
            drugHediffs = drug; ingestedHediffs = ingested; surgeryRemoved = surg;
            setsReady = true;
        }

        static void EnsureTypes()
        {
            if (typesResolved) return;
            typesResolved = true;
            try
            {
                diagnosableType = GenTypes.GetTypeInAnyAssembly("EvenMoreInjuries.Diagnostics.HediffComp_Diagnosable");
                diagnosableKnown = diagnosableType?.GetProperty("Known");
                noPassiveCureType = GenTypes.GetTypeInAnyAssembly("EvenMoreInjuries.Diagnosis.EMI_NoPassiveCure");
                lhmRegrowType = GenTypes.GetTypeInAnyAssembly("LHM.Hediff_RegrowingBodyPart");
                loRegrowType = GenTypes.GetTypeInAnyAssembly("LuciferiumOverhaul.Hediff_LORegrowing");
            }
            catch (Exception ex) { Warn(null, "soft types", ex); }
        }

        static DefEntry Is(KitHealKind k, string why) => new DefEntry { kind = k, reason = why };

        /// <summary>The rules, in order; the first hit wins.</summary>
        static DefEntry Classify(HediffDef def)
        {
            EnsureSets();
            // 0. a marker on the def
            var info = def.GetModExtension<KitHealInfo>();
            if (info != null)
            {
                if (info.never) return Is(KitHealKind.None, "KitHealInfo.never");
                if (info.kind != KitHealKind.None) return Is(info.kind, "KitHealInfo.kind");
            }
            // 1. not bad: anesthesia, highs, tolerances, implants, bionics, pregnancy, psylink, genes' and rituals' hediffs, buffs
            if (!def.isBad) return Is(KitHealKind.None, "not bad");
            // 2. classes, flags and names that are never cured
            string cls = ExcludedClass(def.hediffClass);
            if (cls != null) return Is(KitHealKind.Excluded, "class " + cls);
            if (def.addedPartProps != null || def.countsAsAddedPartOrImplant) return Is(KitHealKind.Excluded, "added part or implant");
            if (def.preventsPregnancy || def.pregnant || HasTag(def, "Sterilized") || HasTag(def, "ReversibleSterilized")) return Is(KitHealKind.Excluded, "sterilisation or pregnancy");
            if (def.IsAddiction || (drugHediffs != null && drugHediffs.Contains(def)) || def.HasComp(typeof(HediffComp_DrugEffectFactor)))
                return Is(KitHealKind.Excluded, "addiction or tolerance");
            if (def == HediffDefOf.Anesthetic || ExcludedNames.Contains(def.defName)) return Is(KitHealKind.Excluded, "protected name");
            if (def.defName.StartsWith("DEV_", StringComparison.Ordinal)) return Is(KitHealKind.Excluded, "developer hediff");
            if (!def.everCurableByItem) return Is(KitHealKind.Excluded, "never curable by items (vanilla)");
            bool injury = typeof(Hediff_Injury).IsAssignableFrom(def.hediffClass);
            if (!injury && !def.chronic && def.modContentPack?.PackageId == AnomalyId) return Is(KitHealKind.Excluded, "Anomaly story state");
            // 3. treatments and life support (More Injuries: Organ Failure: ventilator, dialysis, ECMO ...)
            bool modded = IsModded(def);
            if (def.comps != null)
                foreach (var c in def.comps)
                {
                    string n1 = c?.GetType().Name ?? "", n2 = c?.compClass?.Name ?? "";
                    if (n1.Contains("ExternalOrganSupport") || n2.Contains("ExternalOrganSupport")) return Is(KitHealKind.Excluded, "life support (" + n1 + ")");
                    if (modded && (n1.Contains("Support") || n2.Contains("Support"))) return Is(KitHealKind.Excluded, "modded support comp (" + (n2.Length > 0 ? n2 : n1) + ")");
                }
            // 4. drug and food side effects
            bool immunizable = def.CompProps<HediffCompProperties_Immunizable>() != null;   // also HediffComp_ImmunizableToxic (toxic buildup)
            if (!injury && !def.chronic && !immunizable)
            {
                if (SubstanceNames.Contains(def.defName) || typeof(Hediff_Hangover).IsAssignableFrom(def.hediffClass)) return Substance("side effect");
                if (ingestedHediffs != null && ingestedHediffs.Contains(def)) return Substance("given by an ingestible");
                if (modded && def.defName.EndsWith("Buildup", StringComparison.Ordinal)) return Substance("modded *Buildup");
            }
            // 5. wounds (a permanent one is a Scar per instance)
            if (injury) return Is(KitHealKind.Injury, "Hediff_Injury");
            // 6. severity linked to other hediffs (More Injuries)
            if (HasCompNamed(def, "LinkedSeverity")) return Is(KitHealKind.Derived, "linked severity");
            // 7. chronic, or removed only by surgery
            if (def.chronic) return Is(KitHealKind.Chronic, "chronic");
            bool brain = def.modExtensions != null && def.modExtensions.Any(x => x != null && x.GetType().Name.Contains("BrainDamageTreatment"));
            if (brain || (surgeryRemoved != null && surgeryRemoved.Contains(def)))
                return SelfLimiting(def) ? Is(KitHealKind.Acute, "surgery target, self-limiting") : Is(KitHealKind.Chronic, brain ? "brain damage" : "surgery target");
            // 8. illnesses with an immunity race
            if (immunizable) return Is(KitHealKind.Disease, "immunizable");
            // 9. infections without immunity: gut worms, muscle parasites
            if (def.isInfection) return Is(KitHealKind.Parasite, "infection without immunity");
            var td = def.CompProps<HediffCompProperties_TendDuration>();
            if (def.tendable && td != null && td.disappearsAtTotalTendQuality >= 0) return Is(KitHealKind.Parasite, "ends after enough tending");
            // 10. emergencies, organs, toxins
            if (def.lethalSeverity > 0f || (def.stages != null && def.stages.Any(s => s != null && s.lifeThreatening)) || def.tendable || AcuteNames.Contains(def.defName))
                return Is(KitHealKind.Acute, "lethal, tendable or listed");
            // 11. self-limiting
            if (SelfLimiting(def)) return Is(KitHealKind.Temporary, "self-limiting");
            // 12. unknown shape
            return modded ? Is(KitHealKind.Acute, "modded, no known shape") : Is(KitHealKind.None, "vanilla, no known shape");
        }

        static DefEntry Substance(string why) => new DefEntry { kind = KitHealKind.Temporary, substance = true, reason = "substance: " + why };

        static bool SelfLimiting(HediffDef def)
        {
            if (def.comps == null) return false;
            foreach (var c in def.comps)
            {
                if (c is HediffCompProperties_Disappears) return true;
                if (c is HediffCompProperties_SeverityPerDay spd && spd.severityPerDay + spd.severityPerDayRange.max < 0f) return true;
                if (c?.compClass != null && c.compClass.Name == "HediffComp_SelfHeal") return true;
            }
            return false;
        }

        static string ExcludedClass(Type t)
        {
            for (var x = t; x != null && x != typeof(Hediff); x = x.BaseType)
            {
                if (ExcludedClasses.Contains(x.Name)) return x.Name;
                if (x.Name.Contains("Regrowing")) return x.Name;
            }
            return null;
        }

        static bool HasTag(HediffDef def, string tag) => def.tags != null && def.tags.Contains(tag);

        static bool HasCompNamed(HediffDef def, string part)
        {
            if (def.comps == null) return false;
            foreach (var c in def.comps)
                if ((c?.compClass?.Name ?? "").Contains(part) || (c?.GetType().Name ?? "").Contains(part)) return true;
            return false;
        }

        static KitHealKind KindOf(Hediff h, out string reason)
        {
            reason = null;
            if (h?.def == null) { reason = "null"; return KitHealKind.None; }
            try
            {
                var e = Entry(h.def);
                reason = e.reason;
                if (e.kind == KitHealKind.None || e.kind == KitHealKind.Excluded) return e.kind;
                if (!h.Visible) { reason = "hidden"; return KitHealKind.Excluded; }
                EnsureTypes();
                if ((lhmRegrowType != null && lhmRegrowType.IsInstanceOfType(h)) || (loRegrowType != null && loRegrowType.IsInstanceOfType(h)))
                { reason = "regrowing limb"; return KitHealKind.Excluded; }
                if (PassiveCureBlocked(h)) { reason = "not diagnosed or no passive cure (Even More Injuries)"; return KitHealKind.Excluded; }
                var skips = skipArray;
                for (int i = 0; i < skips.Length; i++)
                {
                    bool skip;
                    try { skip = skips[i](h); }
                    catch (Exception ex) { Warn(h.def, "skip callback", ex); skip = true; }
                    if (skip) { reason = "protected by a mod (AddSkip)"; return KitHealKind.Excluded; }
                }
                if (e.kind == KitHealKind.Injury && h.IsPermanent()) { reason = "permanent injury"; return KitHealKind.Scar; }
                return e.kind;
            }
            catch (Exception ex) { Warn(h.def, "Kind", ex); reason = "error"; return KitHealKind.Excluded; }
        }

        static bool PassiveCureBlocked(Hediff h)
        {
            if (diagnosableType == null) return false;   // without Diagnostics there is no hidden diagnosis
            if (noPassiveCureType != null && h.def.modExtensions != null && h.def.modExtensions.Any(x => noPassiveCureType.IsInstanceOfType(x))) return true;
            if (diagnosableKnown != null && h is HediffWithComps hwc && hwc.comps != null)
                for (int i = 0; i < hwc.comps.Count; i++)
                    if (diagnosableType.IsInstanceOfType(hwc.comps[i]))
                        return diagnosableKnown.GetValue(hwc.comps[i]) is bool b && !b;
            return false;
        }

        static bool LifeThreatening(Hediff h)
        {
            if (h.CurStage != null && h.CurStage.lifeThreatening) return true;
            return h.def.lethalSeverity > 0f && h.Severity >= h.def.lethalSeverity * 0.5f;
        }

        internal static KitHealMask MaskOf(KitHealKind k)
        {
            switch (k)
            {
                case KitHealKind.Injury: return KitHealMask.Injury;
                case KitHealKind.Scar: return KitHealMask.Scar;
                case KitHealKind.Chronic: return KitHealMask.Chronic;
                case KitHealKind.Disease: return KitHealMask.Disease;
                case KitHealKind.Parasite: return KitHealMask.Parasite;
                case KitHealKind.Acute: case KitHealKind.Derived: return KitHealMask.Acute;
                case KitHealKind.Temporary: return KitHealMask.Temporary;
                default: return KitHealMask.None;
            }
        }

        static void Warn(HediffDef def, string where, Exception ex)
        {
            string key = where + "/" + (def?.defName ?? "-");
            lock (warned) { if (!warned.Add(key)) return; }
            try { Framework.Self?.Log.Warn("Health", "KitHealth." + where + (def != null ? " (" + def.defName + ")" : "") + " failed: " + ex.Message); } catch { }
        }
    }
}
