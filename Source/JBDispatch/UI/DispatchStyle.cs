// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace JBDispatch
{
    /// <summary>
    /// Look of Dispatch's UI (rail, hover card, drawer, history, settings): tier colours close to vanilla's letter colours, the icons of
    /// Common/Textures/JBDispatch, rounded shapes from pill.png (9-slice) and small drawing helpers that always restore the GUI state.
    /// Every member allocates nothing per call except where noted.
    /// </summary>
    public static class DispatchStyle
    {
        // ------------------------------------------------------------------------------------------------------------ colours
        /// <summary>Critical: vanilla ThreatBig red, a little brighter for small marks.</summary>
        public static readonly Color Critical = new Color(0.90f, 0.38f, 0.35f);
        /// <summary>Important: between vanilla ThreatSmall orange and NegativeEvent yellow.</summary>
        public static readonly Color Important = new Color(0.93f, 0.68f, 0.33f);
        /// <summary>Normal: vanilla NeutralEvent grey-white.</summary>
        public static readonly Color Normal = new Color(0.80f, 0.81f, 0.85f);
        /// <summary>Low: a quiet grey.</summary>
        public static readonly Color Low = new Color(0.53f, 0.54f, 0.58f);
        /// <summary>Muted: darker grey.</summary>
        public static readonly Color Muted = new Color(0.38f, 0.38f, 0.41f);
        /// <summary>Secondary text.</summary>
        public static readonly Color TextDim = new Color(0.68f, 0.69f, 0.72f);
        /// <summary>Tertiary text (hints, times).</summary>
        public static readonly Color TextFaint = new Color(0.60f, 0.61f, 0.65f);
        /// <summary>Thin separator lines.</summary>
        public static readonly Color Line = new Color(1f, 1f, 1f, 0.10f);
        /// <summary>Pill background on the map.</summary>
        public static readonly Color PillBg = new Color(0.09f, 0.10f, 0.11f, 0.82f);
        /// <summary>Pill background under the mouse.</summary>
        public static readonly Color PillBgHover = new Color(0.20f, 0.21f, 0.23f, 0.92f);
        /// <summary>The tray behind the pills (about 35 % opacity, contract 4.1).</summary>
        public static readonly Color Tray = new Color(0f, 0f, 0f, 0.35f);
        /// <summary>Row highlight in lists.</summary>
        public static readonly Color RowHover = new Color(1f, 1f, 1f, 0.06f);
        /// <summary>Selected row in lists.</summary>
        public static readonly Color RowSelected = new Color(1f, 1f, 1f, 0.11f);

        /// <summary>The accent colour of a tier.</summary>
        public static Color TierColor(DispatchTier t)
        {
            switch (t)
            {
                case DispatchTier.Critical: return Critical;
                case DispatchTier.Important: return Important;
                case DispatchTier.Normal: return Normal;
                case DispatchTier.Low: return Low;
                default: return Muted;
            }
        }

        /// <summary>Text colour that reads well on a badge of <paramref name="t"/>'s colour.</summary>
        public static Color TierInk(DispatchTier t)
            => t == DispatchTier.Critical || t == DispatchTier.Low || t == DispatchTier.Muted ? Color.white : new Color(0.10f, 0.10f, 0.11f);

        /// <summary>The host's accent (framework theme or the standalone's blue), with a fallback.</summary>
        public static Color Accent
        {
            get { try { return DispatchEngine.Host?.Accent ?? Important; } catch { return Important; } }
        }

        // ------------------------------------------------------------------------------------------------------------ textures
        static readonly Dictionary<string, Texture2D> tex = new Dictionary<string, Texture2D>();
        /// <summary>A texture under JBDispatch/UI/ (cached; null when missing, never an error).</summary>
        public static Texture2D Ui(string name)
        {
            if (tex.TryGetValue(name, out var t)) return t;
            try { t = ContentFinder<Texture2D>.Get("JBDispatch/UI/" + name, false); } catch { t = null; }
            tex[name] = t;
            return t;
        }

        internal static Texture2D Pill => Ui("pill");
        internal static Texture2D Badge => Ui("badge");
        internal static Texture2D Glow => Ui("glow");
        internal static Texture2D Gear => Ui("gear");
        internal static Texture2D Bell => Ui("bell");
        internal static Texture2D Pin => Ui("pin");
        internal static Texture2D Jump => Ui("jump");
        internal static Texture2D Snooze => Ui("snooze");
        internal static Texture2D Close => Ui("close");
        internal static Texture2D Expand => Ui("expand");
        internal static Texture2D Collapse => Ui("collapse");
        internal static Texture2D Focus => Ui("focus");
        internal static Texture2D Logo => Ui("dispatch");
        static Texture2D lockTex; static bool lockTried;
        /// <summary>Vanilla's small lock (UI/Overlays/Locked), or null.</summary>
        internal static Texture2D Lock
        {
            get
            {
                if (!lockTried) { lockTried = true; try { lockTex = ContentFinder<Texture2D>.Get("UI/Overlays/Locked", false) ?? ContentFinder<Texture2D>.Get("UI/Overlays/LockedMonochrome", false); } catch { lockTex = null; } }
                return lockTex;
            }
        }

        // ------------------------------------------------------------------------------------------------------------ shapes
        /// <summary>
        /// A rounded rectangle tinted <paramref name="c"/> (9-slice of pill.png, corner radius at most <paramref name="radius"/>). Repaint
        /// only.
        /// </summary>
        public static void Rounded(Rect r, Color c, float radius)
        {
            if (Event.current.type != EventType.Repaint || r.width <= 0f || r.height <= 0f) return;
            var t = Pill;
            var old = GUI.color;
            GUI.color = c;
            if (t == null) { GUI.DrawTexture(r, BaseContent.WhiteTex); GUI.color = old; return; }
            float k = Mathf.Min(radius, Mathf.Min(r.height, r.width) / 2f);
            float x0 = r.x, x1 = r.x + k, x2 = r.xMax - k, y0 = r.y, y1 = r.y + k, y2 = r.yMax - k;
            float mw = Mathf.Max(0f, x2 - x1), mh = Mathf.Max(0f, y2 - y1);
            // texture: 64x32, corner 16 px = 0.25 u / 0.5 v
            Part(new Rect(x0, y0, k, k), 0f, 0.5f, 0.25f, 0.5f, t);
            Part(new Rect(x1, y0, mw, k), 0.25f, 0.5f, 0.5f, 0.5f, t);
            Part(new Rect(x2, y0, k, k), 0.75f, 0.5f, 0.25f, 0.5f, t);
            if (mh > 0f)
            {
                Part(new Rect(x0, y1, k, mh), 0f, 0.49f, 0.25f, 0.02f, t);
                Part(new Rect(x1, y1, mw, mh), 0.25f, 0.49f, 0.5f, 0.02f, t);
                Part(new Rect(x2, y1, k, mh), 0.75f, 0.49f, 0.25f, 0.02f, t);
            }
            Part(new Rect(x0, y2, k, k), 0f, 0f, 0.25f, 0.5f, t);
            Part(new Rect(x1, y2, mw, k), 0.25f, 0f, 0.5f, 0.5f, t);
            Part(new Rect(x2, y2, k, k), 0.75f, 0f, 0.25f, 0.5f, t);
            GUI.color = old;
        }

        static void Part(Rect r, float u, float v, float w, float h, Texture2D t)
        {
            if (r.width <= 0f || r.height <= 0f) return;
            GUI.DrawTextureWithTexCoords(r, t, new Rect(u, v, w, h));
        }

        /// <summary>A solid box (repaint only).</summary>
        public static void Box(Rect r, Color c)
        {
            if (Event.current.type != EventType.Repaint) return;
            var old = GUI.color; GUI.color = c; GUI.DrawTexture(r, BaseContent.WhiteTex); GUI.color = old;
        }

        /// <summary>A texture tinted <paramref name="c"/> (repaint only; nothing when the texture is missing).</summary>
        public static void Icon(Rect r, Texture2D t, Color c)
        {
            if (t == null || Event.current.type != EventType.Repaint) return;
            var old = GUI.color; GUI.color = c; GUI.DrawTexture(r, t); GUI.color = old;
        }

        /// <summary>A soft glow behind <paramref name="r"/> (glow.png), <paramref name="spread"/> pixels outside it.</summary>
        public static void GlowAround(Rect r, Color c, float spread)
        {
            var t = Glow;
            if (t == null || Event.current.type != EventType.Repaint) return;
            var old = GUI.color; GUI.color = c;
            GUI.DrawTexture(r.ExpandedBy(spread), t);
            GUI.color = old;
        }

        // ------------------------------------------------------------------------------------------------------------ text
        /// <summary>A label in colour, font and anchor (restores the GUI state).</summary>
        public static void Label(Rect r, string s, Color c, GameFont font, TextAnchor anchor)
        {
            var of = Text.Font; var oa = Text.Anchor; var oc = GUI.color; bool ow = Text.WordWrap;
            Text.Font = font; Text.Anchor = anchor; GUI.color = c; Text.WordWrap = false;
            Widgets.Label(r, s);
            Text.Font = of; Text.Anchor = oa; GUI.color = oc; Text.WordWrap = ow;
        }

        /// <summary>A wrapped paragraph; returns its height.</summary>
        public static float Paragraph(float x, float y, float w, string s, Color c, GameFont font)
        {
            var of = Text.Font; var oc = GUI.color;
            Text.Font = font;
            float h = Text.CalcHeight(s, w);
            GUI.color = c;
            Widgets.Label(new Rect(x, y, w, h), s);
            Text.Font = of; GUI.color = oc;
            return h;
        }

        /// <summary>"Bold" for unread titles: the label with a 1 px shadow and full white (RimWorld's fonts have no bold face).</summary>
        public static void Strong(Rect r, string s, Color c, GameFont font, TextAnchor anchor)
        {
            if (Event.current.type == EventType.Repaint)
                Label(new Rect(r.x + 1f, r.y + 1f, r.width, r.height), s, new Color(0f, 0f, 0f, 0.55f), font, anchor);
            Label(r, s, c, font, anchor);
        }

        static readonly string[] counts = BuildCounts();
        static string[] BuildCounts()
        {
            var a = new string[101];
            for (int i = 0; i < 100; i++) a[i] = i.ToString();
            a[100] = "99+";
            return a;
        }

        /// <summary>A badge number without allocating ("99+" above 99).</summary>
        public static string Count(int n) => n < 0 ? "0" : n > 99 ? counts[100] : counts[n];

        /// <summary>Text truncated to <paramref name="w"/> in <paramref name="font"/> (vanilla's cache).</summary>
        public static string Fit(string s, float w, GameFont font)
        {
            var of = Text.Font; Text.Font = font;
            string r = (s ?? "").Truncate(w);
            Text.Font = of;
            return r;
        }

        // ------------------------------------------------------------------------------------------------------------ controls
        /// <summary>
        /// A small icon button: icon tinted <paramref name="c"/> (brighter under the mouse), soft round highlight behind it on hover, tooltip.
        /// </summary>
        public static bool IconButton(Rect r, Texture2D t, Color c, string tip)
        {
            bool over = Mouse.IsOver(r);
            if (over) Rounded(r.ExpandedBy(2f), new Color(1f, 1f, 1f, 0.10f), 6f);
            Icon(r.ContractedBy(r.width > 20f ? 3f : 1f), t, over ? Color.white : c);
            if (over && tip != null) TooltipHandler.TipRegion(r, tip);
            if (Widgets.ButtonInvisible(r)) { SoundDefOf.Click.PlayOneShotOnCamera(); return true; }
            return false;
        }

        /// <summary>
        /// A chip: rounded, filled with the accent when <paramref name="on"/>, optional icon and text. Returns true on a left click.
        /// </summary>
        public static bool Chip(Rect r, Texture2D icon, string text, bool on, string tip)
        {
            bool over = Mouse.IsOver(r);
            var acc = Accent;
            if (on)
            {
                Rounded(r, new Color(acc.r, acc.g, acc.b, 0.85f), r.height / 2f);
                Rounded(r.ContractedBy(1f), new Color(acc.r * 0.32f, acc.g * 0.32f, acc.b * 0.32f, 0.95f), r.height / 2f - 1f);
            }
            else Rounded(r, over ? new Color(1f, 1f, 1f, 0.13f) : new Color(1f, 1f, 1f, 0.06f), r.height / 2f);
            float x = r.x + 8f;
            if (icon != null)
            {
                Icon(new Rect(x, r.y + (r.height - 16f) / 2f, 16f, 16f), icon, on || over ? Color.white : TextDim);
                x += 19f;
            }
            if (!string.IsNullOrEmpty(text))
                Label(new Rect(x, r.y, r.xMax - x - 6f, r.height), text, on ? Color.white : over ? Color.white : TextDim, GameFont.Small, TextAnchor.MiddleLeft);
            if (over && tip != null) TooltipHandler.TipRegion(r, tip);
            if (Widgets.ButtonInvisible(r)) { SoundDefOf.Click.PlayOneShotOnCamera(); return true; }
            return false;
        }

        /// <summary>Width a chip needs for its icon and text.</summary>
        public static float ChipWidth(Texture2D icon, string text)
        {
            var of = Text.Font; Text.Font = GameFont.Small;
            float w = 16f + (icon != null ? 19f : 0f) + (string.IsNullOrEmpty(text) ? -4f : Text.CalcSize(text).x);
            Text.Font = of;
            return Mathf.Ceil(w + 6f);
        }

        /// <summary>A text button in vanilla style with a fixed font (restores the font).</summary>
        public static bool Button(Rect r, string text, GameFont font)
        {
            var of = Text.Font; Text.Font = font;
            bool b = Widgets.ButtonText(r, text);
            Text.Font = of;
            return b;
        }

        /// <summary>Width a vanilla text button needs.</summary>
        public static float ButtonWidth(string text, GameFont font)
        {
            var of = Text.Font; Text.Font = font;
            float w = Text.CalcSize(text).x + 20f;
            Text.Font = of;
            return Mathf.Ceil(w);
        }

        /// <summary>A section heading with a thin line under it; returns the new y.</summary>
        public static float Heading(float x, float y, float w, string text)
        {
            y += 8f;
            Label(new Rect(x, y, w, 30f), text, Color.white, GameFont.Medium, TextAnchor.MiddleLeft);
            Box(new Rect(x, y + 31f, w, 1f), Line);
            return y + 38f;
        }

        /// <summary>A small tier dot.</summary>
        public static void Dot(Rect r, DispatchTier t)
        {
            var b = Badge;
            if (b == null) { Box(r, TierColor(t)); return; }
            Icon(r, b, TierColor(t));
        }
    }
}
