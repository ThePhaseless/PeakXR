#!/usr/bin/env bash
# Flat frame times with PeakXR against without it (#260): the same game copy, Proton prefix, settings, spot and view,
# launched in turn with and without the mod's folders. MpObserver's FlatBench, present in every launch, takes the times,
# so nothing of PeakXR measures itself. Runs on a rig2 instance (tools/rig2.sh setup N DIST) with no SteamVR or Monado.
#   run N NAME [ORDER]   launches in ORDER, m = with the mod, v = vanilla (default mvvmmv, about 2.5 min each), then report
#   report DIR           judge the launches saved in DIR
# Needs `mise run build-observer` and every rig instance idle: another game on the card or the CPU ruins the numbers.
# Env: RIG_HOME, RIG_PROTON, PEAK_DIR as in rig2.sh; RIG_API (d3d11|vulkan).
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
RIG_HOME="${RIG_HOME:-$HOME/.local/share/peakxr-rig2}"
STEAM="$HOME/.local/share/Steam"
PROTON="${RIG_PROTON:-$STEAM/compatibilitytools.d/Proton-CachyOS Latest-x86_64_v3}"
APP=3527290
# Title, loading, 45 s of settling and 40 s of measuring fit well inside; a new Proton prefix takes longer.
MAX=420

die() { printf '\033[1;31m[flat-bench] error:\033[0m %s\n' "$*" >&2; exit 1; }
say() { printf '[flat-bench] %s\n' "$*"; }

