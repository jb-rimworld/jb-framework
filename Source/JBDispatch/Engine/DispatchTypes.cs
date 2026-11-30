// SPDX-License-Identifier: MIT
namespace JBDispatch
{
    /// <summary>How loud a notification is. Lower value = more important. Safety floors keep the dangerous ones at Important or above.</summary>
    public enum DispatchTier
    {
        /// <summary>Vanilla letter tile in the pinned lane, vanilla sound and pause (raids, game end).</summary>
        Critical = 0,
        /// <summary>Vanilla letter tile in the pinned lane, vanilla sound and pause (traders, quests, deaths, decisions).</summary>
        Important = 1,
        /// <summary>Toast in the pinned lane for a few seconds, then docks into its category tile; soft category ping; never pauses.</summary>
        Normal = 2,
        /// <summary>Docks at once into its category tile (badge), no sound, never pauses.</summary>
        Low = 3,
        /// <summary>History only: no badge, no sound.</summary>
        Muted = 4,
    }

    /// <summary>What happens to the top-left message line of a category (letters are ruled by the tier).</summary>
    public enum DispatchMessageMode
    {
        /// <summary>Vanilla: the message line shows as usual.</summary>
        Show = 0,
        /// <summary>A burst of the same category within 3 s keeps one live line ("Hearth &amp; Harbor: 6 new (latest: …)").</summary>
        Fold = 1,
        /// <summary>No message line; the item counts on the category badge.</summary>
        Badge = 2,
        /// <summary>No message line, no badge: history only.</summary>
        Mute = 3,
    }

    /// <summary>The four presets of the settings page.</summary>
    public enum DispatchPreset
    {
        /// <summary>Pass-through: everything stays vanilla, Dispatch only keeps the history.</summary>
        Vanilla = 0,
        /// <summary>The default: important things loud, the rest tidied.</summary>
        Balanced = 1,
        /// <summary>Normal becomes Low, Low becomes Muted (except bank and healing).</summary>
        Quiet = 2,
        /// <summary>Everything at Normal or louder, no folding.</summary>
        Verbose = 3,
    }

    /// <summary>Where an item comes from.</summary>
    public enum DispatchItemKind
    {
        /// <summary>A vanilla letter (still in the stack or in the Archive).</summary>
        Letter = 0,
        /// <summary>A vanilla message (archived when historical).</summary>
        Message = 1,
        /// <summary>An entry Dispatch made itself (non-archived message, report, bundle); kept in the sidecar file.</summary>
        Synthetic = 2,
    }
}
