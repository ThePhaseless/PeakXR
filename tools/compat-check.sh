#!/usr/bin/env bash
# Compatibility check after a game update.
# Prints the game and Unity versions, warns when deps/ was built for another Unity version, then
# checks every game member PeakXR resolves by name (tools/compat-targets.pl) against a decompile.
# usage: compat-check.sh [decomp dir (default decomp/)] [baseline dir (default decomp.prev/ if present)]
# The baseline is the decompile the mod was last tested on; `mise run decompile` keeps it in decomp.prev/.
# Exits 1 when a target is missing, ambiguous or changed parameter types.
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"

die() { printf '\033[1;31m[compat] error:\033[0m %s\n' "$*" >&2; exit 1; }

[[ -n "${PEAK_DIR:-}" && -d "$PEAK_DIR" ]] || die "PEAK_DIR is not set or does not exist (${PEAK_DIR:-unset})"
DECOMP="${1:-$ROOT/decomp}"
BASELINE="${2:-}"
[[ -z "$BASELINE" && -d "$ROOT/decomp.prev" && "$DECOMP" == "$ROOT/decomp" ]] && BASELINE="$ROOT/decomp.prev"
[[ -d "$DECOMP" ]] || die "no decompile at $DECOMP; run 'mise run decompile'"

game_version="$(head -n1 "$PEAK_DIR/version.txt" 2>/dev/null || echo unknown)"
game_commit="$(sed -n 2p "$PEAK_DIR/version.txt" 2>/dev/null || echo unknown)"
unity_version="unknown"
if [[ -f "$PEAK_DIR/UnityPlayer.dll" ]]; then
    # grep -m1 closes the pipe early; ignore the resulting SIGPIPE status from strings.
    unity_version="$(strings -n 8 "$PEAK_DIR/UnityPlayer.dll" | grep -m1 -oE '^[0-9]{4,}\.[0-9]+\.[0-9]+[abfpx][0-9]+ \([0-9a-f]+\)' || true)"
    unity_version="${unity_version:-unknown}"
fi
build_id="$(grep -m1 -oP '"buildid"\s+"\K[0-9]+' "$PEAK_DIR/../../appmanifest_3527290.acf" 2>/dev/null || echo unknown)"

echo "PEAK version : $game_version (commit $game_commit, Steam build $build_id)"
echo "Unity        : $unity_version"

if [[ -f "$ROOT/deps/versions.txt" ]]; then
    deps_unity="$(grep -oP '^unity=\K.*' "$ROOT/deps/versions.txt")"
    echo "XR deps      : $(tr '\n' ' ' <"$ROOT/deps/versions.txt")"
    if [[ "$unity_version" != "$deps_unity "* ]]; then
        echo "WARNING: deps/ was built against Unity $deps_unity; re-run 'mise run deps'" >&2
    fi
else
    echo "XR deps      : not built (run 'mise run deps')"
fi
if [[ -f "$ROOT/decomp/VERSION" ]]; then
    decomp_version="$(grep -oP '^game_version=\K.*' "$ROOT/decomp/VERSION")"
    echo "decomp/      : game $decomp_version"
    [[ "$decomp_version" == "$game_version" ]] || echo "WARNING: decomp/ is from game $decomp_version; run 'mise run decompile'" >&2
fi

# The drawn-surface table (#261) against the game's item meshes; informational, so it never fails this script.
echo
if command -v uv >/dev/null; then
    if ! (cd "$ROOT/tools/mesh" && uv run --offline --no-project --with UnityPy==1.25.4 --with numpy==2.5.5 python -I surfaces.py --check); then
        echo "drawn surfaces: check failed to run (skipped)" >&2
    fi
else
    echo "drawn surfaces: uv not on PATH (skipped)"
fi

echo
echo "Patch targets and name lookups in src/PeakXR vs $DECOMP${BASELINE:+ (baseline $BASELINE)}:"
echo "  MISSING-*, PARAMS-MISMATCH, AMBIGUOUS break a feature; SIGNATURE-CHANGED and body-changed need a read."
# pipefail: the script exits with the checker's status.
perl "$ROOT/tools/compat-targets.pl" "$ROOT/src/PeakXR" "$DECOMP" ${BASELINE:+"$BASELINE"} | grep -v '^ok '
