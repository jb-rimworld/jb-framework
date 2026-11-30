// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Verse;

namespace JBDispatch
{
    /// <summary>
    /// One notification category (a C# registry entry, not a def): key, label, icon, defaults and the safety floor. Built-in keys:
    /// threats, deaths, health, quests, trade, colonists, events, research, hospitality, bank, hospital, devil, healing, mods, system, other.
    /// </summary>
    public sealed class DispatchCategory
    {
        internal DispatchCategory() { }
        /// <summary>Stable key ("hospitality"). Never renamed: settings and sidecar files store it.</summary>
        public string Key { get; internal set; }
        /// <summary>Keyed label key ("JBD.Cat.hospitality").</summary>
        public string LabelKey { get; internal set; }
        /// <summary>English label (fallback).</summary>
        public string LabelEn { get; internal set; }
        /// <summary>Texture path of the icon ("JBDispatch/Categories/hospitality").</summary>
        public string IconPath { get; internal set; }
        /// <summary>Default tier for letters and messages of this category (a classification may suggest another).</summary>
        public DispatchTier DefaultTier { get; internal set; }
        /// <summary>Default message mode.</summary>
        public DispatchMessageMode DefaultMessageMode { get; internal set; }
        /// <summary>The loudest tier the player may NOT go below (Muted = no floor). Threats, deaths, trade and system: Important.</summary>
        public DispatchTier Floor { get; internal set; } = DispatchTier.Muted;
        /// <summary>SoundDef name of the category ping.</summary>
        public string Sound { get; internal set; }
        /// <summary>Sort order (tiles, settings table).</summary>
        public int Order { get; internal set; }
        /// <summary>True for the built-in categories.</summary>
        public bool BuiltIn { get; internal set; }

        /// <summary>Translated label.</summary>
        public string Label => DispatchText.T(LabelKey ?? ("JBD.Cat." + Key), LabelEn ?? Key);

        Texture2D icon; bool iconTried;
        /// <summary>The icon (the "other" icon when the texture is missing; null when that is missing too).</summary>
        public Texture2D Icon
        {
            get
            {
                if (!iconTried)
                {
                    iconTried = true;
                    try { icon = string.IsNullOrEmpty(IconPath) ? null : ContentFinder<Texture2D>.Get(IconPath, false); } catch { icon = null; }
                    if (icon == null && Key != "other") icon = DispatchCategories.Get("other")?.Icon;
                }
                return icon;
            }
        }
    }

    /// <summary>The category registry. Thread-safe for registration; reads on the main thread use the snapshot.</summary>
    public static class DispatchCategories
    {
        static readonly object Lock = new object();
        static readonly Dictionary<string, DispatchCategory> byKey = new Dictionary<string, DispatchCategory>();
        static DispatchCategory[] snapshot = new DispatchCategory[0];
        /// <summary>Raised (main thread) after a category was added.</summary>
        internal static int Version;

        /// <summary>Icon folder of the built-in categories.</summary>
        public const string IconFolder = "JBDispatch/Categories/";

