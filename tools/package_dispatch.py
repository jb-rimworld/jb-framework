#!/usr/bin/env python3
"""Builds the Workshop package of the standalone mod "Dispatch" (contract section 5), modeled on HearthHarbor/tools/package.py.

    python3 -I tools/package_dispatch.py [--out DIR] [--no-build] [--framework-package DIR]

Output DIR (default <22_RimWorld>/_Release/R_2026-11-30/Upload/Dispatch; it is emptied first, so give a folder of its own):
  About/About.xml            from standalone/About/About.template.xml (@VERSION@ = JBDispatchVersion of build/JBDispatch.props)
  About/Preview.png, ModIcon.png, LICENSE
  LoadFolders.xml            per version: "/", Content/Always and Content/Gate/<v> ALWAYS;
                             Content/Common and Content/<v> only with IfModNotActive="juliusberger.jbframework"
  Content/Always/Languages   the gate's two Keyed texts (JBDispatchGate.xml, English + German)
  Content/Gate/<v>/Assemblies/JBDispatchGate.dll   the gate (game only: no Harmony, no JB Framework)
  Content/<v>/Assemblies/JBDispatch.dll            the engine, byte-identical with the one in the framework package
  Content/Common/            Defs/SoundDefs/JBDispatch*.xml, Sounds/JBDispatch, Textures/JBDispatch,
                             Languages/<EN,DE>/Keyed/JBDispatch.xml, JBDispatch_UI.xml, JBDispatch_Research.xml
                             (only the Dispatch keys: JBFramework_Dispatch.xml stays in the framework)

With JB Framework active only the always-folders load, so the standalone stays silent and every type exists once (the framework brings the
engine from its own copy). The gate then only warns when that framework is too old (API level below 4).

Checks (any failure stops with exit 1 before the package counts as done):
  * completeness: every Common/Languages/*/Keyed/JBDispatch*.xml, every Common/Defs/SoundDefs/JBDispatch*.xml and every file under
    Textures/JBDispatch and Sounds/JBDispatch is shipped, both languages have all three Keyed files with the same keys;
  * byte identity: JBDispatch.dll per version and every shared asset equal their source in the repo AND, when a framework package exists
    (--framework-package, default <out>/../JBFramework), the copy inside it;
  * the engine and the gate bind to neither JB Framework (engine) nor Harmony (gate and engine's package has Harmony as the only dependency);
  * no test harness strings in the DLLs; no standalone-only file (gate, standalone About) inside the framework package;
  * no packaged file with a relative path longer than MAX_REL characters (Windows MAX_PATH with the Steam folder in front).
Never uploads anything.
"""
import argparse, hashlib, os, re, shutil, subprocess, sys
from pathlib import Path

R = Path(__file__).resolve().parent.parent
RW = R.parent                                              # 22_RimWorld
VERSIONS = ["1.6", "1.7"]
FRAMEWORK_ID = "juliusberger.jbframework"
LANGS = ["English", "German (Deutsch)"]                    # the Dispatch Keyed files exist in these language folders
KEYED = ["JBDispatch.xml", "JBDispatch_UI.xml", "JBDispatch_Research.xml"]   # engine, UI and research texts (JBD.*)
MAX_REL = 140
FORBIDDEN = [b"JBFramework.Testing", b"KitTestRunner", b"KitTestSuite", b"KitSuites", b"SaveFingerprint", b"JB_TEST", b"JB_UI_SHOTS", b"JB_PROBE",
             "JBFramework.Testing".encode("utf-16-le"), "JB_TEST".encode("utf-16-le")]


def die(msg):
    print("ERROR", msg)
    sys.exit(1)


def sh(cmd):
    print("$", cmd)
    env = dict(os.environ, PATH=os.path.expanduser("~/.dotnet") + os.pathsep + os.environ.get("PATH", ""))
    subprocess.run(cmd, shell=True, check=True, cwd=R, env=env)


def sha(p: Path) -> str:
    return hashlib.sha256(p.read_bytes()).hexdigest()


