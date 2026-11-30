// SPDX-License-Identifier: MIT
// Test-only: drives one game with the standalone Dispatch (JB_DCHECK_MODE=standalone) or with JB Framework AND the standalone (=both),
// asserts the engine state, writes lines "PASS|FAIL <what>" and "RESULT PASS|FAIL" to $JB_DCHECK_OUT, saves once and quits the game.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HarmonyLib;
using JBDispatch;
using RimWorld;
using UnityEngine;
using Verse;

namespace JBDispatchCheck
{
    public sealed class CheckMod : Mod
    {
        public CheckMod(ModContentPack content) : base(content)
        {
            if (Environment.GetEnvironmentVariable("JB_DCHECK_MODE") == "oldfw" && Environment.GetEnvironmentVariable("JB_DCHECK_OUT") != null)
            {
                var go = new GameObject("JBDispatchCheckMenuWatcher");
                UnityEngine.Object.DontDestroyOnLoad(go);
                go.AddComponent<MenuWatcher>();
            }
        }
    }

    public sealed class CheckRunner : GameComponent
    {
        readonly StringBuilder rep = new StringBuilder();
        readonly string mode = Environment.GetEnvironmentVariable("JB_DCHECK_MODE") ?? "standalone";
        readonly string outPath = Environment.GetEnvironmentVariable("JB_DCHECK_OUT");
        int fails, step, frames;
        float stepStart;
        string cfg = GenFilePaths.ConfigFolderPath;
        Window settingsWindow;
        string saveName = "jb_dispatch_check";

        public CheckRunner(Game g) { }

        void Ok(bool cond, string what, string detail = null)
        {
            if (!cond) fails++;
            rep.AppendLine((cond ? "PASS " : "FAIL ") + what + (detail != null ? "  [" + detail + "]" : ""));
        }
        void Info(string s) => rep.AppendLine("INFO " + s);
        static string Plain(string pid) { string s = (pid ?? "").ToLowerInvariant(); return s.EndsWith("_steam") ? s.Substring(0, s.Length - 6) : s; }

        public override void GameComponentUpdate()
        {
            if (outPath == null || step < 0) return;
            frames++;
            if (frames < 30) return;                       // let the map settle
            try { Run(); }
            catch (Exception e) { Ok(false, "checker crashed", e.ToString().Split('\n')[0]); Finish(); }
        }

        void Run()
        {
            float now = Time.realtimeSinceStartup;
            switch (step)
            {
                case 0: Engine(); Classify(); step = 1; stepStart = now; break;
                case 1:
                    if (mode != "standalone") { step = 4; break; }
                    // settings file: change, wait for the debounced write
                    try { File.Delete(DispatchSettings.FilePath); } catch { }
                    DispatchSettings.Current.toastSeconds = 12f;
                    DispatchSettings.MarkDirty();
                    step = 2; stepStart = now; break;
                case 2:
                    if (File.Exists(DispatchSettings.FilePath))
                    {
                        string t = File.ReadAllText(DispatchSettings.FilePath);
                        Ok(t.Contains("<toastSeconds>12</toastSeconds>"), "settings file written by the debounce (toastSeconds 12)", DispatchSettings.FilePath);
                        Ok(t.Contains("<version>1</version>"), "settings file is versioned");
                        step = 3; stepStart = now;
                    }
                    else if (now - stepStart > 10f) { Ok(false, "settings file written by the debounce", "not written after 10 s"); step = 3; stepStart = now; }
                    break;
                case 3:
                    {   // the standalone's own settings window (vanilla Mod settings)
                        var mod = LoadedModManager.ModHandles.OfType<JBDispatchMod>().FirstOrDefault(m => !m.InFramework);
                        Ok(mod != null, "JBDispatchMod (standalone) exists and is not hosted");
                        if (mod == null) { step = 4; break; }
                        Ok(mod.SettingsCategory() == "Dispatch", "SettingsCategory() = Dispatch", mod.SettingsCategory());
                        settingsWindow = new Dialog_ModSettings(mod);
                        Find.WindowStack.Add(settingsWindow);
                        step = 31; stepStart = now; frames = 0; break;
                    }
                case 31:
                    if (frames < 40) break;                 // forty frames of drawing DispatchSettingsUi.Draw
                    Ok(Find.WindowStack.IsOpen(settingsWindow), "settings window stays open and draws for 40 frames");
                    DispatchSettings.Current.soundCooldown = 9f;
                    DispatchSettings.MarkDirty();
                    try { File.Delete(DispatchSettings.FilePath); } catch { }
                    settingsWindow.Close(true);
                    step = 32; frames = 0; break;
                case 32:
                    if (frames < 3) break;
                    Ok(File.Exists(DispatchSettings.FilePath) && File.ReadAllText(DispatchSettings.FilePath).Contains("<soundCooldown>9</soundCooldown>"),
                        "closing the settings window writes the file at once");
                    step = 4; break;
                case 4:
                    try { GameDataSaveLoader.SaveGame(saveName); } catch (Exception e) { Ok(false, "save game", e.Message); }
                    step = 5; frames = 0; stepStart = now; break;
                case 5:
                    if (frames < 5 && now - stepStart < 5f) break;
                    Files();
                    Finish(); break;
            }
        }

