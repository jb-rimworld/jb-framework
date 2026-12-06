#!/bin/bash
# SPDX-License-Identifier: MIT
# dispatch_standalone.sh: runs the BUILT standalone package of Dispatch (tools/package_dispatch.py) in a real RimWorld 1.7, offscreen and muted,
# with the real packageIds, in an isolated copy of the game. Never touches ~/Library/Application Support/RimWorld, the game's Mods folder or
# any running RimWorld.
#
#   tools/dispatch_standalone.sh standalone <label>   Harmony + the standalone package only (no framework)
#   tools/dispatch_standalone.sh both       <label>   Harmony + the REAL framework package + the standalone package (real packageIds)
#   tools/dispatch_standalone.sh oldfw      <label>   Harmony + a stub "JB Framework" of API level 3 + the standalone: the gate must warn
#
# How it is isolated (reusing jbmod's profile isolation):
#   * the game install is APFS-cloned into /private/tmp/claude-501/hh_tests/dispatch_<label>/game (copy-on-write, ~0 bytes), its Mods folder
#     emptied; only the mods of this run are put there (so the real packageIds cannot collide with the player's Workshop copies);
#   * a fake HOME with the player's Prefs.xml (read only copy: volume 0, autosave off) and a ModsConfig.xml written for the run;
#   * WAYLITH_BACKEND=offscreen (no window), -quicktest (new colony), the JB probe records every red error from the first mod constructor on,
#     the JBDispatchCheck mod (standalone/tools/check) asserts and writes $S/dispatch_<label>/result.txt and quits the game;
#   * one of jbmod's three shared slot locks (/private/tmp/claude-501/hh_tests/lockN) is held while the game runs.
# Env: BUILD=0 skip the builds · TIMEOUT=seconds (default 420) · KEEP=1 keep the game clone · GAME_LANG=<language folder> (default English)
set -u
KIT="$(cd "$(dirname "$0")/.." && pwd)"
MODE=${1:-}; LABEL=${2:-}
case "$MODE" in standalone|both|oldfw) ;; *) sed -n '3,12p' "$0" | sed 's/^# \{0,1\}//'; exit 2 ;; esac
[ -z "$LABEL" ] && { echo "label missing"; exit 2; }
S=/private/tmp/claude-501/hh_tests; W="$S/dispatch_$LABEL"; mkdir -p "$S"
G="$HOME/Library/Application Support/Steam/steamapps/common/RimWorld"
REALCFG="$HOME/Library/Application Support/RimWorld/Config"        # read only
HARMONY="$HOME/Library/Application Support/Steam/steamapps/workshop/content/294100/2009463077"
export PATH="$HOME/.dotnet:$PATH" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
[ -d "$G/RimWorld.app" ] && [ -d "$HARMONY" ] || { echo "game or Harmony not found"; exit 2; }
rm -rf "$W"; mkdir -p "$W"

# ---- builds and packages
if [ "${BUILD:-1}" = 1 ]; then
  echo "== build"
  ( cd "$KIT" && dotnet build Source/JBFramework -c Release -v q -nologo >"$W/build_fw.txt" 2>&1 \
    && dotnet build Source/JBDispatchGate -c Release -v q -nologo >"$W/build_gate.txt" 2>&1 \
    && dotnet build standalone/tools/check -c Release -v q -nologo >"$W/build_check.txt" 2>&1 \
    && dotnet build standalone/tools/oldfw_stub -c Release -v q -nologo >"$W/build_stub.txt" 2>&1 \
    && dotnet build tools/probe/JBProbe.csproj -c Release -v q -nologo >"$W/build_probe.txt" 2>&1 ) || { echo "BUILD FAILED, see $W/build_*.txt"; tail -5 "$W"/build_*.txt; exit 2; }
fi
echo "== package"
# the framework package = the release.py copy of this tree (same excludes), so the identity check compares against what ships
python3 -I - "$KIT" "$W/pkg/JBFramework" <<'PY' || exit 2
import importlib.util, os, subprocess, sys
kit, dest = sys.argv[1:3]
spec = importlib.util.spec_from_file_location("release", os.path.join(kit, "tools", "release.py")); m = importlib.util.module_from_spec(spec); spec.loader.exec_module(m)
os.makedirs(dest, exist_ok=True)
subprocess.run(["rsync", "-a", "--delete", "--delete-excluded"] + ["--exclude=" + e for e in m.RSYNC_EXCLUDES + m.FRAMEWORK_EXCLUDES] + [kit + "/", dest + "/"], check=True)
PY
python3 -I "$KIT/tools/package_dispatch.py" --no-build --out "$W/pkg/Dispatch" --framework-package "$W/pkg/JBFramework" | tail -4 || exit 2

