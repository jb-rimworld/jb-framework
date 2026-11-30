// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Xml;
using HarmonyLib;
using RimWorld;
using Verse;

namespace JBDispatch
{
    /// <summary>
    /// Per-game state outside the .rws (contract 2): Config/JBDispatch/&lt;worldKey&gt;_&lt;gameHash&gt;.xml. worldKey = the world's
    /// persistentRandomValue plus a hash of its seed (both depend only on the seed string), gameHash = a hash of a per-game fingerprint
    /// (<see cref="GameFingerprint"/>: game start tick, starting tile, scenario), so two colonies on the same seed never share a file. The
    /// fingerprint is also stored in the file and a file with another one is ignored.
    /// Holds per-item metadata (category, kind, source, tier, read, docked, dismissed) by Letter.ID / Message.ID together with the arrival
    /// tick and the def (letters) or a text hash (messages): a record is used only for the live letter or message it was written for, so an
    /// older save of the same game, a branch played after reloading, or a quit without saving cannot move flags onto another letter that
    /// got the same ID. Letters still in the stack are always classified live (floors too); a matching record only adds read / docked /
    /// dismissed and, when the live classifier cannot tell without a stack walk, the category and source it had.
    /// Also: synthetic items (max 300, oldest dropped), snoozes and free sections for other parts (the research queue and the "Rimling
    /// queue imported" flag). Written after every game save (also autosave) and on quit to the menu, only for a game whose state was
    /// rebuilt (never an empty store over a good file), atomically; read after load. Plain XmlDocument (never the game's Scribe, which may
    /// be busy saving the game at that moment).
    /// </summary>
    public static class DispatchSidecar
    {
        /// <summary>File format version (2: per-game file name, fingerprint, arrival tick per record).</summary>
        public const int Version = 2;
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
        /// <summary>What the last <see cref="Restore"/> did with the file ("none", "used", "other game", "unreadable", "old format").</summary>
        public static string LastRestore { get; private set; } = "none";
        /// <summary>Records of the last restore that were dropped because they belong to another letter or message with the same ID.</summary>
        public static int LastStaleRecords { get; private set; }

        /// <summary>The key of the running world, or null without a world (the same for every game started on the same seed).</summary>
        public static string WorldKey()
        {
            var info = Find.World?.info;
            if (info == null) return null;
            uint h = unchecked((uint)GenText.StableStringHash(info.seedString ?? ""));
            return info.persistentRandomValue.ToString(CultureInfo.InvariantCulture).Replace("-", "n") + "_" + h.ToString("x8");
        }

        static readonly FieldInfo startingTileField = AccessTools.Field(typeof(GameInfo), "startingTile");

        /// <summary>
        /// A fingerprint of the running game that stays the same for all its saves and differs between games on the same world seed:
        /// the absolute tick the game started at, the starting tile and the scenario's name. Null without a game.
        /// </summary>
        public static string GameFingerprint()
        {
            var g = Current.Game;
            if (g == null || Find.TickManager == null) return null;
            string tile = "?";
            try { var gi = Find.GameInfo; var v = gi != null && startingTileField != null ? startingTileField.GetValue(gi) : null; if (v != null) tile = v.ToString(); }
            catch { tile = "?"; }
            string scen = "";
            try { scen = Find.Scenario?.name ?? ""; } catch { scen = ""; }
            return "start=" + Find.TickManager.gameStartAbsTick.ToString(CultureInfo.InvariantCulture) + ";tile=" + tile + ";scen=" + scen;
        }

        /// <summary>The key of the running game's file: world key plus a hash of <see cref="GameFingerprint"/>; null without a world.</summary>
        public static string GameKey()
        {
            string w = WorldKey(), fp = GameFingerprint();
            if (w == null || fp == null) return null;
            return w + "_" + unchecked((uint)GenText.StableStringHash(fp)).ToString("x8");
        }

        /// <summary>Path of a file by its key, or null.</summary>
        public static string PathFor(string key) => key == null ? null : Path.Combine(Path.Combine(GenFilePaths.ConfigFolderPath, FolderName), key + ".xml");

        /// <summary>Path of the running game's file, or null.</summary>
        public static string CurrentPath() => PathFor(GameKey());

        static int TextHash(string s) => GenText.StableStringHash(s ?? "");