cmd_run() {
    local n="${1:?usage: run N NAME [ORDER]}" name="${2:?usage: run N NAME [ORDER]}" order="${3:-mvvmmv}" k side
    [[ $n =~ ^[1-9][0-9]?$ ]] || die "instance must be a number from 1 to 99"
    [[ $order =~ ^[mv]+$ ]] || die "ORDER is made of m and v"
    I="$RIG_HOME/i$n" GAME="$I/game" UNIT="peakxr-flat-$n" MOD="$I/flat-mod"
    local out="$I/runs/$name" observer="$ROOT/dist/MpObserver/MpObserver.dll"
    [[ -f $GAME/BepInEx/plugins/PeakXR/PeakXR.dll ]] || die "instance $n is not set up: tools/rig2.sh setup $n DIST"
    [[ -f $observer ]] || die "no $observer: mise run build-observer"
    [[ ! -e $out ]] || die "$out exists"
    [[ ! -e $MOD ]] || die "$MOD is left from a broken run: set the instance up again"
    pgrep -x steam >/dev/null || die "Steam is not running"
    [[ $(cat /sys/class/power_supply/A*/online) == 1 ]] || die "not on AC power"
    ! pgrep -f '[P]EAK\.exe' >/dev/null || die "a PEAK runs already"
    # Held to the end: rig2.sh starts no instance beside the bench.
    exec 9> "$RIG_HOME/launch.lock"
    flock -n 9 || die "rig2.sh is starting an instance"
    mkdir -p "$out" "$MOD/plugins" "$MOD/patchers" "$GAME/BepInEx/plugins/MpObserver"
    cp "$observer" "$GAME/BepInEx/plugins/MpObserver/"
    trap restore EXIT
    # The instance's copy may hold what a VR launch left: both sides start from the game's own files.
    sed -i '/^gc-max-time-slice=3\r\?$/d' "$GAME/PEAK_Data/boot.config"
    for ((k = 0; k < ${#order}; k++)); do
        side=${order:k:1}
        toggle "$side"
        launch "$out/$((k + 1))$side"
    done
    cmd_report "$out"
}

# Moves the mod's two folders in (m) or out (v); BepInEx and the observer stay.
toggle() {
    local side=$1 d
    for d in plugins patchers; do
        if [[ $side == m && -d $MOD/$d/PeakXR ]]; then mv "$MOD/$d/PeakXR" "$GAME/BepInEx/$d/"; fi
        if [[ $side == v && -d $GAME/BepInEx/$d/PeakXR ]]; then mv "$GAME/BepInEx/$d/PeakXR" "$MOD/$d/"; fi
    done
    if [[ $side == m ]]; then return; fi
    # A flat launch with the mod takes its runtime files out; a vanilla one must not find any.
    if [[ -e $GAME/PEAK_Data/PeakXR.Preloader.state ]]; then
        die "PEAK_Data still holds PeakXR's runtime files: start ORDER with m"
    fi
}

restore() {
    systemctl --user stop "$UNIT.scope" 2>/dev/null || true
    toggle m
    rm -rf "$MOD" "$GAME/BepInEx/plugins/MpObserver"
}

# The account's achievements and stats, and the instance's quicksave; MpObserver's guard keeps both.
account_state() {
    sha256sum "$STEAM"/appcache/stats/UserGameStats_*_$APP.bin \
        "$I/compat/pfx/drive_c/users/steamuser/AppData/LocalLow/LandCrab/PEAK/quicksave.peak" 2>/dev/null || true
}

launch() {
    local out=$1 api=-force-d3d11 pid gpu before start=$SECONDS
    [[ ${RIG_API:-d3d11} != vulkan ]] || api=-force-vulkan
    mkdir -p "$out" "$I/compat"
    rm -f "$GAME/BepInEx"/flat-bench.* "$GAME/BepInEx/LogOutput.log"
    before="$(account_state)"
    nvidia-smi --query-gpu=utilization.gpu --format=csv,noheader,nounits -l 1 > "$out/gpu.txt" 2>/dev/null 9>&- &
    gpu=$!
    (
        export DISABLE_VK_LAYER_VALVE_steam_fossilize_1=1 XDG_CONFIG_HOME="$I/config" \
            VK_DRIVER_FILES=/usr/share/vulkan/icd.d/nvidia_icd.x86_64.json:/usr/share/vulkan/icd.d/nvidia_icd.i686.json \
            STEAM_COMPAT_DATA_PATH="$I/compat" STEAM_COMPAT_CLIENT_INSTALL_PATH="$STEAM" SteamAppId=$APP SteamGameId=$APP \
            WINEDLLOVERRIDES="winhttp=n,b" PROTON_ENABLE_WAYLAND=0
        unset WAYLAND_DISPLAY
        cd "$GAME"
        # -r: the headless display's own 60 Hz would cap the game. -peakxr-novr: never VR, whatever SteamVR does.
        exec systemd-run --user --scope --collect --quiet --unit="$UNIT" -p TimeoutStopSec=10 \
            gamescope --backend headless -W 1280 -H 720 -r 1000 -- \
            "$PROTON/proton" waitforexitandrun "$GAME/PEAK.exe" "$api" -peakxr-novr -flatbench
    ) > "$out/proton.log" 2>&1 9>&- &
    pid=$!
    while kill -0 "$pid" 2>/dev/null; do
        if ((SECONDS - start > MAX)); then
            systemctl --user stop "$UNIT.scope" 2>/dev/null || true
            say "${out##*/}: stopped after $MAX s"
            break
        fi
        sleep 1
    done
    wait "$pid" 2>/dev/null || true
    kill "$gpu" 2>/dev/null || true
    [[ $before == "$(account_state)" ]] || say "${out##*/}: THE ACCOUNT'S STATS OR THE QUICKSAVE CHANGED"
    cp "$GAME/BepInEx"/flat-bench.* "$GAME/BepInEx/LogOutput.log" "$out/" 2>/dev/null || true
    say "${out##*/}: $(cat "$out/flat-bench.json" 2>/dev/null || echo "no result, see $out") ($((SECONDS - start)) s)"
}

cmd_report() { python3 -I "$ROOT/tools/flat-bench.py" "${1:?usage: report DIR}"; }

case "${1:-}" in
run | report) c=$1; shift; "cmd_$c" "$@" ;;
*) sed -n '2,/^set -/p' "${BASH_SOURCE[0]}" | sed '$d; s/^# \{0,1\}//' >&2; exit 2 ;;
esac
