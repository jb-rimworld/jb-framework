// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using RimWorld;
using Verse;

namespace JBDispatch
{
    /// <summary>The result of classifying one letter or message.</summary>
    public sealed class DispatchClass
    {
        /// <summary>Category key.</summary>
        public string Category;
        /// <summary>Kind key: category/defName/source[/kind]; the unit of per-kind tier overrides.</summary>
        public string KindKey;
        /// <summary>Effective tier (preset, player rules and floors applied).</summary>
        public DispatchTier Tier;
        /// <summary>Tier before player rules and floors (what the classification suggested).</summary>
        public DispatchTier BaseTier;
        /// <summary>The loudest tier a player rule may not go below here (Muted = no floor).</summary>
        public DispatchTier Floor = DispatchTier.Muted;
        /// <summary>packageId of the source mod, "vanilla" (Core and DLCs) or "unknown".</summary>
        public string Source;
        /// <summary>Display name of the source.</summary>
        public string SourceName;
        /// <summary>Letters: a plain StandardLetter without quest and timeout (may leave the stack when docked).</summary>
        public bool Plain;
        /// <summary>The step that decided ("tag", "incident", "class", "def", "source", "fallback").</summary>
        public string Step;
        /// <summary>Bundle key from a tag scope, or null.</summary>
        public string BundleKey;
        /// <summary>Explicit kind from a tag scope, or null.</summary>
        public string ExplicitKind;
    }

    /// <summary>
    /// Classification (contract 3.1): explicit tag/context → incident context → letter class/quest → LetterDef/MessageTypeDef map →
    /// source mod (built-in table of our packageIds) → mods/&lt;source&gt; → other. Source: the def's mod, the letter class assembly,
    /// letters only: one cheap stack walk; messages: a stack walk only within 20 per real second, cached by (def, text template).
    /// </summary>
    public static class DispatchClassifier
    {
        /// <summary>Source value for Core and DLC content.</summary>
        public const string Vanilla = "vanilla";
        /// <summary>Source value when it could not be determined (or the walk budget was spent).</summary>
        public const string Unknown = "unknown";

