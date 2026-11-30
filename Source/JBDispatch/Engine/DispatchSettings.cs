// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.IO;
using Verse;

namespace JBDispatch
{
    /// <summary>The player's rule for one category (unset fields = the category's default).</summary>
    public sealed class DispatchCategoryRule : IExposable
    {
        /// <summary>Tier override, -1 = default.</summary>
        public int tier = -1;
        /// <summary>Message mode override, -1 = default.</summary>
        public int mode = -1;
        /// <summary>Category ping on/off.</summary>
        public bool sound = true;
        /// <summary>Letters of this category may pause the game like vanilla (Critical and Important only).</summary>
        public bool pause = true;

        /// <summary>Scribe.</summary>
        public void ExposeData()
        {
            Scribe_Values.Look(ref tier, "tier", -1);
            Scribe_Values.Look(ref mode, "mode", -1);
            Scribe_Values.Look(ref sound, "sound", true);
            Scribe_Values.Look(ref pause, "pause", true);
        }

        internal bool IsDefault => tier < 0 && mode < 0 && sound && pause;
    }

    /// <summary>
    /// The settings: one file Config/JBDispatch_Settings.xml (Scribe, versioned), the same for both hosts, so a player who switches
    /// between JB Framework and the standalone keeps every rule. Written when the settings window closes and debounced on change
    /// (<see cref="MarkDirty"/>; flushed by the engine's update about 2 s later).
    /// </summary>
    public sealed class DispatchSettings : IExposable
    {
        /// <summary>File format version (raise on incompatible changes; old files are migrated in <see cref="ExposeData"/>).</summary>
        public const int CurrentVersion = 1;
        /// <summary>The file name under the game's Config folder.</summary>
        public const string FileName = "JBDispatch_Settings.xml";

        /// <summary>The live settings (never null after the engine started; defaults before).</summary>
        public static DispatchSettings Current { get; private set; } = new DispatchSettings();

        /// <summary>Version read from the file.</summary>
        public int version = CurrentVersion;
        /// <summary>The preset.</summary>
        public DispatchPreset preset = DispatchPreset.Balanced;
        /// <summary>Real seconds a Normal letter toasts in the pinned lane (unpaused time only).</summary>
        public float toastSeconds = 15f;
        /// <summary>Per-category ping cooldown in real seconds.</summary>
        public float soundCooldown = 8f;
        /// <summary>Master volume of the pings (0..1).</summary>
        public float masterVolume = 1f;
        /// <summary>Do not disturb: no sound below Important.</summary>
        public bool doNotDisturb;
        /// <summary>The rail may use at most this share of the screen height.</summary>
        public float railMaxHeight = 0.45f;
        /// <summary>Draw the vanilla letter column instead of the rail (the engine still sorts and folds).</summary>
        public bool classicRail;
        /// <summary>Focus mode switches itself on while a major threat is active on the current map.</summary>
        public bool autoFocus = true;
        /// <summary>The drawer closes when a jump goes to another map or the world.</summary>
        public bool drawerClosesOnJump = true;
        /// <summary>The drawer closes on a click outside it.</summary>
        public bool drawerClosesOnClickOutside = true;
        /// <summary>Per-category rules by key.</summary>
        public Dictionary<string, DispatchCategoryRule> categories = new Dictionary<string, DispatchCategoryRule>();
        /// <summary>Per-kind tier overrides: kindKey ("category/defName/source[/kind]") → tier.</summary>
        public Dictionary<string, int> kinds = new Dictionary<string, int>();
        /// <summary>Free values for engine parts (research worker: "research.popup" …), so new parts need no file format change.</summary>
        public Dictionary<string, string> extra = new Dictionary<string, string>();

        static bool dirty; static float dirtySince;
        internal static int Changes;

        /// <summary>Scribe.</summary>
        public void ExposeData()
        {
            Scribe_Values.Look(ref version, "version", 0);
            Scribe_Values.Look(ref preset, "preset", DispatchPreset.Balanced);
            Scribe_Values.Look(ref toastSeconds, "toastSeconds", 15f);
            Scribe_Values.Look(ref soundCooldown, "soundCooldown", 8f);
            Scribe_Values.Look(ref masterVolume, "masterVolume", 1f);
            Scribe_Values.Look(ref doNotDisturb, "doNotDisturb", false);
            Scribe_Values.Look(ref railMaxHeight, "railMaxHeight", 0.45f);
            Scribe_Values.Look(ref classicRail, "classicRail", false);
            Scribe_Values.Look(ref autoFocus, "autoFocus", true);
            Scribe_Values.Look(ref drawerClosesOnJump, "drawerClosesOnJump", true);
            Scribe_Values.Look(ref drawerClosesOnClickOutside, "drawerClosesOnClickOutside", true);
            Scribe_Collections.Look(ref categories, "categories", LookMode.Value, LookMode.Deep);
            Scribe_Collections.Look(ref kinds, "kinds", LookMode.Value, LookMode.Value);
            Scribe_Collections.Look(ref extra, "extra", LookMode.Value, LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit || Scribe.mode == LoadSaveMode.LoadingVars)
            {
                if (categories == null) categories = new Dictionary<string, DispatchCategoryRule>();
                if (kinds == null) kinds = new Dictionary<string, int>();
                if (extra == null) extra = new Dictionary<string, string>();
            }
            if (Scribe.mode == LoadSaveMode.PostLoadInit) Sanitize();
        }

