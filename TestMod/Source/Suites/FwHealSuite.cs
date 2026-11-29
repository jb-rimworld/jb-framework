// SPDX-License-Identifier: MIT
// fw.heal: KitHealth (Source/JBFramework/Shared/KitHealth.cs, API level 3). Classifies every relevant vanilla and DLC HediffDef, checks the
// invariants over all loaded HediffDefs, the More Injuries rules on stand-in defs, the masks and gates, and cures a real colonist.
using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace JBFramework.Testing
{
    // Stand-ins for the comp and extension types of More Injuries / More Injuries: Organ Failure (the classifier matches them by type name).
    internal sealed class HediffCompProperties_ExternalOrganSupport : HediffCompProperties { public HediffCompProperties_ExternalOrganSupport() { compClass = typeof(HediffComp); } }
    internal sealed class HediffCompProperties_LinkedSeverity : HediffCompProperties { public HediffCompProperties_LinkedSeverity() { compClass = typeof(HediffComp); } }
    internal sealed class HediffCompProperties_DialysisSupportLine : HediffCompProperties { public HediffCompProperties_DialysisSupportLine() { compClass = typeof(HediffComp); } }
    internal sealed class BrainDamageTreatmentProps_ModExtension : DefModExtension { }

    /// <summary>fw.heal (explicit; jbmod &lt;fw&gt; fw heal): KitHealth classifies, filters and cures correctly.</summary>
    internal sealed class FwHealSuite : KitTestSuite
    {
        public override string Name => "fw.heal";
        public override int MaxTicks => 6000;
        public override bool ExplicitOnly => true;

        static HediffDef Hd(string n) => DefDatabase<HediffDef>.GetNamedSilentFail(n);

        static readonly Dictionary<KitHealKind, string[]> Expected = new Dictionary<KitHealKind, string[]>
        {
            [KitHealKind.Parasite] = new[] { "GutWorms", "MuscleParasites" },
            [KitHealKind.Disease] = new[] { "Flu", "Plague", "Malaria", "SleepingSickness", "WoundInfection", "ToxicBuildup", "FibrousMechanites", "SensoryMechanites", "ScariaInfection", "Animal_Flu", "Animal_Plague", "InfantIllness" },
            [KitHealKind.Chronic] = new[] { "Asthma", "BadBack", "Frail", "Cataract", "Blindness", "HearingLoss", "Dementia", "Alzheimers", "Carcinoma", "HeartArteryBlockage", "OrganDecay" },
            [KitHealKind.Acute] = new[] { "HeartAttack", "BloodLoss", "Cirrhosis", "TraumaSavant", "ChemicalDamageModerate", "ChemicalDamageSevere", "Heatstroke", "Hypothermia", "LungRot", "BloodRot", "Malnutrition", "ResurrectionPsychosis" },
            [KitHealKind.Temporary] = new[] { "PsychicShock", "CryptosleepSickness", "ResurrectionSickness", "DirtInEyes", "PsychicComa", "BiosculptingSickness", "CatatonicBreakdown",
                                              "FoodPoisoning", "DrugOverdose", "Hangover" },
            [KitHealKind.Injury] = new[] { "Cut", "Bruise", "Gunshot", "Burn", "Bite", "Crush", "Stab", "Frostbite", "SurgicalCut" },
        };
        static readonly string[] Substances = { "FoodPoisoning", "DrugOverdose", "Hangover" };
        // must never be curable (kind None or Excluded)
        static readonly string[] Never =
        {
            "Anesthetic", "LuciferiumHigh", "LuciferiumAddiction", "PsychiteAddiction", "AlcoholAddiction", "GoJuiceAddiction", "WakeUpAddiction",
            "PsychiteTolerance", "AlcoholTolerance", "SmokeleafTolerance", "GoJuiceHigh", "YayoHigh",
            "PregnantHuman", "PregnancyLabor", "PregnancyLaborPushing", "Lactating", "MorningSickness", "PostpartumExhaustion", "OvumExtracted",
            "Sterilized", "Vasectomy", "TubalLigation", "ImplantedIUD",
            "PsychicAmplifier", "PsychicEntropy", "PsychicSuppression", "MechlinkImplant",
            "BionicArm", "BionicEye", "ArchotechArm", "SimpleProstheticLeg", "PegLeg", "Joywire", "Painstopper", "CochlearImplant", "AestheticNose",
            "MissingBodyPart", "Scarification",
            "DeathrestExhaustion", "HemogenCraving", "GeneticDrugNeed", "XenogermReplicating", "XenogerminationComa", "RegenerationComa",
            "Shambler", "Ghoul", "CubeComa", "VoidShock", "BlissLobotomy", "MetalhorrorImplant", "CrumblingMind", "Inhumanized", "DuplicateSickness",
            "DEV_Unburnable",
        };

        public override IEnumerable<int> Run(TestContext t)
        {
            int red0 = t.Mark();
            KitHealth.ClearCache();

            // ---------------------------------------------------------------- 1. the table over real defs
            int found = 0, missing = 0;
            foreach (var kv in Expected)
                foreach (var n in kv.Value)
                {
                    var d = Hd(n);
                    if (d == null) { missing++; t.Note(n + " not loaded"); continue; }
                    found++;
                    var k = KitHealth.Kind(d);
                    t.Check(k == kv.Key, n + " is " + kv.Key + " (" + k + ": " + KitHealth.Reason(d) + ")");
                }
            foreach (var n in Substances)
            {
                var d = Hd(n);
                if (d != null) t.Check(KitHealth.IsSubstance(d), n + " is a substance side effect");
            }
            foreach (var kv in Expected.Where(x => x.Key != KitHealKind.Temporary))
                foreach (var n in kv.Value) { var d = Hd(n); if (d != null && KitHealth.IsSubstance(d)) t.Check(false, n + " is not a substance"); }
            foreach (var n in Never)
            {
                var d = Hd(n);
                if (d == null) { missing++; t.Note(n + " not loaded"); continue; }
                found++;
                var k = KitHealth.Kind(d);
                t.Check(k == KitHealKind.None || k == KitHealKind.Excluded, n + " is never cured (" + k + ": " + KitHealth.Reason(d) + ")");
            }
            t.Check(found >= 100 && (ModsConfig.BiotechActive && ModsConfig.RoyaltyActive && ModsConfig.AnomalyActive ? missing == 0 : true),
                "the table found its defs (" + found + " found, " + missing + " missing)");

            // ---------------------------------------------------------------- 2. invariants over every loaded HediffDef
            var all = DefDatabase<HediffDef>.AllDefsListForReading;
            int threw = 0; var unstable = new List<string>(); var badFlags = new List<string>();
            var counts = new Dictionary<KitHealKind, List<string>>();
            foreach (var d in all)
            {
                KitHealKind a, b;
                try { a = KitHealth.Kind(d); b = KitHealth.Kind(d); }
                catch (Exception e) { threw++; t.Note(d.defName + " threw " + e.Message); continue; }
                if (a != b) unstable.Add(d.defName);
                (counts.TryGetValue(a, out var l) ? l : counts[a] = new List<string>()).Add(d.defName);
                bool curable = a != KitHealKind.None && a != KitHealKind.Excluded;
                if (!d.isBad && curable) badFlags.Add(d.defName + " (not bad)");
                if (curable && (typeof(Hediff_Implant).IsAssignableFrom(d.hediffClass) || typeof(Hediff_Level).IsAssignableFrom(d.hediffClass) || d.addedPartProps != null || d.countsAsAddedPartOrImplant))
                    badFlags.Add(d.defName + " (implant/added part/level)");
                if (curable && (d.IsAddiction || typeof(Hediff_ChemicalDependency).IsAssignableFrom(d.hediffClass))) badFlags.Add(d.defName + " (addiction)");
                if (curable && !d.everCurableByItem) badFlags.Add(d.defName + " (vanilla: not curable by items)");
                if (curable && (d.preventsPregnancy || d.pregnant)) badFlags.Add(d.defName + " (pregnancy/sterilisation)");
                if (curable && typeof(Hediff_MissingPart).IsAssignableFrom(d.hediffClass)) badFlags.Add(d.defName + " (missing part)");
            }
            foreach (var c in DefDatabase<ChemicalDef>.AllDefsListForReading)
                foreach (var d in new[] { c.addictionHediff, c.toleranceHediff })
                    if (d != null && KitHealth.Kind(d) != KitHealKind.None && KitHealth.Kind(d) != KitHealKind.Excluded) badFlags.Add(d.defName + " (addiction/tolerance of " + c.defName + ")");
            t.Check(threw == 0, "Kind never throws over " + all.Count + " HediffDefs");
            t.Check(unstable.Count == 0, "Kind is stable (cache returns the same value): " + string.Join(", ", unstable));
            t.Check(badFlags.Count == 0, "no curable kind for not-bad, implant, level, addiction, tolerance, pregnancy, missing-part or not-curable-by-item defs: " + string.Join(", ", badFlags));
            foreach (var kv in counts.OrderBy(x => x.Key)) t.Note(kv.Key + " (" + kv.Value.Count + "): " + string.Join(", ", kv.Value.OrderBy(x => x)));
            int sum = 0; foreach (KitHealKind k in Enum.GetValues(typeof(KitHealKind))) sum += KitHealth.DefsOfKind(k).Count;
            t.Check(sum == all.Count, "DefsOfKind partitions every HediffDef (" + sum + " of " + all.Count + ")");
            t.Check(KitHealth.DefsOfKind(KitHealKind.Parasite).Contains(Hd("GutWorms")) && KitHealth.DefsOfKind(KitHealKind.Chronic).Contains(Hd("Cataract")), "DefsOfKind lists gut worms as Parasite and cataract as Chronic");
            t.Check(KitHealth.Kind((HediffDef)null) == KitHealKind.None && KitHealth.Kind((Hediff)null) == KitHealKind.None && !KitHealth.IsCurable(null, KitHealMask.All) && !KitHealth.Cure(null), "null is safe");

            // ---------------------------------------------------------------- 3. stand-in defs: More Injuries rules, markers, modded gate
            var modPack = LoadedModManager.RunningModsListForReading.FirstOrDefault(m => !m.IsOfficialMod);
            var corePack = LoadedModManager.RunningModsListForReading.FirstOrDefault(m => m.IsCoreMod);
            HediffDef Fake(string name, ModContentPack pack, Action<HediffDef> setup)
            {
                var d = new HediffDef { defName = name, label = name.ToLowerInvariant(), hediffClass = typeof(Hediff), modContentPack = pack, comps = new List<HediffCompProperties>() };
                setup?.Invoke(d);
                return d;
            }
            var support = Fake("MIFB_ECMOSupport", modPack, d => { d.hediffClass = typeof(HediffWithComps); d.comps.Add(new HediffCompProperties_ExternalOrganSupport()); });
            var support2 = Fake("JBT_DialysisLine", modPack, d => { d.hediffClass = typeof(HediffWithComps); d.comps.Add(new HediffCompProperties_DialysisSupportLine()); });
            var linked = Fake("Coagulopathy", modPack, d => { d.comps.Add(new HediffCompProperties_LinkedSeverity()); });
            var buildup = Fake("KetamineBuildup", modPack, d => { d.hediffClass = typeof(HediffWithComps); d.comps.Add(new HediffCompProperties_SeverityPerDay { severityPerDay = -1f }); });
            var brain = Fake("BrainDamage_Confusion", modPack, d => { d.modExtensions = new List<DefModExtension> { new BrainDamageTreatmentProps_ModExtension() }; });
            var odd = Fake("JBT_OddCondition", modPack, null);
            var oddCore = Fake("JBT_OddVanilla", corePack, null);
            var worm = Fake("JBT_ModWorms", modPack, d => { d.isInfection = true; d.tendable = true; });
            var never = Fake("JBT_Never", modPack, d => { d.modExtensions = new List<DefModExtension> { new KitHealInfo { never = true } }; d.lethalSeverity = 1f; });
            var forced = Fake("JBT_Forced", modPack, d => { d.modExtensions = new List<DefModExtension> { new KitHealInfo { kind = KitHealKind.Parasite } }; });
            var tourniquet = Fake("TourniquetApplied", modPack, d => { d.lethalSeverity = 1f; });
            var goodMod = Fake("JBT_Buff", modPack, d => { d.isBad = false; d.lethalSeverity = 1f; });
            t.Check(modPack != null, "a non-official mod is loaded for the stand-ins (" + modPack?.PackageId + ")");
            t.Check(KitHealth.Kind(support) == KitHealKind.Excluded, "life support (ExternalOrganSupport comp) is Excluded (" + KitHealth.Reason(support) + ")");
            t.Check(KitHealth.Kind(support2) == KitHealKind.Excluded, "a modded *Support* comp is Excluded (" + KitHealth.Reason(support2) + ")");
            t.Check(KitHealth.Kind(linked) == KitHealKind.Derived, "a linked-severity condition is Derived (" + KitHealth.Reason(linked) + ")");
            t.Check(KitHealth.Kind(buildup) == KitHealKind.Temporary && KitHealth.IsSubstance(buildup), "a modded *Buildup is a substance (" + KitHealth.Reason(buildup) + ")");
            t.Check(KitHealth.Kind(brain) == KitHealKind.Chronic, "brain damage with the treatment extension is Chronic (" + KitHealth.Reason(brain) + ")");
            t.Check(KitHealth.Kind(odd) == KitHealKind.Acute && KitHealth.IsModded(odd), "a modded condition of no known shape is Acute");
            t.Check(KitHealth.Kind(oddCore) == KitHealKind.None && !KitHealth.IsModded(oddCore), "a vanilla hediff of no known shape is None");
            t.Check(KitHealth.Kind(worm) == KitHealKind.Parasite, "a modded infection without immunity is a Parasite");
            t.Check(KitHealth.Kind(never) == KitHealKind.None, "KitHealInfo.never wins");
            t.Check(KitHealth.Kind(forced) == KitHealKind.Parasite, "KitHealInfo.kind wins");
            t.Check(KitHealth.Kind(tourniquet) == KitHealKind.Excluded, "an applied tourniquet is Excluded");
            t.Check(KitHealth.Kind(goodMod) == KitHealKind.None, "a modded hediff that is not bad is None");

            // ---------------------------------------------------------------- 4. Chance
            t.Check(KitHealth.Chance(0f, 100f) == 0f && KitHealth.Chance(10f, 0f) == 1f && Math.Abs(KitHealth.Chance(250f, 10000f) - 0.02469f) < 0.0002f
                    && Math.Abs(KitHealth.Chance(2500f, 2500f) - 0.63212f) < 0.0002f, "Chance = 1 - exp(-ticks/mean)");

            // ---------------------------------------------------------------- 5. a real colonist
            var p = PawnGenerator.GeneratePawn(new PawnGenerationRequest(PawnKindDefOf.Colonist, Faction.OfPlayer, fixedGender: Gender.Female));
            GenSpawn.Spawn(p, t.FreeCellNearCenter(), t.Map);
            if (p.playerSettings != null) p.playerSettings.medCare = MedicalCareCategory.NoCare;
            foreach (var h0 in p.health.hediffSet.hediffs.ToList()) if (h0.def.isBad && !(h0 is Hediff_MissingPart)) p.health.RemoveHediff(h0);
            BodyPartRecord Part(string defName) => p.health.hediffSet.GetNotMissingParts().FirstOrDefault(x => x.def.defName == defName);
            Hediff Add(string defName, float sev, BodyPartRecord part)
            {
                var d = Hd(defName);
                if (d == null) { t.Note(defName + " not loaded, skipped"); return null; }
                var h = HediffMaker.MakeHediff(d, p, part);
                h.Severity = sev;
                p.health.AddHediff(h, part);
                var got = p.health.hediffSet.hediffs.LastOrDefault(x => x.def == d && (part == null || x.Part == part));
                t.Check(got != null && !p.Dead, "added " + defName + (part != null ? " on " + part.Label : "") + (p.Dead ? ": the colonist DIED" : ""));
                return got;
            }
            var eyes = p.health.hediffSet.GetNotMissingParts().Where(x => x.def.tags.Contains(BodyPartTagDefOf.SightSource)).ToList();
            // curable
            var worms = Add("GutWorms", 0.001f, Part("Stomach"));
            var muscle = Add("MuscleParasites", 0.001f, null);
            var flu = Add("Flu", 0.2f, null);
            var plague = Add("Plague", 0.1f, null);
            var malaria = Add("Malaria", 0.1f, null);
            var sleeping = Add("SleepingSickness", 0.1f, null);
            var mech = Add("FibrousMechanites", 0.3f, null);
            var toxic = Add("ToxicBuildup", 0.1f, null);
            var attack = Add("HeartAttack", 0.15f, Part("Heart"));
            var asthma = Add("Asthma", 0.2f, Part("Lung"));
            var cirrhosis = Add("Cirrhosis", 0.2f, Part("Liver"));
            var badBack = Add("BadBack", 0.5f, null);
            var cat1 = eyes.Count > 0 ? Add("Cataract", 0.5f, eyes[0]) : null;
            var cat2 = eyes.Count > 1 ? Add("Cataract", 0.5f, eyes[1]) : null;
            var cut = Add("Cut", 3f, Part("Leg"));
            var scar = Add("Cut", 2f, p.health.hediffSet.GetNotMissingParts().Where(x => x.def.defName == "Leg").Skip(1).FirstOrDefault());
            if (scar is HediffWithComps sw && sw.TryGetComp<HediffComp_GetsPermanent>() is HediffComp_GetsPermanent gp) gp.IsPermanent = true;
            var shock = Add("PsychicShock", 0.5f, Part("Brain"));
            var poison = Add("FoodPoisoning", 0.5f, null);
            var wound = Add("WoundInfection", 0.1f, Part("Leg"));
            var carcinoma = Add("Carcinoma", 0.3f, Part("Stomach"));
            var artery = Add("HeartArteryBlockage", 0.05f, Part("Heart"));
            var dementia = Add("Dementia", 0.2f, Part("Brain"));
            var frail = Add("Frail", 0.5f, null);
            var savant = Add("TraumaSavant", 0.5f, Part("Brain"));
            var chem = Add("ChemicalDamageModerate", 0.2f, Part("Kidney"));   // on the brain, with the shock and the anesthetic, consciousness hits zero
            var bloodLoss = Add("BloodLoss", 0.2f, null);
            var lungRot = Add("LungRot", 0.1f, p.health.hediffSet.GetNotMissingParts().Where(x => x.def.defName == "Lung").Skip(1).FirstOrDefault());
            var sensory = Add("SensoryMechanites", 0.3f, null);
            var cryo = Add("CryptosleepSickness", 0.5f, null);
            var resSick = Add("ResurrectionSickness", 0.5f, null);
            // protected
            var anesthetic = Add("Anesthetic", 0.5f, null);
            var addiction = Add("PsychiteAddiction", 0.3f, null);
            var tolerance = Add("PsychiteTolerance", 0.3f, null);
            var luciHigh = Add("LuciferiumHigh", 0.5f, null);
            var luciAdd = Add("LuciferiumAddiction", 0.5f, null);
            var steril = Add("Sterilized", 1f, null);
            var bionic = Add("BionicArm", 1f, p.health.hediffSet.GetNotMissingParts().FirstOrDefault(x => x.def == BodyPartDefOf.Shoulder));
            var psylink = ModsConfig.RoyaltyActive ? Add("PsychicAmplifier", 1f, Part("Brain")) : null;
            var hidden = Add("Hypothermia", 0.02f, null);
            var pregnant = Hd("PregnantHuman") is HediffDef pd ? HediffMaker.MakeHediff(pd, p) : null;   // not added: a pregnancy needs parents

            t.Check(!p.Dead, "the colonist survives the whole list (" + (p.Dead ? p.health.hediffSet.hediffs.Count + " hediffs" : "alive") + ")");
            t.Check(scar != null && scar.IsPermanent() && KitHealth.Kind(scar) == KitHealKind.Scar && KitHealth.Kind(cut) == KitHealKind.Injury, "a permanent cut is a Scar, a fresh one an Injury");
            t.Check(hidden == null || (!hidden.Visible && KitHealth.Kind(hidden) == KitHealKind.Excluded), "a hidden hediff (minor hypothermia) is Excluded");
            t.Check(pregnant == null || !KitHealth.IsCurable(pregnant, KitHealMask.All), "pregnancy is not curable");
            foreach (var h in new[] { anesthetic, addiction, tolerance, luciHigh, luciAdd, steril, bionic, psylink, pregnant }.Where(x => x != null))
            {
                t.Check(!KitHealth.IsCurable(h, KitHealMask.All, out var why) && why != null, h.def.defName + " is not curable with every mask bit (" + why + ")");
            }
            t.Check(anesthetic != null && !KitHealth.Cure(anesthetic) && p.health.hediffSet.hediffs.Contains(anesthetic), "Cure refuses anesthesia");
            t.Check(addiction != null && !KitHealth.Cure(addiction) && p.health.hediffSet.hediffs.Contains(addiction), "Cure refuses an addiction");
            t.Check(bionic != null && !KitHealth.Cure(bionic) && p.health.hediffSet.hediffs.Contains(bionic), "Cure refuses a bionic arm");

            // masks and gates
            t.Check(KitHealth.IsCurable(worms, KitHealMask.Parasite) && !KitHealth.IsCurable(worms, KitHealMask.Disease | KitHealMask.Chronic | KitHealMask.Acute), "worms need the Parasite bit");
            t.Check(KitHealth.IsCurable(flu, KitHealMask.Disease) && !KitHealth.IsCurable(flu, KitHealMask.All & ~KitHealMask.Disease), "flu needs the Disease bit");
            t.Check(!KitHealth.IsCurable(poison, KitHealMask.All & ~KitHealMask.Substances) && KitHealth.IsCurable(poison, KitHealMask.Substances), "food poisoning needs the Substances bit, and only it");
            t.Check(KitHealth.IsCurable(scar, KitHealMask.Scar) && !KitHealth.IsCurable(scar, KitHealMask.Injury) && KitHealth.IsCurable(cut, KitHealMask.Injury), "scars and wounds have their own bits");
            var oddH = HediffMaker.MakeHediff(odd, p);
            var linkedH = HediffMaker.MakeHediff(linked, p);
            var wormH = HediffMaker.MakeHediff(worm, p);
            t.Check(!KitHealth.IsCurable(oddH, KitHealMask.All & ~KitHealMask.Modded) && KitHealth.IsCurable(oddH, KitHealMask.Acute | KitHealMask.Modded), "a modded Acute condition needs the Modded gate");
            t.Check(!KitHealth.IsCurable(linkedH, KitHealMask.Acute) && KitHealth.IsCurable(linkedH, KitHealMask.Acute | KitHealMask.Modded), "a Derived condition counts as Acute behind the Modded gate");
            t.Check(KitHealth.IsCurable(wormH, KitHealMask.Parasite), "a modded Parasite needs only its kind bit");
            t.Check(KitHealth.Priority(attack) > KitHealth.Priority(flu) && KitHealth.Priority(flu) > KitHealth.Priority(asthma) && KitHealth.Priority(asthma) > KitHealth.Priority(scar)
                    && KitHealth.Priority(scar) > KitHealth.Priority(shock) && KitHealth.Priority(anesthetic) == 0f, "Priority: heart attack > flu > asthma > scar > shock > anesthesia (0)");
            // a mechanoid has no flesh
            var mechKind = DefDatabase<PawnKindDef>.GetNamedSilentFail("Mech_Lancer");
            if (mechKind != null)
            {
                Pawn m = null;
                try { m = PawnGenerator.GeneratePawn(mechKind, Faction.OfMechanoids); } catch (Exception e) { t.Note("mechanoid not generated: " + e.Message); }
                if (m != null)
                {
                    var mh = HediffMaker.MakeHediff(Hd("Flu"), m);
                    t.Check(!KitHealth.IsCurable(mh, KitHealMask.All, out var whyMech) && whyMech == "not a flesh pawn", "a mechanoid's hediff is not curable (" + whyMech + ")");
                    m.Discard(true);
                }
            }
            // AddSkip: protect muscle parasites of this pawn only
            bool skipOn = true;
            Func<Hediff, bool> skip = h => skipOn && h.pawn == p && h.def.defName == "MuscleParasites";
            t.Check(KitHealth.AddSkip(skip) && !KitHealth.AddSkip(skip) && !KitHealth.AddSkip(null), "AddSkip adds once, refuses null");
            t.Check(KitHealth.Kind(muscle) == KitHealKind.Excluded && !KitHealth.IsCurable(muscle, KitHealMask.All), "a skipped hediff is Excluded");

            // Parasite only: only the gut worms go
            var only = new List<Hediff>();
            int n1 = KitHealth.CureAll(p, KitHealMask.All, new[] { KitHealKind.Parasite }, only);
            t.Check(n1 == 1 && only.Count == 1 && only[0] == worms && !p.health.hediffSet.hediffs.Contains(worms), "CureAll with only=Parasite cures the gut worms (" + n1 + ": " + string.Join(", ", only.Select(h => h.def.defName)) + ")");
            t.Check(p.health.hediffSet.hediffs.Contains(muscle) && p.health.hediffSet.hediffs.Contains(flu), "... and leaves the skipped muscle parasites and the flu");

            // everything except substances and modded
            var cured = new List<Hediff>();
            var mask = KitHealMask.Injury | KitHealMask.Scar | KitHealMask.Chronic | KitHealMask.Disease | KitHealMask.Parasite | KitHealMask.Acute | KitHealMask.Temporary;
            int n2 = KitHealth.CureAll(p, mask, null, cured);
            t.Note("cured: " + string.Join(", ", cured.Select(h => h.def.defName + (h.Part != null ? "@" + h.Part.Label : ""))));
            t.Check(cured.Count > 0 && (cured[0].def.defName == "Cut"), "wounds are cured first (" + cured.FirstOrDefault()?.def.defName + ")");
            var gone = new[] { flu, plague, malaria, sleeping, mech, toxic, attack, asthma, cirrhosis, badBack, cat1, cut, scar, shock, wound, carcinoma, artery, dementia, frail, savant, chem, bloodLoss, lungRot, sensory, cryo, resSick }.Where(x => x != null).ToList();
            foreach (var h in gone) t.Check(!p.health.hediffSet.hediffs.Contains(h), h.def.defName + (h.Part != null ? " on " + h.Part.Label : "") + " is cured");
            t.Check(cat2 == null || (!p.health.hediffSet.hediffs.Contains(cat1) && !p.health.hediffSet.hediffs.Contains(cat2) && cured.Count(h => h.def.defName == "Cataract") == 1), "both cataracts went with one cure (cure all at once), counted once");
            t.Check(n2 == cured.Count && n2 == gone.Count, "CureAll counts what it cured (" + n2 + ", expected " + gone.Count + ")");
            var stays = new[] { muscle, poison, anesthetic, addiction, tolerance, luciHigh, luciAdd, steril, bionic, psylink }.Where(x => x != null).ToList();
            foreach (var h in stays) t.Check(p.health.hediffSet.hediffs.Contains(h), h.def.defName + " stays");
            t.Check(p.health.hediffSet.HasHediff(Hd("PsychicAmplifier")) == (psylink != null) && (psylink == null || p.GetPsylinkLevel() >= 1), "the psylink stays with its level");

            // substances
            int n3 = KitHealth.CureAll(p, KitHealMask.Substances, null, null);
            t.Check(n3 == 1 && !p.health.hediffSet.hediffs.Contains(poison) && p.health.hediffSet.hediffs.Contains(anesthetic) && p.health.hediffSet.hediffs.Contains(addiction), "Substances cures food poisoning, never anesthesia or the addiction");
            // the skip goes away with the pawn's skip condition: a direct Cure of a skipped hediff is refused
            t.Check(!KitHealth.Cure(muscle) && p.health.hediffSet.hediffs.Contains(muscle), "Cure refuses a skipped hediff");
            // the mod lifts its protection: the muscle parasites are cured now (a Parasite has no severity to drain: removal)
            skipOn = false;
            t.Check(KitHealth.Kind(muscle) == KitHealKind.Parasite && KitHealth.IsCurable(muscle, KitHealMask.Parasite), "without the skip, muscle parasites are a curable Parasite");
            int n4 = KitHealth.CureAll(p, KitHealMask.Parasite, null, null);
            t.Check(n4 == 1 && !p.health.hediffSet.hediffs.Contains(muscle), "CureAll(Parasite) cures the muscle parasites");
            gone.Add(muscle); gone.Add(worms); gone.Add(poison);

            // the game goes on: nothing comes back, the pawn lives, no red error
            yield return 250;
            t.Check(!p.Dead, "the colonist lives");
            var back = gone.Select(h => h.def).Distinct().Where(d => d.defName != "Cut" && p.health.hediffSet.HasHediff(d)).Select(d => d.defName).ToList();
            t.Check(back.Count == 0, "no cured condition came back within 250 ticks: " + string.Join(", ", back));
            t.CheckNoRedErrors(red0, "fw.heal");
            if (!p.Destroyed) p.Destroy();
        }
    }
}
