// SPDX-License-Identifier: MIT
using System;
using System.Text.RegularExpressions;
using UnityEngine;
using Verse;

namespace JBDispatch
{
    /// <summary>
    /// The engine's Mod class. RimWorld creates it for every content pack that carries JBDispatch.dll, so it exists inside JB Framework
    /// too: there it stays invisible (empty settings category) and never starts the engine (the framework adapter does). In the
    /// standalone mod it starts the engine with a <see cref="StandaloneHost"/> and shows the settings in vanilla Mod settings.
    /// </summary>
    public sealed class JBDispatchMod : Mod
    {
        /// <summary>packageId of JB Framework (without Workshop or test-slot suffixes).</summary>
        public const string FrameworkPackageId = "juliusberger.jbframework";

        /// <summary>True when this copy of the DLL belongs to JB Framework's content pack.</summary>
        public bool InFramework { get; }

        /// <summary>Created by RimWorld.</summary>
        public JBDispatchMod(ModContentPack content) : base(content)
        {
            InFramework = IsFrameworkPack(content);
            if (InFramework) return;
            try { DispatchEngine.Start(new StandaloneHost(this), "standalone " + (content?.PackageId ?? "?")); }
            catch (Exception e) { Log.Error("[Dispatch] start failed: " + e); }
        }

        /// <summary>Is <paramref name="content"/> JB Framework (also as a Workshop copy "_steam" or a test slot ".slotN")?</summary>
        public static bool IsFrameworkPack(ModContentPack content)
        {
            string id = content?.PackageId ?? "";
            id = id.ToLowerInvariant();
            if (id.EndsWith("_steam")) id = id.Substring(0, id.Length - 6);
            id = Regex.Replace(id, @"\.slot\d+$", "");
            return id == FrameworkPackageId;
        }

        /// <summary>Empty inside JB Framework (no second settings entry), "Dispatch" for the standalone.</summary>
        public override string SettingsCategory() => InFramework ? "" : "Dispatch";

        /// <summary>The shared settings UI.</summary>
        public override void DoSettingsWindowContents(Rect inRect) => DispatchSettingsUi.Draw(inRect);

        /// <summary>Writes Config/JBDispatch_Settings.xml (the same file for both hosts).</summary>
        public override void WriteSettings()
        {
            if (InFramework) return;
            DispatchSettings.SaveIfDirty();
        }
    }
}
