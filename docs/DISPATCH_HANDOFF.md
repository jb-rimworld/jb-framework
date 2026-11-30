# Dispatch: handoff of the core worker (branch `dispatch/core`)

For the UI worker (rail look, drawer, history window, settings UI), the research worker (contract 3.6) and the
orchestrator (release, standalone package). Contract: `_Planung_Nachrichten/CONTRACT.md` (binding).

## 1. File map

| Path | What |
|---|---|
| `build/JBDispatch.props`, `Source/JBDispatch/JBDispatch.csproj` | engine assembly `JBDispatch.dll`, namespace `JBDispatch`, game + Harmony only, AssemblyVersion 1.0.0.0, output `<repo>/<RimVersion>/Assemblies/` |
| `build/JBFramework.props` | `ProjectReference` to JBDispatch: `dotnet build Source/JBFramework` (and `jbmod JBFramework build`) builds both DLLs for 1.7 and 1.6 |
| `Source/JBDispatch/Host/IDispatchHost.cs` | host interface: `Log`, `Fail`, `Translate`, `Accent`, `IsEnabled`, `Hosted`, `OpenSettings` |
| `Source/JBDispatch/Host/StandaloneHost.cs` | standalone host: `Config/JBDispatch.log`, 3 errors at one site = pass-through for the session + one letter |
| `Source/JBDispatch/Host/JBDispatchMod.cs` | `Verse.Mod`; inside the framework pack (`juliusberger.jbframework`, also `_steam`/`.slotN`) it is passive and `SettingsCategory()` = ""; otherwise it starts the engine with `StandaloneHost` |
| `Source/JBDispatch/Engine/DispatchEngine.cs` | `Start(host, who)` + latch (`AppDomain` key `JBDispatch.v1.owner`), explicit Harmony patches (id `juliusberger.dispatch`, no attributes), `Observing` / `Intercepting`, `Rebuild`, `OnSwitched`, `DiagnosisLines`, patch classes `P_*` |
| `Engine/DispatchTypes.cs` | `DispatchTier`, `DispatchMessageMode`, `DispatchPreset`, `DispatchItemKind` |
| `Engine/DispatchCategories.cs` | category registry (16 built-ins with icon `JBDispatch/Categories/<key>`, default tier, default message mode, floor, ping) |
| `Engine/DispatchClassifier.cs` | classification order of contract 3.1, source resolution, built-in table of our packageIds, kind keys, `Effective` tier (preset → category rule → kind rule → snooze → floor) |
| `Engine/DispatchContext.cs` | `DispatchTagScope` (thread-static tag stack = the "context" mechanism), incident context |
| `Engine/DispatchLetters.cs` | ReceiveLetter prefix/postfix: silence, undo auto pause / forced slowdown below Important (never Prefs), toast or dock |
| `Engine/DispatchMessages.cs` | Messages.Message prefix/postfix: feedback untouched, Show/Fold/Badge/Mute, Important on top; `DispatchSounds` (pings, cooldown, volume, DND) |
| `Engine/DispatchStore.cs` | items, toasts/docking, snoozes, focus, attention, clock (unpaused real seconds), `Report` bundles |
| `Engine/DispatchItem.cs` | `DispatchItem`, `DispatchChild` |
| `Engine/DispatchView.cs` | **view model for the UI** (section 2) |
| `Engine/DispatchSettings.cs` | `Config/JBDispatch_Settings.xml` (Scribe, version 1), per-category rules, per-kind tiers, `extra` free values |
| `Engine/DispatchSidecar.cs` | `Config/JBDispatch/<worldKey>.xml`: item metadata, synthetic items (max 300), snoozes, `Extra` (research queue) |
| `Engine/Dispatch.cs` | public API (contract 3.5) + `Report`, `OnTick` extension points |
| `Engine/DispatchText.cs` | `JBD.*` texts via host, English fallback in code; `Ago`, tier/mode/preset labels |
| `Engine/DispatchTestApi.cs` | test seams (clock, reset, focus, rebuild) |
| `UI/DispatchRail.cs` | **placeholder** rail (functional; replace its look) |
| `UI/DispatchSettingsUi.cs` | **placeholder** settings page (functional; replace its look) |
| `Source/JBFramework/Dispatch/KitDispatchHost.cs` | framework host: section `dispatch`, page `dispatch` (`page:dispatch`), engine start in `FrameworkMod.Register` |
| `Source/JBFramework/Dispatch/KitDispatch.cs` | public facade `KitDispatch` + `KitDispatchTier` (API level 4) |
| `Source/JBFramework/Core/KitModBase.cs` (1 line), `Core/KitGuard.cs` (1 line) | registration; the guard's pause letter is tagged `system/guard` |
| `Common/Languages/{English,German (Deutsch)}/Keyed/JBDispatch.xml` | engine texts `JBD.*` (79 keys, same in both) |
| `Common/Languages/*/Keyed/JBFramework_Dispatch.xml` | `JBF.Section.dispatch`, `.Desc`, `JBF.Page.dispatch` |
| `Common/Textures/JBDispatch/{Categories,UI}/*.png` | icons from the art worker (`_Planung_Nachrichten/art`, copied 30.11. 13:5x) |
| `Common/Sounds/JBDispatch/ping_*.ogg`, `Common/Defs/SoundDefs/JBDispatch_Sounds.xml` | the four pings `JBDispatch_Ping_Soft/Bright/Low/Alert` (art worker's clips and defs, copied) |
| `TestMod/Source/Suites/FwDispatchSuites.cs` | suites `fw.dispatch.*` |

## 2. View model (`JBDispatch.DispatchView`, main thread)

Cache drawing data by `DispatchView.Version` (rises on every change: items, settings, categories). Toast times are live.

```csharp
// lists
static int Version { get; }
static List<DispatchLaneEntry> Lane();            // pinned lane, vanilla order (oldest first; draw the last at the bottom)
                                                  //   struct { Letter Letter; DispatchItem Item (may be null); bool Toast; float ToastRemaining; }
static List<DispatchTile> Tiles();                // categories with docked unread items or an attention phase, category order
                                                  //   { DispatchCategory Category; Key; Label; Icon; int Unread; float AttentionUntil; bool Attention; bool Snoozed; DispatchItem Newest }
static int TotalUnread { get; }                   // Dispatch button number (docked unread)
static List<DispatchItem> Items(string category); // newest first, no dismissed; null = all
static List<(string source, string name, int count)> ModSources();   // "Mods" group of the history
static bool Focus { get; }  static bool FocusAuto { get; }
// actions
static void MarkRead(string category);            // null = all; right click on a tile
static void MarkRead(DispatchItem item);  static void MarkRead(DispatchItem item, bool read);
static DispatchTier SetKindTier(string kindKey, DispatchTier tier, DispatchTier floor);  // clamps to the floor; undo below
static DispatchTier SetKindTier(DispatchItem item, DispatchTier tier);
static DispatchTier CycleTier(DispatchItem item); // the bell: Important → Normal → Low → Muted, respecting the floor
static bool CanUndoTier { get; }  static bool UndoTierChange();   static void ResetKindTier(string kindKey);
static void Snooze(string category, int ticks);   // 2500 = 1 h, 60000 = 1 day, -1 = this session, 0 = wake
static bool IsSnoozed(string category);
static void Pin(DispatchItem item, bool pin);     // letters/archived messages: vanilla Archive pin
static void Dismiss(DispatchItem item);           // [x]; letters in the stack leave it (if right-click dismissable)
static bool Jump(DispatchItem item);              // CameraJumper; true = went to another map or the world (close the drawer then)
static void OpenLetter(DispatchItem item);        // vanilla dialog (choices work); messages: archived box; synthetic/bundle: message box
static void ToggleFocus();  static void OpenSettings();
static void OpenDrawer(string category);          // calls DrawerOpener, else the placeholder float menu
static Action<string> DrawerOpener;               // UI worker: set this to open your drawer
static void Click();
```

`DispatchItem` (read-only for the UI): `Id, Kind, Category, KindKey, Tier, BaseTier, Floor, Source, SourceName, Tick, Letter, LetterId,
Message, MessageId, Archived, SyntheticId, Label, Text, Targets, Read, Dismissed, Plain, Docked, ToastUntil, Toasting, ToastRemaining,
InStack, Hidden, CountsOnBadge, BundleKey, Count, Children (List<DispatchChild>: Label, Text, Tick, Targets), Pinned, Archivable, Icon`.

Other reads: `DispatchCategories.All/Get/GetOrOther`, `DispatchCategory.{Key, Label, Icon, IconPath, DefaultTier, DefaultMessageMode, Floor, Sound}`,
`DispatchStore.AttentionUntil(cat)`, `DispatchStore.FocusNewCount`, `DispatchSettings.Current` (+ `MarkDirty()` after a change;
`Rule(cat)` creates a rule; then `DispatchStore.Reclassify(null)` is internal: call it from engine code after tier changes),
`DispatchText.T/Ago/Tier/Mode/Preset`, `DispatchSounds.Play(defName, volume)` (preview button).

Rail contract kept by the placeholder (keep it when you restyle): prefix on `LetterStack.LettersOnGUI` returns false only when
`DispatchRail.Draw` drew; set `lastTopYInt`; keep `Find.Alerts.AlertsHeight` free; height budget `DispatchSettings.Current.railMaxHeight`;
two passes (draw, then `CheckForMouseOverTextAt` on Repaint); "+N letters" uses vanilla's `BundleLetter`; a click on a lane tile marks
the item read. `DispatchRail.LastRepaintMs`, `LastTop`, `LastPills`, `LastLetters` feed suite `fw.dispatch.rail`.
Pass-through or `classicRail`: the prefix returns true (vanilla column).

## 3. Extension points

- **Context / tags**: `using (Dispatch.Tag(category, kind)) …` or `Dispatch.Tag(category, kind, tier?, bundleKey)` (returns
  `DispatchTagScope`; thread-static stack, innermost wins; tier forced, floors still apply). Classification step 1.
- **Report / bundle**: `Dispatch.Report(category, kind, bundleKey, label, text, targets, tier)` → `DispatchItem` (synthetic, no letter).
  Same `bundleKey` while that item is unread: a child is added, `Count` rises, the item moves to newest. Relabel with
  `DispatchStore.Relabel(item, "Research: 14 projects finished", null)`. Saved in the sidecar (children with label, text, tick).
- **Per-tick work**: `Dispatch.OnTick(Action<int>)` runs every game tick after `LetterStack.LetterStackTick` while the engine observes
  (use it for "advance the research queue on the next tick", never inside `FinishProject`).
- **Research storage**: `DispatchSidecar.Extra["research.queue"]` (comma-separated defNames) and `["research.rimlingImported"] = "1"`
  are saved per world and restored on load (tested). Settings: `DispatchSettings.Current.Extra/SetExtra("research.popup", …)`.
- **Research category**: built-in key `research` (Normal, Fold, ping Soft). A `FinishProject` patch belongs into
  `DispatchEngine.ApplyPatches` (add a `Patch(...)` line; Priority.First per contract 3.4).
- **Other mods' categories**: `Dispatch.RegisterCategory` / `KitDispatch.RegisterCategory`.
- **Built-in source table**: `DispatchClassifier.OurMods` (packageId → category) and the assembly table (Silverline.dll → bank, Hearth → hospitality).
- **Drawer**: set `DispatchView.DrawerOpener`. **Settings page**: replace the body of `DispatchSettingsUi.Draw(Rect)` (both hosts call it).

## 4. Behaviour notes (as built)

- Letters: Critical/Important stay vanilla (lane tile, vanilla sound, vanilla pause unless the category rule `pause` is off). Normal:
  toast `toastSeconds` of unpaused real time, then dock; Low: dock at once; Muted: dock, read, no badge. Docked letters stay in the
  stack, hidden, while unread (since the review fixes, see section 8); a plain letter (exact `StandardLetter`, no quest, no active timeout)
  leaves the stack when it is read (Muted: at once), the Archive keeps it. Below
  Important the vanilla sound is replaced by the category ping (cooldown) and an automatic pause/forced slowdown is undone only when the
  game ran before. Rebuild never removes letters: a quiet letter still in the stack toasts again (≤ 5 s) and docks.
- Floors: active timeout, a ChoiceLetter that is not a plain StandardLetter/DeathLetter (mods' custom choice letters included), ThreatBig,
  GameEnded, Death, NewQuest offers, categories threats/deaths/trade/system: at least Important.
- Incidents: `IncidentWorker.TryExecute` and `SendIncidentLetter` set the incident context; letters/messages inside take the incident's
  source (never a stack walk) — trader caravans, orbital traders, visitors → trade; raids → threats; wanderer joins → colonists.
- Messages: RejectInput/CautionInput always untouched, SilentInput untouched while `Event.current != null`; Important/Critical always shown
  and kept on top; Fold = first of a burst shows, then one synthetic line "Label: n new (latest: …)", originals archived when historical;
  Low tier and focus mode = Badge; non-historical messages become synthetic items (sidecar).
- Focus: manual (`ToggleFocus`) or auto (`DangerRating == High` on the current map, checked every 250 ticks); on leaving it one live line
  "While you were busy: n new".
- Presets: Vanilla = observe only (history), Balanced, Quiet (Normal→Low, Low→Muted except bank/healing), Verbose (≥ Normal, no folding).

## 5. How to run the suites

```
cd /private/tmp/claude-501        # any neutral folder; absolute repo path
W=/Users/julius/Documents/Coding/22_RimWorld/FW_wt_dispatch
$W/tools/jbmod $W build
$W/tools/jbmod $W test fw.dispatch.latch,fw.dispatch.classify,fw.dispatch.letters,fw.dispatch.messages,fw.dispatch.passthrough,fw.dispatch.perf <label>
JB_UI_SHOTS=1 $W/tools/jbmod $W test fw.dispatch.rail <label>          # frames suite, leaves dispatch_rail_placeholder.png
$W/tools/jbmod $W twophase <label> fw.dispatch.sidecar                # save, quit, load
JB_DISPATCH_OFF=1 $W/tools/jbmod $W load /private/tmp/claude-501/hh_tests/jb_saveload_<label>/build/jb_dispatch_sidecar.rws <label2> --suites fw.dispatch.offload
$W/tools/jbmod $W test kit.smoke,kit.defs,kit.settings,kit.window <label>;  $W/tools/jbmod . fw all   # (from the repo: fw scenarios)
```
All suites are `ExplicitOnly` (they never run with `test all`).

## 6. Known gaps / for the next workers

- UI worker: real rail look (attention pulse, hover card with gear, "+N more" pill), drawer, history window, settings UI (category table
  columns per 4.4, compatibility notes, research section), `fw.dispatch.ui` screenshots and `kit.window`. The placeholder settings page
  passes `kit.window` at 1280x720/1920x1080/2560x1440.
- Research worker: `FinishProject` patch, popup modes, queue UI, VRPQ / Research Whatever / Auto Close Research Popup deferral, Rimling
  import, suite `fw.dispatch.research`. Use `Report` + `OnTick` + `DispatchSidecar.Extra` (section 3).
- `OpenAutomaticLetters` is untouched: a hidden letter's final-tick auto-open still happens (only timed letters do that, and they are floored
  to Important, so they are never hidden).
- Settings are written debounced (2 s after the last change, also while the page is open in the main menu) and when the settings
  window closes (standalone `WriteSettings`; framework: one line in `KitModBase.WriteSettings` → `KitDispatchHost.SettingsWindowClosed`).
- Perf numbers (fw.dispatch.perf): 200 non-archived messages in one frame 0.42 ms with the engine vs 0.12 ms vanilla; with
  `historical=true` 7.8 ms, almost all of it vanilla's `Archive.Add` (it sorts the archive on every add), not the engine.
- `fw.alone` now allows the four `JBDispatch_Ping_*` SoundDefs next to the mod notes.
- Category labels of `RegisterCategory` from other mods fall back to the key when the label key is missing.
- 1.6: JBDispatch compiles for 1.6 (Krafs refs, 0 warnings); every Harmony target name exists in the real 1.6.4871 Assembly-CSharp
  (checked by metadata scan, `tools/api_scan.sh` does not see explicit patches). Never run on 1.6.
- Standalone package (`standalone/`, `tools/package_dispatch.py`, `JBDispatchGate.dll`) is not built yet (contract 5).
- About/README/CHANGELOG untouched; `Identity.props` has API level 4 but version still 1.2.0 (orchestrator bumps to 1.3.0 and runs
  `public_api.py generate` once more for the header line).

## 7. Integration (branch `dispatch/int`, 30.11.2026)

- Merged `dispatch/ui`, `dispatch/research`, `dispatch/pkg` (no conflicts). Framework 1.3.0, API level 4.
- Research settings section registered from `DispatchSettingsUi`'s static constructor (`DispatchResearchUi.RegisterSettingsSection`, id
  `research`, order 100; the page draws the heading). `SectionY("research")` works for registered sections.