        void Engine()
        {
            Info("mode " + mode);
            Ok(DispatchEngine.Started, "engine started");
            Info("owner: " + DispatchEngine.Owner + " · host " + DispatchEngine.Host?.GetType().Name + " · Hosted=" + DispatchEngine.Host?.Hosted);
            Ok(AppDomain.CurrentDomain.GetData(DispatchEngine.LatchKey) != null, "latch key set in AppDomain", Convert.ToString(AppDomain.CurrentDomain.GetData(DispatchEngine.LatchKey)));
            int asms = AppDomain.CurrentDomain.GetAssemblies().Count(a => a.GetName().Name == "JBDispatch");
            Ok(asms == 1, "exactly one JBDispatch assembly loaded", asms.ToString());
            int gates = AppDomain.CurrentDomain.GetAssemblies().Count(a => a.GetName().Name == "JBDispatchGate");
            Ok(gates == 1, "the gate assembly is loaded once (always-folder)", gates.ToString());
            var fw = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "JBFramework");
            if (mode == "standalone")
            {
                Ok(fw == null, "no JBFramework assembly in the game");
                Ok(DispatchEngine.Owner != null && DispatchEngine.Owner.StartsWith("standalone juliusberger.dispatch"), "engine owner = standalone", DispatchEngine.Owner);
                Ok(DispatchEngine.Host is StandaloneHost && !DispatchEngine.Host.Hosted, "host is the StandaloneHost");
                Ok(File.Exists(Path.Combine(cfg, "JBDispatch.log")), "Config/JBDispatch.log exists");
            }
            else
            {
                Ok(fw != null, "JBFramework assembly loaded");
                Ok(DispatchEngine.Owner != null && DispatchEngine.Owner.StartsWith("framework"), "engine owner = framework", DispatchEngine.Owner);
                Ok(DispatchEngine.Host != null && DispatchEngine.Host.Hosted, "host is hosted (the framework adapter)");
                var inst = LoadedModManager.ModHandles.OfType<JBDispatchMod>().ToList();
                Ok(inst.Count == 1 && inst[0].InFramework, "exactly one JBDispatchMod (the framework's, passive)", inst.Count.ToString());
                Ok(inst.Count == 1 && inst[0].SettingsCategory() == "", "framework copy has no settings category of its own");
                var sa = LoadedModManager.RunningModsListForReading.FirstOrDefault(m => Plain(m.PackageId) == "juliusberger.dispatch");
                Ok(sa != null, "the standalone is in the active mod list");
                if (sa != null)
                {
                    string loaded = string.Join(",", sa.assemblies.loadedAssemblies.Select(a => a.GetName().Name));
                    Ok(loaded == "JBDispatchGate", "standalone loaded only its gate assembly", loaded);
                }
                Ok(File.Exists(Path.Combine(cfg, "JBDispatch.log")) == false, "no Config/JBDispatch.log (the standalone host never ran)");
            }
            // patches: one owner, no duplicate patch per method and kind
            int methods = 0, dup = 0, foreign = 0;
            foreach (var m in DispatchEngine.PatchedMethods)
            {
                methods++;
                var pi = Harmony.GetPatchInfo(m);
                if (pi == null) { foreign++; continue; }
                foreach (var list in new[] { pi.Prefixes, pi.Postfixes, pi.Transpilers, pi.Finalizers })
                {
                    var mine = list.Where(p => p.owner == DispatchEngine.HarmonyId).GroupBy(p => p.PatchMethod).ToList();
                    foreach (var g in mine) if (g.Count() > 1) dup++;
                }
            }
            Ok(methods > 0 && dup == 0 && foreign == 0, "Dispatch patches: no target patched twice by juliusberger.dispatch", methods + " targets, " + dup + " duplicates, " + foreign + " unpatched");
            var owners = new HashSet<string>();
            foreach (var m in DispatchEngine.PatchedMethods) { var pi = Harmony.GetPatchInfo(m); if (pi != null) foreach (var o in pi.Owners) owners.Add(o); }
            Info("owners on Dispatch targets: " + string.Join(", ", owners));
        }

