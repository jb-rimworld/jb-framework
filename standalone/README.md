# Standalone "Dispatch" (packageId `juliusberger.dispatch`)

"Dispatch – Notification Center (Letters, Messages, Research)": the notification center of JB Framework 1.3.0 as a mod of its own, for
players who do not use the framework. Same engine, same settings file (`Config/JBDispatch_Settings.xml`), same sidecar files beside the
saves; its settings are in the vanilla Mod settings window. With JB Framework active it loads nothing but the gate and the framework's
copy runs instead (an old framework below API level 4 gets one warning: update it or disable it). Depends on Harmony only; RimWorld 1.7,
1.6 best effort (compiled, never run).

Dispatch ships in TWO Workshop items from ONE source tree: inside JB Framework (API level 4) and as this standalone mod.
`JBDispatch.dll` and the shared assets are byte-identical in both packages. Nothing in this folder ever ships in the framework package
(`tools/release.py` excludes `/standalone/`).

| Path | What |
|---|---|
| `About/About.template.xml` | About of the package (`@VERSION@` = `JBDispatchVersion`); Steam text comes later, keep the "steps aside automatically" sentence |
| `About/Preview.png`, `ModIcon.png` | placeholder art (640x360 / 256x256) from the dispatch icon; `make_art.py` regenerates it (needs Pillow) |
| `Languages/*/Keyed/JBDispatchGate.xml` | the two gate texts (English, German) |
| `../Source/JBDispatchGate/` | the gate assembly: game only, no Harmony, no framework; warns once when an active JB Framework has API level < 4 |
| `tools/check/`, `tools/oldfw_stub/` | test-only helper mods for `tools/dispatch_standalone.sh` (never shipped) |

## Package layout (built by `tools/package_dispatch.py`)

```
LoadFolders.xml   per version: "/", Content/Always, Content/Gate/<v> always; Content/Common and Content/<v> only IfModNotActive="juliusberger.jbframework"
Content/Always/Languages/*/Keyed/JBDispatchGate.xml
Content/Gate/<v>/Assemblies/JBDispatchGate.dll
Content/<v>/Assemblies/JBDispatch.dll          (v = 1.6, 1.7)
Content/Common/Defs/SoundDefs/JBDispatch*.xml, Sounds/JBDispatch, Textures/JBDispatch
Content/Common/Languages/{English,German (Deutsch)}/Keyed/{JBDispatch,JBDispatch_UI,JBDispatch_Research}.xml
```

The gate DLL sits in its own per-version folder (`Content/Gate/<v>`), because it is compiled per game version (1.6 Unity, 1.7 Waylith)
and RimWorld loads `Assemblies` only directly below a load folder; `Content/Always` carries the version-independent Keyed files.

## Two-step release

1. Framework: `jbmod . release` (= `tools/release.py`), as before. Pass `--with-dispatch` to run step 2 right after the copy.
2. Standalone: `python3 -I tools/package_dispatch.py --out <release>/Upload/Dispatch --framework-package <release>/Upload/JBFramework`
   (builds both DLLs unless `--no-build`; ships every `JBDispatch*.xml` Keyed file in both languages, every Dispatch sound def, sound and
   texture, and fails when one is missing, when the two languages have different keys, when a texture path the engine names is not
   packaged, on a byte difference against the framework package, a framework/Harmony binding in the
   gate, test strings, or a path longer than 140 characters). `release.py --with-dispatch` also writes
   `<release>/Jobs/<date>-Dispatch/job.json` (a WPub "create" job until `standalone/About/PublishedFileId.txt` exists; the orchestrator
   adds the id file after the first upload, then the job updates by id).

## In-game proof (real packageIds, isolated game copy, offscreen)

```
cd /private/tmp/claude-501
.../tools/dispatch_standalone.sh standalone <label>    # Harmony + standalone only
.../tools/dispatch_standalone.sh both       <label>    # Harmony + real framework package + standalone package
.../tools/dispatch_standalone.sh oldfw      <label>    # stub framework API level 3 + standalone: the gate's box
```
