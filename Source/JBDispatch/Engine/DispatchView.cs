// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace JBDispatch
{
    /// <summary>One letter in the pinned lane (drawn as a vanilla tile).</summary>
    public struct DispatchLaneEntry
    {
        /// <summary>The vanilla letter.</summary>
        public Letter Letter;
        /// <summary>Its item (null for a letter Dispatch never saw, e.g. from before the engine ran: it is drawn like vanilla).</summary>
        public DispatchItem Item;
        /// <summary>A Normal letter in its toast phase.</summary>
        public bool Toast;
        /// <summary>Seconds of toast left (unpaused real time).</summary>
        public float ToastRemaining;
    }

    /// <summary>One category tile of the rail.</summary>
    public sealed class DispatchTile
    {
        /// <summary>The category.</summary>
        public DispatchCategory Category;
        /// <summary>Category key.</summary>
        public string Key => Category?.Key;
        /// <summary>Translated label.</summary>
        public string Label => Category?.Label;
        /// <summary>Icon (may be null).</summary>
        public Texture2D Icon => Category?.Icon;
        /// <summary>Docked unread items (the badge number).</summary>
        public int Unread;
        /// <summary>Real time (Time.realtimeSinceStartup) until which the tile is in its attention phase.</summary>
        public float AttentionUntil;
        /// <summary>In the attention phase right now.</summary>
        public bool Attention => AttentionUntil > Time.realtimeSinceStartup;
        /// <summary>The category is snoozed.</summary>
        public bool Snoozed;
        /// <summary>Newest item of the category (for previews), or null.</summary>
        public DispatchItem Newest;
    }

    /// <summary>
    /// The view model for the UI (rail, drawer, history, settings): read-only lists cached by <see cref="Version"/>, and every action the
    /// UI may take. Main thread only. Lists are snapshots: do not modify them; take a new one when <see cref="Version"/> changed.
    /// </summary>
    public static class DispatchView
    {
        /// <summary>Change counter: cache your drawing data by it (toast times are live, read them every frame).</summary>
        public static int Version => DispatchStore.Version + DispatchSettings.Changes * 7919 + DispatchCategories.Version * 104729;

        // ============================================================================================================ lists
        static readonly List<DispatchLaneEntry> lane = new List<DispatchLaneEntry>();
        /// <summary>
        /// The pinned lane in vanilla order (oldest first, the newest is drawn at the bottom): every letter in the stack that is not docked
        /// (Critical/Important, toasting Normal letters, and letters Dispatch does not know). Rebuilt every call (a handful of letters).
        /// </summary>
        public static List<DispatchLaneEntry> Lane()
        {
            lane.Clear();
            var stack = Find.LetterStack?.LettersListForReading;
            if (stack == null) return lane;
            for (int i = 0; i < stack.Count; i++)
            {
                var l = stack[i];
                var it = DispatchStore.ItemOf(l);
                if (it != null && it.Docked && DispatchEngine.Intercepting) continue;
                bool toast = it != null && it.Toasting;
                lane.Add(new DispatchLaneEntry { Letter = l, Item = it, Toast = toast, ToastRemaining = toast ? it.ToastRemaining : 0f });
            }
            return lane;
        }

        static int tilesVersion = -1;
        static List<DispatchTile> tiles = new List<DispatchTile>();
        /// <summary>Categories with docked unread items or an attention phase, in category order (snapshot).</summary>
        public static List<DispatchTile> Tiles()
        {
            int v = Version;
            if (v == tilesVersion) { RefreshAttention(); return tiles; }
            tilesVersion = v;
            var counts = new Dictionary<string, int>();
            var newest = new Dictionary<string, DispatchItem>();
            foreach (var it in DispatchStore.All)
            {
                if (it.Dismissed) continue;
                if (it.CountsOnBadge) counts[it.Category] = (counts.TryGetValue(it.Category, out int n) ? n : 0) + 1;
                newest[it.Category] = it;
            }
            var list = new List<DispatchTile>();
            float now = Time.realtimeSinceStartup;
            foreach (var cat in DispatchCategories.All)
            {
                counts.TryGetValue(cat.Key, out int n);
                float att = DispatchStore.AttentionUntil(cat.Key);
                if (n == 0 && att <= now) continue;
                newest.TryGetValue(cat.Key, out var nw);
                list.Add(new DispatchTile { Category = cat, Unread = n, AttentionUntil = att, Snoozed = DispatchStore.IsSnoozed(cat.Key), Newest = nw });
            }
            tiles = list;
            return tiles;
        }

        static void RefreshAttention()
        {
            // a tile kept only by its attention phase disappears when the phase ends
            float now = Time.realtimeSinceStartup;
            foreach (var t in tiles) if (t.Unread == 0 && t.AttentionUntil > 0f && t.AttentionUntil <= now) { tilesVersion = -1; return; }
        }

        /// <summary>Total docked unread items (the Dispatch button's number).</summary>
        public static int TotalUnread
        {
            get { int n = 0; foreach (var t in Tiles()) n += t.Unread; return n; }
        }

        static readonly Dictionary<string, (int v, List<DispatchItem> list)> itemCache = new Dictionary<string, (int, List<DispatchItem>)>();
        /// <summary>Items of a category, newest first, without dismissed ones (null = all categories). Cached by version.</summary>
        public static List<DispatchItem> Items(string category)
        {
            string key = category ?? "*";
            int v = Version;
            if (itemCache.TryGetValue(key, out var c) && c.v == v) return c.list;
            var list = new List<DispatchItem>();
            var all = DispatchStore.All;
            for (int i = all.Count - 1; i >= 0; i--)
            {
                var it = all[i];
                if (it.Dismissed) continue;
                if (category != null && it.Category != category) continue;
                list.Add(it);
            }
            itemCache[key] = (v, list);
            if (itemCache.Count > 64) itemCache.Clear();
            return list;
        }

        /// <summary>The source mods of the "mods" category (packageId → display name), for the history's "Mods" group.</summary>
        public static List<(string source, string name, int count)> ModSources()
            => DispatchStore.All.Where(i => !i.Dismissed && i.Category == "mods").GroupBy(i => i.Source)
                .Select(g => (g.Key, g.First().SourceName ?? g.Key, g.Count())).OrderBy(x => x.Item2).ToList();

        /// <summary>Focus mode is on (manual or auto).</summary>
        public static bool Focus => DispatchStore.FocusActive;
        /// <summary>Auto focus is on right now (major threat on the current map).</summary>
        public static bool FocusAuto => DispatchStore.FocusAuto;

        /// <summary>The game ended: drop every cached list (they point at the old game's letters and items).</summary>
        internal static void ReleaseCaches()
        {
            lane.Clear();
            tiles = new List<DispatchTile>();
            tilesVersion = -1;
            itemCache.Clear();
            undo.Clear();
        }

        // ============================================================================================================ actions
        /// <summary>Marks every item of a category read (null = all). Right click on a tile.</summary>
        public static void MarkRead(string category)
        {
            foreach (var it in DispatchStore.All.ToList())
                if (!it.Read && (category == null || it.Category == category) && (it.Kind != DispatchItemKind.Letter || it.Docked)) DispatchStore.SetRead(it, true);
            DispatchStore.Touch();
        }

        /// <summary>Marks one item read (or unread).</summary>
        public static void MarkRead(DispatchItem item, bool read) => DispatchStore.MarkReadRaw(item, read);

        /// <summary>Marks one item read.</summary>
        public static void MarkRead(DispatchItem item) => MarkRead(item, true);

        sealed class TierUndo { public string KindKey; public int Previous; }
        static readonly List<TierUndo> undo = new List<TierUndo>();

        /// <summary>
        /// Sets the tier of a kind (bell icon). Floors win: the stored value is never quieter than the kind's floor. Returns the tier now in
        /// force; <see cref="UndoTierChange"/> reverts the last change.
        /// </summary>
        public static DispatchTier SetKindTier(string kindKey, DispatchTier tier, DispatchTier floor)
        {
            if (kindKey == null) return tier;
            if (tier > floor) tier = floor;
            var kinds = DispatchSettings.Current.kinds;
            undo.Add(new TierUndo { KindKey = kindKey, Previous = kinds.TryGetValue(kindKey, out int p) ? p : -1 });
            if (undo.Count > 20) undo.RemoveAt(0);
            kinds[kindKey] = (int)tier;
            DispatchSettings.MarkDirty();
            DispatchStore.Reclassify(kindKey);
            return tier;
        }

        /// <summary>Sets the tier of an item's kind (floor of the item applies).</summary>
        public static DispatchTier SetKindTier(DispatchItem item, DispatchTier tier) => item == null ? tier : SetKindTier(item.KindKey, tier, item.Floor);

        /// <summary>The bell: Important → Normal → Low → Muted → Important for the item's kind, skipping tiers below its floor.</summary>
        public static DispatchTier CycleTier(DispatchItem item)
        {
            if (item == null) return DispatchTier.Normal;
            var t = item.Tier;
            DispatchTier next = t == DispatchTier.Important ? DispatchTier.Normal : t == DispatchTier.Normal ? DispatchTier.Low : t == DispatchTier.Low ? DispatchTier.Muted : DispatchTier.Important;
            if (next > item.Floor) next = DispatchTier.Important;
            return SetKindTier(item, next);
        }

        /// <summary>Removes the per-kind override (back to category rule / default).</summary>
        public static void ResetKindTier(string kindKey)
        {
            if (kindKey == null) return;
            if (DispatchSettings.Current.kinds.Remove(kindKey)) { DispatchSettings.MarkDirty(); DispatchStore.Reclassify(kindKey); }
        }

        /// <summary>Can <see cref="UndoTierChange"/> undo something?</summary>
        public static bool CanUndoTier => undo.Count > 0;

        /// <summary>Reverts the last <see cref="SetKindTier(string, DispatchTier, DispatchTier)"/>. Returns false when there was nothing to undo.</summary>
        public static bool UndoTierChange()
        {
            if (undo.Count == 0) return false;
            var u = undo[undo.Count - 1];
            undo.RemoveAt(undo.Count - 1);
            if (u.Previous < 0) DispatchSettings.Current.kinds.Remove(u.KindKey); else DispatchSettings.Current.kinds[u.KindKey] = u.Previous;
            DispatchSettings.MarkDirty();
            DispatchStore.Reclassify(u.KindKey);
            return true;
        }

        /// <summary>Snoozes a category for <paramref name="ticks"/> game ticks (-1 = this session, 0 = wake up).</summary>
        public static void Snooze(string category, int ticks) => DispatchStore.Snooze(category, ticks);

        /// <summary>Is the category snoozed?</summary>
        public static bool IsSnoozed(string category) => DispatchStore.IsSnoozed(category);

        /// <summary>Pins or unpins an item (letters and archived messages: synced with the vanilla Archive pin).</summary>
        public static void Pin(DispatchItem item, bool pin)
        {
            if (item == null) return;
            var a = item.Archivable;
            if (a != null && Find.Archive != null)
            {
                if (pin) { if (!Find.Archive.Contains(a)) Find.Archive.Add(a); Find.Archive.Pin(a); }
                else Find.Archive.Unpin(a);
            }
            else item.pinnedSynthetic = pin;
            DispatchStore.Touch();
        }

        /// <summary>
        /// Dismisses an item from Dispatch (the [x]): a letter still in the stack leaves it like a right click (when it may); the vanilla
        /// Archive keeps letters and historical messages.
        /// </summary>
        public static void Dismiss(DispatchItem item)
        {
            if (item == null) return;
            if (item.Letter != null && Find.LetterStack.LettersListForReading.Contains(item.Letter))
            {
                if (!item.Letter.CanDismissWithRightClick) { DispatchStore.SetRead(item, true); DispatchStore.Touch(); return; }
                Find.LetterStack.RemoveLetter(item.Letter);
            }
            item.Read = true; item.Dismissed = true;
            DispatchStore.Touch();
        }

        /// <summary>Jumps to the item's target (and selects it). Returns true when it jumped to another map or the world.</summary>
        public static bool Jump(DispatchItem item)
        {
            var t = item?.Targets;
            if (t == null || !t.IsValid) return false;
            MarkRead(item);
            var target = t.PrimaryTarget;
            Map before = Find.CurrentMap;
            bool worldBefore = WorldRendererUtility.WorldSelected;
            CameraJumper.TryJumpAndSelect(target);
            return Find.CurrentMap != before || WorldRendererUtility.WorldSelected != worldBefore;
        }

        /// <summary>Opens the item: a letter with its vanilla dialog (choices work), anything else as a message box. Marks it read.</summary>
        public static void OpenLetter(DispatchItem item)
        {
            if (item == null) return;
            MarkRead(item);
            if (item.Letter != null) { item.Letter.OpenLetter(); return; }
            if (item.Archived && item.Message != null) { ((IArchivable)item.Message).OpenArchived(); return; }
            string body = item.Text;
            if (item.Children != null && item.Children.Count > 1)
                body = string.Join("\n", item.Children.Select(c => DispatchText.Ago(c.Tick) + ": " + c.Label + (string.IsNullOrEmpty(c.Text) || c.Text == c.Label ? "" : " – " + c.Text)));
            Find.WindowStack.Add(new Dialog_MessageBox(body, title: item.Label));
        }

        /// <summary>Toggles manual focus mode.</summary>
        public static void ToggleFocus() => DispatchStore.SetFocus(!DispatchStore.FocusManual, DispatchStore.FocusAuto);

        /// <summary>Opens the host's settings page.</summary>
        public static void OpenSettings() { try { DispatchEngine.Host?.OpenSettings(); } catch (Exception e) { DispatchEngine.Fail("OpenSettings", e); } }

        /// <summary>
        /// Opens the drawer filtered to a category (null = all). The UI worker replaces <see cref="DrawerOpener"/>; until then a float menu
        /// lists the newest items.
        /// </summary>
        public static void OpenDrawer(string category)
        {
            try
            {
                if (DrawerOpener != null) { DrawerOpener(category); return; }
                DispatchRail.PlaceholderMenu(category);
            }
            catch (Exception e) { DispatchEngine.Fail("OpenDrawer", e); }
        }

        /// <summary>Extension point: the drawer of the UI worker (category key or null).</summary>
        public static Action<string> DrawerOpener;

        /// <summary>Plays a small click (UI feedback for actions).</summary>
        public static void Click() { try { SoundDefOf.Click.PlayOneShotOnCamera(); } catch { } }
    }
}