# ---- slot lock (shared with jbmod, H&H, WPub: at most three games at once)
slot=""; HB=""
cleanup() {
  [ -n "$HB" ] && kill "$HB" 2>/dev/null
  if [ -n "$slot" ]; then [ "$(cat "$S/lock$slot/pid" 2>/dev/null)" = "$$" ] && rm -f "$S/lock$slot/pid"; rmdir "$S/lock$slot" 2>/dev/null; fi
  [ "${KEEP:-0}" = 1 ] || rm -rf "$W/game"
}
trap cleanup EXIT; trap 'cleanup; exit 130' INT TERM
for i in $(seq 1 360); do
  for n in 1 2 3; do
    if mkdir "$S/lock$n" 2>/dev/null; then
      slot=$n; echo $$ > "$S/lock$n/pid"
      ( while [ "$(cat "$S/lock$n/pid" 2>/dev/null)" = "$$" ] && kill -0 $$ 2>/dev/null; do touch "$S/lock$n"; sleep 60; done ) >/dev/null 2>&1 &
      HB=$!; break 2
    fi
  done
  for n in 1 2 3; do
    d="$S/lock$n"; [ -d "$d" ] || continue
    if [ -f "$d/pid" ]; then p=$(cat "$d/pid" 2>/dev/null); [ -n "$p" ] && kill -0 "$p" 2>/dev/null || { rm -f "$d/pid"; rmdir "$d" 2>/dev/null; }
    else mt=$(stat -f %m "$d" 2>/dev/null) && [ $(( $(date +%s) - mt )) -gt 1500 ] && rmdir "$d" 2>/dev/null; fi
  done
  sleep 5
done
[ -z "$slot" ] && { echo "no free test slot"; exit 3; }

# ---- isolated game: APFS clone of the install, Mods folder emptied and filled with this run's mods only
echo "== game clone"
cp -cR "$G" "$W/game" || { echo "clone failed"; exit 2; }
M="$W/game/Mods"; [ -d "$W/game/RimWorld.app/Data" ] && M="$W/game/RimWorld.app/Mods"
rm -rf "$M"; mkdir -p "$M"
rsync -a --exclude 1.4 --exclude 1.5 "$HARMONY/" "$M/Harmony/"
mkdir -p "$M/_probe/About" "$M/_probe/1.7"; cp -R "$KIT/tools/probe/bin/1.7/Assemblies" "$M/_probe/1.7/"
printf '<?xml version="1.0" encoding="utf-8"?>\n<ModMetaData><name>JB probe (tests)</name><author>juliusberger00</author><packageId>juliusberger00.jbprobe</packageId><supportedVersions><li>1.7</li></supportedVersions><description>Test-only.</description></ModMetaData>\n' > "$M/_probe/About/About.xml"
mkdir -p "$M/_dcheck/1.7"; cp -R "$KIT/standalone/tools/check/About" "$M/_dcheck/About"; cp -R "$KIT/standalone/tools/check/bin/1.7/Assemblies" "$M/_dcheck/1.7/"
cp -R "$W/pkg/Dispatch" "$M/Dispatch"
IDS="juliusberger.dispatch"
case "$MODE" in
  both)  cp -R "$W/pkg/JBFramework" "$M/JBFramework"; IDS="juliusberger.jbframework juliusberger.dispatch" ;;
  oldfw) mkdir -p "$M/JBFrameworkStub"; cp -R "$KIT/standalone/tools/oldfw_stub/About" "$KIT/standalone/tools/oldfw_stub/LoadFolders.xml" "$M/JBFrameworkStub/"
         mkdir -p "$M/JBFrameworkStub/1.7"; cp -R "$KIT/standalone/tools/oldfw_stub/bin/1.7/Assemblies" "$M/JBFrameworkStub/1.7/"; IDS="juliusberger.jbframework juliusberger.dispatch" ;;
esac
ls "$M"

FH="$W/home"; C="$FH/Library/Application Support/RimWorld/Config"; mkdir -p "$C"
cp "$REALCFG/Prefs.xml" "$C/" 2>/dev/null
if [ -f "$C/Prefs.xml" ]; then
  sed -i '' -e "s#<langFolderName>[^<]*</langFolderName>#<langFolderName>${GAME_LANG:-English}</langFolderName>#" \
    -e "s#<autosaveIntervalDays>[^<]*</autosaveIntervalDays>#<autosaveIntervalDays>1000</autosaveIntervalDays>#" \
    -e "s#<runInBackground>[^<]*</runInBackground>#<runInBackground>True</runInBackground>#" \
    -e 's#<volumeMaster>[^<]*</volumeMaster>#<volumeMaster>0</volumeMaster>#' "$C/Prefs.xml"
