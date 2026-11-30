// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace JBDispatch
{
    /// <summary>
    /// The settings UI (contract 4.4), drawn by both hosts: JB Framework's "Dispatch" page and the standalone's Mod settings window.
    /// FUNCTIONAL PLACEHOLDER of the core worker (presets, category table, per-kind overrides, rail, focus and sound options, test button);
    /// the UI worker replaces its look. Every change marks the settings dirty (file written ~2 s later).
    /// </summary>
    public static class DispatchSettingsUi
    {
        static Vector2 scroll;
        static float viewH = 1200f;

        /// <summary>Draws the settings into <paramref name="rect"/> (scrolls when it does not fit).</summary>
        public static void Draw(Rect rect)
        {
            var s = DispatchSettings.Current;
            DispatchSettings.Update();   // debounced write also in the main menu (no game update runs there)
            var view = new Rect(0f, 0f, rect.width - 16f, Mathf.Max(viewH, rect.height));
            Widgets.BeginScrollView(rect, ref scroll, view);
            float y = 0f;
            float w = view.width;
            try
            {
                y = Heading(y, w, DispatchText.T("JBD.Set.Presets", "Preset"));
                float bx = 0f;
                foreach (DispatchPreset p in Enum.GetValues(typeof(DispatchPreset)))
                {
                    var r = new Rect(bx, y, 110f, 28f);
                    bool on = s.preset == p;
                    if (on) Widgets.DrawBoxSolid(r, new Color(1f, 1f, 1f, 0.15f));
                    if (Widgets.ButtonText(r, DispatchText.Preset(p), drawBackground: !on)) { s.preset = p; Changed(true); }
                    bx += 116f;
                }
                y += 32f;
                y = Para(y, w, PresetDesc(s.preset));

                y = Heading(y, w, DispatchText.T("JBD.Set.General", "Rail, focus and sound"));
                y = Check(y, w, DispatchText.T("JBD.Set.ClassicRail", "Classic letter column (no rail; Dispatch still sorts and folds)"), ref s.classicRail);
                y = Check(y, w, DispatchText.T("JBD.Set.AutoFocus", "Focus mode switches itself on during a major threat"), ref s.autoFocus);
                y = Check(y, w, DispatchText.T("JBD.Set.Dnd", "Do not disturb (no pings below Important)"), ref s.doNotDisturb);
                y = Slider(y, w, DispatchText.T("JBD.Set.Toast", "Toast time of Normal letters: {0} s", Mathf.RoundToInt(s.toastSeconds)), ref s.toastSeconds, 3f, 60f);
                y = Slider(y, w, DispatchText.T("JBD.Set.RailMax", "Rail height at most {0} of the screen", s.railMaxHeight.ToStringPercent()), ref s.railMaxHeight, 0.2f, 0.8f);
                y = Slider(y, w, DispatchText.T("JBD.Set.Cooldown", "Ping cooldown per category: {0} s", Mathf.RoundToInt(s.soundCooldown)), ref s.soundCooldown, 0f, 60f);
                y = Slider(y, w, DispatchText.T("JBD.Set.Volume", "Ping volume: {0}", s.masterVolume.ToStringPercent()), ref s.masterVolume, 0f, 1f);

                y = Heading(y, w, DispatchText.T("JBD.Set.Categories", "Categories"));
                y = Para(y, w, DispatchText.T("JBD.Set.CategoriesDesc", "Click tier or message mode to change it. (min.) means: this category cannot go below Important, because it may cost you a colonist."));
                foreach (var cat in DispatchCategories.All) y = CategoryRow(y, w, s, cat);

                y = Heading(y, w, DispatchText.T("JBD.Set.Kinds", "Your rules for single kinds"));
                if (s.kinds.Count == 0) y = Para(y, w, DispatchText.T("JBD.Set.KindsNone", "None yet. Use the bell on an item to set one."));
                foreach (var kv in s.kinds.ToList())
                {
                    var r = new Rect(0f, y, w, 24f);
                    Widgets.Label(new Rect(0f, y, w - 200f, 24f), kv.Key.Truncate(w - 210f));
                    Widgets.Label(new Rect(w - 195f, y, 100f, 24f), DispatchText.Tier((DispatchTier)kv.Value));
                    if (Widgets.ButtonText(new Rect(w - 90f, y, 90f, 22f), DispatchText.T("JBD.Set.Reset", "Reset"))) DispatchView.ResetKindTier(kv.Key);
                    y += 26f;
                }

                if (Current.ProgramState == ProgramState.Playing)
                {
                    y += 10f;
                    if (Widgets.ButtonText(new Rect(0f, y, 260f, 30f), DispatchText.T("JBD.Set.Test", "Send test notifications"))) SendTests();
                    y += 36f;
                }
            }
            finally
            {
                viewH = y + 20f;
                Widgets.EndScrollView();
            }
        }

        static string PresetDesc(DispatchPreset p)
        {
            switch (p)
            {
                case DispatchPreset.Vanilla: return DispatchText.T("JBD.Set.PresetVanillaDesc", "Everything like vanilla. Dispatch only keeps the history. For purists and bug hunts.");
                case DispatchPreset.Quiet: return DispatchText.T("JBD.Set.PresetQuietDesc", "Normal becomes Low, Low becomes Muted (bank and healing stay Low). Raids still shout.");
                case DispatchPreset.Verbose: return DispatchText.T("JBD.Set.PresetVerboseDesc", "Everything at Normal or louder, no folding. You asked for it.");
                default: return DispatchText.T("JBD.Set.PresetBalancedDesc", "Important things stay loud, the rest is sorted, counted and folded. The default.");
            }
        }

        static float CategoryRow(float y, float w, DispatchSettings s, DispatchCategory cat)
        {
            var rule = s.RuleOrNull(cat.Key);
            var row = new Rect(0f, y, w, 26f);
            if (Mouse.IsOver(row)) Widgets.DrawHighlight(row);
            if (cat.Icon != null) GUI.DrawTexture(new Rect(0f, y + 2f, 22f, 22f), cat.Icon);
            float x = 28f;
            float labelW = Mathf.Max(120f, w - 28f - 110f - 110f - 70f - 70f - 60f);
            Widgets.Label(new Rect(x, y + 2f, labelW, 24f), cat.Label.Truncate(labelW));
            x += labelW;
            var tier = rule != null && rule.tier >= 0 ? (DispatchTier)rule.tier : cat.DefaultTier;
            string tierLabel = DispatchText.Tier(tier) + (cat.Floor <= DispatchTier.Important ? " " + DispatchText.T("JBD.Set.Locked", "(min.)") : "");
            if (Widgets.ButtonText(new Rect(x, y, 106f, 24f), tierLabel))
            {
                var next = (DispatchTier)(((int)tier + 1) % 5);
                if (next > cat.Floor) next = DispatchTier.Critical;
                s.Rule(cat.Key).tier = (int)next; Changed(true);
            }
            x += 110f;
            var mode = rule != null && rule.mode >= 0 ? (DispatchMessageMode)rule.mode : cat.DefaultMessageMode;
            if (Widgets.ButtonText(new Rect(x, y, 106f, 24f), DispatchText.Mode(mode))) { s.Rule(cat.Key).mode = ((int)mode + 1) % 4; Changed(false); }
            x += 110f;
            bool snd = rule?.sound ?? true;
            Widgets.CheckboxLabeled(new Rect(x, y, 66f, 24f), DispatchText.T("JBD.Set.Sound", "Ping"), ref snd);
            if (snd != (rule?.sound ?? true)) { s.Rule(cat.Key).sound = snd; Changed(false); }
            x += 70f;
            bool pause = rule?.pause ?? true;
            Widgets.CheckboxLabeled(new Rect(x, y, 66f, 24f), DispatchText.T("JBD.Set.Pause", "Pause"), ref pause);
            if (pause != (rule?.pause ?? true)) { s.Rule(cat.Key).pause = pause; Changed(false); }
            x += 70f;
            if (Widgets.ButtonText(new Rect(x, y, 56f, 24f), "▶")) DispatchSounds.Play(cat.Sound, s.masterVolume);
            return y + 28f;
        }

        static void Changed(bool reclassify)
        {
            DispatchSettings.MarkDirty();
            if (reclassify && Current.Game != null) DispatchStore.Reclassify(null);
        }

        static float Heading(float y, float w, string text)
        {
            y += 6f;
            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(0f, y, w, 32f), text);
            Text.Font = GameFont.Small;
            return y + 34f;
        }

        static float Para(float y, float w, string text)
        {
            float h = Text.CalcHeight(text, w);
            GUI.color = new Color(1f, 1f, 1f, 0.75f);
            Widgets.Label(new Rect(0f, y, w, h), text);
            GUI.color = Color.white;
            return y + h + 4f;
        }

        static float Check(float y, float w, string label, ref bool value)
        {
            bool old = value;
            Widgets.CheckboxLabeled(new Rect(0f, y, Mathf.Min(w, 620f), 26f), label, ref value);
            if (old != value) Changed(false);
            return y + 28f;
        }

        static float Slider(float y, float w, string label, ref float value, float min, float max)
        {
            Widgets.Label(new Rect(0f, y, Mathf.Min(w, 620f) * 0.55f, 26f), label);
            float old = value;
            value = Widgets.HorizontalSlider(new Rect(Mathf.Min(w, 620f) * 0.56f, y + 6f, Mathf.Min(w, 620f) * 0.44f, 20f), value, min, max);
            if (Math.Abs(old - value) > 0.0001f) Changed(false);
            return y + 28f;
        }

        /// <summary>Sends one notification per tier through the public API (the "send test notifications" button).</summary>
        public static void SendTests()
        {
            Dispatch.Send("system", "test.critical", DispatchText.T("JBD.Test.CriticalLabel", "Test: critical"), DispatchText.T("JBD.Test.CriticalText", "This is how a raid would feel. It is not one. Probably."), null, DispatchTier.Critical);
            Dispatch.Send("events", "test.normal", DispatchText.T("JBD.Test.NormalLabel", "Test: normal"), DispatchText.T("JBD.Test.NormalText", "A toast. It docks in a few seconds."), null, DispatchTier.Normal);
            Dispatch.Send("mods", "test.low", DispatchText.T("JBD.Test.LowLabel", "Test: low"), DispatchText.T("JBD.Test.LowText", "Straight into the badge. No fuss."), null, DispatchTier.Low);
            using (Dispatch.Tag("hospitality", "test.message"))
                for (int i = 1; i <= 4; i++) Messages.Message(DispatchText.T("JBD.Test.Message", "Test message {0}", i), MessageTypeDefOf.NeutralEvent, false);
        }
    }
}
