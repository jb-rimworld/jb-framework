// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using RimWorld;
using Verse;

namespace JBDispatch
{
    /// <summary>
    /// Per-save state outside the .rws (contract 2): Config/JBDispatch/&lt;worldKey&gt;.xml, worldKey = the world's persistentRandomValue plus
    /// a hash of its seed. Holds per-item metadata (category, kind, source, tier, read, docked, dismissed) by Letter.ID / Message.ID,
    /// synthetic items (max 300, oldest dropped), snoozes and free sections for other parts (the research queue and the "Rimling queue
    /// imported" flag). Written after every game save (also autosave) and on quit to the menu; read after load. Unknown or stale ids are
    /// ignored. Plain XmlDocument (never the game's Scribe, which may be busy saving the game at that moment).
    /// </summary>
    public static class DispatchSidecar
    {
        /// <summary>File format version.</summary>
        public const int Version = 1;
        /// <summary>Synthetic items kept at most.</summary>
        public const int MaxSynthetic = 300;
        /// <summary>Folder under Config.</summary>
        public const string FolderName = "JBDispatch";

        /// <summary>Free values of other engine parts (research: "research.queue" = defNames, "research.rimlingImported" = "1").</summary>
        public static readonly Dictionary<string, string> Extra = new Dictionary<string, string>();
        /// <summary>Times the file was written this session (tests, diagnosis).</summary>
        public static int Writes { get; private set; }
        /// <summary>Times the file was read this session.</summary>
        public static int Reads { get; private set; }
        /// <summary>Path of the last file written or read.</summary>
        public static string LastPath { get; private set; }

        /// <summary>The key of the running world, or null without a world.</summary>
        public static string WorldKey()
        {
            var info = Find.World?.info;
            if (info == null) return null;
            uint h = unchecked((uint)GenText.StableStringHash(info.seedString ?? ""));
            return info.persistentRandomValue.ToString(CultureInfo.InvariantCulture).Replace("-", "n") + "_" + h.ToString("x8");
        }

        /// <summary>Path of the running world's file, or null.</summary>
        public static string PathFor(string worldKey) => worldKey == null ? null : Path.Combine(Path.Combine(GenFilePaths.ConfigFolderPath, FolderName), worldKey + ".xml");