fi
V=$(sed -n 's/.*<version>\(.*\)<\/version>.*/\1/p' "$REALCFG/ModsConfig.xml" 2>/dev/null | head -1)
{ echo '<?xml version="1.0" encoding="utf-8"?><ModsConfigData><version>'"$V"'</version><activeMods>'
  for p in brrainz.harmony ludeon.rimworld ludeon.rimworld.royalty ludeon.rimworld.ideology ludeon.rimworld.biotech ludeon.rimworld.anomaly ludeon.rimworld.odyssey \
           juliusberger00.jbprobe $IDS juliusberger00.dispatchcheck; do echo "<li>$p</li>"; done
  echo '</activeMods><knownExpansions><li>ludeon.rimworld.royalty</li><li>ludeon.rimworld.ideology</li><li>ludeon.rimworld.biotech</li><li>ludeon.rimworld.anomaly</li><li>ludeon.rimworld.odyssey</li></knownExpansions></ModsConfigData>'; } > "$C/ModsConfig.xml"
cp "$C/ModsConfig.xml" "$W/ModsConfig_before.xml"

# ---- run
OUT="$W/result.txt"; LOG="$W/Player.log"; PERR="$W/probe_err.txt"; PWARN="$W/probe_warn.txt"
started=$(date +%s)
QT=-quicktest; [ "$MODE" = oldfw ] && QT=""   # oldfw stays at the main menu (the gate's box lives there)
( cd "$W/game/RimWorld.app/Contents/MacOS" && HOME="$FH" JB_DCHECK_MODE="$MODE" JB_DCHECK_OUT="$OUT" JB_PROBE_ERR="$PERR" JB_PROBE_WARN="$PWARN" \
    timeout "${TIMEOUT:-420}" env WAYLITH_BACKEND=offscreen ./RimWorld $QT > "$LOG" 2>&1 )
code=$?
echo "game exit $code · $(( $(date +%s) - started )) s · log $LOG"
mkdir -p "$W/config_after"; cp -R "$C"/. "$W/config_after/" 2>/dev/null
mkdir -p "$W/config_after/Saves"; cp "$FH/Library/Application Support/RimWorld/Saves/"* "$W/config_after/Saves/" 2>/dev/null

# ---- report
rc=0
echo "== mods in the run: $(grep -o "<li>[^<]*</li>" "$W/ModsConfig_before.xml" | sed "s/<[^>]*>//g" | tr "\n" " ")"
sed 's/\x1b\[[0-9;]*m//g' "$LOG" | grep -E "^\[Dispatch\]|Dispatch|JBDispatch|did not load any content|JBDCHECK|JBPROBE\] recording" | grep -v "^\s*at " | head -20 | cut -c1-260
echo "== result"
if [ -f "$OUT" ]; then cat "$OUT"; grep -q "^RESULT PASS" "$OUT" || rc=1; else echo "NO RESULT FILE (crash or timeout)"; tail -25 "$LOG" | cut -c1-200; rc=4; fi
echo "== red errors recorded by the probe (all mods): $(grep -c . "$PERR" 2>/dev/null)"
[ -s "$PERR" ] && { cut -c1-300 "$PERR" | head -12; rc=1; }
echo "== warnings mentioning Dispatch: $(grep -ci "dispatch" "$PWARN" 2>/dev/null)"
grep -i dispatch "$PWARN" 2>/dev/null | cut -c1-300 | head -5
if [ "$MODE" = oldfw ]; then
  if sed 's/\x1b\[[0-9;]*m//g' "$LOG" | grep -q "JB Framework (API level 3) is too old to bring Dispatch"; then echo "PASS gate warned once about the old framework (log line)"; else echo "FAIL gate did not warn"; rc=1; fi
  n=$(sed 's/\x1b\[[0-9;]*m//g' "$LOG" | grep -c "is too old to bring Dispatch"); [ "$n" = 1 ] && echo "PASS exactly one gate warning" || { echo "FAIL $n gate warnings"; rc=1; }
fi
if [ "$MODE" = both ]; then
  n=$(sed 's/\x1b\[[0-9;]*m//g' "$LOG" | grep -ci "Dispatch engine already running"); echo "info: 'engine already running' lines: $n (0 expected: the standalone never starts its engine)"
  [ "$n" = 0 ] || rc=1
fi
echo "$MODE $LABEL: $([ $rc = 0 ] && echo PASS || echo FAIL) (exit $rc) · everything in $W"
exit $rc