- `KitDispatch` research queue wrappers: `Queue`, `Enqueue`, `Dequeue`, `ClearQueue`, `QueueActive` (API level 4, in `api/Since.txt`).
- Bundle pulse: a `Report` merge restarts the tile's attention phase at most once per `DispatchStore.MergePulseSeconds` (30 real s) per category.
- Rimling: `DispatchResearchCompat.RimlingAssist` (type `Rimling.Core.GameComponent_Rimling` present and Rimling's `researchQueueUi` or
  `researchAutoPick` on, read by reflection from `Rimling.Core.RimlingMod.Settings`) defers queue driver and auto-pick like VRPQ /
  Research Whatever (note in settings); bundling and letter adoption stay. The one-time import runs only while Rimling's queue is off
  (`RimlingImportAllowed`). Test seam `DispatchResearchTestApi.SetRimlingAssist`.
- `package_dispatch.py` ships all `JBDispatch*.xml` Keyed files (EN+DE, key parity checked), every `JBDispatch*` sound def, all sounds and
  textures, and checks texture paths named in the engine. `release.py` picks `Source/JBFramework/JBFramework.csproj` for the framework,
  names the package `Upload/JBFramework` from a worktree and excludes a worktree's `.git` file.

## 8. Engine fixes after the review (branch `dispatch/fix_engine`, 30.11.2026; REVIEW.json letters-*, messages-*, packaging-*)

