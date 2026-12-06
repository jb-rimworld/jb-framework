# Changelog

## 1.4.0 (2026-12-06)
- New for modders: **`KitResearch`** (API level 5), one line in `Register` that makes a mod's buildings, terrain and recipes need no research by default. The player gets a setting "Research" (Tech level / Research) on the General page, independent of presets and difficulty. In Tech level mode everything that fits the colony's tech level is open; content above it (industrial things in a tribe) keeps its real vanilla project, and a tribe that researches an industrial project moves up by itself. In Research mode every prerequisite is back, exactly like vanilla. Nothing is written into saves and no project is marked finished, so switching back and forth is always clean.
- For modders: `KitResearch` (`Register`, `Mode`, `Required`, `ColonyLevel`, `DerivedLevel`, `Apply`) and `KitResearchMode`.
- Nothing changes for mods that do not use it: no rebuild or update of them needed. Mods that adopt it need framework 1.4.0 (API level 5).

## 1.3.0 (2026-11-30)
- New: **Dispatch**, a notification center for every letter and message, from vanilla and from every mod. Raids, deaths, traders, quests and anything with a timer or a choice still arrive exactly like vanilla letters. Everything else is sorted into categories (threats, health, quests, trade, colonists, events, research, hospitality, bank, hospital, healing, other mods, ...) and waits as a small counted tile on the right instead of a wall of envelopes.
- Ordinary letters show for 15 seconds, then dock into their category with a soft ping instead of the vanilla sound, and never pause the game. Message spam from one category folds into one line ("Hearth & Harbor: 6 new"); your own input errors ("Cannot build there") are never touched. Everything still lands in the History tab.
- Click a tile for the drawer (cards, search, filters, the letter's own choice buttons, jump, pin, dismiss), hover for the latest five, right-click to mark the category read, shift+right-click to snooze it or mute one kind, middle-click to fly the camera through its news. A full history window has every category and every mod in a sidebar. Typing in either search box never pauses or fast-forwards the colony, and Escape leaves the box first.
- Prefer the vanilla look? "Classic letter column" keeps every letter as a vanilla tile and puts only the Dispatch button above them; messages are still sorted and folded.
- The bell on a card makes that kind of notification quieter or louder for good. Floors stay: a raid or a letter that needs an answer can never be muted.
- Focus mode (by hand, or on its own while a big threat is on the map) keeps everything below Important quiet and tells you afterwards what you missed.
- Research: finished projects no longer open a pausing window, twelve finished at once become one bundle, and a research queue (shift+click in the research tab, ctrl+click to put a project first, numbered badges on the tree, a small chip beside the tab strip instead of a panel over it) keeps the benches busy. "Stop research" means stop: the queue and the auto-pick wait until you start something or press Resume, also after a reload. Auto-pick skips what vanilla would not let you start (hidden at this difficulty, missing memes). It steps aside for Research Whatever, Vanilla Research Panel (Queue), ResearchPal and friends, Auto Close Research Popup and Rimling's own research assist.
- Presets Vanilla (history only), Balanced, Quiet and Verbose; per-category tier, letter behaviour, message mode, ping and pause; sounds with a master volume and do-not-disturb. All of it is in the framework's settings under "Dispatch", and the whole area can be switched off: then every unread letter is back in the vanilla column at once and new ones arrive the vanilla way (letters you already read inside Dispatch stay in the History tab, where vanilla keeps read letters anyway).
- Nothing of Dispatch is written into your save. Unread letters stay in the game's own letter stack (just hidden while docked), and read flags, snoozes and the research queue live in one small file per colony (`Config/JBDispatch/`). Two colonies on the same seed never share it, an older save never inherits a newer save's read flags for other letters, and removing the framework or switching Dispatch off never breaks a save or loses an unread letter.
- Also available on its own as the mod "Dispatch" for players without JB Framework. With the framework active, that mod steps aside automatically.
- For modders: `KitDispatch` (`RegisterCategory`, `Tag`, `Send`, `Unread`, `Active`, and the research queue `Queue`, `Enqueue`, `Dequeue`, `ClearQueue`, `QueueActive`) and `KitDispatchTier` (API level 4). Your mod needs none of it to be sorted: Dispatch recognises the sending mod by itself.
- Nothing changes for mods built on the framework: no rebuild or update of them needed.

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
