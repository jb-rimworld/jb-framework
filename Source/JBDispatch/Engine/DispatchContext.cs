// SPDX-License-Identifier: MIT
using System;
using RimWorld;

namespace JBDispatch
{
    /// <summary>
    /// The "context" mechanism: a thread-static stack of tag scopes. Every letter or message sent inside a scope gets the scope's
    /// category and kind (and tier, when the scope sets one), before any other classification step. Scopes nest; the innermost wins.
    /// <code>using (Dispatch.Tag("research", "finished")) Find.LetterStack.ReceiveLetter(...);</code>
    /// The research part and <see cref="Dispatch.Send"/> use it; other engine parts may push scopes the same way.
    /// </summary>
    public sealed class DispatchTagScope : IDisposable
    {
        [ThreadStatic] static DispatchTagScope current;
        readonly DispatchTagScope parent;
        bool disposed;

        /// <summary>Category key of the scope.</summary>
        public string Category { get; }
        /// <summary>Kind (free word: "finished", "guest.arrived"); part of the kind key.</summary>
        public string Kind { get; }
        /// <summary>Tier the scope forces (null = classify normally, floors still apply).</summary>
        public DispatchTier? Tier { get; }
        /// <summary>Bundle key: letters/messages in this scope join one bundle item (null = none).</summary>
        public string BundleKey { get; internal set; }

        internal DispatchTagScope(string category, string kind, DispatchTier? tier)
        {
            Category = string.IsNullOrEmpty(category) ? "other" : category.ToLowerInvariant();
            Kind = kind;
            Tier = tier;
            parent = current;
            current = this;
        }

        /// <summary>The innermost open scope on this thread, or null.</summary>
        public static DispatchTagScope Current => current;

        /// <summary>Closes the scope (restores the outer one even when scopes are closed out of order).</summary>
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (current == this) { current = parent; while (current != null && current.disposed) current = current.parent; }
        }
    }

    /// <summary>The incident context: set while an IncidentWorker runs or sends its letter (thread-static, restored by finalizers).</summary>
    internal static class DispatchIncidentContext
    {
        [ThreadStatic] internal static IncidentDef Current;
        [ThreadStatic] internal static int Depth;
    }
}