- **Docked letters stay in the stack while unread** (decision for letters-3 / packaging-3, instead of Archive pins + putting letters back):
  an unread letter in the stack can never be culled from the Archive (`CanCullArchivedNow` is false), is saved by the game itself, and
  is in the vanilla column at once when Dispatch is switched off, paused by the guard, or removed. Read docked plain letters leave the
  stack (`DispatchStore.SetRead`; marked unread again they come back, hidden). Every read change goes through `SetRead`. A letter that
  leaves the stack by any other way (right click, choice, "dismiss all" mods, expiry, a mod editing the list) is read.
- **Letter pass** (`DispatchStore.LetterPass`, after a rebuild and after every settings change): quiet letters left in the lane dock,
  docked ones that became Important or louder come back to the lane, read plain ones leave the stack. Not in the classic column.
- **Classic letter column** (`classicRail`): no toast, no docking, no removal: every letter is a vanilla tile. A `LettersOnGUI` postfix
  draws the Dispatch button above the vanilla column (`DispatchRail.DrawClassicButton`) and moves `lastTopYInt` above it; messages still
  fold/badge because the button reaches the drawer.
- **Sidecar per game**: `Config/JBDispatch/<worldKey>_<hash of GameFingerprint>.xml`, fingerprint = `gameStartAbsTick`, starting tile,
  scenario name, also stored in the file (`game` attribute; another one = file ignored). Records carry `at` (arrival / starting tick) and
  `def` (letters) or `h` (text hash, messages); a record whose letter or message differs is dropped (`LastStaleRecords`). When most
  records of letters that exist here by ID describe other letters, the whole file is treated as another game's (`LastRestore`).
  Letters in the stack are classified live (floors always live); a matching record adds read/docked/dismissed and, only when the live
  classifier falls back, the category/source it had. Synthetic items newer than the loaded tick are skipped. `Write` runs only for a
  game whose state was rebuilt (`DispatchStore.BuiltForCurrentGame`), never writes nothing over a file, and commits with `File.Replace`;
  an unreadable file is kept as `.bad`. IO errors on write are a warning and are retried on the next save (not counted by the fence).
