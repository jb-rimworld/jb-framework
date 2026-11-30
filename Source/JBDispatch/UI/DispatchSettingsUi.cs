// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace JBDispatch
{
    /// <summary>A settings section added by another part of Dispatch (e.g. research): draws at (x, y) with width w and returns the new y.</summary>
    public delegate float DispatchSettingsSection(float x, float y, float width);

    /// <summary>
    /// The settings UI (contract 4.4), drawn by both hosts: JB Framework's "Dispatch" page and the standalone's Mod settings window (same
    /// code). Presets, the category table (icon, name, tier, letter behaviour, message mode, ping with preview, pause), per-kind rules with
    /// reset, rail and drawer, focus, sounds, research (a registered section), compatibility notes and the test button. Every change marks
    /// the settings dirty (file written ~2 s later and when the window closes).
    /// </summary>
    public static class DispatchSettingsUi
    {
        static Vector2 scroll;
        static float viewH = 1400f;
        /// <summary>Scrolls the page to <paramref name="y"/> (tests and "Category settings" links).</summary>
        public static void ScrollTo(float y) { scroll.y = Mathf.Max(0f, y); }
        /// <summary>The y of a section heading in the last draw ("categories", "kinds", "rail", "focus", "sound", "compat", or a registered section's id such as "research"), or -1.</summary>
        public static float SectionY(string id) => sectionY.TryGetValue(id, out var v) ? v : -1f;
        static readonly Dictionary<string, float> sectionY = new Dictionary<string, float>();
        /// <summary>Height of the content in the last draw (for tests).</summary>
        public static float LastContentHeight => viewH;
        /// <summary>Width of the content in the last draw (for tests).</summary>
        public static float LastWidth { get; private set; }
        /// <summary>Number of category rows in the last draw (for tests).</summary>
        public static int LastCategoryRows { get; private set; }

        sealed class Section { public string Id, TitleKey, TitleEn; public int Order; public DispatchSettingsSection Draw; }
        static readonly List<Section> sections = new List<Section>();
        static DispatchSettingsUi() { try { DispatchResearchUi.RegisterSettingsSection(); } catch { } }

        /// <summary>
        /// Adds a section (or replaces one with the same <paramref name="id"/>). Order: research = 100 (between sounds and compatibility).
        /// The section "research" replaces the built-in research placeholder.
        /// </summary>
        public static void AddSection(string id, string titleKey, string titleEnglish, int order, DispatchSettingsSection draw)
        {
            if (id == null || draw == null) return;
            sections.RemoveAll(s => s.Id == id);
            sections.Add(new Section { Id = id, TitleKey = titleKey, TitleEn = titleEnglish, Order = order, Draw = draw });
            sections.Sort((a, b) => a.Order.CompareTo(b.Order));
        }

        /// <summary>Draws the settings into <paramref name="rect"/> (scrolls when it does not fit).</summary>
        public static void Draw(Rect rect)
        {
            var s = DispatchSettings.Current;
            DispatchSettings.Update();   // debounced write also in the main menu (no game update runs there)
            rect.height -= BottomGap;   // a row cut at the very bottom edge looked jammed against the Close button
            bool needBar = viewH > rect.height;
            var view = new Rect(0f, 0f, rect.width - (needBar ? 16f : 0f), Mathf.Max(viewH, rect.height));
            LastWidth = view.width;
            Widgets.BeginScrollView(rect, ref scroll, view);
            float y = 0f, w = view.width - 4f;
            var ofont = Text.Font; var oanchor = Text.Anchor;
            try
            {
                Text.Font = GameFont.Small;
                y = Intro(y, w);
                y = Presets(y, w, s);
                sectionY["categories"] = y; y = Categories(y, w, s);
                sectionY["kinds"] = y; y = Kinds(y, w, s);
                sectionY["rail"] = y; y = RailOptions(y, w, s);
                sectionY["focus"] = y; y = FocusOptions(y, w, s);
                sectionY["sound"] = y; y = SoundOptions(y, w, s);
                foreach (var sec in sections.Where(x => x.Order < 100)) y = Extra(sec, y, w);
                if (!sections.Any(x => x.Id == "research")) y = ResearchPlaceholder(y, w);
                foreach (var sec in sections.Where(x => x.Order >= 100)) y = Extra(sec, y, w);
                sectionY["compat"] = y; y = Compat(y, w);
                y = TestButton(y, w);
            }
            finally
            {
                Text.Font = ofont; Text.Anchor = oanchor; GUI.color = Color.white;
                viewH = y + 16f;
                Widgets.EndScrollView();
            }
            if (viewH > rect.height && scroll.y < viewH - rect.height - 2f && Event.current.type == EventType.Repaint)
            {
                // more below: a soft fade on the last few pixels instead of a hard cut through a row
                for (int i = 0; i < 6; i++) DispatchStyle.Box(new Rect(rect.x, rect.yMax - 12f + i * 2f, rect.width - 16f, 2f), new Color(0.08f, 0.08f, 0.09f, 0.10f + i * 0.13f));
            }
        }

        /// <summary>Space the page leaves free below its scroll view.</summary>
        public const float BottomGap = 10f;

        static float Extra(Section sec, float y, float w)
        {
            sectionY[sec.Id] = y;
            y = DispatchStyle.Heading(0f, y, w, DispatchText.T(sec.TitleKey ?? "", sec.TitleEn ?? sec.Id));
            // the same column as the built-in options, so every checkbox of the page lines up
            try { y = sec.Draw(0f, y, Mathf.Min(w, OptionsWidth)); }
            catch (Exception e) { DispatchEngine.Fail("Settings." + sec.Id, e); y += 24f; }
            return y + 4f;
        }

        // ============================================================================================================ parts
        static float Intro(float y, float w)
        {
            y += DispatchStyle.Paragraph(0f, y + 2f, Mathf.Min(w, 760f), DispatchText.T("JBD.UI.SetIntro", "Sorts every letter and message by how loud it should be. Raids, deaths, traders and quests always stay loud; the rest waits in the rail on the right, counted and folded."), DispatchStyle.TextDim, GameFont.Small) + 6f;
            string state = null; Color sc = DispatchStyle.Important;
            if (!DispatchEngine.Started) state = DispatchText.T("JBD.UI.StateNotStarted", "The engine is not running (another copy of Dispatch owns it, or it failed to start; see the log).");
            else if (!DispatchEngine.Observing) state = DispatchText.T("JBD.UI.StateOff", "Dispatch is switched off or paused: everything works exactly like vanilla right now.");
            else if (!DispatchEngine.Intercepting) { state = DispatchText.T("JBD.UI.StateVanilla", "Preset Vanilla: Dispatch only keeps the history."); sc = DispatchStyle.TextDim; }
            if (state != null)
            {
                float th = Text.CalcHeight(state, w - 20f);
                var r = new Rect(0f, y, w, th + 12f);
                DispatchStyle.Rounded(r, new Color(sc.r, sc.g, sc.b, 0.16f), 5f);
                DispatchStyle.Box(new Rect(0f, y, 3f, r.height), sc);
                DispatchStyle.Paragraph(12f, y + 6f, w - 20f, state, Color.white, GameFont.Small);
                y += r.height + 6f;
            }
            return y;
        }

        static float Presets(float y, float w, DispatchSettings s)
        {
            y = DispatchStyle.Heading(0f, y, w, DispatchText.T("JBD.Set.Presets", "Preset"));
            float x = 0f;
            foreach (DispatchPreset p in Enum.GetValues(typeof(DispatchPreset)))
            {
                string label = DispatchText.Preset(p);
                float cw = Mathf.Max(96f, DispatchStyle.ChipWidth(null, label) + 12f);
                if (x + cw > w && x > 0f) { x = 0f; y += 34f; }
                if (DispatchStyle.Chip(new Rect(x, y, cw, 28f), null, label, s.preset == p, PresetDesc(p)) && s.preset != p) { s.preset = p; Changed(true); }
                x += cw + 6f;
            }
            y += 36f;
            y += DispatchStyle.Paragraph(0f, y, Mathf.Min(w, 760f), PresetDesc(s.preset), DispatchStyle.TextDim, GameFont.Small) + 4f;
            return y;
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

        // ------------------------------------------------------------------------------------------------------------ category table
        struct Cols { public float Icon, Name, Tier, Letters, Mode, Ping, Pause; public bool ShowLetters; }

        static Cols Layout(float w)
        {
            var c = new Cols { Icon = 30f, Tier = 112f, Mode = 104f, Ping = 64f, Pause = 56f, Letters = 132f, ShowLetters = true };
            float fixedW = c.Icon + c.Tier + c.Letters + c.Mode + c.Ping + c.Pause + 6f * 6f;
            c.Name = w - fixedW;
            if (c.Name < 150f)
            {
                c.ShowLetters = false; c.Letters = 0f; c.Tier = 104f; c.Mode = 96f;
                c.Name = w - (c.Icon + c.Tier + c.Mode + c.Ping + c.Pause + 6f * 5f);
            }
            if (c.Name > 230f)
            {
                float spare = c.Name - 230f;
                c.Name = 230f;
                if (c.ShowLetters) { float add = Mathf.Min(spare, 90f); c.Letters += add; spare -= add; }
                float m = Mathf.Min(spare, 30f); c.Mode += m;
            }
            return c;
        }

        static float Categories(float y, float w, DispatchSettings s)
        {
            y = DispatchStyle.Heading(0f, y, w, DispatchText.T("JBD.Set.Categories", "Categories"));
            y += DispatchStyle.Paragraph(0f, y, Mathf.Min(w, 760f), DispatchText.T("JBD.UI.CatHelp", "Tier decides how loud a letter is; message mode decides what happens to the small messages top left. A lock means: never quieter than Important, because it can cost you a colonist."), DispatchStyle.TextDim, GameFont.Small) + 6f;
            var c = Layout(w);
            // header
            float x = c.Icon + c.Name + 6f;
            void Head(float cw, string t) { if (cw <= 0f) return; DispatchStyle.Label(new Rect(x, y, cw, 20f), t.ToUpperInvariant(), DispatchStyle.TextFaint, GameFont.Tiny, TextAnchor.MiddleLeft); x += cw + 6f; }
            DispatchStyle.Label(new Rect(c.Icon, y, c.Name, 20f), DispatchText.T("JBD.UI.ColCategory", "Category").ToUpperInvariant(), DispatchStyle.TextFaint, GameFont.Tiny, TextAnchor.MiddleLeft);
            Head(c.Tier, DispatchText.T("JBD.UI.ColTier", "Tier"));
            if (c.ShowLetters) Head(c.Letters, DispatchText.T("JBD.UI.ColLetters", "Letters"));
            Head(c.Mode, DispatchText.T("JBD.UI.ColMessages", "Messages"));
            Head(c.Ping, DispatchText.T("JBD.Set.Sound", "Ping"));
            Head(c.Pause, DispatchText.T("JBD.Set.Pause", "Pause"));
            y += 22f;
            int n = 0;
            foreach (var cat in DispatchCategories.All) { y = CategoryRow(y, w, s, cat, c, n % 2 == 1); n++; }
            LastCategoryRows = n;
            return y + 6f;
        }

        static DispatchTier TierOf(DispatchSettings s, DispatchCategory cat)
        {
            var rule = s.RuleOrNull(cat.Key);
            var t = rule != null && rule.tier >= 0 ? (DispatchTier)rule.tier : cat.DefaultTier;
            if (t > cat.Floor) t = cat.Floor;
            return t;
        }

        static string LetterBehaviour(DispatchTier t, bool pause)
        {
            switch (t)
            {
                case DispatchTier.Critical:
                case DispatchTier.Important: return pause ? DispatchText.T("JBD.UI.LetPinnedPause", "Stays, may pause") : DispatchText.T("JBD.UI.LetPinned", "Stays, no pause");
                case DispatchTier.Normal: return DispatchText.T("JBD.UI.LetToast", "Toast, then docks");
                case DispatchTier.Low: return DispatchText.T("JBD.UI.LetDock", "Docks at once");
                default: return DispatchText.T("JBD.UI.LetHistory", "History only");
            }
        }

        static float CategoryRow(float y, float w, DispatchSettings s, DispatchCategory cat, Cols c, bool alt)
        {
            const float h = 30f;
            var rule = s.RuleOrNull(cat.Key);
            var row = new Rect(0f, y, w, h);
            if (Mouse.IsOver(row)) DispatchStyle.Rounded(row, DispatchStyle.RowHover, 4f);
            else if (alt) DispatchStyle.Box(row, new Color(1f, 1f, 1f, 0.025f));
            DispatchStyle.Icon(new Rect(4f, y + 5f, 20f, 20f), cat.Icon, Color.white);
            bool locked = cat.Floor <= DispatchTier.Important;
            string name = DispatchStyle.Fit(cat.Label, c.Name - (locked ? 18f : 0f), GameFont.Small);
            DispatchStyle.Label(new Rect(c.Icon, y, c.Name, h), name, Color.white, GameFont.Small, TextAnchor.MiddleLeft);
            if (!cat.BuiltIn && Mouse.IsOver(new Rect(c.Icon, y, c.Name, h))) TooltipHandler.TipRegion(new Rect(c.Icon, y, c.Name, h), DispatchText.T("JBD.UI.RegisteredCat", "Registered by a mod ({0}).", cat.Key));
            float x = c.Icon + c.Name + 6f;
            // tier
            var tier = TierOf(s, cat);
            var tr = new Rect(x, y + 3f, c.Tier, h - 6f);
            if (TierButton(tr, tier, locked, rule != null && rule.tier >= 0)) TierMenu(s, cat);
            if (Mouse.IsOver(tr))
                TooltipHandler.TipRegion(tr, DispatchText.T("JBD.UI.TierTip", "Default: {0}. Click to change.", DispatchText.Tier(cat.DefaultTier)) + (locked ? "\n" + DispatchText.T("JBD.UI.BellFloor", "Never quieter than Important: it can cost you a colonist.") : ""));
            x += c.Tier + 6f;
            bool pause = rule?.pause ?? true;
            if (c.ShowLetters)
            {
                DispatchStyle.Label(new Rect(x, y, c.Letters, h), DispatchStyle.Fit(LetterBehaviour(tier, pause), c.Letters, GameFont.Small), DispatchStyle.TextDim, GameFont.Small, TextAnchor.MiddleLeft);
                x += c.Letters + 6f;
            }
            // message mode
            var mode = rule != null && rule.mode >= 0 ? (DispatchMessageMode)rule.mode : cat.DefaultMessageMode;
            var mr = new Rect(x, y + 3f, c.Mode, h - 6f);
            if (DispatchStyle.Button(mr, DispatchText.Mode(mode) + (rule != null && rule.mode >= 0 ? "" : ""), GameFont.Small)) ModeMenu(s, cat);
            if (Mouse.IsOver(mr)) TooltipHandler.TipRegion(mr, ModeDesc(mode));
            x += c.Mode + 6f;
            // ping: one bell toggle (switching it on plays the ping)
            bool snd = rule?.sound ?? true;
            if (BellToggle(new Rect(x + 2f, y + 3f, 24f, 24f), snd, DispatchText.T("JBD.UI.PingTip", "Ping for this category: {0}. Click: switch; switching on plays it.", snd ? DispatchText.T("JBD.UI.On", "on") : DispatchText.T("JBD.UI.Off", "off"))))
            {
                s.Rule(cat.Key).sound = !snd; Changed(false);
                if (!snd) DispatchSounds.Play(cat.Sound, s.masterVolume);
            }
            x += c.Ping + 6f;
            // pause: only loud tiers can pause; the others show a muted dash, not a dimmed tick that looks switched on
            bool canPause = tier <= DispatchTier.Important;
            var pz = new Rect(x, y, 30f, h);
            if (canPause)
            {
                bool pb = pause;
                Widgets.Checkbox(new Vector2(x + 2f, y + 3f), ref pause, 24f);
                if (pause != pb) { s.Rule(cat.Key).pause = pause; Changed(false); }
            }
            else DispatchStyle.Box(new Rect(x + 8f, y + h / 2f - 1f, 12f, 2f), DispatchStyle.TextFaint);
            if (Mouse.IsOver(pz)) TooltipHandler.TipRegion(pz, canPause ? DispatchText.T("JBD.UI.PauseTip", "Let vanilla pause the game for these letters.") : DispatchText.T("JBD.UI.PauseNever", "Quieter tiers never pause."));
            return y + h;
        }

        /// <summary>The ping toggle: a bright bell when on, a dim bell with a stroke when off. Returns true on a click.</summary>
        static bool BellToggle(Rect r, bool on, string tip)
        {
            bool over = Mouse.IsOver(r);
            if (over) DispatchStyle.Rounded(r.ExpandedBy(1f), new Color(1f, 1f, 1f, 0.10f), 6f);
            DispatchStyle.Icon(r.ContractedBy(3f), DispatchStyle.Bell, on ? Color.white : new Color(1f, 1f, 1f, 0.30f));
            if (!on && Event.current.type == EventType.Repaint)
                Widgets.DrawLine(new Vector2(r.x + 4f, r.yMax - 4f), new Vector2(r.xMax - 4f, r.y + 4f), DispatchStyle.Critical, 2f);
            if (over) TooltipHandler.TipRegion(r, tip);
            if (Widgets.ButtonInvisible(r)) { SoundDefOf.Click.PlayOneShotOnCamera(); return true; }
            return false;
        }

        static bool TierButton(Rect r, DispatchTier t, bool locked, bool custom)
        {
            bool over = Mouse.IsOver(r);
            var tc = DispatchStyle.TierColor(t);
            DispatchStyle.Rounded(r, new Color(tc.r, tc.g, tc.b, over ? 0.34f : 0.20f), 5f);
            DispatchStyle.Dot(new Rect(r.x + 8f, r.center.y - 5f, 10f, 10f), t);
            string label = DispatchText.Tier(t) + (custom ? " *" : "");
            DispatchStyle.Label(new Rect(r.x + 24f, r.y, r.width - 24f - (locked ? 18f : 4f), r.height), label, Color.white, GameFont.Small, TextAnchor.MiddleLeft);
            if (locked)
            {
                var lr = new Rect(r.xMax - 18f, r.center.y - 7f, 14f, 14f);
                var lt = DispatchStyle.Lock;
                if (lt != null) DispatchStyle.Icon(lr, lt, new Color(1f, 1f, 1f, 0.85f));
                else DispatchStyle.Label(new Rect(r.xMax - 18f, r.y, 16f, r.height), "≥", DispatchStyle.TextDim, GameFont.Small, TextAnchor.MiddleCenter);
                if (Mouse.IsOver(lr.ExpandedBy(3f))) TooltipHandler.TipRegion(lr.ExpandedBy(3f), DispatchText.T("JBD.UI.LockTip", "Locked minimum: cannot be set below Important."));
            }
            if (Widgets.ButtonInvisible(r)) { SoundDefOf.Click.PlayOneShotOnCamera(); return true; }
            return false;
        }

        static void TierMenu(DispatchSettings s, DispatchCategory cat)
        {
            var opts = new List<FloatMenuOption>();
            foreach (DispatchTier t in Enum.GetValues(typeof(DispatchTier)))
            {
                var tier = t;
                if (tier > cat.Floor) opts.Add(new FloatMenuOption(DispatchText.Tier(tier) + " " + DispatchText.T("JBD.Set.Locked", "(min.)"), null));
                else opts.Add(new FloatMenuOption(DispatchText.Tier(tier) + TierHint(tier), () => { s.Rule(cat.Key).tier = (int)tier; Changed(true); }, DispatchStyle.Badge, DispatchStyle.TierColor(tier)));
            }
            var rule = s.RuleOrNull(cat.Key);
            if (rule != null && rule.tier >= 0)
                opts.Add(new FloatMenuOption(DispatchText.T("JBD.UI.DefaultIs", "Default ({0})", DispatchText.Tier(cat.DefaultTier)), () => { s.Rule(cat.Key).tier = -1; Changed(true); }));
            Find.WindowStack.Add(new FloatMenu(opts));
        }

        static string TierHint(DispatchTier t)
        {
            switch (t)
            {
                case DispatchTier.Critical: return " – " + DispatchText.T("JBD.UI.TierHintCritical", "stays, sound, may pause");
                case DispatchTier.Important: return " – " + DispatchText.T("JBD.UI.TierHintImportant", "stays, sound");
                case DispatchTier.Normal: return " – " + DispatchText.T("JBD.UI.TierHintNormal", "toast, ping, then docks");
                case DispatchTier.Low: return " – " + DispatchText.T("JBD.UI.TierHintLow", "silent badge");
                default: return " – " + DispatchText.T("JBD.UI.TierHintMuted", "history only");
            }
        }

        static string ModeDesc(DispatchMessageMode m)
        {
            switch (m)
            {
                case DispatchMessageMode.Show: return DispatchText.T("JBD.UI.ModeShowDesc", "Show: the message line appears like vanilla.");
                case DispatchMessageMode.Fold: return DispatchText.T("JBD.UI.ModeFoldDesc", "Fold: a burst becomes one line (\"6 new, latest: …\").");
                case DispatchMessageMode.Badge: return DispatchText.T("JBD.UI.ModeBadgeDesc", "Badge only: no line, it just counts on the rail.");
                default: return DispatchText.T("JBD.UI.ModeMuteDesc", "Mute: history only. Not even a badge.");
            }
        }

        static void ModeMenu(DispatchSettings s, DispatchCategory cat)
        {
            var opts = new List<FloatMenuOption>();
            foreach (DispatchMessageMode m in Enum.GetValues(typeof(DispatchMessageMode)))
            {
                var mode = m;
                opts.Add(new FloatMenuOption(ModeDesc(mode), () => { s.Rule(cat.Key).mode = (int)mode; Changed(false); }));
            }
            var rule = s.RuleOrNull(cat.Key);
            if (rule != null && rule.mode >= 0)
                opts.Add(new FloatMenuOption(DispatchText.T("JBD.UI.DefaultIs", "Default ({0})", DispatchText.Mode(cat.DefaultMessageMode)), () => { s.Rule(cat.Key).mode = -1; Changed(false); }));
            Find.WindowStack.Add(new FloatMenu(opts));
        }

        // ------------------------------------------------------------------------------------------------------------ kinds
        static float Kinds(float y, float w, DispatchSettings s)
        {
            y = DispatchStyle.Heading(0f, y, w, DispatchText.T("JBD.Set.Kinds", "Your rules for single kinds"));
            if (s.kinds.Count > 1)
            {
                string ra = DispatchText.T("JBD.UI.ResetAll", "Reset all");
                float rw = DispatchStyle.ButtonWidth(ra, GameFont.Tiny);
                if (DispatchStyle.Button(new Rect(w - rw, y - 34f, rw, 24f), ra, GameFont.Tiny))
                    Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(DispatchText.T("JBD.UI.ResetAllConfirm", "Forget all {0} rules for single kinds?", s.kinds.Count),
                        () => { foreach (var k in s.kinds.Keys.ToList()) DispatchView.ResetKindTier(k); }, true));
            }
            if (s.kinds.Count == 0)
                return y + DispatchStyle.Paragraph(0f, y, Mathf.Min(w, 760f), DispatchText.T("JBD.UI.KindsNone", "None yet. Hover a card in the drawer and click its bell to make one kind louder or quieter."), DispatchStyle.TextDim, GameFont.Small) + 6f;
            int n = 0;
            foreach (var kv in s.kinds.OrderBy(k => k.Key).ToList())
            {
                const float h = 30f;
                var row = new Rect(0f, y, w, h);
                if (Mouse.IsOver(row)) DispatchStyle.Rounded(row, DispatchStyle.RowHover, 4f);
                else if (n % 2 == 1) DispatchStyle.Box(row, new Color(1f, 1f, 1f, 0.025f));
                var (cat, def, src, kind) = DispatchUi.KindParts(kv.Key);
                var c = DispatchCategories.GetOrOther(cat);
                DispatchStyle.Icon(new Rect(4f, y + 5f, 20f, 20f), c.Icon, Color.white);
                string reset = DispatchText.T("JBD.Set.Reset", "Reset");
                float rw = DispatchStyle.ButtonWidth(reset, GameFont.Tiny);
                float tw = 112f;
                float lw = w - 30f - tw - rw - 18f;
                var sample = SampleOf(kv.Key);
                string main = sample != null ? "\u201C" + sample.Label + "\u201D" : (kind ?? def ?? kv.Key);
                string sub = c.Label + " · " + (sample?.SourceName ?? DispatchUi.SourceName(src)) + (sample != null && def != null ? " · " + (kind ?? def) : "");
                var of = Text.Font; Text.Font = GameFont.Small; float mw = Mathf.Min(Text.CalcSize(main).x, lw * 0.6f); Text.Font = of;
                DispatchStyle.Label(new Rect(30f, y, mw, h), DispatchStyle.Fit(main, mw, GameFont.Small), Color.white, GameFont.Small, TextAnchor.MiddleLeft);
                DispatchStyle.Label(new Rect(30f + mw + 10f, y, lw - mw - 10f, h), DispatchStyle.Fit(sub, lw - mw - 10f, GameFont.Tiny), DispatchStyle.TextFaint, GameFont.Tiny, TextAnchor.MiddleLeft);
                if (Mouse.IsOver(new Rect(30f, y, lw, h))) TooltipHandler.TipRegion(new Rect(30f, y, lw, h), kv.Key);
                var tier = (DispatchTier)kv.Value;
                var tr = new Rect(w - tw - rw - 8f, y + 3f, tw, h - 6f);
                if (TierButton(tr, tier, false, false)) KindTierMenu(kv.Key, c);
                if (DispatchStyle.Button(new Rect(w - rw, y + 3f, rw, h - 6f), reset, GameFont.Tiny)) DispatchView.ResetKindTier(kv.Key);
                y += h; n++;
            }
            return y + 6f;
        }

        static int samplesVersion = int.MinValue;
        static readonly Dictionary<string, DispatchItem> samples = new Dictionary<string, DispatchItem>();
        /// <summary>The newest item of a kind (for a readable name), or null.</summary>
        static DispatchItem SampleOf(string kindKey)
        {
            if (Current.Game == null || kindKey == null) return null;
            int v = DispatchView.Version;
            if (v != samplesVersion)
            {
                samplesVersion = v; samples.Clear();
                foreach (var it in DispatchStore.All) if (it.KindKey != null) samples[it.KindKey] = it;
            }
            return samples.TryGetValue(kindKey, out var r) ? r : null;
        }

        static void KindTierMenu(string kindKey, DispatchCategory cat)
        {
            DispatchTier floor = cat.Floor;
            foreach (var it in DispatchStore.All) if (it.KindKey == kindKey) { if (it.Floor < floor) floor = it.Floor; break; }
            var opts = new List<FloatMenuOption>();
            foreach (DispatchTier t in Enum.GetValues(typeof(DispatchTier)))
            {
                var tier = t;
                if (tier > floor) opts.Add(new FloatMenuOption(DispatchText.Tier(tier) + " " + DispatchText.T("JBD.Set.Locked", "(min.)"), null));
                else opts.Add(new FloatMenuOption(DispatchText.Tier(tier) + TierHint(tier), () => DispatchView.SetKindTier(kindKey, tier, floor), DispatchStyle.Badge, DispatchStyle.TierColor(tier)));
            }
            Find.WindowStack.Add(new FloatMenu(opts));
        }

        // ------------------------------------------------------------------------------------------------------------ options
        /// <summary>Width of the option column (checkboxes and sliders of every section end here).</summary>
        public const float OptionsWidth = 680f;

        static float RailOptions(float y, float w, DispatchSettings s)
        {
            y = DispatchStyle.Heading(0f, y, w, DispatchText.T("JBD.UI.SecRail", "Rail and drawer"));
            float cw = Mathf.Min(w, OptionsWidth);
            y = Check(y, cw, DispatchText.T("JBD.Set.ClassicRail", "Classic letter column (every letter stays a vanilla tile; the Dispatch button above it opens the drawer)"), ref s.classicRail, null);
            y = Slider(y, cw, DispatchText.T("JBD.Set.Toast", "Toast time of Normal letters: {0} s", Mathf.RoundToInt(s.toastSeconds)), ref s.toastSeconds, 3f, 60f, 1f);
            y = Slider(y, cw, DispatchText.T("JBD.Set.RailMax", "Rail height at most {0} of the screen", s.railMaxHeight.ToStringPercent()), ref s.railMaxHeight, 0.2f, 0.8f, 0.05f);
            y = Check(y, cw, DispatchText.T("JBD.UI.CloseOnJump", "Drawer closes when a jump goes to another map or the world"), ref s.drawerClosesOnJump, null);
            y = Check(y, cw, DispatchText.T("JBD.UI.CloseOnClick", "Drawer closes on a click outside it (Escape always does)"), ref s.drawerClosesOnClickOutside, null);
            return y + 4f;
        }

        static float FocusOptions(float y, float w, DispatchSettings s)
        {
            y = DispatchStyle.Heading(0f, y, w, DispatchText.T("JBD.UI.SecFocus", "Focus mode"));
            float cw = Mathf.Min(w, OptionsWidth);
            y += DispatchStyle.Paragraph(0f, y, cw, DispatchText.T("JBD.UI.FocusHelp", "While focus is on, Normal letters behave like Low and small messages only count. When it ends you get one calm summary."), DispatchStyle.TextDim, GameFont.Small) + 4f;
            y = Check(y, cw, DispatchText.T("JBD.Set.AutoFocus", "Focus mode switches itself on during a major threat"), ref s.autoFocus, null);
            if (Current.ProgramState == ProgramState.Playing)
            {
                string l = DispatchView.Focus ? DispatchText.T("JBD.Menu.FocusOff", "Focus mode off") : DispatchText.T("JBD.Menu.FocusOn", "Focus mode on");
                float bw = Mathf.Max(160f, DispatchStyle.ButtonWidth(l, GameFont.Small));
                if (DispatchStyle.Button(new Rect(0f, y + 2f, bw, 28f), l, GameFont.Small)) DispatchView.ToggleFocus();
                y += 34f;
            }
            return y + 4f;
        }

        static float SoundOptions(float y, float w, DispatchSettings s)
        {
            y = DispatchStyle.Heading(0f, y, w, DispatchText.T("JBD.UI.SecSound", "Sounds"));
            float cw = Mathf.Min(w, OptionsWidth);
            y = Slider(y, cw, DispatchText.T("JBD.Set.Volume", "Ping volume: {0}", s.masterVolume.ToStringPercent()), ref s.masterVolume, 0f, 1f, 0.05f);
            y = Slider(y, cw, DispatchText.T("JBD.Set.Cooldown", "Ping cooldown per category: {0} s", Mathf.RoundToInt(s.soundCooldown)), ref s.soundCooldown, 0f, 60f, 1f);
            y = Check(y, cw, DispatchText.T("JBD.Set.Dnd", "Do not disturb (no pings below Important)"), ref s.doNotDisturb, null);
            return y + 4f;
        }

        static float ResearchPlaceholder(float y, float w)
        {
            y = DispatchStyle.Heading(0f, y, w, DispatchText.T("JBD.UI.SecResearch", "Research"));
            y += DispatchStyle.Paragraph(0f, y, Mathf.Min(w, 760f), DispatchText.T("JBD.UI.ResearchNone", "Finished research lands in the category Research. Its own options (pop-up, bundles, queue) appear here when the research module is present."), DispatchStyle.TextDim, GameFont.Small);
            return y + 8f;
        }

        // ------------------------------------------------------------------------------------------------------------ compatibility
        static List<(string name, string note)> compat;
        static float Compat(float y, float w)
        {
            y = DispatchStyle.Heading(0f, y, w, DispatchText.T("JBD.UI.SecCompat", "Other mods"));
            if (compat == null)
            {
                compat = new List<(string, string)>();
                void Add(string id, string key, string en) { if (DispatchUi.ModActive(id)) compat.Add((DispatchUi.SourceName(id), DispatchText.T(key, en))); }
                Add("Aruclya.DismissAllLetters", "JBD.UI.CompatDismissAll", "Works. It clears only the letters in the vanilla stack; \"Mark all read\" in Dispatch does the rest.");
                Add("Amro.AutoCloseResearchPopup", "JBD.UI.CompatAutoClose", "Works. It keeps handling the research pop-up; Dispatch files its letter under Research.");
                Add("net.avilmask.rimworld.mod.ResearchWhatever", "JBD.UI.CompatRW", "Works. Its \"started research\" messages are folded; Dispatch's auto-pick stays off.");
                Add("A3I.Mods.VRPQ", "JBD.UI.CompatVRPQ", "Works. Its queue wins; Dispatch's research queue stays hidden.");
                Add("visibleraidpoints.1trickPwnyta", "JBD.UI.CompatVRP", "Works. Raid letters keep their live labels and stay loud.");
                Add("juliusberger00.rimling", "JBD.UI.CompatRimling", "Works. Its research queue is taken over once per colony.");
                Add("arakos.callatrader.acat", "JBD.UI.CompatCAT", "Works. Trader selection letters stay in the lane and are never dismissed for you.");
            }
            if (compat.Count == 0)
                return y + DispatchStyle.Paragraph(0f, y, Mathf.Min(w, 760f), DispatchText.T("JBD.UI.CompatNone", "None of the mods Dispatch knows about are active. Letters and messages of all other mods are sorted through the vanilla funnels anyway."), DispatchStyle.TextDim, GameFont.Small) + 6f;
            foreach (var (name, note) in compat)
            {
                DispatchStyle.Icon(new Rect(0f, y + 3f, 18f, 18f), DispatchCategories.Get("mods")?.Icon, DispatchStyle.TextDim);
                DispatchStyle.Label(new Rect(26f, y, w - 26f, 24f), name, Color.white, GameFont.Small, TextAnchor.MiddleLeft);
                y += 22f;
                y += DispatchStyle.Paragraph(26f, y, Mathf.Min(w, 760f) - 26f, note, DispatchStyle.TextDim, GameFont.Small) + 6f;
            }
            return y;
        }

        static float TestButton(float y, float w)
        {
            y += 8f;
            DispatchStyle.Box(new Rect(0f, y, w, 1f), DispatchStyle.Line);
            y += 10f;
            string l = DispatchText.T("JBD.Set.Test", "Send test notifications");
            float bw = Mathf.Max(220f, DispatchStyle.ButtonWidth(l, GameFont.Small));
            if (Current.ProgramState == ProgramState.Playing)
            {
                if (DispatchStyle.Button(new Rect(0f, y, bw, 30f), l, GameFont.Small)) SendTests();
                DispatchStyle.Label(new Rect(bw + 12f, y, w - bw - 12f, 30f), DispatchText.T("JBD.UI.TestHint", "One per tier, plus a burst of messages to fold."), DispatchStyle.TextFaint, GameFont.Small, TextAnchor.MiddleLeft);
            }
            else DispatchStyle.Label(new Rect(0f, y, w, 30f), DispatchText.T("JBD.UI.TestInGame", "Test notifications work in a running game."), DispatchStyle.TextFaint, GameFont.Small, TextAnchor.MiddleLeft);
            return y + 36f;
        }

        // ------------------------------------------------------------------------------------------------------------ controls
        static void Changed(bool reclassify)
        {
            DispatchSettings.MarkDirty();
            if (reclassify && Current.Game != null) DispatchStore.Reclassify(null);
        }

        static float Check(float y, float w, string label, ref bool value, string tip)
        {
            bool old = value;
            var r = new Rect(0f, y, w, 28f);
            if (Mouse.IsOver(r)) DispatchStyle.Rounded(r, DispatchStyle.RowHover, 4f);
            Widgets.CheckboxLabeled(new Rect(4f, y + 2f, w - 8f, 24f), label, ref value);
            if (tip != null && Mouse.IsOver(r)) TooltipHandler.TipRegion(r, tip);
            if (old != value) Changed(false);
            return y + 30f;
        }

        static float Slider(float y, float w, string label, ref float value, float min, float max, float step)
        {
            float lw = Mathf.Floor(w * 0.56f);
            DispatchStyle.Label(new Rect(4f, y, lw - 4f, 28f), DispatchStyle.Fit(label, lw - 8f, GameFont.Small), Color.white, GameFont.Small, TextAnchor.MiddleLeft);
            float old = value;
            value = Widgets.HorizontalSlider(new Rect(lw + 8f, y + 8f, w - lw - 12f, 16f), value, min, max, roundTo: step);
            if (Math.Abs(old - value) > 0.0001f) Changed(false);
            return y + 30f;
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
