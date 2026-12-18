#!/usr/bin/env bash
# Extra PeakXR self-test rigs on the NVIDIA GPU, beside (or instead of) the SteamVR one. Each instance N is a game copy,
# a Proton prefix and a Monado (OpenXR) with a virtual headset of its own; nothing of SteamVR, the game folder or its
# prefix is written. The instances share the Steam client that is already running. Rootless.
#   build                  build Monado with the rig's patch into the rig folder (once; podman, about 6 minutes)
#   setup N DIST           (re)make instance N with the packaged build in DIST (<worktree>/dist)
#   ensure N DIST          setup N DIST, unless every DLL of DIST is already in instance N byte for byte; says which.
#                          A queue calls this before each run instead of trusting its own note of what it deployed
#   run N NAME MAX [args]  one game run: start Monado, launch, wait for the self-test's end or MAX seconds, collect; a
#                          launch with no BepInEx log after 100 s is started again once. It waits until the card has
#                          room (free memory, at most three instances), and is refused at once when that could take
#                          a full-length run; a run that ran out of the card's memory is marked VOID in result.txt
#   shards K LOG           split the steps of a full run's PeakXR-selftest.log into K lists of equal time, one per line,
#                          each for -peakxr-selftest-only: K instances then do a full run's steps in a K-th of the time
#   stop N                 stop instance N (its own processes only)
#   status                 what runs, with CPU, RAM and VRAM
#   remove [N]             delete instance N, or the whole rig folder
# Only self-test runs: `run` always adds -peakxr-selftest, whose progress guard keeps the player's profile untouched.
# Env: RIG_HOME, PEAK_DIR, RIG_PROTON (folder), RIG_CFG (cfg to start from), RIG_HZ (72), RIG_API (d3d11|vulkan),
# RIG_WINDOW (headless|desktop).
set -euo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
RIG_HOME="${RIG_HOME:-$HOME/.local/share/peakxr-rig2}"
STEAM="$HOME/.local/share/Steam"
PEAK_DIR="${PEAK_DIR:-$STEAM/steamapps/common/PEAK}"
PROTON="${RIG_PROTON:-$STEAM/compatibilitytools.d/Proton-CachyOS Latest-x86_64_v3}"
APP=3527290
MONADO="$RIG_HOME/monado/usr"
MONADO_SRPM="https://kojipkgs.fedoraproject.org/packages/monado/25.1.0%5E20261109git4f5025c/1.fc44/src/monado-25.1.0%5E20261109git4f5025c-1.fc44.src.rpm"
MONADO_SHA256=eb123be53177bd57fa287be01fced7ab8c42b4bc865030c22e1c02107970b87e
HOST_RUNTIME="/run/user/$(id -u)"

die() { printf '\033[1;31m[rig2] error:\033[0m %s\n' "$*" >&2; exit 1; }
say() { printf '[rig2] %s\n' "$*"; }

instance() {
    [[ ${1:-} =~ ^[1-9][0-9]?$ ]] || die "instance must be a number from 1 to 99"
    N=$1 I="$RIG_HOME/i$1" RUN="$HOST_RUNTIME/peakxr-rig/$1" UNIT="peakxr-rig-$1"
}
running() { systemctl --user is-active --quiet "$UNIT.scope"; }

# From the 448 saved gpu.csv files of b61 to b64 (8188 MiB card, used memory): one instance peaks at 2.9 to 3.6 GB, two
# at 5.5 GB (median), and any three at 7.8 GB whatever their lists: the driver then moves textures to RAM and they go
# on, one-step lists and full-run shards alike. What fails there is a VR start, whose eye images cannot be moved: 1 of
# 18 launches as the fourth (b62, s344a), none of 202 as the third, and 1 of 10 VR restarts inside a run beside two
# others (b64, L1-mouth, in vr.588; vr.261 restarts VR too). So three at most, of any length.
MOST=3
# Free memory (MiB, as nvidia-smi gives it) a launch needs: a game takes 2.0 GB by the title, and the fullest card a
# third one came up on had this much.
ROOM=2100
# Longer than this (s) is full length: a filtered run takes minutes, a third of a full run about 50. No launch waits
# for one of those to end.
FULL_LENGTH=1200
ROOM_WAIT=900
# No BepInEx log this long (s) after a launch is a hang: the ones that hung never wrote a line (#361).
SILENT=100

