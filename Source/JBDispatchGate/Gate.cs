// SPDX-License-Identifier: MIT
// The gate of the standalone mod "Dispatch": the one tiny assembly of the package that loads in EVERY case (the engine, its defs and its
// textures load only when JB Framework is not active; with the framework active the framework brings Dispatch itself).
//
// Its single job: JB Framework is active but too old to bring Dispatch (API level below 4). Then nothing of Dispatch loads at all, so the
// player is told once, in one box: update the framework (Steam does that by itself) or switch it off to use the standalone.
//
// Rules for this file: references nothing but the game (no Harmony, no JB Framework: the framework is read by reflection), never throws,
// no per-frame work, at most one box per session (AppDomain data), no test code.
using System;
using System.Linq;
using System.Reflection;
using RimWorld;
using UnityEngine;
using Verse;

namespace JBDispatchGate
{
    /// <summary>Runs once all defs and languages are loaded.</summary>
    [StaticConstructorOnStartup]
    internal static class GateStartup
    {
        static GateStartup() { Gate.Run(); }
    }

    /// <summary>Waits, frame by frame, until a window can be shown, opens the box once, and removes itself (gives up after ten minutes).</summary>
    internal sealed class GateOpener : MonoBehaviour
    {
        string title, text;
        float since = -1f;

        internal void Set(string t, string x) { title = t; text = x; }

        void Update()
        {
            try
            {
                if (since < 0f) since = Time.realtimeSinceStartup;
                if (!LongEventHandler.AnyEventNowOrWaiting && Current.Root != null && Find.UIRoot != null && Find.WindowStack != null)
                {
                    Find.WindowStack.Add(new Dialog_MessageBox(text, null, null, null, null, title));
                    Destroy(gameObject);
                }
                else if (Time.realtimeSinceStartup - since > 600f) Destroy(gameObject);
            }
            catch (Exception e) { Log.Warning("[Dispatch] could not show the box: " + e.Message); Destroy(gameObject); }
        }
    }

    internal static class Gate
    {
        /// <summary>packageId of JB Framework.</summary>
        internal const string FrameworkId = "juliusberger.jbframework";
        /// <summary>First API level that contains Dispatch.</summary>
        internal const int NeededApiLevel = 4;
        const string ShownKey = "JBDispatchGate.v1.shown";
        const string Prefix = "[Dispatch] ";

        internal static void Run()
        {
            try
            {
                if (AppDomain.CurrentDomain.GetData(ShownKey) != null) return;
                string packageId = ActiveFramework();
                if (packageId == null) return;                       // no framework: the standalone runs its own engine
                int level = ReadApiLevel(out string why);
                if (level < 0)
                {
                    Log.Warning(Prefix + "JB Framework is active but its API level could not be read (" + why + "); not warning about it.");
                    return;
                }
                if (level >= NeededApiLevel) return;                 // the framework brings Dispatch, the standalone stays silent
                AppDomain.CurrentDomain.SetData(ShownKey, "1");
                Log.Message(Prefix + "JB Framework (API level " + level + ") is too old to bring Dispatch; the standalone stays off until it is updated or switched off.");
                string text = "JBDispatchGate.TooOld".Translate(level, NeededApiLevel).ToString();
                string title = "JBDispatchGate.Title".Translate().ToString();
                // the window stack exists only once the main menu is up: a tiny behaviour waits for it (as the framework guard does)
                var go = new GameObject("JBDispatchGateOpener");
                UnityEngine.Object.DontDestroyOnLoad(go);
                go.AddComponent<GateOpener>().Set(title, text);
            }
            catch (Exception e) { Log.Warning(Prefix + "gate failed: " + e.Message); }
        }

        static string Plain(string pid)
        {
            string s = (pid ?? "").Trim().ToLowerInvariant();
            return s.EndsWith("_steam") ? s.Substring(0, s.Length - 6) : s;
        }

        /// <summary>The packageId of the active JB Framework, or null.</summary>
        static string ActiveFramework()
        {
            var m = ModsConfig.ActiveModsInLoadOrder.FirstOrDefault(x => x != null && Plain(x.PackageId) == FrameworkId);
            return m?.PackageId;
        }

        /// <summary>JBFramework.Framework.ApiLevel by reflection; -1 when it cannot be read.</summary>
        static int ReadApiLevel(out string why)
        {
            why = "";
            try
            {
                var asm = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "JBFramework");
                if (asm == null) { why = "assembly JBFramework not loaded"; return -1; }
                var type = asm.GetType("JBFramework.Framework", false);
                if (type == null) { why = "type JBFramework.Framework not found"; return -1; }
                var prop = type.GetProperty("ApiLevel", BindingFlags.Public | BindingFlags.Static);
                if (prop == null) { why = "property ApiLevel not found"; return -1; }
                object v = prop.GetValue(null, null);
                return v is int i ? i : -1;
            }
            catch (Exception e) { why = e.GetType().Name; return -1; }
        }
    }
}
