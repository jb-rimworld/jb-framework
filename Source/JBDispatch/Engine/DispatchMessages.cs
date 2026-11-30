// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace JBDispatch
{
    /// <summary>
    /// Messages (contract 3.3): player feedback untouched; per category Show / Fold / Badge / Mute; Important and Critical always shown and
    /// kept on top. Folding keeps one synthetic live line per category burst (3 s), the original messages still go to the Archive.
    /// </summary>
    public static class DispatchMessages
    {
        /// <summary>A burst ends this many real seconds after its last message.</summary>
        public const float BurstSeconds = 3f;

        /// <summary>A repeat of the same text and target within this many real seconds is dropped (vanilla's live time of a line).</summary>
        public const float RepeatSeconds = 13f;

        sealed class Burst { public int Count; public float Last; public Message Live; public Message First; }
        static readonly Dictionary<string, Burst> bursts = new Dictionary<string, Burst>();
        // (text, target) → real time last seen, for messages Dispatch kept out of the live list (vanilla's duplicate check cannot see them)
        static readonly Dictionary<long, float> recent = new Dictionary<long, float>();
        static readonly List<long> recentDrop = new List<long>();
        /// <summary>Repeats dropped by the duplicate check (diagnosis, tests).</summary>
        public static int RepeatsDropped { get; private set; }
        [ThreadStatic] static bool own;

        static AccessTools.FieldRef<List<Message>> liveRef;
        static Func<string, LookTargets, bool> accepts;
        static int importantLive;

        internal static bool Prepare()
        {
            try { liveRef = AccessTools.StaticFieldRefAccess<List<Message>>(AccessTools.Field(typeof(Messages), "liveMessages")); } catch { liveRef = null; }
            try
            {
                var m = AccessTools.Method(typeof(Messages), "AcceptsMessage", new[] { typeof(string), typeof(LookTargets) });
                accepts = m == null ? null : (Func<string, LookTargets, bool>)Delegate.CreateDelegate(typeof(Func<string, LookTargets, bool>), m);
            }
            catch { accepts = null; }
            return liveRef != null && accepts != null;
        }

        /// <summary>The vanilla live message list (do not keep it).</summary>
        public static List<Message> Live => liveRef?.Invoke();

        internal static void Reset() { bursts.Clear(); recent.Clear(); importantLive = 0; }

        /// <summary>Is this message player feedback that must stay untouched?</summary>
        public static bool IsFeedback(Message msg)
        {
            var d = msg?.def;
            if (d == null) return true;
            if (d == MessageTypeDefOf.RejectInput || d == MessageTypeDefOf.CautionInput) return true;
            if (d == MessageTypeDefOf.SilentInput && Event.current != null) return true;
            return false;
        }

        /// <summary>
        /// Prefix of Messages.Message(Message, bool). Returns false when the engine handled the message (vanilla must not add it).
        /// </summary>
        internal static bool Prefix(Message msg, bool historical)
        {
            if (own || msg == null || !DispatchEngine.Observing || Current.Game == null || Current.ProgramState != ProgramState.Playing) return true;
            if (IsFeedback(msg)) return true;
            DispatchStore.EnsureGame();
            // vanilla's duplicate check first: a duplicate only flashes the live line (do it once, then skip vanilla)
            if (!accepts(msg.text, msg.lookTargets)) return false;
            var c = DispatchClassifier.Classify(msg, true);
            if (!DispatchEngine.Intercepting)
            {
                DispatchStore.AddMessage(msg, c, historical && Find.Archive != null, true);
                return true;
            }
            var mode = ModeFor(c);
            if (mode != DispatchMessageMode.Show && IsRepeat(msg)) { RepeatsDropped++; return false; }
            switch (mode)
            {
                case DispatchMessageMode.Show:
                    DispatchStore.AddMessage(msg, c, historical && Find.Archive != null, true);
                    if (c.Tier <= DispatchTier.Important) importantLive++;
                    return true;
                case DispatchMessageMode.Mute:
                case DispatchMessageMode.Badge:
                    if (historical && Find.Archive != null) Find.Archive.Add(msg);
                    DispatchStore.AddMessage(msg, c, historical && Find.Archive != null, mode == DispatchMessageMode.Mute);
                    if (mode == DispatchMessageMode.Badge) DispatchSounds.Ping(c.Category, c.Tier);
                    return false;
                default:
                    return Fold(msg, historical, c);
            }
        }

        /// <summary>
        /// Vanilla drops a message whose text and target equal a live line; lines Dispatch folds, badges or mutes are not live, so the
        /// same check runs here over the last <see cref="RepeatSeconds"/> (a mod re-sending the same line every second makes one item, not
        /// one archive entry per second that pushes older letters out of the History).
        /// </summary>
        static bool IsRepeat(Message msg)
        {
            long key = RepeatKey(msg);
            float now = Time.realtimeSinceStartup;
            if (recent.TryGetValue(key, out float last) && now - last < RepeatSeconds)
            {
                recent[key] = now;
                return true;
            }
            if (recent.Count >= 256)
            {
                recentDrop.Clear();
                foreach (var kv in recent) if (now - kv.Value >= RepeatSeconds) recentDrop.Add(kv.Key);
                foreach (var k in recentDrop) recent.Remove(k);
                if (recent.Count >= 1024) recent.Clear();
            }
            recent[key] = now;
            return false;
        }

        static long RepeatKey(Message msg)
        {
            int h = 17;
            string s = msg.text;
            if (s != null) h = s.GetHashCode();
            long t = 0;
            var lt = msg.lookTargets;
            if (lt != null && lt.IsValid)
            {
                var p = lt.PrimaryTarget;
                if (p.HasThing) t = p.Thing.thingIDNumber;
                else if (p.Cell.IsValid) t = ((long)p.Cell.x << 20) ^ (long)p.Cell.z ^ ((long)(p.Map?.uniqueID ?? -1) << 40);
                else t = p.Tile.GetHashCode();
            }
            return ((long)h << 32) ^ t;
        }

        /// <summary>Postfix: Important and Critical live lines stay on top (and are never the oldest one vanilla drops).</summary>
        internal static void Postfix()
        {
            if (importantLive <= 0) return;
            var live = Live;
            if (live == null || live.Count < 2) return;
            // stable partition: unimportant first, important last (vanilla draws the last one on top)
            int n = live.Count, important = 0;
            for (int i = 0; i < n; i++) if (IsImportant(live[i])) important++;
            if (important == 0) { importantLive = 0; return; }
            bool ordered = true;
            for (int i = n - important; i < n; i++) if (!IsImportant(live[i])) { ordered = false; break; }
            if (ordered) return;
            var tmp = new List<Message>(n);
            for (int i = 0; i < n; i++) if (!IsImportant(live[i])) tmp.Add(live[i]);
            for (int i = 0; i < n; i++) if (IsImportant(live[i])) tmp.Add(live[i]);
            live.Clear(); live.AddRange(tmp);
        }

        static bool IsImportant(Message m)
        {
            var it = m == null ? null : DispatchStore.ByMessageId(DispatchEngine.MessageId(m));
            if (it != null) return it.Tier <= DispatchTier.Important;
            var d = m?.def;
            return d == MessageTypeDefOf.ThreatBig || d == MessageTypeDefOf.ThreatSmall || d == MessageTypeDefOf.PawnDeath;
        }

        /// <summary>The message mode for a classified message (tier, focus, preset and the category rule).</summary>
        public static DispatchMessageMode ModeFor(DispatchClass c)
        {
            if (c.Tier <= DispatchTier.Important) return DispatchMessageMode.Show;
            if (c.Tier == DispatchTier.Muted) return DispatchMessageMode.Mute;
            var s = DispatchSettings.Current;
            if (s.preset == DispatchPreset.Verbose) return DispatchMessageMode.Show;
            if (DispatchStore.FocusActive) return DispatchMessageMode.Badge;
            // the player's explicit mode for the category wins over the Low-tier shortcut (the settings table offers it for every category)
            var rule = s.RuleOrNull(c.Category);
            if (rule != null && rule.mode >= 0 && rule.mode <= 3) return (DispatchMessageMode)rule.mode;
            if (c.Tier == DispatchTier.Low) return DispatchMessageMode.Badge;
            return DispatchCategories.GetOrOther(c.Category).DefaultMessageMode;
        }

        static bool Fold(Message msg, bool historical, DispatchClass c)
        {
            float now = Time.realtimeSinceStartup;
            bursts.TryGetValue(c.Category, out var b);
            var live = Live;
            if (b == null || now - b.Last > BurstSeconds || live == null || (b.Live != null && !live.Contains(b.Live)))
            {
                // the first message of a burst shows like vanilla
                bursts[c.Category] = new Burst { Count = 1, Last = now, Live = msg, First = msg };
                DispatchStore.AddMessage(msg, c, historical && Find.Archive != null, true);
                return true;
            }
            b.Count++; b.Last = now;
            if (historical && Find.Archive != null) Find.Archive.Add(msg);
            DispatchStore.AddMessage(msg, c, historical && Find.Archive != null, false);
            if (b.Live != null) live.Remove(b.Live);
            string catLabel = DispatchCategories.GetOrOther(c.Category).Label;
            var line = new Message(DispatchText.T("JBD.Fold.Line", "{0}: {1} new (latest: {2})", catLabel, b.Count, msg.text), msg.def, msg.lookTargets);
            live.Add(line);
            while (live.Count > 12) live.RemoveAt(0);
            b.Live = line;
            DispatchSounds.Ping(c.Category, c.Tier);
            return false;
        }

        /// <summary>Live lines of a category burst (tests: 1 after a folded burst).</summary>
        public static Message BurstLine(string category) => category != null && bursts.TryGetValue(category, out var b) ? b.Live : null;

        /// <summary>Shows an own live line (not archived, not classified), e.g. the focus summary.</summary>
        public static void ShowOwnLine(string text, MessageTypeDef def)
        {
            if (string.IsNullOrEmpty(text) || Current.Game == null) return;
            own = true;
            try { Messages.Message(text, def ?? MessageTypeDefOf.SilentInput, false); }
            catch (Exception e) { DispatchEngine.Fail("Messages.Own", e); }
            finally { own = false; }
        }
    }

    /// <summary>Category pings: own SoundDefs JBDispatch_Ping_* (not saved, so safe), per-category cooldown, master volume, do not disturb.</summary>
    public static class DispatchSounds
    {
        static readonly Dictionary<string, float> last = new Dictionary<string, float>();
        static readonly Dictionary<string, SoundDef> defs = new Dictionary<string, SoundDef>();
        /// <summary>Pings played (diagnosis, tests).</summary>
        public static int Played { get; private set; }
        /// <summary>Pings skipped by cooldown, snooze, do not disturb or a switched-off category (diagnosis, tests).</summary>
        public static int Skipped { get; private set; }

        /// <summary>The four SoundDef names.</summary>
        public static readonly string[] All = { "JBDispatch_Ping_Soft", "JBDispatch_Ping_Bright", "JBDispatch_Ping_Low", "JBDispatch_Ping_Alert" };

        /// <summary>Plays the category ping for a Normal (or Low with badge) arrival, if allowed.</summary>
        public static void Ping(string category, DispatchTier tier)
        {
            var s = DispatchSettings.Current;
            if (tier > DispatchTier.Normal || s.doNotDisturb || DispatchStore.FocusActive || DispatchStore.IsSnoozed(category)) { Skipped++; return; }
            var rule = s.RuleOrNull(category);
            if (rule != null && !rule.sound) { Skipped++; return; }
            float now = Time.realtimeSinceStartup;
            if (last.TryGetValue(category ?? "", out float t) && now - t < s.soundCooldown) { Skipped++; return; }
            last[category ?? ""] = now;
            Play(DispatchCategories.GetOrOther(category)?.Sound, s.masterVolume);
        }

        /// <summary>Plays a ping def at a volume (settings preview button).</summary>
        public static void Play(string defName, float volume)
        {
            if (string.IsNullOrEmpty(defName) || volume <= 0f) return;
            if (!defs.TryGetValue(defName, out var d)) { d = DefDatabase<SoundDef>.GetNamedSilentFail(defName); defs[defName] = d; }
            if (d == null) return;
            try
            {
                var info = SoundInfo.OnCamera(MaintenanceType.None);
                info.volumeFactor = volume;
                d.PlayOneShot(info);
                Played++;
            }
            catch { }
        }

        internal static void ResetCooldowns() => last.Clear();
    }
}
