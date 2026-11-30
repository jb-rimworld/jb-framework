// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using Verse;

namespace JBFramework
{
    /// <summary>How loud a Dispatch notification is (mirror of the engine's tiers). Lower = louder.</summary>
    public enum KitDispatchTier
    {
        /// <summary>Vanilla letter tile in the pinned lane, vanilla sound and pause (raids, game end).</summary>
        Critical = 0,
        /// <summary>Vanilla letter tile in the pinned lane (traders, quests, deaths, decisions).</summary>
        Important = 1,
        /// <summary>Shown for a few seconds, then docks into its category tile with a soft ping; never pauses.</summary>
        Normal = 2,
        /// <summary>Straight into the category badge, no sound.</summary>
        Low = 3,
        /// <summary>History only.</summary>
        Muted = 4,
    }

    /// <summary>
    /// Dispatch, the notification center of JB Framework (section "dispatch"): letters and messages of every mod are sorted into categories,
    /// counted and folded; raids, deaths, traders, quests and decisions with a timeout always stay loud. Your mod needs nothing to be
    /// sorted (the engine knows the sending mod); use this class to name a category and a kind yourself, or to send a notification.
    /// Every call is safe when the player switched Dispatch off: letters then stay plain vanilla letters. API level 4.
    /// <code>
    /// using (KitDispatch.Tag("hospitality", "guest.left")) Find.LetterStack.ReceiveLetter(label, text, LetterDefOf.NeutralEvent);
    /// KitDispatch.Send("hospital", "invoice", "Invoice paid", text, patient, KitDispatchTier.Low);
    /// </code>
    /// </summary>
    public static class KitDispatch
    {
        /// <summary>
        /// Adds a category of your own: a stable lower-case <paramref name="key"/> (never rename it: players' rules are stored by it), a Keyed
        /// key for its label, an icon texture path (about 64x64, white on transparent) and its default tier. The first registration of a key
        /// wins; built-in keys (threats, deaths, health, quests, trade, colonists, events, research, hospitality, bank, hospital, devil,
        /// healing, mods, system, other) cannot be replaced. Call it once, e.g. in OnDefsLoaded.
        /// </summary>
        public static void RegisterCategory(string key, string labelKey, string iconTexPath, KitDispatchTier defaultTier)
        {
            try { JBDispatch.Dispatch.RegisterCategory(key, labelKey, iconTexPath, (JBDispatch.DispatchTier)(int)defaultTier); }
            catch (Exception e) { Framework.Self?.Log.Warn(KitDispatchHost.Section, "RegisterCategory(" + key + ") failed: " + e.Message); }
        }

        /// <summary>
        /// A scope: every letter and message your code sends inside it belongs to <paramref name="category"/> and <paramref name="kind"/>
        /// (a short stable word such as "guest.left"; players can set a tier per kind). Always dispose it: <c>using (KitDispatch.Tag(…)) …</c>.
        /// </summary>
        public static IDisposable Tag(string category, string kind)
        {
            try { return JBDispatch.Dispatch.Tag(category, kind); }
            catch (Exception e) { Framework.Self?.Log.Warn(KitDispatchHost.Section, "Tag failed: " + e.Message); return new Nothing(); }
        }

        /// <summary>
        /// Sends a notification as a real vanilla letter (so it also lands in the History tab and survives without Dispatch), in
        /// <paramref name="category"/> with <paramref name="kind"/> and <paramref name="tier"/>. Safety floors still apply (a category such as
        /// threats never goes below Important). <paramref name="targets"/> may be null. Needs a running game.
        /// </summary>
        public static void Send(string category, string kind, string label, string text, LookTargets targets, KitDispatchTier tier)
        {
            try { JBDispatch.Dispatch.Send(category, kind, label, text, targets, (JBDispatch.DispatchTier)(int)tier); }
            catch (Exception e) { Framework.Self?.Guard.Fail(KitMod.Core, "KitDispatch.Send", e); }
        }

        /// <summary>Unread notifications of a category (not muted, not dismissed); null = all categories. 0 when Dispatch is off.</summary>
        public static int Unread(string category)
        {
            try { return JBDispatch.Dispatch.Unread(category); }
            catch { return 0; }
        }

        /// <summary>True while Dispatch runs and changes what the player sees (switched on, not the "Vanilla" preset).</summary>
        public static bool Active
        {
            get { try { return JBDispatch.Dispatch.Active; } catch { return false; } }
        }

        /// <summary>
        /// The research queue (project defNames, next first): when the running project finishes, the next one starts on the following tick.
        /// A copy. It is kept while Dispatch is off (check <see cref="QueueActive"/> to know whether it drives research). The queue is stored beside the save (per game), never inside it.
        /// </summary>
        public static IReadOnlyList<string> Queue
        {
            get { try { return JBDispatch.DispatchResearch.Queue; } catch { return new List<string>(); } }
        }

        /// <summary>
        /// Queues a research project by defName (with its missing prerequisites in front when the player wants that). False when it was
        /// refused (unknown, finished, not queueable, queue full) or Dispatch is off.
        /// </summary>
        public static bool Enqueue(string defName)
        {
            try { return JBDispatch.DispatchResearch.Enqueue(defName); }
            catch (Exception e) { Framework.Self?.Guard.Fail(KitMod.Core, "KitDispatch.Enqueue", e); return false; }
        }

        /// <summary>Removes a research project from the queue. False when it was not queued.</summary>
        public static bool Dequeue(string defName)
        {
            try { return JBDispatch.DispatchResearch.Dequeue(defName); }
            catch (Exception e) { Framework.Self?.Guard.Fail(KitMod.Core, "KitDispatch.Dequeue", e); return false; }
        }

        /// <summary>Empties the research queue (the running project is untouched).</summary>
        public static void ClearQueue()
        {
            try { JBDispatch.DispatchResearch.ClearQueue(); }
            catch (Exception e) { Framework.Self?.Guard.Fail(KitMod.Core, "KitDispatch.ClearQueue", e); }
        }

        /// <summary>
        /// True when the research queue actually drives research: Dispatch runs, the queue is switched on and no other mod owns the queue
        /// (Vanilla Research Panel, ResearchPal and friends, Rimling's research assist). Queued entries are kept either way.
        /// </summary>
        public static bool QueueActive
        {
            get { try { return JBDispatch.DispatchResearch.QueueActive; } catch { return false; } }
        }

        sealed class Nothing : IDisposable { public void Dispose() { } }
    }
}