        void Sanitize()
        {
            toastSeconds = Mathf.Clamp(toastSeconds, 2f, 120f);
            soundCooldown = Mathf.Clamp(soundCooldown, 0f, 120f);
            masterVolume = Mathf.Clamp01(masterVolume);
            railMaxHeight = Mathf.Clamp(railMaxHeight, 0.2f, 0.8f);
            version = CurrentVersion;
        }

        static class Mathf
        {
            public static float Clamp(float v, float a, float b) => v < a ? a : v > b ? b : v;
            public static float Clamp01(float v) => Clamp(v, 0f, 1f);
        }

        // ------------------------------------------------------------------------------------------------------- rules
        /// <summary>The rule of a category (created on demand).</summary>
        public DispatchCategoryRule Rule(string category)
        {
            if (category == null) category = "other";
            if (!categories.TryGetValue(category, out var r)) { r = new DispatchCategoryRule(); categories[category] = r; }
            return r;
        }

        /// <summary>The rule of a category or null when the player never changed it.</summary>
        public DispatchCategoryRule RuleOrNull(string category) => category != null && categories.TryGetValue(category, out var r) ? r : null;

        /// <summary>Extra value or <paramref name="fallback"/>.</summary>
        public string Extra(string key, string fallback) => key != null && extra.TryGetValue(key, out var v) ? v : fallback;

        /// <summary>Sets an extra value and marks the settings dirty.</summary>
        public void SetExtra(string key, string value)
        {
            if (key == null) return;
            if (value == null) extra.Remove(key); else extra[key] = value;
            MarkDirty();
        }

        // ------------------------------------------------------------------------------------------------------- file
        /// <summary>Full path of the settings file.</summary>
        public static string FilePath => Path.Combine(GenFilePaths.ConfigFolderPath, FileName);

        /// <summary>Something changed: write the file soon (debounced), bump the view's change counter.</summary>
        public static void MarkDirty()
        {
            if (!dirty) dirtySince = UnityEngine.Time.realtimeSinceStartup;
            dirty = true;
            Changes++;
            DispatchStore.Touch();
        }

        /// <summary>Writes the file now when something changed since the last write (settings window closed).</summary>
        public static void SaveIfDirty() { if (dirty) SaveNow(); }

        /// <summary>Called every frame by the engine (and by the settings page): writes the file 2 s after the last change.</summary>
        internal static void Update()
        {
            if (dirty && UnityEngine.Time.realtimeSinceStartup - dirtySince > 2f) SaveNow();
        }

        /// <summary>Reads the file (missing or broken file = defaults). Only while no other Scribe work runs.</summary>
        internal static void Load()
        {
            var s = new DispatchSettings();
            string path = FilePath;
            if (File.Exists(path) && Scribe.mode == LoadSaveMode.Inactive)
            {
                try
                {
                    Scribe.loader.InitLoading(path);
                    try { Scribe_Deep.Look(ref s, "settings"); }
                    finally { Scribe.loader.FinalizeLoading(); }
                    if (s == null) s = new DispatchSettings();
                }
                catch (Exception e)
                {
                    try { Scribe.ForceStop(); } catch { }
                    s = new DispatchSettings();
                    DispatchEngine.Warn("Settings file could not be read, using defaults: " + e.Message);
                }
            }
            Current = s;
        }

        /// <summary>Writes the file now (no-op while the game's own Scribe is busy; then it stays dirty and is written later).</summary>
        public static void SaveNow()
        {
            if (Scribe.mode != LoadSaveMode.Inactive) return;
            try
            {
                var s = Current;
                s.version = CurrentVersion;
                Scribe.saver.InitSaving(FilePath, "JBDispatch");
                try { Scribe_Deep.Look(ref s, "settings"); }
                finally { Scribe.saver.FinalizeSaving(); }
                dirty = false;
            }
            catch (Exception e)
            {
                try { Scribe.ForceStop(); } catch { }
                dirty = false;
                DispatchEngine.Warn("Settings file could not be written: " + e.Message);
            }
        }

        /// <summary>Tests: replace the live settings (no file write) and return the old ones.</summary>
        public static DispatchSettings SwapForTests(DispatchSettings s)
        {
            var old = Current;
            Current = s ?? new DispatchSettings();
            Changes++;
            DispatchStore.Touch();
            return old;
        }
    }
}
