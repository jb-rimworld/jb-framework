// SPDX-License-Identifier: MIT
using System;
using UnityEngine;

namespace JBDispatch
{
    /// <summary>Severity of a host log line.</summary>
    public enum DispatchLogLevel
    {
        /// <summary>Developer detail (own log file only).</summary>
        Debug,
        /// <summary>Normal information.</summary>
        Info,
        /// <summary>Something odd that the engine handled.</summary>
        Warn,
        /// <summary>A real error.</summary>
        Error,
    }

    /// <summary>
    /// What the engine needs from whoever runs it: JB Framework (hosted, section "dispatch") or the standalone mod "Dispatch".
    /// The engine never references JB Framework; the framework implements this interface in its adapter.
    /// </summary>
    public interface IDispatchHost
    {
        /// <summary>Writes one log line (the host decides where: framework log, or Config/JBDispatch.log).</summary>
        void Log(DispatchLogLevel level, string text);
        /// <summary>
        /// An exception the engine caught at <paramref name="site"/>. The host logs it once and counts it; repeated failures may switch
        /// the engine to pass-through (<see cref="IsEnabled"/> false), so the game keeps running like vanilla.
        /// </summary>
        void Fail(string site, Exception e);
        /// <summary>
        /// The site <paramref name="site"/> ran without an error after it had failed before: the host resets that site's count, so only
        /// failures in a row pause the engine. The engine calls it only for sites that failed earlier (never on the hot path otherwise).
        /// </summary>
        void Ok(string site);
        /// <summary>The translation of a Keyed key, or null when the active language has none (the engine then uses its English text).</summary>
        string Translate(string key);
        /// <summary>Accent colour for the engine's UI.</summary>
        Color Accent { get; }
        /// <summary>
        /// False when the player switched the feature off or the host paused it after errors: then every patch is a pass-through
        /// (vanilla behaviour, vanilla drawing, nothing recorded).
        /// </summary>
        bool IsEnabled { get; }
        /// <summary>True when JB Framework hosts the engine, false for the standalone mod.</summary>
        bool Hosted { get; }
        /// <summary>Opens the host's settings window on the Dispatch page.</summary>
        void OpenSettings();
    }
}
