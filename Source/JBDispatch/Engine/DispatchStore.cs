// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace JBDispatch
{
    /// <summary>
    /// The engine's state for the running game: every item, toasts and docking, snoozes, focus mode, attention phases, the clock. Not
    /// saved in the .rws: the sidecar file (<see cref="DispatchSidecar"/>) and the vanilla LetterStack/Archive rebuild it on load.
    /// The UI reads it through <see cref="DispatchView"/>.
    /// </summary>
    public static class DispatchStore
    {
        internal static readonly List<DispatchItem> items = new List<DispatchItem>();
        static readonly Dictionary<Letter, DispatchItem> byLetter = new Dictionary<Letter, DispatchItem>();
        static readonly Dictionary<int, DispatchItem> byMessageId = new Dictionary<int, DispatchItem>();
        static readonly Dictionary<string, DispatchItem> bySynthetic = new Dictionary<string, DispatchItem>();
        static readonly Dictionary<string, int> snoozes = new Dictionary<string, int>();          // category → until tick, -1 = this session
        static readonly Dictionary<string, float> attentionUntil = new Dictionary<string, float>(); // category → realtime
        static readonly Dictionary<string, float> mergePulseAt = new Dictionary<string, float>();   // category → realtime of the last bundle pulse
        static readonly List<DispatchItem> toasting = new List<DispatchItem>();                     // letters with a running toast
        static int nextId = 1, nextSynthetic = 1;
        static bool internalRemoval;
        static int pruneFrame;
        static int trimAgainAt;           // Trim found nothing to drop: do not rescan before the list grew this far
        static int letterPassSettings = -1;
        static bool letterPassPending;
        static Game builtFor;             // the game whose state Rebuild made (the sidecar is only written for it)
        static WeakReference released;    // the game Release let go of (no state is built for it again)

        /// <summary>Maximum items kept in memory (oldest read ones go first).</summary>
        public const int MaxItems = 1500;
        /// <summary>Real seconds of a tile's attention phase.</summary>
        public const float AttentionSeconds = 2f;
        /// <summary>Real seconds between two attention phases a growing bundle may start on its tile (Report merges).</summary>
        public const float MergePulseSeconds = 30f;

        /// <summary>Change counter: rises on every change the UI may want to redraw (cache your lists by it).</summary>
        public static int Version { get; private set; }
        /// <summary>Engine clock: real seconds while the game was not paused (toasts use it; paused time does not count).</summary>
        public static float Clock { get; private set; }
        /// <summary>Game the state belongs to (reset when another Game object appears).</summary>
        static Game stateGame;

        internal static void Touch() => Version++;

        // ======================================================================================================== lifecycle
        /// <summary>Drops everything (new game object, tests).</summary>
        internal static void Clear()
        {
            items.Clear(); byLetter.Clear(); byMessageId.Clear(); bySynthetic.Clear(); snoozes.Clear(); attentionUntil.Clear(); mergePulseAt.Clear();
            toasting.Clear();
            focusManual = false; focusAuto = false; focusNew = 0;
            trimAgainAt = 0; letterPassPending = false;
            DispatchMessages.Reset();
            stateGame = Current.Game;
            builtFor = null;
            Touch();
        }

        /// <summary>Is the state for the running game? (A loaded or new game replaces it.)</summary>
        internal static void EnsureGame()
        {
            if (stateGame == Current.Game) return;
            if (Current.Game != null && released != null && ReferenceEquals(released.Target, Current.Game)) return;   // a disposed game
            Clear();
            DispatchSidecar.Extra.Clear();   // another game: its research queue and flags must not leak into this one
        }

        /// <summary>Rebuild finished for the running game: from now on the sidecar may be written for it.</summary>
        internal static void MarkBuilt() { stateGame = Current.Game; builtFor = Current.Game; }

        /// <summary>The state was rebuilt for the running game (only then the sidecar file may be overwritten).</summary>
        internal static bool BuiltForCurrentGame => Current.Game != null && builtFor == Current.Game && stateGame == Current.Game;

        /// <summary>
        /// The game <paramref name="game"/> ends (quit to the menu, another save loads): drop every item, letter, message and look target of
        /// it and the caches that point into it, so the old colony is not kept alive while the next one loads.
        /// </summary>
        internal static void Release(Game game)
        {
            if (game != null && stateGame != null && stateGame != game) return;   // the state already belongs to another game
            Clear();
            stateGame = null; builtFor = null;
            released = game == null ? null : new WeakReference(game);
            DispatchSidecar.Extra.Clear();
            DispatchClassifier.ResetCaches();
            DispatchSounds.ResetCooldowns();
            DispatchView.ReleaseCaches();
        }

        // ======================================================================================================== adding
        internal static DispatchItem AddLetter(Letter let, DispatchClass c)
        {
            EnsureGame();
            if (let == null) return null;
            if (byLetter.TryGetValue(let, out var have)) { have.InStack = true; return have; }
            var it = new DispatchItem
            {
                Id = nextId++, Kind = DispatchItemKind.Letter, Letter = let, LetterId = let.ID, Tick = let.arrivalTick > 0 ? let.arrivalTick : Now,
                Plain = c.Plain, InStack = Find.LetterStack.LettersListForReading.Contains(let),
            };
            Apply(it, c);
            Add(it);
            byLetter[let] = it;
            return it;
        }

        internal static DispatchItem AddMessage(Message msg, DispatchClass c, bool archived, bool read)
        {
            EnsureGame();
            if (msg == null) return null;
            int id = DispatchEngine.MessageId(msg);
            if (byMessageId.TryGetValue(id, out var have)) return have;
            var it = new DispatchItem
            {
                Id = nextId++, Kind = archived ? DispatchItemKind.Message : DispatchItemKind.Synthetic, Message = msg, MessageId = id,
                Archived = archived, Tick = msg.startingTick > 0 ? msg.startingTick : Now, Read = read, Docked = true,
            };
            it.label = msg.text; it.text = msg.text;
            if (!archived) it.SyntheticId = "m" + id;
            Apply(it, c);
            if (it.Tier == DispatchTier.Muted) it.Read = true;
            Add(it);
            byMessageId[id] = it;
            if (it.SyntheticId != null) bySynthetic[it.SyntheticId] = it;
            if (it.CountsOnBadge) NewUnread(it, it.Tier == DispatchTier.Normal);
            return it;
        }

        /// <summary>A synthetic item (no letter, no archived message).</summary>
        internal static DispatchItem AddSynthetic(string category, string kindKey, DispatchTier tier, string label, string text, LookTargets targets, string source, string sourceName, int tick, string syntheticId, bool read)
        {
            EnsureGame();
            if (syntheticId == null) syntheticId = "s" + Now + "_" + (nextSynthetic++);
            if (bySynthetic.TryGetValue(syntheticId, out var have)) return have;
            var it = new DispatchItem
            {
                Id = nextId++, Kind = DispatchItemKind.Synthetic, Category = DispatchCategories.GetOrOther(category).Key, KindKey = kindKey, Tier = tier, BaseTier = tier,
                Source = source ?? DispatchClassifier.Unknown, SourceName = sourceName, Tick = tick, SyntheticId = syntheticId, Read = read || tier == DispatchTier.Muted, Docked = true,
            };
            it.label = label; it.text = text; it.Targets = targets;
            Add(it);
            bySynthetic[syntheticId] = it;
            return it;
        }

        static void Apply(DispatchItem it, DispatchClass c)
        {
            it.Category = c.Category; it.KindKey = c.KindKey; it.Tier = c.Tier; it.BaseTier = c.BaseTier; it.Floor = c.Floor;
            it.Source = c.Source; it.SourceName = c.SourceName; it.BundleKey = c.BundleKey;
        }

        static void Add(DispatchItem it)
        {
            items.Add(it);
            if (items.Count > MaxItems && items.Count >= trimAgainAt) Trim();
            Touch();
        }

        /// <summary>
        /// Keeps at most <see cref="MaxItems"/> (drops 100 at a time): first the oldest read or dismissed items, then, when the player never
        /// reads, the oldest unread messages and synthetic items (they stay in the vanilla Archive / were one-liners). Letters in the stack
        /// and toasting ones are never dropped. When nothing can go, the next scan waits until 100 more items arrived.
        /// </summary>
        static void Trim()
        {
            int left = TrimTo(MaxItems - 100);
            trimAgainAt = left > 0 ? items.Count + 100 : 0;
        }

        /// <summary>Drops items until at most <paramref name="keep"/> are left (rules above); returns how many it could not drop.</summary>
        static int TrimTo(int keep)
        {
            int drop = items.Count - keep;
            bool removed = false;
            for (int pass = 0; pass < 2 && drop > 0; pass++)
            {
                int w = 0;
                for (int i = 0; i < items.Count; i++)
                {
                    var it = items[i];
                    bool go = drop > 0 && !it.InStack && !it.Toasting && (pass == 0
                        ? (it.Read || it.Dismissed)
                        : it.Kind != DispatchItemKind.Letter && !it.pinnedSynthetic && !(it.Archivable != null && it.Pinned));
                    if (go) { Forget(it); drop--; removed = true; continue; }
                    items[w++] = it;
                }
                if (w < items.Count) items.RemoveRange(w, items.Count - w);
            }
            if (removed) Touch();
            return Math.Max(0, drop);
        }

        /// <summary>Tests: trims to <paramref name="keep"/> items with the same rules; returns how many could not be dropped.</summary>
        internal static int TrimForTests(int keep) => TrimTo(keep);

        static void Forget(DispatchItem it)
        {
            toasting.Remove(it);
            if (it.Letter != null) byLetter.Remove(it.Letter);
            if ((it.Message != null || it.Kind == DispatchItemKind.Message) && byMessageId.TryGetValue(it.MessageId, out var m) && m == it) byMessageId.Remove(it.MessageId);
            if (it.SyntheticId != null) bySynthetic.Remove(it.SyntheticId);
        }

        /// <summary>
        /// A bundled report (research worker: "Research: 14 projects finished"): the first call makes the item, later calls with the same
        /// <paramref name="bundleKey"/> while that item is unread add a child and raise <see cref="DispatchItem.Count"/>. Returns the item;
        /// relabel it with <see cref="Relabel"/>. bundleKey null = a single synthetic item.
        /// </summary>
        public static DispatchItem Report(string category, string kind, string bundleKey, string label, string text, LookTargets targets, DispatchTier tier)
        {
            EnsureGame();
            string cat = DispatchCategories.GetOrOther(category).Key;
            string kindKey = cat + "/report/" + DispatchClassifier.Vanilla + (kind != null ? "/" + kind : "");
            var eff = DispatchClassifier.Effective(cat, kindKey, tier, DispatchTier.Muted, true);
            var child = new DispatchChild { Label = label, Text = text, Tick = Now, Targets = targets };
            if (bundleKey != null)
            {
                for (int i = items.Count - 1; i >= 0; i--)
                {
                    var b = items[i];
                    if (b.BundleKey != bundleKey || b.Dismissed || b.Read || b.Kind != DispatchItemKind.Synthetic) continue;
                    if (b.Children == null) b.Children = new List<DispatchChild>();
                    b.Children.Add(child);
                    b.Count = b.Children.Count;
                    b.Tick = Now;
                    items.RemoveAt(i); items.Add(b);   // newest
                    Touch();
                    if (b.CountsOnBadge) NewUnread(b, eff == DispatchTier.Normal && MergePulse(b.Category));
                    return b;
                }
            }
            var it = AddSynthetic(cat, kindKey, eff, label, text, targets, DispatchClassifier.Vanilla, "RimWorld", Now, null, false);
            it.BundleKey = bundleKey;
            if (bundleKey != null) { it.Children = new List<DispatchChild> { child }; it.Count = 1; }
            if (it.CountsOnBadge) NewUnread(it, eff == DispatchTier.Normal);
            if (bundleKey != null && it.CountsOnBadge && eff == DispatchTier.Normal) mergePulseAt[cat] = UnityEngine.Time.realtimeSinceStartup;
            return it;
        }

        /// <summary>
        /// A bundle grew: true (and remembered) when its tile may pulse again, i.e. at most once per <see cref="MergePulseSeconds"/> real
        /// seconds per category, counted from the bundle's first pulse.
        /// </summary>
        static bool MergePulse(string category)
        {
            float now = UnityEngine.Time.realtimeSinceStartup;
            if (category != null && mergePulseAt.TryGetValue(category, out var last) && now - last < MergePulseSeconds) return false;
            if (category != null) mergePulseAt[category] = now;
            return true;
        }

        internal static void ResetMergePulse() => mergePulseAt.Clear();
        internal static void AgeMergePulse(float seconds) { foreach (var k in new List<string>(mergePulseAt.Keys)) mergePulseAt[k] -= seconds; }
        internal static void ClearAttention() { attentionUntil.Clear(); Touch(); }

        /// <summary>Changes the label (and text, when not null) of a synthetic item.</summary>
        public static void Relabel(DispatchItem it, string label, string text)
        {
            if (it == null || it.Letter != null) return;
            it.label = label;
            if (text != null) it.text = text;
            Touch();
        }

        // ======================================================================================================== letters
        /// <summary>The item of a letter, or null.</summary>
        public static DispatchItem ItemOf(Letter let) => let != null && byLetter.TryGetValue(let, out var it) ? it : null;

        internal static void StartToast(DispatchItem it, float seconds)
        {
            it.Docked = false;
            it.ToastUntil = Clock + Math.Max(0.5f, seconds);
            if (!toasting.Contains(it)) toasting.Add(it);
            Touch();
        }

        /// <summary>
        /// Docks a letter into its tile. The letter stays in the vanilla stack (hidden from drawing) while it is unread, so it can never be
        /// culled from the Archive, survives a reload in the save itself, and is back in the vanilla column at once when Dispatch is switched
        /// off, paused or removed. A plain letter leaves the stack when it is read (here for muted ones, else in <see cref="SetRead"/>).
        /// </summary>
        internal static void Dock(DispatchItem it, bool attention)
        {
            if (it == null || it.Docked) return;
            it.Docked = true;
            it.ToastUntil = 0f;
            toasting.Remove(it);
            if (it.Read) LeaveStackIfRead(it);
            if (it.CountsOnBadge) NewUnread(it, attention);
            Touch();
        }

        /// <summary>A docked plain letter the player has read (or a muted one) leaves the stack; the Archive keeps it like vanilla.</summary>
        static void LeaveStackIfRead(DispatchItem it)
        {
            if (it.Letter == null || !it.Plain || !it.Docked || !it.Read || !it.InStack) return;
            if (Find.LetterStack != null && Find.LetterStack.LettersListForReading.Contains(it.Letter))
            {
                internalRemoval = true;
                try { Find.LetterStack.RemoveLetter(it.Letter); }
                finally { internalRemoval = false; }
            }
            it.InStack = false;
        }

        /// <summary>
        /// Marks an item read or unread (every UI path goes through here). A docked plain letter leaves the stack when read and comes back
        /// into it (hidden) when marked unread again, so "unread" always means "still in the vanilla stack".
        /// </summary>
        internal static void SetRead(DispatchItem it, bool read)
        {
            if (it == null || it.Read == read) return;
            it.Read = read;
            if (read) LeaveStackIfRead(it);
            else if (it.Letter != null && it.Plain && it.Docked && !it.InStack && !it.Dismissed && DispatchEngine.Observing)
            {
                var stack = Find.LetterStack?.LettersListForReading;
                if (stack != null && it.Letter.CanShowInLetterStack)
                {
                    if (Find.Archive != null && !Find.Archive.Contains(it.Letter)) Find.Archive.Add(it.Letter);
                    if (!stack.Contains(it.Letter)) stack.Add(it.Letter);
                    it.InStack = true;
                }
            }
            Touch();
        }

        /// <summary>RemoveLetter postfix: a letter left the stack (right click, a choice, a "dismiss all" mod, expiry): it is read.</summary>
        internal static void OnLetterRemoved(Letter let)
        {
            if (internalRemoval || let == null || !byLetter.TryGetValue(let, out var it)) return;
            it.InStack = false;
            it.Read = true;
            if (!it.Docked) { it.Docked = true; it.ToastUntil = 0f; }
            toasting.Remove(it);
            Touch();
        }

        static void NewUnread(DispatchItem it, bool attention)
        {
            if (attention && it.Tier <= DispatchTier.Normal) attentionUntil[it.Category] = UnityEngine.Time.realtimeSinceStartup + AttentionSeconds;
            if (FocusActive) focusNew++;
        }

        /// <summary>Real time until which a category tile is in its attention phase.</summary>
        public static float AttentionUntil(string category) => category != null && attentionUntil.TryGetValue(category, out var t) ? t : 0f;

        // ======================================================================================================== snooze
        /// <summary>Is the category snoozed (no toast, no sound, no pulse; floors still apply)?</summary>
        public static bool IsSnoozed(string category)
        {
            if (category == null || snoozes.Count == 0 || !snoozes.TryGetValue(category, out int until)) return false;
            if (until < 0) return true;
            return (Find.TickManager?.TicksGame ?? 0) < until;
        }

        internal static void Snooze(string category, int ticks)
        {
            if (category == null) return;
            if (ticks == 0) snoozes.Remove(category); else snoozes[category] = ticks < 0 ? -1 : Now + ticks;
            Touch();
        }

        internal static IEnumerable<KeyValuePair<string, int>> Snoozes => snoozes;

        // ======================================================================================================== focus
        static bool focusManual, focusAuto; static int focusNew;
        /// <summary>Focus mode is on (manual toggle or auto during a major threat).</summary>
        public static bool FocusActive => focusManual || focusAuto;
        /// <summary>The manual focus toggle.</summary>
        public static bool FocusManual => focusManual;
        /// <summary>Auto focus (major threat on the current map) is on right now.</summary>
        public static bool FocusAuto => focusAuto;
        /// <summary>New unread items while focus was on (for the summary).</summary>
        public static int FocusNewCount => focusNew;

        internal static void SetFocus(bool manual, bool auto)
        {
            bool was = FocusActive;
            focusManual = manual; focusAuto = auto;
            bool now = FocusActive;
            if (was == now) { Touch(); return; }
            if (now) focusNew = 0;
            else
            {
                if (focusNew > 0)
                    DispatchMessages.ShowOwnLine(DispatchText.T("JBD.Focus.Summary", "While you were busy: {0} new", focusNew), MessageTypeDefOf.SilentInput);
                focusNew = 0;
            }
            Touch();
        }

        // ======================================================================================================== frame and tick
        /// <summary>Every frame (LetterStack.LetterStackUpdate postfix): clock, toasts, pruning.</summary>
        internal static void Update()
        {
            EnsureGame();
            var tm = Find.TickManager;
            if (tm != null && !tm.Paused) Clock += Math.Min(RealTime.realDeltaTime, 0.25f);
            UpdateToasts();
            if (letterPassPending || letterPassSettings != DispatchSettings.Changes) LetterPass();
            if (++pruneFrame >= 20) { pruneFrame = 0; Prune(); }
        }

        static void UpdateToasts()
        {
            if (toasting.Count == 0) return;
            float c = Clock;
            for (int i = toasting.Count - 1; i >= 0; i--)
            {
                if (i >= toasting.Count) continue;
                var it = toasting[i];
                if (it.Docked || it.ToastUntil <= 0f) { toasting.RemoveAt(i); continue; }
                if (it.ToastUntil <= c) Dock(it, true);
            }
        }

        /// <summary>Asks for one <see cref="LetterPass"/> on the next frame (after a rebuild).</summary>
        internal static void RequestLetterPass() => letterPassPending = true;

        /// <summary>
        /// After a rebuild or a settings change (classic column off, a tier changed, a preset): letters follow their tier again. A quiet
        /// letter left in the lane without a toast docks, a docked one that is now Important or louder comes back to the lane, and a read
        /// plain letter still in the stack leaves it. Nothing happens in the classic column or while the engine only observes.
        /// </summary>
        static void LetterPass()
        {
            letterPassPending = false;
            letterPassSettings = DispatchSettings.Changes;
            if (!DispatchEngine.Intercepting || DispatchSettings.Current.classicRail || byLetter.Count == 0) return;
            var stack = Find.LetterStack?.LettersListForReading;
            if (stack == null) return;
            bool changed = false;
            foreach (var it in byLetter.Values.ToList())
            {
                if (!it.InStack || it.Dismissed) continue;
                if (!it.Docked && !it.Toasting && it.Tier >= DispatchTier.Normal) { Dock(it, false); changed = true; }
                else if (it.Docked && it.Tier <= DispatchTier.Important) { it.Docked = false; changed = true; }
                if (it.Docked && it.Read && it.Plain) { LeaveStackIfRead(it); changed = true; }
            }
            if (changed) Touch();
        }

        static readonly HashSet<Letter> pruneSet = new HashSet<Letter>();
        static void Prune()
        {
            var stack = Find.LetterStack?.LettersListForReading;
            if (stack == null || byLetter.Count == 0) return;
            bool changed = false;
            pruneSet.Clear();
            for (int i = 0; i < stack.Count; i++) pruneSet.Add(stack[i]);   // unread docked letters stay in the stack: no O(n²) Contains
            foreach (var kv in byLetter)
            {
                var it = kv.Value;
                if (!it.InStack) continue;
                if (!pruneSet.Contains(kv.Key))
                {
                    // gone without RemoveLetter (another mod edited the list): like a dismissal
                    it.InStack = false;
                    it.Read = true;
                    if (!it.Docked) { it.Docked = true; it.ToastUntil = 0f; }
                    changed = true;
                }
            }
            pruneSet.Clear();
            if (changed) Touch();
        }

        /// <summary>Every 250 ticks: auto focus, snooze expiry.</summary>
        internal static void Tick(int ticksGame)
        {
            if (ticksGame % 250 != 0) return;
            bool auto = false;
            if (DispatchSettings.Current.autoFocus && DispatchEngine.Intercepting)
            {
                try { auto = Find.CurrentMap?.dangerWatcher?.DangerRating == StoryDanger.High; } catch { auto = false; }
            }
            if (auto != focusAuto) SetFocus(focusManual, auto);
            if (snoozes.Count > 0)
                foreach (var k in snoozes.Where(kv => kv.Value >= 0 && kv.Value <= ticksGame).Select(kv => kv.Key).ToList()) { snoozes.Remove(k); Touch(); }
        }

        // ======================================================================================================== reads
        internal static int Now => Find.TickManager?.TicksGame ?? 0;

        /// <summary>All items (oldest first; do not modify).</summary>
        public static IReadOnlyList<DispatchItem> All => items;

        /// <summary>Letters with a running toast (tests, diagnosis).</summary>
        internal static int ToastingCount => toasting.Count;

        /// <summary>Unread items of a category (not muted, not dismissed; letters in the lane count too). null = all categories.</summary>
        public static int Unread(string category)
        {
            int n = 0;
            foreach (var it in items)
                if (!it.Read && !it.Dismissed && it.Tier != DispatchTier.Muted && (category == null || it.Category == category)) n++;
            return n;
        }

        internal static DispatchItem BySynthetic(string id) => id != null && bySynthetic.TryGetValue(id, out var it) ? it : null;
        internal static DispatchItem ByMessageId(int id) => byMessageId.TryGetValue(id, out var it) ? it : null;

        /// <summary>Re-applies the current rules to every item's tier (after a kind or category rule changed).</summary>
        internal static void Reclassify(string kindKey)
        {
            foreach (var it in items)
            {
                if (kindKey != null && it.KindKey != kindKey) continue;
                it.Tier = DispatchClassifier.Effective(it.Category, it.KindKey, it.BaseTier, it.Floor, false);
            }
            Touch();
        }

        // ======================================================================================================== sidecar support
        internal static void SetClockForTests(float add) { Clock += add; Touch(); }
        internal static void MarkReadRaw(DispatchItem it, bool read) => SetRead(it, read);
        internal static void AddRestored(DispatchItem it)
        {
            if (it == null) return;
            it.Id = nextId++;
            if (it.Letter != null) { if (byLetter.ContainsKey(it.Letter)) return; byLetter[it.Letter] = it; }
            if (it.Message != null || it.Kind == DispatchItemKind.Message) byMessageId[it.MessageId] = it;   // message ids start at 0
            if (it.SyntheticId != null) bySynthetic[it.SyntheticId] = it;
            items.Add(it);
        }
        internal static void SortByTick() { items.Sort((a, b) => a.Tick != b.Tick ? a.Tick.CompareTo(b.Tick) : a.Id.CompareTo(b.Id)); Touch(); }
        internal static void RestoreSnooze(string category, int until) { if (category != null) snoozes[category] = until; }
    }
}