        void Classify()
        {
            DispatchTestApi.ResetSession();
            string Send(string label, LetterDef def) { Find.LetterStack.ReceiveLetter(label, "Dispatch check: " + label, def); return label; }
            Send("chk raid", LetterDefOf.ThreatBig);
            Send("chk small threat", LetterDefOf.ThreatSmall);
            Send("chk death", LetterDefOf.Death);
            Send("chk good", LetterDefOf.PositiveEvent);
            Send("chk neutral", LetterDefOf.NeutralEvent);
            Send("chk bad", LetterDefOf.NegativeEvent);
            Messages.Message("chk message", MessageTypeDefOf.PositiveEvent, false);
            var items = DispatchView.Items(null);
            DispatchItem F(string l) => items.FirstOrDefault(i => i.Label != null && i.Label.IndexOf(l, StringComparison.OrdinalIgnoreCase) >= 0);
            Ok(items.Count >= 6, "letters became Dispatch items", items.Count + " items");
            var raid = F("chk raid"); var death = F("chk death"); var good = F("chk good"); var bad = F("chk bad"); var small = F("chk small");
            Ok(raid != null && raid.Category == "threats" && raid.Tier <= DispatchTier.Important, "ThreatBig -> threats, at least Important", raid?.ToString());
            Ok(small != null && small.Category == "threats", "ThreatSmall -> threats", small?.ToString());
            Ok(death != null && death.Category == "deaths" && death.Tier <= DispatchTier.Important, "Death -> deaths, at least Important", death?.ToString());
            Ok(good != null && good.Tier >= DispatchTier.Normal, "PositiveEvent is a quiet tier (toast then dock)", good?.ToString());
            Ok(bad != null, "NegativeEvent classified", bad?.ToString());
            Ok(good != null && good.Source != null, "source resolved for a letter sent from a mod assembly", good?.Source + " / " + good?.SourceName);
            Ok(raid != null && Find.LetterStack.LettersListForReading.Any(l => l.Label.ToString().IndexOf("chk raid", StringComparison.OrdinalIgnoreCase) >= 0), "Critical letter stays in the vanilla stack");
            Info("items: " + string.Join(" | ", items.Take(8).Select(i => i.ToString())));
            Ok(DispatchView.Tiles() != null && DispatchView.TotalUnread >= 0, "view model usable", "unread " + DispatchView.TotalUnread);
        }