        // ================================================================================================================ write
        /// <summary>Writes the running game's state (no-op without a game or before the state was built for it).</summary>
        public static void Write()
        {
            if (Current.Game == null) return;
            string path = PathFor(WorldKey());
            if (path == null) return;
            DispatchStore.EnsureGame();
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var doc = new XmlDocument();
            var root = doc.CreateElement("JBDispatchState");
            root.SetAttribute("version", Version.ToString(CultureInfo.InvariantCulture));
            root.SetAttribute("tick", DispatchStore.Now.ToString(CultureInfo.InvariantCulture));
            doc.AppendChild(root);
            var itemsNode = doc.CreateElement("items");
            root.AppendChild(itemsNode);
            var all = DispatchStore.All;
            var synthetic = all.Where(i => i.Kind == DispatchItemKind.Synthetic && !i.Dismissed).ToList();
            var keepSynthetic = new HashSet<DispatchItem>(synthetic.Skip(Math.Max(0, synthetic.Count - MaxSynthetic)));
            foreach (var it in all)
            {
                if (it.Kind == DispatchItemKind.Synthetic && !keepSynthetic.Contains(it) && !it.Dismissed) continue;
                var e = doc.CreateElement("i");
                switch (it.Kind)
                {
                    case DispatchItemKind.Letter: e.SetAttribute("k", "L"); e.SetAttribute("id", Str(it.LetterId)); break;
                    case DispatchItemKind.Message: e.SetAttribute("k", "M"); e.SetAttribute("id", Str(it.MessageId)); break;
                    default:
                        if (it.Dismissed) continue;
                        e.SetAttribute("k", "S"); e.SetAttribute("sid", it.SyntheticId ?? "");
                        e.SetAttribute("tick", Str(it.Tick));
                        e.SetAttribute("label", it.label ?? "");
                        if (!string.IsNullOrEmpty(it.text) && it.text != it.label) e.SetAttribute("text", it.text);
                        if (it.BundleKey != null) e.SetAttribute("bundle", it.BundleKey);
                        if (it.pinnedSynthetic) e.SetAttribute("pin", "1");
                        if (it.Children != null)
                            foreach (var ch in it.Children)
                            {
                                var ce = doc.CreateElement("ch");
                                ce.SetAttribute("tick", Str(ch.Tick)); ce.SetAttribute("label", ch.Label ?? "");
                                if (!string.IsNullOrEmpty(ch.Text)) ce.SetAttribute("text", ch.Text);
                                e.AppendChild(ce);
                            }
                        break;
                }
                e.SetAttribute("c", it.Category ?? "other");
                e.SetAttribute("kind", it.KindKey ?? "");
                e.SetAttribute("src", it.Source ?? "");
                if (!string.IsNullOrEmpty(it.SourceName)) e.SetAttribute("srcName", it.SourceName);
                e.SetAttribute("t", Str((int)it.BaseTier));
                e.SetAttribute("f", Str((int)it.Floor));
                if (it.Read) e.SetAttribute("r", "1");
                if (it.Docked) e.SetAttribute("d", "1");
                if (it.Dismissed) e.SetAttribute("x", "1");
                if (it.Plain) e.SetAttribute("p", "1");
                itemsNode.AppendChild(e);
            }
            foreach (var kv in DispatchStore.Snoozes)
            {
                if (kv.Value < 0) continue;   // "this session" is not kept
                var e = doc.CreateElement("snooze");
                e.SetAttribute("c", kv.Key); e.SetAttribute("until", Str(kv.Value));
                root.AppendChild(e);
            }
            foreach (var kv in Extra)
            {
                var e = doc.CreateElement("extra");
                e.SetAttribute("key", kv.Key); e.SetAttribute("value", kv.Value ?? "");
                root.AppendChild(e);
            }
            string tmp = path + ".tmp";
            var ws = new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false) };
            using (var w = XmlWriter.Create(tmp, ws)) doc.Save(w);
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
            Writes++;
            LastPath = path;
        }

        static string Str(int v) => v.ToString(CultureInfo.InvariantCulture);
        static int Int(XmlElement e, string a, int fallback) => int.TryParse(e.GetAttribute(a), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : fallback;

        // ================================================================================================================ read
        sealed class Meta
        {
            public string Category, KindKey, Source, SourceName; public int BaseTier, Floor; public bool Read, Docked, Dismissed, Plain;
        }

        static Meta ReadMeta(XmlElement e) => new Meta
        {
            Category = e.GetAttribute("c"), KindKey = e.GetAttribute("kind"), Source = e.GetAttribute("src"), SourceName = e.GetAttribute("srcName"),
            BaseTier = Int(e, "t", 2), Floor = Int(e, "f", 4), Read = e.GetAttribute("r") == "1", Docked = e.GetAttribute("d") == "1",
            Dismissed = e.GetAttribute("x") == "1", Plain = e.GetAttribute("p") == "1",
        };

        static DispatchClass ClassOf(Meta m)
        {
            var c = new DispatchClass
            {
                Category = DispatchCategories.GetOrOther(m.Category).Key, KindKey = m.KindKey, Source = m.Source, SourceName = m.SourceName,
                BaseTier = (DispatchTier)Math.Max(0, Math.Min(4, m.BaseTier)), Floor = (DispatchTier)Math.Max(0, Math.Min(4, m.Floor)), Step = "sidecar",
            };
            c.Tier = DispatchClassifier.Effective(c.Category, c.KindKey, c.BaseTier, c.Floor, false);
            return c;
        }

        /// <summary>
        /// Rebuilds the store for the running game (contract 2 "Rebuild on load"): items from the LetterStack (unread, still in the stack),
        /// from the Archive (letters and historical messages: read unless still in the stack or flagged) and from the sidecar. Never walks
        /// the call stack. Letters of a quiet tier that are still in the stack toast again briefly and then dock.
        /// </summary>
        internal static void Restore()
        {
            var letters = new Dictionary<int, Meta>();
            var messages = new Dictionary<int, Meta>();
            var synth = new List<XmlElement>();
            Extra.Clear();
            string path = PathFor(WorldKey());
            if (path != null && File.Exists(path))
            {
                try
                {
                    var doc = new XmlDocument();
                    doc.Load(path);
                    var root = doc.DocumentElement;
                    foreach (XmlNode n in root.ChildNodes)
                    {
                        if (!(n is XmlElement e)) continue;
                        if (e.Name == "items")
                            foreach (XmlNode cn in e.ChildNodes)
                            {
                                if (!(cn is XmlElement ie)) continue;
                                string k = ie.GetAttribute("k");
                                if (k == "L") letters[Int(ie, "id", 0)] = ReadMeta(ie);
                                else if (k == "M") messages[Int(ie, "id", 0)] = ReadMeta(ie);
                                else if (k == "S") synth.Add(ie);
                            }
                        else if (e.Name == "snooze") DispatchStore.RestoreSnooze(e.GetAttribute("c"), Int(e, "until", 0));
                        else if (e.Name == "extra") Extra[e.GetAttribute("key")] = e.GetAttribute("value");
                    }
                    Reads++;
                    LastPath = path;
                }
                catch (Exception ex) { DispatchEngine.Warn("Sidecar " + path + " could not be read (" + ex.Message + "); starting fresh."); }
            }

            var stack = Find.LetterStack?.LettersListForReading ?? new List<Letter>();
            var seen = new HashSet<Letter>();
            var archive = Find.Archive?.ArchivablesListForReading;
            if (archive != null)
                foreach (var a in archive)
                {
                    if (a is Letter l) { seen.Add(l); RestoreLetter(l, stack.Contains(l), letters); }
                    else if (a is Message m) RestoreMessage(m, messages);
                }
            foreach (var l in stack) if (!seen.Contains(l)) RestoreLetter(l, true, letters);
            foreach (var e in synth) RestoreSynthetic(e);
            DispatchStore.SortByTick();
        }

        static void RestoreLetter(Letter l, bool inStack, Dictionary<int, Meta> metas)
        {
            if (l == null) return;
            metas.TryGetValue(l.ID, out var m);
            if (m != null && m.Dismissed && !inStack) return;
            var c = m != null ? ClassOf(m) : DispatchClassifier.Classify(l, false);
            var it = new DispatchItem
            {
                Kind = DispatchItemKind.Letter, Letter = l, LetterId = l.ID, Tick = l.arrivalTick, InStack = inStack,
                Plain = DispatchClassifier.IsPlain(l), Dismissed = m != null && m.Dismissed,
            };
            it.Category = c.Category; it.KindKey = c.KindKey; it.Tier = c.Tier; it.BaseTier = c.BaseTier; it.Floor = c.Floor; it.Source = c.Source; it.SourceName = c.SourceName;
            it.Read = m != null ? m.Read : !inStack;
            if (it.Tier == DispatchTier.Muted) it.Read = true;
            if (!inStack) it.Docked = true;
            else if (it.Tier <= DispatchTier.Important) it.Docked = false;
            else if (m != null && m.Docked) it.Docked = true;
            DispatchStore.AddRestored(it);
            // a quiet letter still in the stack without a docked flag: toast again briefly (never remove letters during a load)
            if (inStack && !it.Docked && it.Tier >= DispatchTier.Normal)
            {
                if (it.Tier == DispatchTier.Normal) DispatchStore.StartToast(it, Math.Min(5f, DispatchSettings.Current.toastSeconds));
                else it.Docked = true;
            }
        }

        static void RestoreMessage(Message msg, Dictionary<int, Meta> metas)
        {
            int id = DispatchEngine.MessageId(msg);
            metas.TryGetValue(id, out var m);
            if (m != null && m.Dismissed) return;
            DispatchClass c;
            if (m != null) c = ClassOf(m);
            else
            {
                // no metadata: classify without a stack walk (the def's mod, else vanilla)
                c = DispatchClassifier.Classify(msg, false);
            }
            var it = new DispatchItem
            {
                Kind = DispatchItemKind.Message, Message = msg, MessageId = id, Archived = true, Tick = msg.startingTick, Docked = true,
                Read = m == null || m.Read,
            };
            it.label = msg.text; it.text = msg.text;
            it.Category = c.Category; it.KindKey = c.KindKey; it.Tier = c.Tier; it.BaseTier = c.BaseTier; it.Floor = c.Floor; it.Source = c.Source; it.SourceName = c.SourceName;
            if (it.Tier == DispatchTier.Muted) it.Read = true;
            DispatchStore.AddRestored(it);
        }

        static void RestoreSynthetic(XmlElement e)
        {
            var m = ReadMeta(e);
            if (m.Dismissed) return;
            var c = ClassOf(m);
            var it = new DispatchItem
            {
                Kind = DispatchItemKind.Synthetic, SyntheticId = e.GetAttribute("sid"), Tick = Int(e, "tick", 0), Docked = true, Read = m.Read,
                BundleKey = string.IsNullOrEmpty(e.GetAttribute("bundle")) ? null : e.GetAttribute("bundle"),
            };
            if (string.IsNullOrEmpty(it.SyntheticId)) return;
            it.label = e.GetAttribute("label");
            string text = e.GetAttribute("text");
            it.text = string.IsNullOrEmpty(text) ? it.label : text;
            it.pinnedSynthetic = e.GetAttribute("pin") == "1";
            it.Category = c.Category; it.KindKey = c.KindKey; it.Tier = c.Tier; it.BaseTier = c.BaseTier; it.Floor = c.Floor; it.Source = c.Source; it.SourceName = c.SourceName;
            foreach (XmlNode cn in e.ChildNodes)
            {
                if (!(cn is XmlElement ce) || ce.Name != "ch") continue;
                if (it.Children == null) it.Children = new List<DispatchChild>();
                it.Children.Add(new DispatchChild { Label = ce.GetAttribute("label"), Text = ce.GetAttribute("text"), Tick = Int(ce, "tick", 0) });
            }
            if (it.Children != null) it.Count = it.Children.Count;
            DispatchStore.AddRestored(it);
        }
    }
}
