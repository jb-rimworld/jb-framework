// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace JBDispatch
{
    /// <summary>Shared pieces of the drawer, the history window and the hover card: item texts, tier menu, the bell.</summary>
    public static class DispatchUi
    {
        /// <summary>"3 h ago · Hearth &amp; Harbor · x14" for an item (allocates; call it for visible rows only).</summary>
        public static string Meta(DispatchItem it)
        {
            if (it == null) return "";
            string s = DispatchText.Ago(it.Tick);
            if (!string.IsNullOrEmpty(it.SourceName) && it.Source != DispatchClassifier.Vanilla && it.Source != null) s += "  ·  " + it.SourceName;
            if (it.Count > 1) s += "  ·  x" + it.Count;
            return s;
        }

        /// <summary>A readable name for an item's kind: "\"Guest wants a refund\" and similar" (the kind is the unit of tier rules).</summary>
        public static string KindLabel(DispatchItem it)
        {
            if (it == null) return "";
            return DispatchText.T("JBD.UI.KindLike", "\"{0}\" and similar", it.Label.Truncate(260f));
        }

        /// <summary>Parts of a kind key "category/def/source[/kind]".</summary>
        public static (string cat, string def, string source, string kind) KindParts(string kindKey)
        {
            if (string.IsNullOrEmpty(kindKey)) return (null, null, null, null);
            var p = kindKey.Split('/');
            return (p.Length > 0 ? p[0] : null, p.Length > 1 ? Pretty(p[1]) : null, p.Length > 2 ? p[2] : null, p.Length > 3 ? Pretty(string.Join("/", p, 3, p.Length - 3)) : null);
        }

        /// <summary>"ThreatSmall" → "Threat small", "rail" stays.</summary>
        public static string Pretty(string def)
        {
            if (string.IsNullOrEmpty(def)) return def;
            var sb = new System.Text.StringBuilder(def.Length + 4);
            for (int i = 0; i < def.Length; i++)
            {
                char c = def[i];
                if (c == '_' || c == '.') { sb.Append(' '); continue; }
                if (i > 0 && char.IsUpper(c) && char.IsLower(def[i - 1])) { sb.Append(' '); sb.Append(char.ToLowerInvariant(c)); continue; }
                sb.Append(c);
            }
            return sb.ToString();
        }

        internal static readonly Dictionary<string, string> modNames = new Dictionary<string, string>();
        /// <summary>Display name of a source packageId ("vanilla" → "RimWorld").</summary>
        public static string SourceName(string packageId)
        {
            if (string.IsNullOrEmpty(packageId) || packageId == DispatchClassifier.Vanilla) return "RimWorld";
            if (packageId == "unknown") return DispatchText.T("JBD.Source.Unknown", "unknown");
            if (modNames.TryGetValue(packageId, out var n)) return n;
            try { n = ModLister.GetActiveModWithIdentifier(packageId, true)?.Name; } catch { n = null; }
            n = string.IsNullOrEmpty(n) ? packageId : n;
            modNames[packageId] = n;
            return n;
        }

        /// <summary>Is a mod active (with or without the Steam suffix)?</summary>
        public static bool ModActive(string packageId)
        {
            try { return ModLister.GetActiveModWithIdentifier(packageId, true) != null; } catch { return false; }
        }

        /// <summary>
        /// The bell: cycles the tier of the item's kind (Important → Normal → Low → Muted, floors respected) and shows the undo toast.
        /// </summary>
        public static void Bell(DispatchItem it)
        {
            if (it == null) return;
            var before = it.Tier;
            var now = DispatchView.CycleTier(it);
            if (now == before && it.Floor <= DispatchTier.Important)
                DispatchUndo.Show(DispatchText.T("JBD.UI.Undo.Floor", "{0} stays at least Important. It can cost you a colonist.", KindLabel(it)), false);
            else
                DispatchUndo.Show(DispatchText.T("JBD.UI.Undo.Tier", "{0}: now {1}.", KindLabel(it), DispatchText.Tier(now)), true);
        }

        /// <summary>Tooltip of the bell.</summary>
        public static string BellTip(DispatchItem it)
            => DispatchText.T("JBD.UI.BellTip", "How loud is this kind? Now: {0}.\nClick: Important → Normal → Low → Muted.", DispatchText.Tier(it.Tier))
               + (it.Floor <= DispatchTier.Important ? "\n" + DispatchText.T("JBD.UI.BellFloor", "Never quieter than Important: it can cost you a colonist.") : "");

        /// <summary>A float menu to set the tier of an item's kind directly (history window).</summary>
        public static void TierMenu(DispatchItem it)
        {
            if (it == null) return;
            var opts = new List<FloatMenuOption>();
            foreach (DispatchTier t in Enum.GetValues(typeof(DispatchTier)))
            {
                var tier = t;
                bool allowed = tier <= it.Floor;
                string label = DispatchText.Tier(tier) + (tier == it.Tier ? "  ✓" : "");
                opts.Add(allowed
                    ? new FloatMenuOption(label, () =>
                    {
                        var now = DispatchView.SetKindTier(it, tier);
                        DispatchUndo.Show(DispatchText.T("JBD.UI.Undo.Tier", "{0}: now {1}.", KindLabel(it), DispatchText.Tier(now)), true);
                    }, DispatchStyle.Badge, DispatchStyle.TierColor(tier))
                    : new FloatMenuOption(label + " " + DispatchText.T("JBD.Set.Locked", "(min.)"), null));
            }
            if (DispatchSettings.Current.kinds.ContainsKey(it.KindKey ?? ""))
                opts.Add(new FloatMenuOption(DispatchText.T("JBD.UI.ResetKind", "Back to the category's rule"), () => DispatchView.ResetKindTier(it.KindKey)));
            Find.WindowStack.Add(new FloatMenu(opts));
        }

        /// <summary>Opens an item: a letter with its vanilla dialog (choices work), else the message box. Returns nothing.</summary>
        public static void Open(DispatchItem it) { if (it != null) DispatchView.OpenLetter(it); }

        /// <summary>Does the item wait for an answer (a choice letter that is not a plain one)?</summary>
        public static bool NeedsAnswer(DispatchItem it)
        {
            if (it?.Letter is ChoiceLetter cl && !it.Plain)
            {
                try { return !cl.ArchivedOnly && Find.LetterStack.LettersListForReading.Contains(cl); } catch { return false; }
            }
            return false;
        }

        /// <summary>The label of the open button of an item ("Answer…" for choice letters, "Open letter", "Show all").</summary>
        public static string OpenLabel(DispatchItem it)
        {
            if (NeedsAnswer(it)) return DispatchText.T("JBD.UI.Answer", "Answer…");
            if (it?.Letter != null) return DispatchText.T("JBD.UI.OpenLetter", "Open letter");
            return DispatchText.T("JBD.UI.Open", "Open");
        }

        /// <summary>Jump to the item; closes <paramref name="w"/> when the view switched map or world and the setting says so.</summary>
        public static void Jump(DispatchItem it, Window w)
        {
            if (it == null) return;
            bool switched = DispatchView.Jump(it);
            if (switched && w != null && DispatchSettings.Current.drawerClosesOnJump) w.Close(false);
        }

        /// <summary>
        /// The prefix every entry of a bundle shares, up to and including its last ": " ("Research finished: "), or "" when they share
        /// none. Inside an expanded bundle the rows show only what follows it, so names stop truncating.
        /// </summary>
        public static string CommonPrefix(List<DispatchChild> children)
        {
            if (children == null || children.Count < 2) return "";
            string first = children[0].Label ?? "";
            int len = first.Length;
            for (int i = 1; i < children.Count && len > 0; i++)
            {
                string l = children[i].Label ?? "";
                int n = Math.Min(len, l.Length), k = 0;
                while (k < n && l[k] == first[k]) k++;
                len = k;
            }
            int cut = first.LastIndexOf(": ", Math.Max(0, len - 1), StringComparison.Ordinal);
            if (len < 2 || cut < 0 || cut + 2 > len) return "";
            return first.Substring(0, cut + 2);
        }

        /// <summary>The label of a bundle entry without the bundle's common prefix (never empty).</summary>
        public static string ChildLabel(DispatchChild c, string prefix)
        {
            string l = c?.Label ?? "";
            if (!string.IsNullOrEmpty(prefix) && l.Length > prefix.Length && l.StartsWith(prefix, StringComparison.Ordinal)) return l.Substring(prefix.Length);
            return l;
        }

        /// <summary>Does any entry of the bundle carry another time than the item's header ("just now" everywhere = no time column)?</summary>
        public static bool ChildTimesDiffer(DispatchItem it)
        {
            if (it?.Children == null) return false;
            string head = DispatchText.Ago(it.Tick);
            foreach (var c in it.Children) if (DispatchText.Ago(c.Tick) != head) return true;
            return false;
        }

        /// <summary>Plain-text body of an item for the expanded card (letters: their text; bundles: their entries elsewhere).</summary>
        public static string Body(DispatchItem it)
        {
            if (it == null) return "";
            string t;
            try { t = it.Text; } catch { t = ""; }
            if (string.IsNullOrEmpty(t) || t == it.Label) return "";
            return t.StripTags();
        }
    }

    /// <summary>The undo toast after a tier change ("Hearth &amp; Harbor: now Low. [Undo]"), shared by drawer and history (6 s).</summary>
    public static class DispatchUndo
    {
        static string text;
        static bool canUndo;
        static float until;
        /// <summary>Seconds the toast stays.</summary>
        public const float Seconds = 6f;

        /// <summary>Shows a toast with an undo button.</summary>
        public static void Show(string message) => Show(message, true);

        /// <summary>Shows a toast; <paramref name="undo"/> = with the undo button.</summary>
        public static void Show(string message, bool undo)
        {
            text = message; canUndo = undo && DispatchView.CanUndoTier; until = Time.realtimeSinceStartup + Seconds;
            if (DispatchDrawer.IsShown || Find.WindowStack.IsOpen<DispatchHistoryWindow>()) return;
            // no window to carry it: a vanilla message (silent)
            try { Messages.Message(message, MessageTypeDefOf.SilentInput, false); } catch { }
            text = null;
        }

        /// <summary>Hides the toast at once.</summary>
        public static void Hide() { text = null; }

        /// <summary>A toast is showing.</summary>
        public static bool Active => text != null && Time.realtimeSinceStartup < until;

        /// <summary>Draws the toast into <paramref name="r"/> (call it only when <see cref="Active"/>).</summary>
        public static void Draw(Rect r)
        {
            if (!Active) return;
            float left = until - Time.realtimeSinceStartup;
            float a = Mathf.Clamp01(left / 0.4f);
            DispatchStyle.Rounded(r, new Color(0.06f, 0.06f, 0.07f, 0.94f * a), 6f);
            var acc = DispatchStyle.Accent;
            DispatchStyle.Box(new Rect(r.x + 6f, r.yMax - 3f, (r.width - 12f) * Mathf.Clamp01(left / Seconds), 2f), new Color(acc.r, acc.g, acc.b, 0.8f * a));
            float bw = 0f;
            if (canUndo)
            {
                string u = DispatchText.T("JBD.UI.Undo", "Undo");
                bw = DispatchStyle.ButtonWidth(u, GameFont.Small);
                if (DispatchStyle.Button(new Rect(r.xMax - bw - 6f, r.y + (r.height - 26f) / 2f, bw, 26f), u, GameFont.Small))
                {
                    DispatchView.UndoTierChange();
                    SoundDefOf.Click.PlayOneShotOnCamera();
                    text = DispatchText.T("JBD.UI.Undone", "Undone."); canUndo = false; until = Time.realtimeSinceStartup + 1.5f;
                }
                bw += 10f;
            }
            var tr = new Rect(r.x + 10f, r.y, r.width - 20f - bw, r.height);
            var of = Text.Font; Text.Font = GameFont.Small;
            bool fits = Text.CalcSize(text).x <= tr.width;
            Text.Font = of;
            if (fits) DispatchStyle.Label(tr, text, new Color(1f, 1f, 1f, a), GameFont.Small, TextAnchor.MiddleLeft);
            else
            {
                // two lines in the small font, so a long kind name is never cut
                var of2 = Text.Font; var oa = Text.Anchor; var oc = GUI.color;
                Text.Font = GameFont.Tiny; Text.Anchor = TextAnchor.MiddleLeft; GUI.color = new Color(1f, 1f, 1f, a);
                Widgets.Label(tr, text);
                Text.Font = of2; Text.Anchor = oa; GUI.color = oc;
            }
        }
    }
}
