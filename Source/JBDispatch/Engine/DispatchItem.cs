// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace JBDispatch
{
    /// <summary>One entry of a bundle ("Research: 14 projects finished" → 14 children with their own time and target).</summary>
    public sealed class DispatchChild
    {
        /// <summary>Label of the entry.</summary>
        public string Label;
        /// <summary>Text of the entry (may be empty).</summary>
        public string Text;
        /// <summary>Game tick of the entry.</summary>
        public int Tick;
        /// <summary>Jump target (may be null; not kept across a reload).</summary>
        public LookTargets Targets;
    }

    /// <summary>
    /// One notification in Dispatch: a vanilla letter, a vanilla message or a synthetic entry (bundle, report, non-archived message).
    /// The UI reads these through <see cref="DispatchView"/>; changes go through the view's actions.
    /// </summary>
    public sealed class DispatchItem
    {
        internal DispatchItem() { }

        /// <summary>Session-unique id (not saved; synthetic items keep <see cref="SyntheticId"/>).</summary>
        public int Id { get; internal set; }
        /// <summary>Letter, message or synthetic.</summary>
        public DispatchItemKind Kind { get; internal set; }
        /// <summary>Category key.</summary>
        public string Category { get; internal set; }
        /// <summary>Kind key (category/defName/source[/kind]): the unit of per-kind tier overrides.</summary>
        public string KindKey { get; internal set; }
        /// <summary>Effective tier.</summary>
        public DispatchTier Tier { get; internal set; }
        /// <summary>Suggested tier before rules and floors.</summary>
        public DispatchTier BaseTier { get; internal set; }
        /// <summary>The floor (the player cannot set this kind quieter than that).</summary>
        public DispatchTier Floor { get; internal set; } = DispatchTier.Muted;
        /// <summary>Source packageId, "vanilla" or "unknown".</summary>
        public string Source { get; internal set; }
        /// <summary>Display name of the source.</summary>
        public string SourceName { get; internal set; }
        /// <summary>Game tick of arrival.</summary>
        public int Tick { get; internal set; }

        /// <summary>The letter (letters only; also when it left the stack: the Archive keeps it).</summary>
        public Letter Letter { get; internal set; }
        /// <summary>Letter.ID (letters only).</summary>
        public int LetterId { get; internal set; }
        /// <summary>The message (messages only, while known in this session).</summary>
        public Message Message { get; internal set; }
        /// <summary>Message.ID (messages only).</summary>
        public int MessageId { get; internal set; }
        /// <summary>The message went to the Archive (historical).</summary>
        public bool Archived { get; internal set; }
        /// <summary>Stable id of a synthetic item (kept in the sidecar file).</summary>
        public string SyntheticId { get; internal set; }

        internal string label, text;
        LookTargets targets;

        /// <summary>Title (live from the letter).</summary>
        public string Label
        {
            get
            {
                if (Letter != null) { try { return Letter.Label.ToString(); } catch { } }
                return label ?? "";
            }
        }

        /// <summary>Full text (letters: their mouse-over text).</summary>
        public string Text
        {
            get
            {
                if (text != null) return text;
                if (Letter != null) { try { return ((IArchivable)Letter).ArchivedTooltip ?? ""; } catch { return ""; } }
                return "";
            }
        }

        /// <summary>Jump target (may be null or invalid).</summary>
        public LookTargets Targets
        {
            get
            {
                if (Letter != null) return Letter.lookTargets;
                if (Message != null) return Message.lookTargets;
                return targets;
            }
            internal set { targets = value; }
        }

        /// <summary>Read by the player (or never meant to be counted: shown messages, muted items).</summary>
        public bool Read { get; internal set; }
        /// <summary>Dismissed from Dispatch (the vanilla Archive keeps letters and historical messages).</summary>
        public bool Dismissed { get; internal set; }
        /// <summary>Letters: a plain StandardLetter (leaves the stack when it docks).</summary>
        public bool Plain { get; internal set; }
        /// <summary>Docked into its category tile (no longer in the pinned lane).</summary>
        public bool Docked { get; internal set; }
        /// <summary>Engine clock (unpaused real seconds) until which a Normal letter toasts in the pinned lane; 0 = no toast.</summary>
        public float ToastUntil { get; internal set; }
        /// <summary>Toasting right now.</summary>
        public bool Toasting => !Docked && ToastUntil > 0f && ToastUntil > DispatchStore.Clock;
        /// <summary>Seconds of toast left (0 when not toasting).</summary>
        public float ToastRemaining => Toasting ? ToastUntil - DispatchStore.Clock : 0f;
        /// <summary>The letter is in the vanilla stack (as far as the engine last saw).</summary>
        public bool InStack { get; internal set; }
        /// <summary>A letter that stays in the stack but is not drawn (docked, not plain).</summary>
        public bool Hidden => Kind == DispatchItemKind.Letter && Docked && InStack;
        /// <summary>Counts on the badge: unread, not dismissed, not muted, docked (or not a letter).</summary>
        public bool CountsOnBadge => !Read && !Dismissed && Tier != DispatchTier.Muted && (Kind != DispatchItemKind.Letter || Docked);

        /// <summary>Bundle key (null = not a bundle).</summary>
        public string BundleKey { get; internal set; }
        /// <summary>Number of entries (1 for a plain item).</summary>
        public int Count { get; internal set; } = 1;
        /// <summary>Bundle entries, oldest first (null for a plain item).</summary>
        public List<DispatchChild> Children { get; internal set; }

        /// <summary>Pinned in the vanilla Archive (letters and archived messages) or in Dispatch (synthetic).</summary>
        public bool Pinned
        {
            get
            {
                var a = Archivable;
                if (a != null) { try { return Find.Archive != null && Find.Archive.IsPinned(a); } catch { return false; } }
                return pinnedSynthetic;
            }
        }
        internal bool pinnedSynthetic;

        /// <summary>The vanilla archivable behind the item (letter, or archived message), or null.</summary>
        public IArchivable Archivable => Letter != null ? (IArchivable)Letter : (Archived ? Message : null);

        /// <summary>Icon of the category.</summary>
        public UnityEngine.Texture2D Icon => DispatchCategories.GetOrOther(Category)?.Icon;

        /// <summary>Text for logs.</summary>
        public override string ToString() => Kind + "#" + Id + " " + Category + " " + Tier + (Read ? " read" : "") + (Docked ? " docked" : "") + " '" + Label + "'";
    }
}