        // ================================================================================================================ write
        /// <summary>
        /// Writes the running game's state. No-op without a game, outside play, or when the state was not rebuilt for this game (a failed
        /// load, a cancelled start, Dispatch off at load): then the file on disk stays as it is.
        /// </summary>
        public static void Write()
        {
            if (Current.Game == null || Current.ProgramState != ProgramState.Playing || !DispatchStore.BuiltForCurrentGame) return;
            string fp = GameFingerprint();
            string path = CurrentPath();
            if (path == null || fp == null) return;
            var all = DispatchStore.All;
            if (all.Count == 0 && Extra.Count == 0 && !DispatchStore.Snoozes.Any() && File.Exists(path)) return;   // nothing would replace something
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var doc = new XmlDocument();
            var root = doc.CreateElement("JBDispatchState");
            root.SetAttribute("version", Version.ToString(CultureInfo.InvariantCulture));
            root.SetAttribute("tick", DispatchStore.Now.ToString(CultureInfo.InvariantCulture));
            root.SetAttribute("world", WorldKey() ?? "");
            root.SetAttribute("game", fp);
            doc.AppendChild(root);
            var itemsNode = doc.CreateElement("items");
            root.AppendChild(itemsNode);
            var synthetic = all.Where(i => i.Kind == DispatchItemKind.Synthetic && !i.Dismissed).ToList();
            var keepSynthetic = new HashSet<DispatchItem>(synthetic.Skip(Math.Max(0, synthetic.Count - MaxSynthetic)));
            foreach (var it in all)
            {
                if (it.Kind == DispatchItemKind.Synthetic && !keepSynthetic.Contains(it) && !it.Dismissed) continue;
                var e = doc.CreateElement("i");
                switch (it.Kind)
                {
                    case DispatchItemKind.Letter:
                        e.SetAttribute("k", "L"); e.SetAttribute("id", Str(it.LetterId));
                        e.SetAttribute("at", Str(it.Letter != null ? it.Letter.arrivalTick : it.Tick));
                        if (it.Letter?.def != null) e.SetAttribute("def", it.Letter.def.defName);
                        break;
                    case DispatchItemKind.Message:
                        e.SetAttribute("k", "M"); e.SetAttribute("id", Str(it.MessageId));
                        e.SetAttribute("at", Str(it.Message != null ? it.Message.startingTick : it.Tick));
                        e.SetAttribute("h", Str(TextHash(it.Message != null ? it.Message.text : it.label)));
                        break;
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
            Commit(tmp, path);
            Writes++;
            LastPath = path;
        }

        /// <summary>Puts the finished temp file in place atomically (File.Replace; the game's .NET profile has no File.Move overwrite).</summary>
        static void Commit(string tmp, string path)
        {
            if (!File.Exists(path)) { File.Move(tmp, path); return; }
            try { File.Replace(tmp, path, null); }
            catch (PlatformNotSupportedException) { File.Copy(tmp, path, true); File.Delete(tmp); }
        }

        static string Str(int v) => v.ToString(CultureInfo.InvariantCulture);
        static int Int(XmlElement e, string a, int fallback) => int.TryParse(e.GetAttribute(a), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : fallback;

        // ================================================================================================================ read
        sealed class Meta
        {
            public string Category, KindKey, Source, SourceName, Def; public int BaseTier, Floor, At, Hash; public bool Read, Docked, Dismissed, Plain, HasHash;
        }

        static Meta ReadMeta(XmlElement e) => new Meta
        {
            Category = e.GetAttribute("c"), KindKey = e.GetAttribute("kind"), Source = e.GetAttribute("src"), SourceName = e.GetAttribute("srcName"),
            BaseTier = Int(e, "t", 2), Floor = Int(e, "f", 4), Read = e.GetAttribute("r") == "1", Docked = e.GetAttribute("d") == "1",
            Dismissed = e.GetAttribute("x") == "1", Plain = e.GetAttribute("p") == "1",
            At = Int(e, "at", int.MinValue), Def = e.GetAttribute("def"), HasHash = e.HasAttribute("h"), Hash = Int(e, "h", 0),
        };

        /// <summary>The record was written for exactly this letter (same ID was checked by the caller; same arrival tick and def).</summary>
        static bool Matches(Meta m, Letter l) => m != null && l != null && m.At == l.arrivalTick && (string.IsNullOrEmpty(m.Def) || m.Def == l.def?.defName);
        static bool Matches(Meta m, Message msg) => m != null && msg != null && m.At == msg.startingTick && (!m.HasHash || m.Hash == TextHash(msg.text));

        static DispatchClass ClassOf(Meta m, DispatchTier liveFloor)
        {
            var c = new DispatchClass
            {
                Category = DispatchCategories.GetOrOther(m.Category).Key, KindKey = m.KindKey, Source = m.Source, SourceName = m.SourceName,
                BaseTier = (DispatchTier)Math.Max(0, Math.Min(4, m.BaseTier)), Floor = (DispatchTier)Math.Max(0, Math.Min(4, m.Floor)), Step = "sidecar",
            };
            if (liveFloor < c.Floor) c.Floor = liveFloor;   // floors are always the live ones (a record can never make a letter quieter)
            c.Tier = DispatchClassifier.Effective(c.Category, c.KindKey, c.BaseTier, c.Floor, false);
            return c;
        }

        /// <summary>
        /// Rebuilds the store for the running game (contract 2 "Rebuild on load"): items from the LetterStack (unread, still in the stack),
        /// from the Archive (letters and historical messages: read unless still in the stack or flagged) and from the sidecar. Never walks
        /// the call stack. Letters of a quiet tier that are still in the stack dock; one that arrived in the last game hour toasts briefly.
        /// </summary>
        internal static void Restore()
        {
            var letters = new Dictionary<int, Meta>();
            var messages = new Dictionary<int, Meta>();
            var synth = new List<XmlElement>();
            var snoozes = new List<(string c, int until)>();
            var extra = new List<(string k, string v)>();
            Extra.Clear();
            LastStaleRecords = 0;
            LastRestore = "none";
            string path = CurrentPath();
            string fp = GameFingerprint();
            if (path != null && File.Exists(path))
            {
                try
                {
                    var doc = new XmlDocument();
                    doc.Load(path);
                    var root = doc.DocumentElement;
                    int version = Int(root, "version", 1);
                    if (version < 2) LastRestore = "old format";
                    else if (root.GetAttribute("game") != fp) LastRestore = "other game";
                    else
                    {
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
                            else if (e.Name == "snooze") snoozes.Add((e.GetAttribute("c"), Int(e, "until", 0)));
                            else if (e.Name == "extra") extra.Add((e.GetAttribute("key"), e.GetAttribute("value")));
                        }
                        LastRestore = "used";
                    }
                    Reads++;
                    LastPath = path;
                }
                catch (Exception ex)
                {
                    LastRestore = "unreadable";
                    letters.Clear(); messages.Clear(); synth.Clear(); snoozes.Clear(); extra.Clear();
                    try { File.Copy(path, path + ".bad", true); } catch { }
                    DispatchEngine.Warn("Sidecar " + path + " could not be read (" + ex.Message + "); starting fresh (a copy is kept as .bad).");
                }
            }

            var stack = Find.LetterStack?.LettersListForReading ?? new List<Letter>();
            var archive = Find.Archive?.ArchivablesListForReading;
            // the same fingerprint on another game (same seed, tile, scenario and start date) still shows: most records of letters that
            // exist here by ID belong to other letters. Then the whole file is someone else's.
            if (letters.Count > 0 && IsForeign(letters, stack, archive))
            {
                LastRestore = "other game";
                letters.Clear(); messages.Clear(); synth.Clear(); snoozes.Clear(); extra.Clear();
            }
            foreach (var (k, v) in extra) if (!string.IsNullOrEmpty(k)) Extra[k] = v;
            foreach (var (c, until) in snoozes) DispatchStore.RestoreSnooze(c, until);

            var seen = new HashSet<Letter>();
            if (archive != null)
                foreach (var a in archive)
                {
                    if (a is Letter l) { seen.Add(l); RestoreLetter(l, stack.Contains(l), letters); }
                    else if (a is Message m) RestoreMessage(m, messages);
                }
            foreach (var l in stack) if (!seen.Contains(l)) RestoreLetter(l, true, letters);
            int now = DispatchStore.Now;
            foreach (var e in synth) RestoreSynthetic(e, now);
            DispatchStore.SortByTick();
            DispatchStore.MarkBuilt();
            DispatchStore.RequestLetterPass();
        }

        static bool IsForeign(Dictionary<int, Meta> letters, List<Letter> stack, List<IArchivable> archive)
        {
            int overlap = 0, matched = 0;
            void Check(Letter l)
            {
                if (l == null || !letters.TryGetValue(l.ID, out var m)) return;
                overlap++;
                if (Matches(m, l)) matched++;
            }
            var done = new HashSet<Letter>();
            if (archive != null) foreach (var a in archive) if (a is Letter l && done.Add(l)) Check(l);
            foreach (var l in stack) if (done.Add(l)) Check(l);
            return overlap >= 3 && matched * 2 < overlap;
        }

        static void RestoreLetter(Letter l, bool inStack, Dictionary<int, Meta> metas)
        {
            if (l == null) return;
            metas.TryGetValue(l.ID, out var m);
            if (m != null && !Matches(m, l)) { m = null; LastStaleRecords++; }   // same ID, another letter (older save, other branch)
            if (m != null && m.Dismissed && !inStack) return;
            var live = DispatchClassifier.Classify(l, false);
            DispatchClass c;
            if (inStack)
            {
                // in the stack: always the live class (floors, letter class, def); the record only fills in what the classifier cannot
                // know without a stack walk (the tag or mod that sent it)
                c = live;
                if (m != null && live.Step == "fallback")
                {
                    var r = ClassOf(m, live.Floor);
                    c.Category = r.Category; c.KindKey = r.KindKey; c.Source = r.Source; c.SourceName = r.SourceName; c.BaseTier = r.BaseTier;
                    c.Floor = r.Floor; c.Tier = r.Tier;
                }
            }
            else c = m != null ? ClassOf(m, live.Floor) : live;
            var it = new DispatchItem
            {
                Kind = DispatchItemKind.Letter, Letter = l, LetterId = l.ID, Tick = l.arrivalTick, InStack = inStack,
                Plain = DispatchClassifier.IsPlain(l), Dismissed = m != null && m.Dismissed,
            };
            it.Category = c.Category; it.KindKey = c.KindKey; it.Tier = c.Tier; it.BaseTier = c.BaseTier; it.Floor = c.Floor; it.Source = c.Source; it.SourceName = c.SourceName;
            it.Read = m != null ? m.Read : !inStack;
            if (it.Tier == DispatchTier.Muted) it.Read = true;
            if (!inStack) it.Docked = true;
            else if (it.Tier <= DispatchTier.Important) it.Docked = false;   // a quieter record never hides a loud letter
            else if (m != null && m.Docked) it.Docked = true;
            DispatchStore.AddRestored(it);
            // a quiet letter still in the stack without a docked flag: a fresh one toasts again briefly, an older one docks at once
            // (never remove letters during a load; the letter pass on the next frame tidies read ones)
            if (inStack && !it.Docked && it.Tier >= DispatchTier.Normal)
            {
                bool fresh = DispatchStore.Now - l.arrivalTick < GenDate.TicksPerHour;
                if (it.Tier == DispatchTier.Normal && fresh && m == null) DispatchStore.StartToast(it, Math.Min(5f, DispatchSettings.Current.toastSeconds));
                else it.Docked = true;
            }
        }

        static void RestoreMessage(Message msg, Dictionary<int, Meta> metas)
        {
            int id = DispatchEngine.MessageId(msg);
            metas.TryGetValue(id, out var m);
            if (m != null && !Matches(m, msg)) { m = null; LastStaleRecords++; }
            if (m != null && m.Dismissed) return;
            var live = DispatchClassifier.Classify(msg, false);   // no stack walk: the def's mod, else vanilla
            var c = m != null ? ClassOf(m, live.Floor) : live;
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

        static void RestoreSynthetic(XmlElement e, int now)
        {
            var m = ReadMeta(e);
            if (m.Dismissed) return;
            int tick = Int(e, "tick", 0);
            if (tick > now + 60) return;   // written by a later save of this game: not part of this one
            var c = ClassOf(m, DispatchTier.Muted);
            var it = new DispatchItem
            {
                Kind = DispatchItemKind.Synthetic, SyntheticId = e.GetAttribute("sid"), Tick = tick, Docked = true, Read = m.Read,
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
                int ct = Int(ce, "tick", 0);
                if (ct > now + 60) continue;
                if (it.Children == null) it.Children = new List<DispatchChild>();
                it.Children.Add(new DispatchChild { Label = ce.GetAttribute("label"), Text = ce.GetAttribute("text"), Tick = ct });
            }
            if (it.Children != null) it.Count = it.Children.Count;
            DispatchStore.AddRestored(it);
        }
    }
}