def prop(name: str) -> str:
    m = re.search(r"<%s>([^<]*)</%s>" % (name, name), (R / "build" / "JBDispatch.props").read_text(encoding="utf-8"))
    if not m:
        die(f"{name} not found in build/JBDispatch.props")
    return m.group(1).strip()


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", default=str(RW / "_Release" / "R_2026-11-30" / "Upload" / "Dispatch"))
    ap.add_argument("--no-build", action="store_true")
    ap.add_argument("--build-gate", action="store_true",
                    help="build Source/JBDispatchGate for 1.7 and 1.6 even with --no-build (release.py: the framework build does not build the gate)")
    ap.add_argument("--framework-package", default=None)
    a = ap.parse_args()
    out = Path(a.out).resolve()
    if out == R or R in out.parents and out.name in ("1.6", "1.7", "Common", "Source"):
        die(f"--out {out} looks like a folder of the repo")
    fwpkg = Path(a.framework_package).resolve() if a.framework_package else out.parent / "JBFramework"

    if not a.no_build:
        sh("dotnet build Source/JBDispatch -c Release -v q -nologo")
        sh("dotnet build Source/JBDispatch -c Release -p:RimVersion=1.6 -v q -nologo")
    if not a.no_build or a.build_gate:
        sh("dotnet build Source/JBDispatchGate -c Release -v q -nologo")
        sh("dotnet build Source/JBDispatchGate -c Release -p:RimVersion=1.6 -v q -nologo")

    # ---- sources
    engine = {v: R / v / "Assemblies" / "JBDispatch.dll" for v in VERSIONS}
    gate = {v: R / "Source" / "JBDispatchGate" / "bin" / v / "JBDispatchGate.dll" for v in VERSIONS}
    for p in list(engine.values()) + list(gate.values()):
        if not p.is_file():
            die(f"missing {p} (build first, or drop --no-build)")
    # a gate DLL older than its sources is a leftover of an earlier build: never ship it
    gsrc = [f for f in (R / "Source" / "JBDispatchGate").rglob("*") if f.is_file() and f.suffix in (".cs", ".csproj", ".props")
            and "bin" not in f.relative_to(R / "Source" / "JBDispatchGate").parts and "obj" not in f.relative_to(R / "Source" / "JBDispatchGate").parts]
    gsrc += [R / "build" / "JBDispatchGate.props"] if (R / "build" / "JBDispatchGate.props").is_file() else []
    newest = max((f.stat().st_mtime for f in gsrc), default=0)
    for v in VERSIONS:
        if gate[v].stat().st_mtime < newest:
            die(f"{gate[v]} is older than the gate's sources (stale build): run with --build-gate or without --no-build")
    for v in VERSIONS:
        for label, p in (("JBDispatch.dll", engine[v]), ("JBDispatchGate.dll", gate[v])):
            data = p.read_bytes()
            bad = [f.decode("utf-8", "ignore") or "?" for f in FORBIDDEN if f in data]
            if bad:
                die(f"{v}/{label} contains test harness strings {bad}")
        if b"JBFramework" in engine[v].read_bytes():
            die(f"{v}/JBDispatch.dll references JBFramework (the engine must not)")
        g = gate[v].read_bytes()
        if b"0Harmony" in g or b"JBFramework" in g or b"JBDispatch\x00" in g:
            die(f"{v}/JBDispatchGate.dll binds to Harmony, JB Framework or the engine (it must load alone)")
    ver = prop("JBDispatchVersion")

    # ---- assemble
    if out.exists():
        shutil.rmtree(out)
    (out / "About").mkdir(parents=True)
    about = (R / "standalone" / "About" / "About.template.xml").read_text(encoding="utf-8")
    about = re.sub(r"<!--.*?-->\s*", "", about, count=1, flags=re.S).replace("@VERSION@", ver)
    for need in ("<packageId>juliusberger.dispatch</packageId>", "Already using JB Framework? You do not need this mod: it steps aside automatically",
                 "<li>1.6</li>", "<li>1.7</li>", "<name>Dispatch – Notification Center (Letters, Messages, Research)</name>"):
        if need not in about:
            die(f"About template: missing {need}")
    if about.count("<packageId>") != 2 or "<packageId>brrainz.harmony</packageId>" not in about:
        die("About template: Harmony must be the only dependency")
    if re.search(r"<modDependencies>.*?%s.*?</modDependencies>" % FRAMEWORK_ID, about, flags=re.S):
        die("About template: the framework must not be a dependency (only loadAfter)")
    (out / "About" / "About.xml").write_text(about, encoding="utf-8")
    for f in ("Preview.png", "ModIcon.png"):
        shutil.copy2(R / "standalone" / "About" / f, out / "About" / f)
    shutil.copy2(R / "LICENSE", out / "LICENSE")

    C = out / "Content" / "Common"
    shared = []                                            # (package path relative to Content, repo source)

    def copy_shared(src: Path, rel: str):
        dst = out / "Content" / rel
        dst.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(src, dst)
        shared.append((rel, src))

    snd_defs = sorted((R / "Common" / "Defs" / "SoundDefs").glob("JBDispatch*.xml"))
    if not snd_defs:
        die("no Common/Defs/SoundDefs/JBDispatch*.xml")
    for snd in snd_defs:
        copy_shared(snd, "Common/Defs/SoundDefs/" + snd.name)
    for root in ("Sounds/JBDispatch", "Textures/JBDispatch"):
        files = [f for f in sorted((R / "Common" / root).rglob("*")) if f.is_file() and f.name != ".DS_Store"]
        if not files:
            die(f"no files under Common/{root}")
        for f in files:
            copy_shared(f, "Common/" + f.relative_to(R / "Common").as_posix())
    keys_of = {}
    for lang in LANGS:
        kdir = R / "Common" / "Languages" / lang / "Keyed"
        present = sorted(f.name for f in kdir.glob("JBDispatch*.xml"))
        extra = [n for n in present if n not in KEYED]
        if extra:
            die(f"{lang}: Dispatch Keyed file(s) {extra} not in the package list KEYED (add them)")
        for name in KEYED:
            src = kdir / name
            if not src.is_file():
                die(f"missing {src}")
            copy_shared(src, f"Common/Languages/{lang}/Keyed/{name}")
            keys_of.setdefault(name, {})[lang] = set(re.findall(r"<([A-Za-z0-9_.]+)>", src.read_text(encoding="utf-8"))) - {"LanguageData"}
    for name, per in keys_of.items():
        en = per.get("English", set())
        for lang, ks in per.items():
            if ks != en:
                die(f"{lang}/{name}: keys differ from English (missing {sorted(en - ks)[:5]}, extra {sorted(ks - en)[:5]})")
    # the Dispatch defs the package ships: every sound path they point to must exist in the package
    for snd in snd_defs:
        for clip in re.findall(r"<clipPath>\s*([^<\s]+)\s*</clipPath>", snd.read_text(encoding="utf-8")):
            if not any((C / "Sounds").glob(clip + ".*")):
                die(f"sound clip {clip} of {snd.name} is not in the package")
    # every texture path the engine names (JBDispatch/...) must be in the package
    tex = {f.relative_to(C / "Textures").with_suffix("").as_posix() for f in (C / "Textures").rglob("*.png")}
    used = set()
    for cs in (R / "Source" / "JBDispatch").rglob("*.cs"):
        used |= {u.rstrip("/") for u in re.findall(r'"(JBDispatch/[A-Za-z0-9_/]+)"', cs.read_text(encoding="utf-8"))}
    missing_tex = sorted(u for u in used if u not in tex and not any(t.startswith(u + "/") for t in tex))
    if missing_tex:
        die(f"texture paths named in Source/JBDispatch but not packaged: {missing_tex[:10]}")
    print(f"shared assets: {len(shared)} files ({len(snd_defs)} sound def file(s), {len(KEYED) * len(LANGS)} Keyed files, {len(tex)} textures)")

    for lang in LANGS:                                      # the gate's texts: always loaded
        src = R / "standalone" / "Languages" / lang / "Keyed" / "JBDispatchGate.xml"
        if not src.is_file():
            die(f"missing {src}")
        dst = out / "Content" / "Always" / "Languages" / lang / "Keyed" / "JBDispatchGate.xml"
        dst.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(src, dst)
    for v in VERSIONS:
        (out / "Content" / v / "Assemblies").mkdir(parents=True)
        shutil.copy2(engine[v], out / "Content" / v / "Assemblies" / "JBDispatch.dll")
        (out / "Content" / "Gate" / v / "Assemblies").mkdir(parents=True)
        shutil.copy2(gate[v], out / "Content" / "Gate" / v / "Assemblies" / "JBDispatchGate.dll")

    lf = ['<?xml version="1.0" encoding="utf-8"?>', "<loadFolders>"]
    for v in VERSIONS:
        lf += [f"  <v{v}>", "    <li>/</li>", "    <li>Content/Always</li>", f"    <li>Content/Gate/{v}</li>",
               f'    <li IfModNotActive="{FRAMEWORK_ID}">Content/Common</li>', f'    <li IfModNotActive="{FRAMEWORK_ID}">Content/{v}</li>', f"  </v{v}>"]
    lf.append("</loadFolders>")
    (out / "LoadFolders.xml").write_text("\n".join(lf) + "\n", encoding="utf-8")

    # ---- byte identity: package vs repo (always) and vs the framework package (when it exists)
    bad = []
    for rel, src in shared:
        if sha(out / "Content" / rel) != sha(src):
            bad.append(rel)
    for v in VERSIONS:
        if sha(out / "Content" / v / "Assemblies" / "JBDispatch.dll") != sha(engine[v]):
            bad.append(f"{v}/JBDispatch.dll")
    compared = 0
    if fwpkg.is_dir():
        for v in VERSIONS:
            f = fwpkg / v / "Assemblies" / "JBDispatch.dll"
            if not f.is_file():
                bad.append(f"framework package lacks {v}/Assemblies/JBDispatch.dll")
            elif sha(f) != sha(out / "Content" / v / "Assemblies" / "JBDispatch.dll"):
                bad.append(f"framework package {v}/JBDispatch.dll differs")
            compared += 1
        for rel, _ in shared:
            f = fwpkg / rel                                  # same relative path: Common/... in both packages
            if not f.is_file():
                bad.append(f"framework package lacks {rel}")
            elif sha(f) != sha(out / "Content" / rel):
                bad.append(f"framework package {rel} differs")
            compared += 1
        for f in fwpkg.rglob("*"):
            if f.is_file() and (f.name in ("JBDispatchGate.dll", "JBDispatchGate.xml") or "standalone" in f.relative_to(fwpkg).parts):
                bad.append(f"standalone-only file inside the framework package: {f.relative_to(fwpkg)}")
        print(f"framework package {fwpkg}: {compared} files compared")
    else:
        print(f"note: no framework package at {fwpkg}; identity checked against the repo only (pass --framework-package to compare)")
    if bad:
        die("byte identity / separation broken:\n  " + "\n  ".join(bad[:25]))

    # ---- path length
    longest = sorted(((len(f.relative_to(out).as_posix().encode("utf-16-le")) // 2, f.relative_to(out).as_posix()) for f in out.rglob("*") if f.is_file()), reverse=True)
    too_long = [x for x in longest if x[0] > MAX_REL]
    if too_long:
        die(f"{len(too_long)} packaged paths longer than {MAX_REL} characters:\n  " + "\n  ".join(f"{n} {p}" for n, p in too_long[:10]))
    n_files = sum(1 for f in out.rglob("*") if f.is_file())
    print(f"longest path: {longest[0][0]} characters (limit {MAX_REL})  {longest[0][1]}")
    print(f"OK  {out} ({n_files} files, version {ver})")


if __name__ == "__main__":
    main()