        /// <summary>Built-in table: our packageIds → category.</summary>
        public static readonly Dictionary<string, string> OurMods = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["juliusberger00.hearthharbor"] = "hospitality",
            ["juliusberger00.silverline"] = "bank",
            ["juliusberger.rimward"] = "hospital",
            ["juliusberger00.definitelynotdevmode"] = "devil",
            ["juliusberger00.luciferiumoverhaul"] = "healing",
            ["juliusberger.hospitalbedsgen2"] = "healing",
            ["juliusberger.jbframework"] = "system",
            ["juliusberger.dispatch"] = "system",
        };
        /// <summary>Built-in table by assembly name (one package can carry several of our parts).</summary>
        static readonly Dictionary<string, string> OurAssemblies = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Silverline"] = "bank", ["Hearth"] = "hospitality", ["Hearth.Core"] = "hospitality",
        };

        static readonly Dictionary<string, (string cat, DispatchTier? tier)> LetterDefMap = new Dictionary<string, (string, DispatchTier?)>
        {
            ["ThreatBig"] = ("threats", DispatchTier.Critical), ["NewQuest_ThreatBig"] = ("threats", DispatchTier.Critical), ["Bossgroup"] = ("threats", DispatchTier.Critical),
            ["ThreatSmall"] = ("threats", DispatchTier.Important),
            ["Death"] = ("deaths", DispatchTier.Important), ["GameEnded"] = ("deaths", DispatchTier.Critical),
            ["NewQuest"] = ("quests", DispatchTier.Important),
            ["AcceptJoiner"] = ("colonists", DispatchTier.Important), ["AcceptCreepJoiner"] = ("colonists", DispatchTier.Important),
            ["ChoosePawn"] = ("colonists", DispatchTier.Important), ["RansomDemand"] = ("colonists", DispatchTier.Important),
            ["BabyBirth"] = ("colonists", DispatchTier.Important), ["BabyToChild"] = ("colonists", DispatchTier.Important),
            ["ChildBirthday"] = ("colonists", DispatchTier.Important), ["ChildToAdult"] = ("colonists", DispatchTier.Important),
            ["HumanPregnancy"] = ("colonists", null),
            ["AcceptVisitors"] = ("trade", DispatchTier.Important), ["BetrayVisitors"] = ("trade", DispatchTier.Important),
            ["RitualOutcomePositive"] = ("colonists", null), ["RitualOutcomeNegative"] = ("colonists", null),
            ["RelicHuntInstallationFound"] = ("quests", null), ["EntityDiscovered"] = ("events", null),
        };
        static readonly Dictionary<string, (string cat, DispatchTier? tier)> LetterClassMap = new Dictionary<string, (string, DispatchTier?)>
        {
            ["DeathLetter"] = ("deaths", DispatchTier.Important), ["NewQuestLetter"] = ("quests", DispatchTier.Important),
            ["ChoiceLetter_GameEnded"] = ("deaths", DispatchTier.Critical),
            ["ChoiceLetter_AcceptJoiner"] = ("colonists", DispatchTier.Important), ["ChoiceLetter_AcceptCreepJoiner"] = ("colonists", DispatchTier.Important),
            ["ChoiceLetter_ChoosePawn"] = ("colonists", DispatchTier.Important), ["ChoiceLetter_RansomDemand"] = ("colonists", DispatchTier.Important),
            ["ChoiceLetter_BabyBirth"] = ("colonists", DispatchTier.Important), ["ChoiceLetter_BabyToChild"] = ("colonists", DispatchTier.Important),
            ["ChoiceLetter_GrowthMoment"] = ("colonists", DispatchTier.Important),
            ["ChoiceLetter_AcceptVisitors"] = ("trade", DispatchTier.Important), ["ChoiceLetter_BetrayVisitors"] = ("trade", DispatchTier.Important),
            ["ChoiceLetter_EntityDiscovered"] = ("events", DispatchTier.Important),
        };
        static readonly Dictionary<string, (string cat, DispatchTier? tier)> IncidentCategoryMap = new Dictionary<string, (string, DispatchTier?)>
        {
            ["ThreatBig"] = ("threats", DispatchTier.Critical), ["ThreatSmall"] = ("threats", DispatchTier.Important),
            ["DeepDrillInfestation"] = ("threats", DispatchTier.Important),
            ["FactionArrival"] = ("trade", DispatchTier.Important), ["OrbitalVisitor"] = ("trade", DispatchTier.Important),
            ["DiseaseHuman"] = ("health", DispatchTier.Important), ["DiseaseAnimal"] = ("health", DispatchTier.Normal),
            ["GiveQuest"] = ("quests", DispatchTier.Important),
        };
        static readonly (string typeName, string cat, DispatchTier tier)[] IncidentWorkerMap =
        {
            ("IncidentWorker_TraderCaravanArrival", "trade", DispatchTier.Important), ("IncidentWorker_OrbitalTraderArrival", "trade", DispatchTier.Important),
            ("IncidentWorker_VisitorGroup", "trade", DispatchTier.Important), ("IncidentWorker_TravelerGroup", "trade", DispatchTier.Normal),
            ("IncidentWorker_WandererJoin", "colonists", DispatchTier.Important), ("IncidentWorker_RaidEnemy", "threats", DispatchTier.Critical),
        };

        // ============================================================================================================ letters
        /// <summary>Classifies a letter. <paramref name="mayWalkStack"/> false on rebuild (never walks the stack then).</summary>
        public static DispatchClass Classify(Letter let, bool mayWalkStack)
        {
            var c = new DispatchClass();
            string defName = let?.def?.defName ?? "?";
            DispatchTier? tier = null;
            var tag = DispatchTagScope.Current;
            var choice = let as ChoiceLetter;
            if (tag != null)
            {
                c.Category = tag.Category; c.ExplicitKind = tag.Kind; c.BundleKey = tag.BundleKey; tier = tag.Tier; c.Step = "tag";
            }
            if (c.Category == null && DispatchIncidentContext.Current != null)
                FromIncident(DispatchIncidentContext.Current, c, ref tier);
            if (c.Category == null && let != null)
            {
                if (LetterClassMap.TryGetValue(let.GetType().Name, out var m) && IsGameType(let.GetType())) { c.Category = m.cat; tier = m.tier; c.Step = "class"; }
                else if (choice?.quest != null) { c.Category = "quests"; tier = DispatchTier.Important; c.Step = "class"; }
            }
            if (c.Category == null && LetterDefMap.TryGetValue(defName, out var dm)) { c.Category = dm.cat; tier = dm.tier; c.Step = "def"; }
            // the def ThreatBig is always Critical unless a tag says otherwise
            if (tag?.Tier == null && (defName == "ThreatBig" || defName == "NewQuest_ThreatBig" || defName == "Bossgroup")) tier = DispatchTier.Critical;

            // source: def's mod, letter class assembly, a cheap stack walk
            ModContentPack src = OwnMod(let?.def?.modContentPack);
            Assembly srcAsm = null;
            if (src == null && let != null && !IsGameType(let.GetType())) { srcAsm = let.GetType().Assembly; src = PackOf(srcAsm); }
            bool inIncident = DispatchIncidentContext.Current != null;
            if (src == null && inIncident) src = OwnMod(DispatchIncidentContext.Current.modContentPack);   // the incident's mod (null: vanilla), no walk
            if (src == null && mayWalkStack && !inIncident) srcAsm = WalkStack(out src);
            SetSource(c, src);
            if (c.Category == null)
            {
                string byTable = TableCategory(src, srcAsm);
                if (byTable != null) { c.Category = byTable; c.Step = "source"; }
                else if (src != null) { c.Category = "mods"; c.Step = "source"; }
                else { c.Category = c.Source == Unknown && !IsGenericVanillaDef(let?.def) ? "other" : "events"; c.Step = "fallback"; }
            }
            c.Plain = IsPlain(let);
            var floor = LetterFloor(let, defName);
            Finish(c, defName, tier, floor, tag?.Tier != null);
            return c;
        }

        static bool IsGenericVanillaDef(Def d) => d != null && (d.modContentPack == null || d.modContentPack.IsOfficialMod);

        /// <summary>A plain StandardLetter (no quest, no active timeout): it may leave the stack when it docks; the Archive keeps it.</summary>
        public static bool IsPlain(Letter let)
        {
            if (let == null || let.GetType() != typeof(StandardLetter)) return false;
            var s = (StandardLetter)let;
            return s.quest == null && !s.TimeoutActive;
        }

        /// <summary>Contract floors: timeouts, choices that need an answer, game end, ThreatBig, deaths: at least Important.</summary>
        static DispatchTier LetterFloor(Letter let, string defName)
        {
            if (let == null) return DispatchTier.Muted;
            if (let is LetterWithTimeout lwt && lwt.TimeoutActive) return DispatchTier.Important;
            if (defName == "ThreatBig" || defName == "NewQuest_ThreatBig" || defName == "Bossgroup" || defName == "GameEnded" || defName == "Death") return DispatchTier.Important;
            if (let is ChoiceLetter cl && NeedsAnswer(cl)) return DispatchTier.Important;
            return DispatchTier.Muted;
        }

        /// <summary>A choice letter whose buttons decide something (any ChoiceLetter that is not a plain StandardLetter or a death letter).</summary>
        static bool NeedsAnswer(ChoiceLetter cl)
        {
            var t = cl.GetType();
            if (typeof(StandardLetter).IsAssignableFrom(t)) return cl.quest != null && cl is NewQuestLetter;
            if (t == typeof(DeathLetter)) return false;
            if (t.Name == "BundleLetter") return false;
            return true;
        }

        static void FromIncident(IncidentDef def, DispatchClass c, ref DispatchTier? tier)
        {
            if (def == null) return;
            var wc = def.workerClass;
            for (var t = wc; t != null && t != typeof(object); t = t.BaseType)
                foreach (var e in IncidentWorkerMap)
                    if (t.Name == e.typeName) { c.Category = e.cat; tier = e.tier; c.Step = "incident"; return; }
            string cat = def.category?.defName;
            if (cat != null && IncidentCategoryMap.TryGetValue(cat, out var m)) { c.Category = m.cat; tier = m.tier; c.Step = "incident"; }
        }

        // ============================================================================================================ messages
        static readonly Dictionary<long, string> msgSourceCache = new Dictionary<long, string>();
        // def → (real time, cached source) of the last walk: over the budget a burst of the same def takes the source its walked
        // messages had a moment ago instead of "unknown" (so it still folds, and the source's per-kind rules still match)
        static readonly Dictionary<ushort, (float at, string src)> lastWalkByDef = new Dictionary<ushort, (float, string)>();
        static int walksThisSecond; static float walkSecond = -1f;
        /// <summary>Stack walks for messages per real second (contract: 20).</summary>
        public const int MessageWalkBudget = 20;
        /// <summary>Stack walks done so far (diagnosis).</summary>
        public static int WalksTotal { get; private set; }

        /// <summary>Classifies a message.</summary>
        public static DispatchClass Classify(Message msg, bool mayWalkStack)
        {
            var c = new DispatchClass();
            var def = msg?.def;
            string defName = def?.defName ?? "?";
            DispatchTier? tier = null;
            var tag = DispatchTagScope.Current;
            if (tag != null) { c.Category = tag.Category; c.ExplicitKind = tag.Kind; c.BundleKey = tag.BundleKey; tier = tag.Tier; c.Step = "tag"; }
            if (c.Category == null && DispatchIncidentContext.Current != null) FromIncident(DispatchIncidentContext.Current, c, ref tier);
            if (c.Category == null && msg?.quest != null) { c.Category = "quests"; tier = DispatchTier.Important; c.Step = "class"; }
            if (c.Category == null)
            {
                switch (defName)
                {
                    case "ThreatBig": c.Category = "threats"; tier = DispatchTier.Critical; c.Step = "def"; break;
                    case "ThreatSmall": c.Category = "threats"; tier = DispatchTier.Important; c.Step = "def"; break;
                    case "PawnDeath": c.Category = "deaths"; tier = DispatchTier.Important; c.Step = "def"; break;
                    case "NegativeHealthEvent": c.Category = "health"; c.Step = "def"; break;
                }
            }
            if (tier == null && tag?.Tier == null)
            {
                if (defName == "ThreatBig") tier = DispatchTier.Critical;
                else if (defName == "ThreatSmall" || defName == "PawnDeath" || msg?.quest != null) tier = DispatchTier.Important;
            }
            ModContentPack src = OwnMod(def?.modContentPack);
            Assembly srcAsm = null;
            string cachedSource = null;
            if (src == null && DispatchIncidentContext.Current != null) src = OwnMod(DispatchIncidentContext.Current.modContentPack);
            else if (src == null)   // tagged messages too: the tag gives category and kind, the walk gives the real source
            {
                long key = MessageKey(msg);
                ushort defKey = def?.shortHash ?? 0;
                if (msgSourceCache.TryGetValue(key, out cachedSource)) { }
                else if (mayWalkStack && TakeWalkBudget())
                {
                    srcAsm = WalkStack(out src);
                    cachedSource = src != null ? Strip(src.PackageId) : (srcAsm == null ? Vanilla : Unknown);   // stripped: PackById compares stripped ids
                    if (msgSourceCache.Count > 4000) msgSourceCache.Clear();
                    msgSourceCache[key] = cachedSource + "|" + (srcAsm?.GetName().Name ?? "");
                    cachedSource = msgSourceCache[key];
                    lastWalkByDef[defKey] = (UnityEngine.Time.realtimeSinceStartup, cachedSource);
                }
                else if (mayWalkStack && lastWalkByDef.TryGetValue(defKey, out var lw) && UnityEngine.Time.realtimeSinceStartup - lw.at < 1f)
                {
                    cachedSource = lw.src;   // over budget within a burst: same def, same moment → most likely the same sender (not cached)
                    BudgetInferred++;
                }
                else cachedSource = Unknown + "|";
            }
            if (cachedSource != null && src == null)
            {
                int bar = cachedSource.IndexOf('|');
                string pid = bar < 0 ? cachedSource : cachedSource.Substring(0, bar);
                string asmName = bar < 0 ? "" : cachedSource.Substring(bar + 1);
                src = pid == Vanilla || pid == Unknown ? null : PackById(pid);
                if (src == null) { c.Source = pid; c.SourceName = pid == Vanilla ? "RimWorld" : DispatchText.T("JBD.Source.Unknown", "unknown"); }
                if (asmName.Length > 0 && OurAssemblies.TryGetValue(asmName, out var ac) && c.Category == null) { c.Category = ac; c.Step = "source"; }
            }
            if (src != null || c.Source == null) SetSource(c, src);
            if (c.Category == null)
            {
                string byTable = TableCategory(src, srcAsm);
                if (byTable != null) { c.Category = byTable; c.Step = "source"; }
                else if (src != null) { c.Category = "mods"; c.Step = "source"; }
                else { c.Category = c.Source == Unknown ? "other" : "events"; c.Step = "fallback"; }
            }
            var floor = (defName == "ThreatBig" || defName == "ThreatSmall" || defName == "PawnDeath" || msg?.quest != null) ? DispatchTier.Important : DispatchTier.Muted;
            Finish(c, defName, tier, floor, tag?.Tier != null);
            return c;
        }

        /// <summary>Hash of (def, text with digits stripped).</summary>
        static long MessageKey(Message msg)
        {
            int h = 17;
            string s = msg?.text;
            if (s != null)
                for (int i = 0; i < s.Length; i++) { char ch = s[i]; if (ch >= '0' && ch <= '9') continue; h = unchecked(h * 31 + ch); }
            long d = msg?.def == null ? 0 : msg.def.shortHash;
            return (d << 32) ^ (uint)h;
        }

        static bool TakeWalkBudget()
        {
            float now = UnityEngine.Time.realtimeSinceStartup;
            if (now - walkSecond >= 1f) { walkSecond = now; walksThisSecond = 0; }
            if (walksThisSecond >= MessageWalkBudget) return false;
            walksThisSecond++;
            return true;
        }

        /// <summary>Messages over the walk budget that took the source of a walk of the same def a moment earlier (diagnosis, tests).</summary>
        public static int BudgetInferred { get; private set; }

        /// <summary>Tests: forget the message source cache and the walk budget.</summary>
        public static void ResetCaches() { msgSourceCache.Clear(); lastWalkByDef.Clear(); walksThisSecond = 0; walkSecond = -1f; }

        /// <summary>Tests: spends the whole walk budget of this real second (the next messages are over budget).</summary>
        public static void SpendWalkBudgetForTests() { walkSecond = UnityEngine.Time.realtimeSinceStartup; walksThisSecond = MessageWalkBudget; }

        // ============================================================================================================ shared
        static void Finish(DispatchClass c, string defName, DispatchTier? suggested, DispatchTier floor, bool explicitTier)
        {
            var cat = DispatchCategories.GetOrOther(c.Category);
            c.Category = cat.Key;
            c.KindKey = c.Category + "/" + defName + "/" + (c.Source ?? Unknown) + (c.ExplicitKind != null ? "/" + c.ExplicitKind : "");
            c.BaseTier = suggested ?? cat.DefaultTier;
            if (cat.Floor < floor) floor = cat.Floor;
            c.Floor = floor;
            c.Tier = Effective(c.Category, c.KindKey, c.BaseTier, floor, explicitTier);
        }

        /// <summary>The tier after preset, the player's category and kind rules, snooze and the floor.</summary>
        public static DispatchTier Effective(string category, string kindKey, DispatchTier suggested, DispatchTier floor, bool explicitTier)
        {
            var s = DispatchSettings.Current;
            var tier = suggested;
            if (!explicitTier) tier = PresetTransform(tier, category, s.preset);
            var rule = s.RuleOrNull(category);
            if (rule != null && rule.tier >= 0 && rule.tier <= 4) tier = (DispatchTier)rule.tier;
            if (kindKey != null && s.kinds.TryGetValue(kindKey, out int kt) && kt >= 0 && kt <= 4) tier = (DispatchTier)kt;
            if (DispatchStore.IsSnoozed(category) && tier < DispatchTier.Low) tier = DispatchTier.Low;
            if (tier > floor) tier = floor;
            return tier;
        }

        /// <summary>What a preset does to a tier.</summary>
        public static DispatchTier PresetTransform(DispatchTier t, string category, DispatchPreset p)
        {
            switch (p)
            {
                case DispatchPreset.Quiet:
                    if (t == DispatchTier.Normal) return DispatchTier.Low;
                    if (t == DispatchTier.Low && category != "bank" && category != "healing") return DispatchTier.Muted;
                    return t;
                case DispatchPreset.Verbose:
                    return t > DispatchTier.Normal ? DispatchTier.Normal : t;
                default: return t;
            }
        }

        static void SetSource(DispatchClass c, ModContentPack src)
        {
            if (src != null) { c.Source = Strip(src.PackageId); c.SourceName = src.Name; }
            else if (c.Source == null) { c.Source = Vanilla; c.SourceName = "RimWorld"; }
        }

        /// <summary>packageId without "_steam" and test-slot suffixes, lower case.</summary>
        public static string Strip(string id)
        {
            if (id == null) return null;
            id = id.ToLowerInvariant();
            if (id.EndsWith("_steam")) id = id.Substring(0, id.Length - 6);
            int slot = id.LastIndexOf(".slot", StringComparison.Ordinal);
            if (slot > 0 && slot + 5 < id.Length && char.IsDigit(id[slot + 5])) id = id.Substring(0, slot);
            return id;
        }

        static string TableCategory(ModContentPack src, Assembly asm)
        {
            if (asm != null && OurAssemblies.TryGetValue(SafeName(asm), out var ac)) return ac;
            if (src == null) return null;
            return OurMods.TryGetValue(Strip(src.PackageId), out var cat) ? cat : null;
        }

        /// <summary>A non-official content pack, or null.</summary>
        static ModContentPack OwnMod(ModContentPack p) => p != null && !p.IsOfficialMod ? p : null;

        static bool IsGameType(Type t)
        {
            var a = t?.Assembly;
            return a != null && (a == typeof(Letter).Assembly || SafeName(a) == "Assembly-CSharp");
        }

        // ------------------------------------------------------------------------------------------------- assembly → mod
        static readonly Dictionary<Assembly, ModContentPack> packByAsm = new Dictionary<Assembly, ModContentPack>();
        static int packsBuiltFor = -1;

        static void EnsurePacks()
        {
            var mods = LoadedModManager.RunningModsListForReading;
            if (mods == null || mods.Count == packsBuiltFor) return;
            packByAsm.Clear();
            foreach (var m in mods)
            {
                var asms = m?.assemblies?.loadedAssemblies;
                if (asms == null) continue;
                foreach (var a in asms) if (a != null && !packByAsm.ContainsKey(a)) packByAsm[a] = m;
            }
            packsBuiltFor = mods.Count;
        }

        /// <summary>The content pack that loaded <paramref name="a"/> (non-official only), or null.</summary>
        public static ModContentPack PackOf(Assembly a)
        {
            if (a == null) return null;
            EnsurePacks();
            return packByAsm.TryGetValue(a, out var m) ? OwnMod(m) : null;
        }

        static readonly Dictionary<string, ModContentPack> packById = new Dictionary<string, ModContentPack>();
        static ModContentPack PackById(string pid)
        {
            if (pid == null) return null;
            if (packById.TryGetValue(pid, out var hit)) return hit;
            ModContentPack found = null;
            var mods = LoadedModManager.RunningModsListForReading;
            if (mods != null) foreach (var m in mods) if (m != null && Strip(m.PackageId) == pid) { found = m; break; }
            packById[pid] = found;
            return found;
        }

        static string SafeName(Assembly a) { try { return a.GetName().Name ?? ""; } catch { return ""; } }

        static readonly Dictionary<Assembly, bool> skipAsm = new Dictionary<Assembly, bool>();
        static bool Skip(Assembly a)
        {
            if (a == null) return true;
            if (skipAsm.TryGetValue(a, out bool s)) return s;
            string n = SafeName(a);
            s = n == "Assembly-CSharp" || n == "0Harmony" || n == "JBDispatch" || n == "JBFramework" || n == "mscorlib" || n == "netstandard"
                || n.StartsWith("System") || n.StartsWith("Unity") || n.StartsWith("Waylith") || n.StartsWith("Microsoft") || n.StartsWith("HarmonyMod")
                || n.StartsWith("MonoMod") || n.StartsWith("Mono.");
            skipAsm[a] = s;
            return s;
        }

        /// <summary>
        /// One cheap walk to the first frame outside the game, Harmony, Dispatch and the framework. Returns that frame's assembly (null:
        /// all frames were game code) and its content pack.
        /// </summary>
        static Assembly WalkStack(out ModContentPack pack)
        {
            pack = null;
            WalksTotal++;
            try
            {
                var st = new StackTrace(2, false);
                int n = st.FrameCount;
                for (int i = 0; i < n; i++)
                {
                    MethodBase m;
                    try { m = st.GetFrame(i)?.GetMethod(); } catch { continue; }
                    var t = m?.DeclaringType;
                    if (t == null) continue;
                    var a = t.Assembly;
                    if (Skip(a)) continue;
                    pack = PackOf(a);
                    return a;
                }
            }
            catch { }
            return null;
        }
    }
}