        static DispatchCategories()
        {
            int o = 0;
            Builtin("threats", "Threats", DispatchTier.Important, DispatchMessageMode.Show, DispatchTier.Important, "JBDispatch_Ping_Alert", o++);
            Builtin("deaths", "Deaths", DispatchTier.Important, DispatchMessageMode.Show, DispatchTier.Important, "JBDispatch_Ping_Low", o++);
            Builtin("health", "Health", DispatchTier.Normal, DispatchMessageMode.Show, DispatchTier.Muted, "JBDispatch_Ping_Low", o++);
            Builtin("quests", "Quests", DispatchTier.Important, DispatchMessageMode.Show, DispatchTier.Muted, "JBDispatch_Ping_Bright", o++);
            Builtin("trade", "Trade & visitors", DispatchTier.Important, DispatchMessageMode.Show, DispatchTier.Important, "JBDispatch_Ping_Bright", o++);
            Builtin("colonists", "Colonists", DispatchTier.Normal, DispatchMessageMode.Show, DispatchTier.Muted, "JBDispatch_Ping_Bright", o++);
            Builtin("events", "Events", DispatchTier.Normal, DispatchMessageMode.Show, DispatchTier.Muted, "JBDispatch_Ping_Soft", o++);
            Builtin("research", "Research", DispatchTier.Normal, DispatchMessageMode.Fold, DispatchTier.Muted, "JBDispatch_Ping_Soft", o++);
            Builtin("hospitality", "Hearth & Harbor", DispatchTier.Normal, DispatchMessageMode.Fold, DispatchTier.Muted, "JBDispatch_Ping_Soft", o++);
            Builtin("bank", "Silverline", DispatchTier.Low, DispatchMessageMode.Fold, DispatchTier.Muted, "JBDispatch_Ping_Soft", o++);
            Builtin("hospital", "RimWard", DispatchTier.Normal, DispatchMessageMode.Fold, DispatchTier.Muted, "JBDispatch_Ping_Soft", o++);
            Builtin("devil", "Devil & Angel", DispatchTier.Normal, DispatchMessageMode.Fold, DispatchTier.Muted, "JBDispatch_Ping_Soft", o++);
            Builtin("healing", "Healing", DispatchTier.Low, DispatchMessageMode.Fold, DispatchTier.Muted, "JBDispatch_Ping_Low", o++);
            Builtin("mods", "Other mods", DispatchTier.Normal, DispatchMessageMode.Fold, DispatchTier.Muted, "JBDispatch_Ping_Soft", o++);
            Builtin("system", "System", DispatchTier.Important, DispatchMessageMode.Show, DispatchTier.Important, "JBDispatch_Ping_Alert", o++);
            Builtin("other", "Other", DispatchTier.Normal, DispatchMessageMode.Show, DispatchTier.Muted, "JBDispatch_Ping_Soft", o++);
        }

        static void Builtin(string key, string label, DispatchTier tier, DispatchMessageMode mode, DispatchTier floor, string sound, int order)
        {
            var c = new DispatchCategory
            {
                Key = key, LabelKey = "JBD.Cat." + key, LabelEn = label, IconPath = IconFolder + key, DefaultTier = tier, DefaultMessageMode = mode,
                Floor = floor, Sound = sound, Order = order, BuiltIn = true,
            };
            byKey[key] = c;
            snapshot = byKey.Values.OrderBy(x => x.Order).ToArray();
        }

        /// <summary>
        /// Adds a category (another mod's). An existing key is left as it is (first registration wins; built-ins cannot be replaced).
        /// Returns the category with that key.
        /// </summary>
        public static DispatchCategory Register(string key, string labelKey, string iconTexPath, DispatchTier defaultTier)
        {
            if (string.IsNullOrEmpty(key)) return null;
            key = key.Trim().ToLowerInvariant();
            lock (Lock)
            {
                if (byKey.TryGetValue(key, out var have)) return have;
                var c = new DispatchCategory
                {
                    Key = key, LabelKey = string.IsNullOrEmpty(labelKey) ? "JBD.Cat." + key : labelKey, LabelEn = key, IconPath = iconTexPath,
                    DefaultTier = defaultTier, DefaultMessageMode = defaultTier <= DispatchTier.Important ? DispatchMessageMode.Show : DispatchMessageMode.Fold,
                    Floor = DispatchTier.Muted, Sound = "JBDispatch_Ping_Soft", Order = 1000 + byKey.Count, BuiltIn = false,
                };
                byKey[key] = c;
                snapshot = byKey.Values.OrderBy(x => x.Order).ToArray();
                Version++;
                return c;
            }
        }

        /// <summary>The category with <paramref name="key"/>, or null.</summary>
        public static DispatchCategory Get(string key)
        {
            if (key == null) return null;
            lock (Lock) return byKey.TryGetValue(key, out var c) ? c : null;
        }

        /// <summary>The category with <paramref name="key"/>, else "other".</summary>
        public static DispatchCategory GetOrOther(string key) => Get(key) ?? Get("other");

        /// <summary>All categories in display order (snapshot; do not modify).</summary>
        public static IReadOnlyList<DispatchCategory> All => snapshot;
    }
}