# Says why the card has no room for instance N's launch now; nothing when it has. Fails when waiting is no use.
no_room() {
    local n=$1 d others=0 short=0 free
    for d in "$RIG_HOME"/i[0-9]*; do
        [[ ${d##*/i} != "$n" ]] || continue
        (
            instance "${d##*/i}"
            running
        ) || continue
        others=$((others + 1))
        (($(cat "$d/max" 2>/dev/null || echo 0) > FULL_LENGTH)) || short=$((short + 1))
    done
    if ((others >= MOST)); then
        ((short > 0)) ||
            die "$others full-length instances run already (over $FULL_LENGTH s each) and the card holds $MOST: wait for one to end"
        echo "$others instances run already and the card holds $MOST"
        return
    fi
    ((others > 0)) || return 0
    free="$(nvidia-smi --query-gpu=memory.free --format=csv,noheader,nounits)" || die "nvidia-smi does not answer"
    ((free >= ROOM)) || echo "the card has $free MiB free and a launch needs $ROOM"
}

# Waits until the card has room for instance N, and returns holding the launch lock (fd 9), until the run's scope is up,
# so runs started together count each other.
wait_for_room() {
    local until=$((SECONDS + ROOM_WAIT)) why said=""
    while :; do
        exec 9> "$RIG_HOME/launch.lock"
        flock 9
        why="$(no_room "$1")" || exit 1
        [[ -n $why ]] || return 0
        # Not held while waiting: a silent launch beside this one takes it to start again.
        exec 9>&-
        [[ ! -e $I/stop ]] || die "instance $1 was stopped while it waited"
        ((SECONDS < until)) || die "no room after $ROOM_WAIT s: $why"
        [[ -n $said ]] || say "instance $1 waits: $why"
        said=1
        sleep 2
    done
}

# Monado from Fedora's source package, pinned, plus tools/rig2-monado.patch, which gives its "remote" headset a wear
# sensor, eye gaze and a haptics log. Built in a container, so the host needs no development packages.
cmd_build() {
    local w="$RIG_HOME/build"
    rm -rf "$w"
    mkdir -p "$w"
    cp "$HERE/rig2-monado.patch" "$w/rig2.patch"
    curl -sfL -o "$w/monado.src.rpm" "$MONADO_SRPM"
    echo "$MONADO_SHA256  $w/monado.src.rpm" | sha256sum -c --quiet || die "unexpected Monado source package"
    nice -n 19 podman build -q -t peakxr-monado-build - > /dev/null <<'IMAGE'
FROM registry.fedoraproject.org/fedora:44
RUN dnf -y -q install cmake ninja-build gcc-c++ glslc glslang-devel eigen3-devel vulkan-headers vulkan-loader-devel \
    cjson-devel hidapi-devel libusb1-devel systemd-devel libdrm-devel nanopb-devel stb_image_write-devel openxr-devel \
    mesa-libEGL-devel mesa-libGL-devel libX11-devel libxcb-devel libXrandr-devel wayland-devel wayland-protocols-devel \
    libbsd-devel zlib-devel openvr-devel python3 patch cpio && dnf clean all
IMAGE
    nice -n 19 podman run --rm -i --security-opt label=disable -v "$w:/w" -w /w peakxr-monado-build bash -e <<'BUILD'
rpm2cpio monado.src.rpm | cpio -idm --quiet
mkdir src && tar xf monado-*.tar.gz -C src --strip-components=1
(cd src && patch -p1 -s < ../monado-system-nanopb-stb.patch && patch -p1 -s < ../rig2.patch)
cmake -S src -B out -GNinja -DCMAKE_BUILD_TYPE=Release -DCMAKE_INSTALL_PREFIX=/usr -DCMAKE_INSTALL_LIBDIR=lib64/monado \
    -DGIT_DESC:STRING=peakxr-rig2 -DBUILD_TESTING=OFF -DXRT_HAVE_OPENCV=OFF -DXRT_HAVE_SDL2=OFF > cmake.log
ninja -C out -j4 > ninja.log
DESTDIR=/w/root ninja -C out install > install.log
mkdir root/lib && cp -L /usr/lib64/libopenvr_api.so.2.0.0 /usr/lib64/libprotobuf-nanopb.so.0 root/lib/
BUILD
    rm -rf "$RIG_HOME/monado"
    mv "$w/root" "$RIG_HOME/monado"
    rm -rf "$w"
    LD_LIBRARY_PATH="$RIG_HOME/monado/lib" ldd "$MONADO/bin/monado-service" | grep 'not found' && die "Monado misses libraries"
    say "Monado built in $RIG_HOME/monado"
}

cmd_setup() {
    instance "${1:-}"
    local dist="${2:?usage: setup N DIST}" cfg
    [[ -f $dist/PeakXR/BepInEx/plugins/PeakXR/PeakXR.dll ]] || die "no packaged build in $dist"
    running && die "instance $N runs"
    mkdir -p "$I"
    exec 8> "$I/run.lock"
    flock -n 8 || die "instance $N has a run waiting or ending"
    mkdir -p "$I/config/monado" "$I/config/openvr" "$I/config/openxr/1" "$I/runs"
    rm -rf "$I/game"
    mkdir "$I/game"
    # Copy on write: on btrfs the copy costs no space until a file changes.
    (cd "$PEAK_DIR" && find . -mindepth 1 -maxdepth 1 ! -name BepInEx -exec cp -a --reflink=auto -t "$I/game" {} +)
    mkdir -p "$I/game/BepInEx"
    cp -a --reflink=auto "$PEAK_DIR/BepInEx/core" "$PEAK_DIR/BepInEx/config" "$I/game/BepInEx/"
    cp -a "$dist/PeakXR/BepInEx/." "$I/game/BepInEx/"
    cfg="$I/game/BepInEx/config/com.thephaseless.peakxr.cfg"
    [[ -z ${RIG_CFG:-} ]] || cp "$RIG_CFG" "$cfg"
    # Never fall back to OpenVR: that would look for a running SteamVR.
    sed -i 's/^FallbackToOpenVR = true/FallbackToOpenVR = false/' "$cfg"
    sed -i 's/^OpenVRFallback = true/OpenVRFallback = false/' "$I/game/BepInEx/config/PeakXR.Preloader.cfg"
    cp "$cfg" "$I/peakxr.cfg"
    cp "$I/game/PEAK_Data/boot.config" "$I/boot.config"
    # config/ is the instance's XDG_CONFIG_HOME. Proton reads its OpenVR folder from it: Monado's own, never SteamVR's.
    printf '{"version":1,"jsonid":"vrpathreg","runtime":["%s"],"config":["%s"],"log":["%s"]}\n' \
        "$MONADO/share/st-openvr" "$I/config" "$I/config" > "$I/config/openvr/openvrpaths.vrpath"
    # The Linux OpenXR loader reads this one. XR_RUNTIME_JSON would reach the game's Windows loader too, which has to
    # find Proton's wineopenxr and cannot load Monado.
    printf '{"file_format_version":"1.0.0","runtime":{"name":"Monado","library_path":"%s"}}\n' \
        "$MONADO/lib64/monado/libopenxr_monado.so" > "$I/config/openxr/1/active_runtime.json"
    # Monado's "remote" device: a headset and two Index controllers that take poses and buttons over TCP.
    # 1536x1720 per eye is the SteamVR rig's eye texture. Each Monado has its own network namespace, so the port
    # is the same in every instance and closed to the host and the LAN.
    printf '{"active":"remote","remote":{"version":0,"port":4242,"view_count":2,"w_pixels":3072,"h_pixels":1720,"w_meters":0.13,"h_meters":0.07}}\n' \
        > "$I/config/monado/config_v0.json"
    sha256sum "$I/game/BepInEx/plugins/PeakXR/PeakXR.dll" | cut -c1-8 > "$I/build"
    say "instance $N ready: PeakXR.dll $(cat "$I/build")"
}

# Checks the DLLs themselves: a note of what was deployed goes stale as soon as anyone else sets the instance up (#422).
cmd_ensure() {
    instance "${1:-}"
    local dist="${2:?usage: ensure N DIST}" sum f why=""
    [[ -f $dist/PeakXR/BepInEx/plugins/PeakXR/PeakXR.dll ]] || die "no packaged build in $dist"
    while read -r sum f; do
        if [[ ! -f $I/game/BepInEx/$f ]]; then
            why="$f is missing"
        elif [[ $(sha256sum < "$I/game/BepInEx/$f") != "$sum  -" ]]; then
            why="$f differs"
        fi
        [[ -z $why ]] || break
    done < <(cd "$dist/PeakXR/BepInEx" && find . -name '*.dll' -exec sha256sum {} +)
    if [[ -z $why ]]; then
        say "instance $N already has the build in $dist (PeakXR.dll $(cut -c1-8 "$I/build" 2>/dev/null)), setup skipped"
        return
    fi
    say "instance $N: ${why#./}, setting it up again"
    cmd_setup "$N" "$dist"
}

# What the player's account and the first rig must look like before and after a run.
account_state() {
    sha256sum "$STEAM"/appcache/stats/UserGameStats_*_$APP.bin \
        "$STEAM/steamapps/compatdata/$APP/pfx/drive_c/users/steamuser/AppData/LocalLow/LandCrab/PEAK/quicksave.peak" \
        "$STEAM/config/loginusers.vdf" "$HOME/.config/openxr/1/active_runtime.json" \
        "$HOME/.config/openvr/openvrpaths.vrpath" 2>/dev/null | awk '{print $1}' | paste -sd' '
}

cmd_run() {
    instance "${1:-}"
    local name="${2:?usage: run N NAME MAX [args]}" max="${3:?usage: run N NAME MAX [args]}"
    shift 3
    [[ -d $I/game ]] || die "instance $N is not set up"
    running && die "instance $N runs already"
    # For the whole run: it may wait for room with no scope up yet, and nothing else may take or rebuild the instance.
    exec 8> "$I/run.lock"
    flock -w 30 8 || die "instance $N has a run already"
    rm -f "$I/stop"
    pgrep -x steam >/dev/null || die "Steam is not running"
    [[ $(cat /sys/class/power_supply/A*/online) == 1 ]] || die "not on AC power"
    local out="$I/runs/$name" before
    [[ ! -e $out ]] || die "$out exists"
    # Before the wait: whoever watches these for the new run must not read the last one's.
    rm -f "$I/game/BepInEx/PeakXR-selftest.log" "$I/game/BepInEx/LogOutput.log"
    wait_for_room "$N"
    echo "$max" > "$I/max"
    mkdir -p "$out" "$RUN"
    chmod 700 "$HOST_RUNTIME/peakxr-rig" "$RUN"
    rm -rf "$I/game/BepInEx/PeakXR-selftest"
    cp "$I/peakxr.cfg" "$I/game/BepInEx/config/com.thephaseless.peakxr.cfg"
    cp "$I/boot.config" "$I/game/PEAK_Data/boot.config"
    before="$(account_state)"
    local pid start end="" retried="" log="$I/game/BepInEx/PeakXR-selftest.log" silent=$SILENT
    # The first launch makes the Proton prefix before the game starts; a stop half way would leave it broken.
    [[ -f $I/compat/pfx/system.reg ]] || silent=300
    # Called with the launch lock held; lets it go once the scope is up.
    launch() {
        : > "$out/load.txt"
        # A scope of its own: stop ends exactly these processes, and systemd counts their CPU time and RAM.
        systemd-run --user --scope --collect --quiet --unit="$UNIT" -p TimeoutStopSec=10 \
            "$HERE/rig2.sh" _inner "$N" "$out" "$@" >> "$out/launch.log" 2>&1 8>&- 9>&- &
        pid=$! start=$SECONDS
        for _ in {1..50}; do running && break; sleep 0.1; done
        exec 9>&-
    }
    nvidia-smi --query-gpu=timestamp,utilization.gpu,memory.used,power.draw,clocks.sm --format=csv,noheader,nounits -l 2 \
        > "$out/gpu.csv" 2>/dev/null 8>&- 9>&- &
    local gpu=$!
    # shellcheck disable=SC2064 # the values of now
    trap "kill $gpu 2>/dev/null; systemctl --user stop '$UNIT.scope' 2>/dev/null" EXIT
    launch "$@"
    while [[ -z $end ]]; do
        sleep 2
        if grep -q '^summary:' "$log" 2>/dev/null; then end=SUMMARY
        elif ! kill -0 "$pid" 2>/dev/null; then end=GONE
        elif grep -q 'No XR runtime started' "$I/game/BepInEx/LogOutput.log" 2>/dev/null; then end=FLAT
        elif [[ ! -s $I/game/BepInEx/LogOutput.log ]] && ((SECONDS - start > silent)); then
            if [[ -n $retried ]]; then
                end=HUNG
            else
                say "instance $N: no BepInEx log after $silent s, starting it again"
                exec 9> "$RIG_HOME/launch.lock"
                flock 9
                systemctl --user stop "$UNIT.scope" 2>/dev/null || true
                wait "$pid" 2>/dev/null || true
                running && die "instance $N still runs"
                retried=" (started again after $silent s without a BepInEx log)"
                launch "$@"
            fi
        elif ((SECONDS - start > max)); then end=TIMEOUT
        fi
        if running; then
            echo "$SECONDS $(systemctl --user show "$UNIT.scope" -P CPUUsageNSec) $(systemctl --user show "$UNIT.scope" -P MemoryCurrent) $(awk '/MHz/{s+=$4;n++} END{printf "%.0f", s/n}' /proc/cpuinfo)" >> "$out/load.txt"
        fi
    done
    # The game quits by itself after the summary; its last log lines come then.
    [[ $end != SUMMARY ]] || for _ in {1..60}; do kill -0 "$pid" 2>/dev/null || break; sleep 1; done
    systemctl --user stop "$UNIT.scope" 2>/dev/null || true
    kill "$gpu" 2>/dev/null || true
    trap - EXIT
    cp "$log" "$I/game/BepInEx/LogOutput.log" "$out/" 2>/dev/null || true
    cp -r "$I/game/BepInEx/PeakXR-selftest" "$out/shots" 2>/dev/null || true
    python3 "$HERE/rig2-remote.py" haptics "$out/monado.log" > "$out/haptics.jsonl" || true
    cp "$I/compat/pfx/drive_c/users/steamuser/AppData/LocalLow/LandCrab/PEAK/Player.log" "$out/" 2>/dev/null || true
    {
        echo "$end after $((SECONDS - start)) s$retried, build $(cat "$I/build"), args: $*"
        grep -qs OUT_OF_DEVICE_MEMORY "$out/monado.log" &&
            echo "VOID: the card ran out of memory as VR started (Monado's log). Run it again"
        [[ $before == "$(account_state)" ]] && echo "account and rig 1 files unchanged" || echo "ACCOUNT OR RIG 1 FILES CHANGED"
        awk -F', *' '{n++; u+=$2; p+=$4; if($3>m)m=$3} END{if(n) printf "4070: util %.0f %%, VRAM max %d MiB, %.1f W mean\n", u/n, m, p/n}' "$out/gpu.csv"
        awk 'NR==1{t=$1;c=$2} {if($3>m)m=$3; f+=$4; n++; T=$1; C=$2} END{if(T>t) printf "CPU %.2f threads mean, RAM max %.1f GB, clock %.0f MHz mean\n", (C-c)/1e9/(T-t), m/1e9, f/n}' "$out/load.txt" 2>/dev/null
        grep '^summary:' "$out/PeakXR-selftest.log" 2>/dev/null
    } | tee "$out/result.txt"
}

# Runs inside the instance's scope.
cmd__inner() {
    instance "$1"
    local out=$2 api=(-force-d3d11) window=()
    shift 2
    [[ ${RIG_API:-d3d11} == vulkan ]] && api=(-force-vulkan)
    # Steam records pipelines into one folder for all; leave the first rig's alone.
    export DISABLE_VK_LAYER_VALVE_steam_fossilize_1=1
    export XDG_RUNTIME_DIR="$RUN" XDG_CONFIG_HOME="$I/config" VK_DRIVER_FILES=/usr/share/vulkan/icd.d/nvidia_icd.x86_64.json:/usr/share/vulkan/icd.d/nvidia_icd.i686.json
    rm -f "$RUN/monado_comp_ipc"
    # shellcheck disable=SC2016 # expanded by the inner sh
    # Its own network namespace keeps the remote device's port private; the game reaches Monado by a socket file.
    LD_LIBRARY_PATH="$RIG_HOME/monado/lib" \
        XRT_COMPOSITOR_NULL=1 XRT_COMPOSITOR_NULL_FPS="${RIG_HZ:-72}" XRT_NO_STDIN=1 \
        unshare --user --map-root-user --net sh -c 'ip link set lo up; exec "$0"' "$MONADO/bin/monado-service" \
        > "$out/monado.log" 2>&1 &
    local monado=$! i
    for ((i = 0; i < 100; i++)); do
        [[ -S $RUN/monado_comp_ipc ]] && break
        kill -0 $monado 2>/dev/null || die "monado-service ended: $(tail -3 "$out/monado.log")"
        sleep 0.1
    done
    [[ -S $RUN/monado_comp_ipc ]] || die "monado-service made no socket in 10 s"
    echo "$monado" > "$RUN/monado.pid"
    nsenter -t "$monado" -U -n --preserve-credentials python3 "$HERE/rig2-remote.py" follow "$I/game/BepInEx/LogOutput.log" \
        > "$out/remote.log" 2>&1 &
    for ((i = 0; i < 100; i++)); do grep -q ready "$out/remote.log" && break; sleep 0.1; done
    grep -q ready "$out/remote.log" || die "no headset: $(tail -1 "$out/remote.log")"

    unset XR_RUNTIME_JSON VR_OVERRIDE VR_PATHREG_OVERRIDE
    export STEAM_COMPAT_DATA_PATH="$I/compat" STEAM_COMPAT_CLIENT_INSTALL_PATH="$STEAM" SteamAppId=$APP SteamGameId=$APP \
        WINEDLLOVERRIDES="winhttp=n,b" PROTON_ENABLE_WAYLAND=0
    mkdir -p "$I/compat"
    if [[ ${RIG_WINDOW:-headless} == headless ]]; then
        # No window on the desktop: it cannot take the focus or the cursor, and the Radeon has nothing to draw for it.
        window=(gamescope --backend headless -W 1280 -H 720 --)
        unset WAYLAND_DISPLAY
    fi
    cd "$I/game"
    # Set here: gamescope has file capabilities, so the dynamic linker drops the variable on its way in.
    "${window[@]}" env LD_LIBRARY_PATH="$RIG_HOME/monado/lib" "$PROTON/proton" waitforexitandrun "$I/game/PEAK.exe" "${api[@]}" -peakxr-openxr -peakxr-selftest "$@" \
        > "$out/proton.log" 2>&1 || echo "game ended with $?"
    kill %1 %2 2>/dev/null || true
}

cmd_shards() {
    [[ ${1:-} =~ ^[1-9]$ && -f ${2:-} ]] || die "usage: shards K LOG"
    # Steps that only run when named stay out, as in a full run.
    sed -nE '/runs only when chosen by name/d; s/^(.+) (PASS|FAIL|SKIP)( \(partial\))? ([0-9.]+)s( .*)?$/\4\t\1/p' "$2" |
        awk -F'\t' -v k="$1" '{ t[NR] = $1; id[NR] = $2; all += $1 }
            END { for (i = 1; i <= NR; i++) { s = int(at / all * k); line[s] = line[s] (line[s] == "" ? "" : ",") id[i]; at += t[i] }
                  for (s = 0; s < k; s++) print line[s] }'
}

cmd_stop() {
    instance "${1:-}"
    # Ends a run still waiting for room, which has no scope yet.
    [[ ! -d $I ]] || touch "$I/stop"
    systemctl --user stop "$UNIT.scope" 2>/dev/null || true
    running && die "instance $N still runs"
    say "instance $N stopped"
}

cmd_status() {
    local d
    for d in "$RIG_HOME"/i[0-9]*; do
        [[ -d $d ]] || continue
        instance "${d##*/i}"
        if running; then
            say "$N: runs, build $(cat "$I/build"), RAM $(($(systemctl --user show "$UNIT.scope" -P MemoryCurrent) / 1048576)) MiB"
        else
            say "$N: stopped, build $(cat "$I/build" 2>/dev/null || echo none)"
        fi
    done
    nvidia-smi --query-gpu=utilization.gpu,memory.used,power.draw --format=csv
}

cmd_remove() {
    if [[ -n ${1:-} ]]; then
        instance "$1"
        running && die "instance $N runs"
        rm -rf "$I"
    else
        rm -rf "$RIG_HOME"
    fi
}

case "${1:-}" in
build | setup | ensure | run | shards | stop | status | remove | _inner) c=$1; shift; "cmd_$c" "$@" ;;
*) sed -n '2,/^set -/p' "${BASH_SOURCE[0]}" | sed '$d; s/^# \{0,1\}//' >&2; exit 2 ;;
esac
