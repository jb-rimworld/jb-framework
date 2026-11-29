# Changelog

## 1.2.0 (2026-11-29)
- New for mods that heal (Luciferium, medical beds, healing stations): one shared rule book for what passive healing may cure. Gut worms, muscle parasites, the flu and its relatives, mechanites, heart attacks, lung rot, chronic conditions, scars and modded conditions are recognised the same way everywhere, and cured like vanilla's healer serum does (a cataract goes from both eyes at once).
- Never cured, whatever a mod's settings say: anesthesia, addictions and tolerances, implants and bionics, psylinks and neural heat, pregnancy and the states around it, sterilisation, gene and ritual states, Anomaly's story states, hidden or undiagnosed conditions, and the life support of More Injuries: Organ Failure (ventilator, dialysis, ECMO).
- For modders: `KitHealth` (`Kind`, `IsCurable`, `Cure`, `CureAll`, `Priority`, `Chance`, `AddSkip`, `DefsOfKind`, `IsModded`, `IsSubstance`), the enums `KitHealKind` and `KitHealMask`, and the def marker `KitHealInfo` (API level 3).
- "Prepare this save for removal" now also clears the mod's buildings and items from stockpile, shelf, outfit, food policy, reading policy and bill filters. A stockpile that allowed "all buildings" kept their names, and the save then logged "Could not load reference" errors without the mod. Every mod that removes its things through `KitRemoval.RemoveThings` gets this automatically.
- For modders: `KitRemoval.RemoveFromFilters(which, report)` (API level 3); `KitRemoval.RemoveThings` calls it.
- Nothing changes for mods that do not use the healing rules: no rebuild or update of them needed.

## 1.1.0 (2026-11-29)
- Settings windows can now sort their areas under headings (for example "Buildings" and "Rules"), in the sidebar and on the Overview page. Mods that do not use headings look exactly as before.
- For modders: `KitSection.InGroup(groupId, label, order)` and `KitSection.GroupLabel` (API level 2). Translated through `<Prefix>.SectionGroup.<groupId>`.

## 1.0.2 (2026-11-28)
- Fixed for RimWorld 1.6: in the settings window of every JB mod, clicks did nothing. You could open the window and see the highlight under the mouse, but no button, page, preset, close button (X) or Close worked; only the tick boxes and sliders did. The search box dropped the keyboard focus on every mouse click, and on 1.6 that made the game lose the release of the mouse button, so no button ever fired. Now the focus is only dropped when you clear the search, and never while a mouse button is held down.
- RimWorld 1.7 was not affected and behaves as before.
- The 1.6 build is now compiled against the RimWorld 1.6 game itself, and the settings windows and welcome cards were clicked through in a real 1.6 game.
- Nothing changes for mods built on the framework: no rebuild or update of them needed.

## 1.0.1 (2026-11-27)
- Fixed: welcome cards could cover a settings window and make it ignore every click. With several JB mods, "Open settings" on one mod's card opened its settings, and a moment later the next mod's card opened on top of them; the settings window then took no clicks and Escape did nothing. Now the next card waits until the settings window (or any other window that pauses the game, such as the scenario's intro) is closed, and only one card is ever on screen.
- Welcome cards now have a close button (X) and close with Escape. Closing a card any way keeps your choices, exactly like Start.
- With "Don't show welcome cards again" ticked, the remaining mods skip their cards at once instead of one after another.
- Nothing changes for mods built on the framework: no rebuild or update of them needed.

## 1.0.0 (2026-11-25)
- First public release: the settings window from Hearth and Harbor (sidebar, search, presets, switchable areas, values per save with a template for new games) for every mod that depends on the framework.
- Error fences: a feature that keeps failing pauses itself with a letter and a Resume button; the game and every other mod keep running.
- Compatibility page and knowledge base of more than 60 known mods; soft integrations that are applied only when the other mod is there and say plainly when they failed or found nothing to patch.
- Per-save and per-map data that never breaks a save when a mod is removed, a way to retire old game and map components, and building blocks for "prepare for removal".
- Save-stable random streams, reversible def edits, material menu, one architect entry per building family, tier swap gizmo.
- Settings are never changed by looking at them: a value a slider cannot show exactly (0.67 %, a value from an old settings file) is shown rounded and stays as stored until you move the control.
- A plain message when a mod needs a newer framework; that mod's features stay off and nothing else breaks.
- A missing-framework guard for the mods that need it: when such a mod is updated but the framework is missing or switched off, the mod loads nothing but a tiny guard (no red errors, a colony saved now loses nothing of it), and one window at the main menu says so in plain words and installs the framework through Steam, switches it on directly above that mod and restarts the game. Without Steam it shows where to download it and which folder to put it in.
- Built and tested on RimWorld 1.7. The 1.6 build is best effort: compiled against the 1.6 reference assemblies and checked statically, never run in a 1.6 game.
