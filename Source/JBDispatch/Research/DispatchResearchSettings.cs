// SPDX-License-Identifier: MIT
using System;
using System.Globalization;

namespace JBDispatch
{
    /// <summary>What happens to the pausing "research finished" window.</summary>
    public enum DispatchResearchPopup
    {
        /// <summary>Keep the vanilla window (the engine still records a quiet history entry).</summary>
        Vanilla,
        /// <summary>Replace it by a Dispatch item (no pause). The default.</summary>
        Notification,
        /// <summary>Drop it; the entry only lands in the history.</summary>
        Silent,
    }

    /// <summary>How finished projects are bundled.</summary>
    public enum DispatchResearchBundle
    {
        /// <summary>One item per project.</summary>
        Off,
        /// <summary>The first project shows at once, projects finished within the window join that item. The default.</summary>
        Smart,
        /// <summary>No immediate item; one summary after a quiet window.</summary>
        Digest,
    }

    /// <summary>What happens to Research Whatever's "has started a new research" messages.</summary>
    public enum DispatchResearchStarted
    {
        /// <summary>Untouched.</summary>
        Vanilla,
        /// <summary>Classified as research and folded by the message rules. The default.</summary>
        Fold,
        /// <summary>History only.</summary>
        Hide,
    }

    /// <summary>How the auto-pick chooses when nothing is queued.</summary>
    public enum DispatchResearchPick
    {
        /// <summary>Lowest total cost.</summary>
        Cheapest,
        /// <summary>Lowest cost still to pay (cost minus progress). The default (what Research Whatever does).</summary>
        CheapestRemaining,
        /// <summary>Any startable project.</summary>
        Random,
    }

    /// <summary>
    /// The research settings (contract 3.6), stored in the shared settings file as free values ("research.*", see
    /// <see cref="DispatchSettings.extra"/>), so the settings file format did not change. Draw them with
    /// <see cref="DispatchResearchUi.DrawSection(UnityEngine.Rect)"/>.
    /// </summary>
    public static class DispatchResearchSettings
    {
        /// <summary>Key of <see cref="Popup"/>.</summary>
        public const string KeyPopup = "research.popup";
        /// <summary>Key of <see cref="Bundle"/>.</summary>
        public const string KeyBundle = "research.bundle";
        /// <summary>Key of <see cref="BundleWindow"/>.</summary>
        public const string KeyWindow = "research.bundleWindow";
        /// <summary>Key of <see cref="Started"/>.</summary>
        public const string KeyStarted = "research.started";
        /// <summary>Key of <see cref="Queue"/>.</summary>
        public const string KeyQueue = "research.queue";
        /// <summary>Key of <see cref="QueueMax"/>.</summary>
        public const string KeyQueueMax = "research.queueMax";
        /// <summary>Key of <see cref="QueueUi"/>.</summary>
        public const string KeyQueueUi = "research.queueUi";
        /// <summary>Key of <see cref="QueueWithPrereqs"/>.</summary>
        public const string KeyPrereqs = "research.queueWithPrereqs";
        /// <summary>Key of <see cref="AutoPick"/>.</summary>
        public const string KeyAutoPick = "research.autoPick";
        /// <summary>Key of <see cref="Strategy"/>.</summary>
        public const string KeyStrategy = "research.autoPickStrategy";

        /// <summary>Smallest and largest merge window in game ticks.</summary>
        public const int WindowMin = 300, WindowMax = 15000;
        /// <summary>Smallest and largest queue length.</summary>
        public const int QueueMaxMin = 1, QueueMaxMax = 30;

        static string S(string key) => DispatchSettings.Current.Extra(key, null);

        static T E<T>(string key, T fallback) where T : struct
        {
            string s = S(key);
            return s != null && Enum.TryParse(s, true, out T v) && Enum.IsDefined(typeof(T), v) ? v : fallback;
        }

        static bool B(string key, bool fallback)
        {
            string s = S(key);
            return s == "1" ? true : s == "0" ? false : fallback;
        }

        static int I(string key, int fallback, int min, int max)
        {
            string s = S(key);
            int v = s != null && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int r) ? r : fallback;
            return v < min ? min : v > max ? max : v;
        }

        static void Set(string key, string value) => DispatchSettings.Current.SetExtra(key, value);

        /// <summary>The pausing "research finished" window. Default: <see cref="DispatchResearchPopup.Notification"/>.</summary>
        public static DispatchResearchPopup Popup { get => E(KeyPopup, DispatchResearchPopup.Notification); set => Set(KeyPopup, value.ToString()); }
        /// <summary>Bundling of finished projects. Default: <see cref="DispatchResearchBundle.Smart"/>.</summary>
        public static DispatchResearchBundle Bundle { get => E(KeyBundle, DispatchResearchBundle.Smart); set => Set(KeyBundle, value.ToString()); }
        /// <summary>Merge window (Smart) or quiet time (Digest) in game ticks. Default 2500 (about one in-game hour).</summary>
        public static int BundleWindow { get => I(KeyWindow, 2500, WindowMin, WindowMax); set => Set(KeyWindow, Math.Max(WindowMin, Math.Min(WindowMax, value)).ToString(CultureInfo.InvariantCulture)); }
        /// <summary>Research Whatever's "started" messages. Default: <see cref="DispatchResearchStarted.Fold"/>.</summary>
        public static DispatchResearchStarted Started { get => E(KeyStarted, DispatchResearchStarted.Fold); set => Set(KeyStarted, value.ToString()); }
        /// <summary>The research queue and its driver. Default on (deferred to a queue or panel mod when one is active).</summary>
        public static bool Queue
        {
            get => B(KeyQueue, true);
            set { bool was = B(KeyQueue, true); Set(KeyQueue, value ? "1" : "0"); if (value && !was) DispatchResearch.ClearStopped(); }   // switching it back on is a "resume"
        }
        /// <summary>Longest queue. Default 10.</summary>
        public static int QueueMax { get => I(KeyQueueMax, 10, QueueMaxMin, QueueMaxMax); set => Set(KeyQueueMax, Math.Max(QueueMaxMin, Math.Min(QueueMaxMax, value)).ToString(CultureInfo.InvariantCulture)); }
        /// <summary>Shift/ctrl-click and the queue panel in the research tab. Default on.</summary>
        public static bool QueueUi { get => B(KeyQueueUi, true); set => Set(KeyQueueUi, value ? "1" : "0"); }
        /// <summary>Queuing a project also queues its missing prerequisites (visibly, in order). Default on.</summary>
        public static bool QueueWithPrereqs { get => B(KeyPrereqs, true); set => Set(KeyPrereqs, value ? "1" : "0"); }
        /// <summary>Start something when nothing is researched and nothing is queued. Default on (off while Research Whatever is active).</summary>
        public static bool AutoPick
        {
            get => B(KeyAutoPick, true);
            set { bool was = B(KeyAutoPick, true); Set(KeyAutoPick, value ? "1" : "0"); if (value && !was) DispatchResearch.ClearStopped(); }   // switching it back on is a "resume"
        }
        /// <summary>Auto-pick rule. Default: <see cref="DispatchResearchPick.CheapestRemaining"/>.</summary>
        public static DispatchResearchPick Strategy { get => E(KeyStrategy, DispatchResearchPick.CheapestRemaining); set => Set(KeyStrategy, value.ToString()); }
    }
}