- **Release**: `GenScene.GoToMainMenu` prefix (after the write) and a `Game.Dispose` prefix/postfix (write once more, then release)
  drop items, caches, bursts, cooldowns and `Extra` of the ending game (`DispatchStore.Release`).
- **Host fence**: `IDispatchHost.Ok(site)` (new member). The engine reports a success only for sites that failed before (one HashSet
  check otherwise); `StandaloneHost` resets that site, `KitDispatchHost` calls `KitGuard.Ok` (now internal). So only failures in a row pause.
- **Threads**: `ReceiveLetter`, `RemoveLetter` and `Messages.Message` patches pass through off the main thread.
- **Messages**: repeats of the same text and target within 13 s are dropped for Fold/Badge/Mute (`RepeatsDropped`); the player's message
  mode for a category wins over the Low-tier badge shortcut (focus still badges); tagged messages get their real source by the budgeted
  walk; over the budget a message takes the source walked for the same def in the last second (`BudgetInferred`); the source cache now
  stores stripped packageIds (before, a cache hit lost the mod in test slots or with `_steam` ids and fell to "events").
- **Store**: toasts are tracked in their own list (any number of newer items); `Trim` drops unread messages/synthetic items too when the
  player never reads, never unread letters in the stack, and does not rescan before 100 more items arrived.
- Suite `fw.dispatch.state` (new, one game) covers all of this; `fw.dispatch.letters` and `fw.dispatch.sidecar` were adjusted.
- `package_dispatch.py --build-gate` (release.py passes it) builds the gate; a gate DLL older than its sources is refused.
