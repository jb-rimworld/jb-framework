// SPDX-License-Identifier: MIT
// The framework side of Dispatch (the notification center engine in JBDispatch.dll, which never references the framework): section
// "dispatch" (on/off, guard pause = engine pass-through, diagnosis = its report lines), one settings page drawing JBDispatch.DispatchSettingsUi,
// and the engine start with this host. The only file that sees both worlds besides the public facade KitDispatch.
using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace JBFramework
{
    internal sealed class KitDispatchHost : JBDispatch.IDispatchHost
    {
        internal const string Section = "dispatch";
        internal static KitDispatchHost Instance;
        internal static bool StartedHere;

        public Color Accent => new Color(0.95f, 0.72f, 0.30f);   // the framework's theme accent
        public bool IsEnabled
        {
            get { var k = Framework.Self; return k != null && k.On(Section); }
        }
        public bool Hosted => true;

        public void Log(JBDispatch.DispatchLogLevel level, string text)
        {
            var k = Framework.Self;
            if (k == null) { Verse.Log.Message("[Dispatch] " + text); return; }
            switch (level)
            {
                case JBDispatch.DispatchLogLevel.Debug: k.Log.Debug(Section, text); break;
                case JBDispatch.DispatchLogLevel.Info: k.Log.Info(Section, text); break;
                case JBDispatch.DispatchLogLevel.Warn: k.Log.Warn(Section, text); break;
                default: k.Log.Error(Section, text); break;
            }
        }

        public void Fail(string site, Exception e)
        {
            var k = Framework.Self;
            if (k == null) { Verse.Log.Error("[Dispatch] " + site + ": " + e); return; }
            k.Guard.Fail(Section, "Dispatch." + site, e);
        }

        public void Ok(string site)
        {
            var k = Framework.Self;
            if (k != null && site != null) k.Guard.Ok(Section, "Dispatch." + site);
        }

        public string Translate(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            try { return key.CanTranslate() ? key.Translate().ToString() : null; } catch { return null; }
        }

        public void OpenSettings() => Framework.Self?.OpenSettings("page:" + Section);

        /// <summary>Called from FrameworkMod.Register: section, page, report lines, engine start.</summary>
        internal static void Register(KitRegistry r)
        {
            r.Section(Section, "Dispatch (notification center)",
                    "Sorts, counts and folds letters and messages of every mod; raids, deaths, traders and quests stay loud. Off = everything exactly like vanilla.")
                .WithIcon("JBDispatch/UI/dispatch")
                .WithDiagnosis(JBDispatch.DispatchEngine.DiagnosisLines)
                .WhenSwitched(on => JBDispatch.DispatchEngine.OnSwitched(on));
            r.Page(Section, "Dispatch", JBDispatch.DispatchSettingsUi.Draw).WithIcon("JBDispatch/UI/dispatch").InSection(Section).AsGlobal();
            Instance = new KitDispatchHost();
            try { StartedHere = JBDispatch.DispatchEngine.Start(Instance, "framework " + Framework.Version); }
            catch (Exception e) { Framework.Self?.Log.Error(Section, "Dispatch engine could not start", e); }
        }

        /// <summary>The framework's settings window closed: write Dispatch's settings file now if its page changed something.</summary>
        internal static void SettingsWindowClosed()
        {
            try { JBDispatch.DispatchSettings.SaveIfDirty(); }
            catch (Exception e) { Framework.Self?.Log.Warn(Section, "Dispatch settings could not be written: " + e.Message); }
        }

        /// <summary>The framework's own pause letter (KitGuard) is a "system" notification, never folded or muted.</summary>
        internal static IDisposable GuardTag()
        {
            try { return JBDispatch.Dispatch.Tag("system", "guard"); }
            catch { return null; }
        }
    }
}