        void Files()
        {
            if (mode == "standalone")
            {
                Ok(File.Exists(DispatchSettings.FilePath), "Config/JBDispatch_Settings.xml exists");
                string dir = Path.Combine(cfg, "JBDispatch");
                var side = Directory.Exists(dir) ? Directory.GetFiles(dir, "*.xml") : new string[0];
                Ok(side.Length > 0, "sidecar written after the game save", side.Length + " file(s) in Config/JBDispatch");
                string log = Path.Combine(cfg, "JBDispatch.log");
                Info("JBDispatch.log: " + (File.Exists(log) ? File.ReadAllText(log).Replace("\n", " / ") : "(missing)"));
            }
            string sv = Path.Combine(GenFilePaths.SavedGamesFolderPath, saveName + ".rws");
            if (File.Exists(sv)) Ok(!System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(sv), "JBDispatch(?!Check)"), "nothing of JBDispatch in the .rws (the test mod's own JBDispatchCheck component is ignored)");
            else Ok(false, "save file exists", sv);
        }

        void Finish()
        {
            step = -1;
            rep.AppendLine((fails == 0 ? "RESULT PASS" : "RESULT FAIL") + " (" + fails + " failed)");
            try { File.WriteAllText(outPath, rep.ToString()); } catch { }
            Log.Message("[JBDCHECK] done: " + (fails == 0 ? "PASS" : "FAIL"));
            LongEventHandler.ExecuteWhenFinished(() => Root.Shutdown());
        }
    }

    /// <summary>Old-framework scenario (no new game: the main menu stays): the gate's message box must be open, and no Dispatch type may exist.
    /// Touches no JBDispatch type.</summary>
    public sealed class MenuWatcher : MonoBehaviour
    {
        int readyFrames;
        void Update()
        {
            if (LongEventHandler.AnyEventNowOrWaiting || Current.Root == null || Find.UIRoot == null || Find.WindowStack == null) return;
            if (++readyFrames < 90) return;
            var rep = new StringBuilder(); int fails = 0;
            void Ok(bool c, string w, string d = null) { if (!c) fails++; rep.AppendLine((c ? "PASS " : "FAIL ") + w + (d != null ? "  [" + d + "]" : "")); }
            rep.AppendLine("INFO mode oldfw (main menu, program state " + Current.ProgramState + ")");
            var asms = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetName().Name).ToList();
            Ok(asms.Contains("JBDispatchGate"), "gate assembly loaded");
            Ok(asms.Contains("JBFramework"), "(stub) JBFramework assembly loaded, API level 3");
            Ok(!asms.Contains("JBDispatch"), "no JBDispatch engine loaded (standalone content is skipped while a framework is active)");
            Ok(LoadedModManager.RunningModsListForReading.Any(m => (m.PackageId ?? "").ToLowerInvariant().StartsWith("juliusberger.dispatch")), "standalone is in the active mod list");
            var boxes = Find.WindowStack.Windows.OfType<Dialog_MessageBox>().ToList();
            Ok(boxes.Count == 1, "exactly one message box is open at the main menu", boxes.Count.ToString());
            string t = boxes.Count > 0 ? boxes[0].text.RawText : "";
            bool en = t.Contains("too old"), de = t.Contains("zu alt");
            Ok((en && t.Contains("API level 3") && t.Contains("needs 4")) || (de && t.Contains("API-Stufe 3") && t.Contains("braucht 4")), "box says: too old, API level 3, Dispatch needs 4 (English or German)", t.Replace("\\n", " / "));
            Ok((en && t.Contains("switch it off") && t.Contains("standalone")) || (de && t.Contains("schalte es aus") && t.Contains("eigenständige")), "box tells the player to update or switch the framework off");
            rep.AppendLine((fails == 0 ? "RESULT PASS" : "RESULT FAIL") + " (" + fails + " failed)");
            try { File.WriteAllText(Environment.GetEnvironmentVariable("JB_DCHECK_OUT"), rep.ToString()); } catch { }
            Destroy(gameObject);
            Root.Shutdown();
        }
    }
}
