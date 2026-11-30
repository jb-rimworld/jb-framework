// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Verse;

namespace JBDispatch
{
    /// <summary>
    /// The host of the standalone mod "Dispatch": own log file Config/JBDispatch.log, own error fence (three failures in a row at one site switch
    /// the engine to pass-through for the session and tell the player once), the vanilla Mod settings window.
    /// </summary>
    public sealed class StandaloneHost : IDispatchHost
    {
        readonly Mod mod;
        readonly Dictionary<string, int> failures = new Dictionary<string, int>();
        readonly HashSet<string> logged = new HashSet<string>();
        bool paused;
        string logPath;
        bool logBroken;

        /// <summary>A host for the standalone mod; <paramref name="mod"/> is its Mod class (for the settings window).</summary>
        public StandaloneHost(Mod mod) { this.mod = mod; }

        /// <summary>Paused after repeated errors (this session).</summary>
        public bool Paused => paused;

        /// <inheritdoc />
        public Color Accent => new Color(0.42f, 0.71f, 0.93f);
        /// <inheritdoc />
        public bool IsEnabled => !paused;
        /// <inheritdoc />
        public bool Hosted => false;

        /// <inheritdoc />
        public string Translate(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            try { return key.CanTranslate() ? key.Translate().ToString() : null; } catch { return null; }
        }

        /// <inheritdoc />
        public void Log(DispatchLogLevel level, string text)
        {
            if (level == DispatchLogLevel.Error) Verse.Log.Error("[Dispatch] " + text);
            else if (level == DispatchLogLevel.Warn) Verse.Log.Warning("[Dispatch] " + text);
            WriteFile(level, text);
        }

        /// <inheritdoc />
        public void Fail(string site, Exception e)
        {
            site = site ?? "?";
            string msg = e == null ? "(no exception)" : e.GetType().Name + ": " + e.Message;
            if (logged.Add(site + "|" + (e?.GetType().Name ?? "")))
                Log(DispatchLogLevel.Error, "Error in " + site + " (logged once per site): " + e);
            int c = failures.TryGetValue(site, out int v) ? v + 1 : 1;
            failures[site] = c;
            if (c >= 3 && !paused)
            {
                paused = true;
                Log(DispatchLogLevel.Error, "Dispatch paused itself after " + c + " errors in a row at " + site + " (" + msg + "). The game runs like vanilla until the next start.");
                try
                {
                    if (Current.Game != null)
                        Find.LetterStack.ReceiveLetter(DispatchText.T("JBD.Paused.Title", "Dispatch: paused"),
                            DispatchText.T("JBD.Paused.Text", "Dispatch ran into repeated errors and stepped aside, so your letters and messages work like vanilla again until the next start.\n\n{0}\n\nDetails are in Config/JBDispatch.log.", site + ": " + msg),
                            RimWorld.LetterDefOf.NegativeEvent);
                }
                catch { }
            }
        }

        /// <inheritdoc />
        public void Ok(string site)
        {
            if (site != null && failures.Count != 0) failures.Remove(site);
        }

        /// <inheritdoc />
        public void OpenSettings()
        {
            try { if (mod != null) Find.WindowStack.Add(new RimWorld.Dialog_ModSettings(mod)); } catch (Exception e) { Fail("OpenSettings", e); }
        }

        void WriteFile(DispatchLogLevel level, string text)
        {
            if (logBroken) return;
            try
            {
                if (logPath == null)
                {
                    logPath = Path.Combine(GenFilePaths.ConfigFolderPath, "JBDispatch.log");
                    File.WriteAllText(logPath, "Dispatch log, started " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\n");
                }
                File.AppendAllText(logPath, DateTime.Now.ToString("HH:mm:ss") + " " + level + " " + text + "\n");
            }
            catch { logBroken = true; }
        }
    }
}
