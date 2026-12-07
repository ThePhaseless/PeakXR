#!/usr/bin/env bash
# Client B of the two-client MP self-test, run as another OS user on this machine with its own native Steam
# and Steam account (#182). If sudo needs a password to run as that user, the password comes on stdin.
#   check [--modded]    read-only OK/WARN/BLOCK lines: B's install, builds, launch options, processes, A's side
#   prep [--modded]     snapshot B's install, give B the loader and MpObserver (and PeakXR flat with --modded),
#                       make a fresh MP_DIR and grant B's user the X display
#   start [game args]   launch B's Steam and PEAK; wait for lobby.json (b-observer.jsonl under -mprole a-host)
#   teardown <out-dir>  stop B, revoke the X grant, collect logs, restore B's install as found, remove MP_DIR
# Env: B_USER (required), B_DIR, MP_DIR, PEAK_DIR, DISPLAY, B_ENV (extra NAME=value for B's Steam), B_WAIT.
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
APP=3527290
MP_DIR="${MP_DIR:-/tmp/peakxr-mp-shared}"
PEAK_DIR="${PEAK_DIR:-$HOME/.local/share/Steam/steamapps/common/PEAK}"
# A's own file, outside MP_DIR, so the revoke never depends on sudo.
XFLAG="${XDG_RUNTIME_DIR:-/tmp}/peakxr-mp-b.xhost-added"
# Paths in B_DIR the test install touches; prep snapshots them and teardown restores them.
MANAGED=(BepInEx winhttp.dll doorstop_config.ini .doorstop_version PEAK_Data/PeakXR.Preloader.state)
LOADER=(BepInEx/core winhttp.dll doorstop_config.ini .doorstop_version)
PW=""

die() { printf '\033[1;31m[mp-b] error:\033[0m %s\n' "$*" >&2; exit 1; }
err() { printf '\033[1;31m[mp-b] error:\033[0m %s\n' "$*" >&2; }
say() { printf '[mp-b] %s\n' "$*"; }

usage() {
    cat >&2 <<'EOF'
usage: tools/mp-b.sh check [--modded]
       tools/mp-b.sh prep [--modded]
       tools/mp-b.sh start [game args...]
       tools/mp-b.sh teardown <out-dir>
Client B of the two-client MP self-test as another OS user (docs/testing.md).
Env: B_USER (required), B_DIR (B's PEAK folder), MP_DIR (default /tmp/peakxr-mp-shared, the -mpdir in B's
launch options), PEAK_DIR (A's PEAK folder), DISPLAY, B_ENV (extra NAME=value words for B's Steam),
B_WAIT (start's deadline in seconds, default 900).
If sudo needs a password to run as B_USER, pass the password file on stdin.
EOF
    exit 2
}

init() {
    [[ -n ${B_USER:-} ]] || die "B_USER is not set (B's OS user)"
    B_HOME="$(getent passwd "$B_USER" | cut -d: -f6)" || true
    [[ -n $B_HOME ]] || die "no OS user $B_USER"
    B_DIR="${B_DIR:-$B_HOME/.local/share/Steam/steamapps/common/PEAK}"
    B_LIB="$(dirname "$(dirname "$B_DIR")")"
    SNAP="$B_HOME/.cache/peakxr-mp-b"
}

# Invariant: no command run through asb reads stdin. Lists go in as arguments; files come out with `asb cat`.
# printf is a builtin, so the password never shows in ps. -k makes sudo ignore a cached credential and always
# read the password line, so the line never reaches the command.
asb() {
    if [[ -n $PW ]]; then
        printf '%s\n' "$PW" | sudo -k -S -p '' -u "$B_USER" -H -- "$@"
    else
        sudo -n -u "$B_USER" -H -- "$@" </dev/null
    fi
}

# Reads stdin only when sudo needs a password; returns 1 (never exits) so teardown can go on without sudo.
sudo_init() {
    if sudo -n -u "$B_USER" -H true </dev/null 2>/dev/null; then
        PW=""
        return 0
    fi
    IFS= read -r PW || true
    if [[ -z $PW ]]; then
        err "sudo needs a password to run as $B_USER: pass the password file on stdin (tools/mp-b.sh <cmd> < <file>)"
        return 1
    fi
    if ! asb true 2>/dev/null; then
        err "sudo as $B_USER failed (wrong password?)"
        return 1
    fi
}

# sums <out-file> <path>...: sha256 of every file under the paths (relative to B_DIR), sorted, as B.
# prep and teardown both use it, so the two lists compare byte for byte. No paths gives an empty file.
sums() {
    # shellcheck disable=SC2016 # expanded by the bash that runs as B
    asb bash -c 'set -o pipefail; out=$1 dir=$2; shift 2; cd "$dir" || exit 1
        if (($#)); then find "$@" -type f -print0 | LC_ALL=C sort -z | xargs -0 -r sha256sum; fi > "$out"' \
        _ "$1" "$B_DIR" "${@:2}"
}

# peak_data_files <state-file>: the PEAK_Data files a preloader state file lists, one per line, with the
# preloader's own guard (RuntimeInstaller.LoadState): no "..", nothing rooted.
peak_data_files() {
    # shellcheck disable=SC2016 # awk's own fields
    asb awk -F'\t' '!/^#/ && NF == 2 { p = $2; sub(/\r$/, "", p); gsub(/\\/, "/", p)
        if (p != "" && p !~ /\.\./ && p !~ /^\//) print "PEAK_Data/" p }' "$1" 2>/dev/null || true
}

b_game_runs() { pgrep -u "$B_USER" -f 'PEAK\.exe' >/dev/null; }
b_steam_runs() { pgrep -u "$B_USER" -x steam >/dev/null; }

# acf_get <key>: a number from an appmanifest on stdin.
acf_get() { grep -m1 -oP "\"$1\"\\s+\"\\K[0-9]+" || echo unknown; }

has_x_grant() {
    local list
    list="$(xhost 2>/dev/null)" || return 1
    grep -qxF "SI:localuser:$B_USER" <<<"$list"
}

# wait_gone <test-fn> <seconds> <what>: poll every 2 s until the test fails; prints what ended the wait.
wait_gone() {
    local end=$((SECONDS + $2))
    while "$1"; do
        if ((SECONDS >= end)); then
            say "$3: still running after $2 s (deadline)"
            return 1
        fi
        sleep 2
    done
    say "$3: gone"
}

blocks=0
ok() { say "OK    $*"; }
warn() { say "WARN  $*"; }
block() {
    say "BLOCK $*"
    blocks=$((blocks + 1))
}
info() { say "      $*"; }

# Read-only. Called under `if`/`||`, so errexit is off and every line prints; exits 1 at the end on any BLOCK.
cmd_check() {
    local modded=0 a_acf b_acf a_build b_build a_ver b_ver line opts="" list f d
    case ${1:-} in --modded) modded=1 ;; "") ;; *) usage ;; esac
    blocks=0

    ok "B's OS user $B_USER exists"
    if asb test -f "$B_DIR/PEAK.exe"; then ok "B's PEAK is installed (B_DIR)"; else block "no PEAK.exe in B_DIR ($B_DIR)"; fi

    a_acf="$(cat "$PEAK_DIR/../../appmanifest_$APP.acf" 2>/dev/null)" || a_acf=""
    b_acf="$(asb cat "$B_LIB/appmanifest_$APP.acf" 2>/dev/null)" || b_acf=""
    a_build="$(acf_get buildid <<<"$a_acf")"
    b_build="$(acf_get buildid <<<"$b_acf")"
    a_ver="$(head -n1 "$PEAK_DIR/version.txt" 2>/dev/null)" || a_ver=unknown
    b_ver="$(asb head -n1 "$B_DIR/version.txt" 2>/dev/null)" || b_ver=unknown
    if [[ $a_build == "$b_build" && $a_build != unknown ]]; then
        ok "same PEAK build on A and B: $a_build ($a_ver)"
    else
        warn "PEAK builds differ: A $a_build ($a_ver), B $b_build ($b_ver); B's Steam updates PEAK on start; start waits for it"
    fi

    for d in plugins patchers; do
        list="$(asb ls -1 "$B_DIR/BepInEx/$d" 2>/dev/null | paste -sd' ')" || list=""
        info "B's BepInEx/$d: ${list:-none}"
    done
    for f in winhttp.dll BepInEx/core; do
        if asb test -e "$B_DIR/$f"; then info "B has $f"; else info "B has no $f"; fi
    done
    list="$(peak_data_files "$B_DIR/PEAK_Data/PeakXR.Preloader.state" | paste -sd' ')"
    info "files B's preloader state lists: ${list:-none}"

    # shellcheck disable=SC2016 # $HOME is B's, expanded by the bash that runs as B
    while IFS= read -r line; do
        if [[ $line == *-mpobs* && $line == *winhttp=n,b* && $line == *"-mpdir $MP_DIR"* ]]; then opts="$line"; fi
    done < <(asb bash -c 'grep -h "\"LaunchOptions\"" "$HOME"/.steam/steam/userdata/*/config/localconfig.vdf' 2>/dev/null || true)
    if [[ -n $opts ]]; then
        ok "B's launch options:$(tr -s '\t' ' ' <<<"$opts")"
    else
        block "B's PEAK launch options lack -mpobs, winhttp=n,b or -mpdir $MP_DIR; set them in B's Steam to:"
        info "WINEDLLOVERRIDES=\"winhttp=n,b\" %command% -mpobs -force-vulkan -mpdir $MP_DIR"
    fi

    if b_game_runs; then block "B's game runs"; else ok "B's game is not running"; fi
    if b_steam_runs; then warn "B's Steam runs; start needs it stopped (teardown stops it)"; else ok "B's Steam is not running"; fi
    if asb test -e "$SNAP/found.tar"; then warn "an earlier prep was not torn down (snapshot in B's ~/.cache/peakxr-mp-b)"; fi

    if [[ -f $ROOT/dist/MpObserver/MpObserver.dll ]]; then ok "dist/MpObserver built"; else block "no dist/MpObserver/MpObserver.dll: mise run build-observer"; fi
    if ((modded)); then
        if [[ -d $ROOT/dist/PeakXR/BepInEx/plugins/PeakXR && -d $ROOT/dist/PeakXR/BepInEx/patchers/PeakXR ]]; then
            ok "dist/PeakXR packaged"
        else
            block "no dist/PeakXR/BepInEx/{plugins,patchers}/PeakXR: mise run package"
        fi
    fi
    for f in "${LOADER[@]}"; do
        [[ -e $PEAK_DIR/$f ]] || block "A's PEAK_DIR has no $f (install BepInExPack_PEAK on A)"
    done

    if [[ -n ${DISPLAY:-} ]]; then
        ok "DISPLAY=$DISPLAY"
        if has_x_grant; then info "xhost lists SI:localuser:$B_USER"; else info "xhost does not list SI:localuser:$B_USER"; fi
    else
        block "DISPLAY is not set (prep, start and teardown need it)"
    fi
    if [[ -e $XFLAG ]]; then info "the X-grant flag exists (prep added the grant)"; fi

    if [[ -e $MP_DIR ]]; then info "$MP_DIR exists, owner $(stat -c %U "$MP_DIR"); prep moves it aside"; else info "$MP_DIR absent"; fi

    for d in /tmp/dumps /tmp/steam; do
        if [[ -O $d ]] && ! asb test -w "$d"; then
            warn "$d belongs to A ($(stat -c '%U %A' "$d")) and B cannot write there; if B's Steam fails early, look for $d in steam-b.log"
        fi
    done

    ((blocks == 0))
}

cmd_prep() {
    local modded=0 p
    local -a cand=() paths=()
    case ${1:-} in --modded) modded=1 ;; "") ;; *) usage ;; esac
    cmd_check "$@" || die "check found a BLOCK; fix it first"
    if asb test -e "$SNAP/found.tar"; then die "an earlier prep was not torn down: run teardown <out-dir> first"; fi

    # Snapshot B's install as found, as B.
    asb mkdir -p "$SNAP"
    mapfile -t cand < <(printf '%s\n' "${MANAGED[@]}"; peak_data_files "$B_DIR/PEAK_Data/PeakXR.Preloader.state")
    while IFS= read -r p; do
        if asb test -e "$B_DIR/$p"; then paths+=("$p"); fi
    done < <(printf '%s\n' "${cand[@]}" | awk 'NF && !seen[$0]++')
    # shellcheck disable=SC2016 # expanded by the bash that runs as B
    asb bash -c 'out=$1; shift; if (($#)); then printf "%s\n" "$@"; fi > "$out"' _ "$SNAP/found.paths" "${paths[@]}"
    asb tar -C "$B_DIR" -cpf "$SNAP/found.tar.part" -T "$SNAP/found.paths"
    sums "$SNAP/found.sha256" "${paths[@]}"
    # found.tar appears last: teardown restores (and first deletes) only from a complete snapshot.
    asb mv "$SNAP/found.tar.part" "$SNAP/found.tar"
    say "snapshot of B's install: ${#paths[@]} paths"

    # Stage in B's target layout; B cannot read A's home.
    stage="$(mktemp -d /tmp/peakxr-b-stage.XXXXXX)"
    trap 'rm -rf "$stage"' EXIT
    mkdir -p "$stage/BepInEx/plugins/MpObserver" "$stage/BepInEx/config"
    for p in "${LOADER[@]}"; do cp -r "$PEAK_DIR/$p" "$stage/$p"; done
    cp "$ROOT/dist/MpObserver/MpObserver.dll" "$stage/BepInEx/plugins/MpObserver/"
    if ((modded)); then
        mkdir -p "$stage/BepInEx/patchers"
        cp -r "$ROOT/dist/PeakXR/BepInEx/plugins/PeakXR" "$stage/BepInEx/plugins/"
        cp -r "$ROOT/dist/PeakXR/BepInEx/patchers/PeakXR" "$stage/BepInEx/patchers/"
        printf '[Runtime]\nMode = Disabled\n' >"$stage/BepInEx/config/PeakXR.Preloader.cfg"
    fi
    chmod -R a+rX "$stage"

    # Install as B, so the files stay B's. PEAK_Data stays alone: teardown puts the state file back.
    # shellcheck disable=SC2016 # expanded by the bash that runs as B
    asb bash -c 'set -e; cd "$1"
        rm -rf BepInEx/core BepInEx/plugins BepInEx/patchers BepInEx/config/com.thephaseless.peakxr.cfg BepInEx/config/PeakXR.Preloader.cfg
        cp -r "$2"/. .' _ "$B_DIR" "$stage"

    if [[ -e $MP_DIR || -L $MP_DIR ]]; then
        [[ -O $MP_DIR ]] || die "$MP_DIR exists and is not yours; remove it first"
        p="$MP_DIR.old-$(date +%s)"
        mv "$MP_DIR" "$p"
        say "moved the old $MP_DIR aside to $p"
    fi
    # No .peakxr-mp marker: neither client then clears the folder or writes a file the other owns.
    mkdir -m 1777 "$MP_DIR"

    if has_x_grant; then
        say "B's user already has the X display; teardown leaves that grant"
    else
        # Flag first: a flag without a grant only makes teardown revoke nothing.
        touch "$XFLAG"
        xhost +SI:localuser:"$B_USER" >/dev/null
        say "granted B's user the X display (teardown revokes it)"
    fi

    local b_acf
    b_acf="$(asb cat "$B_LIB/appmanifest_$APP.acf" 2>/dev/null)" || b_acf=""
    say "ready: B $( ((modded)) && echo modded || echo vanilla), B's build $(acf_get buildid <<<"$b_acf"), MP_DIR $MP_DIR, ${#paths[@]} found paths kept"
}

cmd_start() {
    local want=lobby.json arg t0 now m b_acf ended="" seen=0 next
    asb test -e "$SNAP/found.tar" || die "no snapshot of B's install: run prep first"
    if b_steam_runs; then die "B's Steam already runs; run teardown, then prep"; fi
    [[ -d $MP_DIR ]] || die "$MP_DIR missing: run prep first"
    [[ -n ${DISPLAY:-} ]] || die "DISPLAY is not set"
    for arg in "$@"; do [[ $arg == a-host ]] && want=b-observer.jsonl; done

    t0="$(date +%s)"
    # setsid -f keeps sudo, and with it B's PAM session (bus, pipewire), alive for Steam's whole life.
    if [[ -n $PW ]]; then
        printf '%s\n' "$PW" | setsid -f bash "${BASH_SOURCE[0]}" _launch "$@" >>"$MP_DIR/steam-b.log" 2>&1
    else
        setsid -f bash "${BASH_SOURCE[0]}" _launch "$@" </dev/null >>"$MP_DIR/steam-b.log" 2>&1
    fi
    say "B's Steam launching (log $MP_DIR/steam-b.log); waiting up to ${B_WAIT:-900} s for $want"

    next=$((t0 + 30))
    while :; do
        now="$(date +%s)"
        if m="$(stat -c %Y "$MP_DIR/$want" 2>/dev/null)" && ((m >= t0)); then
            ended=success
            break
        fi
        if b_game_runs; then
            seen=1
        elif ((seen)); then
            ended="failure: B's PEAK.exe started and exited"
            break
        fi
        if ((now - t0 >= 60)) && ! b_steam_runs; then
            ended="failure: B's Steam is not running (see $MP_DIR/steam-b.log)"
            break
        fi
        if ((now - t0 >= ${B_WAIT:-900})); then
            ended="deadline"
            break
        fi
        if ((now >= next)); then
            b_acf="$(asb cat "$B_LIB/appmanifest_$APP.acf" 2>/dev/null)" || b_acf=""
            say "$((now - t0)) s: B's build $(acf_get buildid <<<"$b_acf"), StateFlags $(acf_get StateFlags <<<"$b_acf"), PEAK $(b_game_runs && echo running || echo 'not running')"
            next=$((now + 30))
        fi
        sleep 2
    done
    say "wait ended after $(($(date +%s) - t0)) s: $ended"
    [[ $ended == success ]]
}

# Private: runs detached from start, as the one sudo that owns B's session.
cmd_launch() {
    # shellcheck disable=SC2086 # B_ENV is a list of NAME=value words, split on purpose
    # shellcheck disable=SC2016 # expanded by the bash that runs as B
    asb env -u XAUTHORITY -u WAYLAND_DISPLAY DISPLAY="$DISPLAY" ${B_ENV:-} \
        bash -c 'umask 022; exec steam -applaunch '"$APP"' "$@" </dev/null' _ "$@"
}

# Teardown parts: return 0 done, 3 skipped, anything else failed. Each checks its own commands.
part_stop_game() {
    b_game_runs || return 3
    say "waiting up to 90 s for B's game to quit (it quits on a-done.json)"
    wait_gone b_game_runs 90 "B's game" && return 0
    ((nosudo)) && { err "no sudo as $B_USER: cannot stop B's game"; return 1; }
    asb pkill -TERM -u "$B_USER" -f 'PEAK\.exe' || true
    wait_gone b_game_runs 20 "B's game after SIGTERM"
}

part_stop_steam() {
    b_steam_runs || return 3
    ((nosudo)) && { err "no sudo as $B_USER: cannot stop B's Steam"; return 1; }
    asb timeout 30 env -u XAUTHORITY DISPLAY="${DISPLAY:-}" steam -shutdown >/dev/null 2>&1 || true
    wait_gone b_steam_runs 60 "B's Steam after steam -shutdown" && return 0
    asb pkill -TERM -u "$B_USER" -x steam || true
    wait_gone b_steam_runs 15 "B's Steam after SIGTERM"
}

part_revoke() {
    [[ -e $XFLAG ]] || return 3
    if ! xhost -SI:localuser:"$B_USER" >/dev/null; then
        err "xhost -SI:localuser:$B_USER failed (DISPLAY=${DISPLAY:-unset}); the grant may still be open"
        return 1
    fi
    rm -f "$XFLAG"
}

part_collect() {
    local s=0 src name snap_t
    mkdir -p "$out/mpdir" "$out/B" || return 1
    if [[ -d $MP_DIR ]]; then
        if cp -a "$MP_DIR/." "$out/mpdir/"; then mp_saved=1; else err "copying $MP_DIR failed"; s=1; fi
    else
        say "note: no $MP_DIR"
    fi
    if ((nosudo)); then
        err "no sudo as $B_USER: B's logs not collected"
        return 1
    fi
    # The snapshot's time is this run's prep; 0 once restore has removed it.
    snap_t="$(asb stat -c %Y "$SNAP/found.tar" 2>/dev/null)" || snap_t=0
    for src in "$B_DIR/BepInEx/LogOutput.log" \
        "$B_LIB/compatdata/$APP/pfx/drive_c/users/steamuser/AppData/LocalLow/LandCrab/PEAK/Player.log"; do
        name="$(basename "$src")"
        # A copy made since this prep is the run's own: a rerun after restore (even a
        # failed one) would copy B's pre-test log over it. An older copy is another run's.
        if [[ -f $out/B/$name ]] && (($(stat -c %Y "$out/B/$name") > snap_t)); then
            say "note: kept $out/B/$name from an earlier teardown"
        elif ! asb test -f "$src"; then
            say "note: B has no $name"
            rm -f "$out/B/$name"
        elif ! asb cat "$src" >"$out/B/$name"; then
            # A partial copy must not pass for the run's log on a rerun.
            rm -f "$out/B/$name"
            err "copying B's $name failed"
            s=1
        fi
    done
    return "$s"
}

part_restore() {
    local fp
    local -a found=() union=()
    ((nosudo)) && { err "no sudo as $B_USER: cannot restore B's install"; return 1; }
    asb test -e "$SNAP/found.tar" || return 3
    fp="$(asb cat "$SNAP/found.paths")" || { err "cannot read the snapshot's path list"; return 1; }
    [[ -z $fp ]] || mapfile -t found <<<"$fp"
    mapfile -t union < <(printf '%s\n' "${MANAGED[@]}" "${found[@]}"; peak_data_files "$B_DIR/PEAK_Data/PeakXR.Preloader.state")
    # shellcheck disable=SC2016 # expanded by the bash that runs as B
    asb bash -c 'cd "$1" || exit 1; shift; rm -rf -- "$@"' _ "$B_DIR" "${union[@]}" || { err "removing the test install failed"; return 1; }
    asb tar -xpf "$SNAP/found.tar" -C "$B_DIR" || { err "extracting the snapshot failed"; return 1; }
    sums "$SNAP/now.sha256" "${found[@]}" || { err "hashing the restored install failed"; return 1; }
    if asb cmp -s "$SNAP/found.sha256" "$SNAP/now.sha256"; then
        say "B's install restored as found (${#found[@]} paths, sha256 equal)"
        # Named one by one: a glob would expand on A's side, which cannot read B's home.
        asb rm -f "$SNAP/found.tar" "$SNAP/found.paths" "$SNAP/found.sha256" "$SNAP/now.sha256" || return 1
    else
        err "B's install differs from the snapshot after the restore (snapshot kept):"
        asb diff "$SNAP/found.sha256" "$SNAP/now.sha256" || true
        return 1
    fi
}

part_rm_mpdir() {
    [[ -e $MP_DIR ]] || return 3
    if ((!mp_saved)); then
        err "kept $MP_DIR: its files were not copied to $out/mpdir"
        return 1
    fi
    rm -rf -- "$MP_DIR" 2>/dev/null || true
    if [[ -e $MP_DIR ]]; then
        err "left in $MP_DIR:"
        ls -la "$MP_DIR" >&2 || true
        return 1
    fi
}

cmd_teardown() {
    [[ $# -eq 1 && -n $1 ]] || usage
    out="$1" rc=0 nosudo=0 mp_saved=0
    local -a summary=()
    local s label fn
    if ! sudo_init; then
        nosudo=1
        rc=1
    fi
    for label in "stop B's game:part_stop_game" "stop B's Steam:part_stop_steam" "revoke the X grant:part_revoke" \
        "collect logs:part_collect" "restore B's install:part_restore" "remove MP_DIR:part_rm_mpdir"; do
        fn="${label##*:}"
        label="${label%:*}"
        s=0
        "$fn" || s=$?
        case $s in
            0) summary+=("$label: done") ;;
            3) summary+=("$label: skipped") ;;
            *)
                summary+=("$label: FAILED")
                rc=1
                ;;
        esac
    done
    for s in "${summary[@]}"; do say "$s"; done
    return "$rc"
}

cmd="${1:-}"
shift || true
case $cmd in
    check)
        init
        sudo_init || exit 1
        if cmd_check "$@"; then exit 0; else exit 1; fi
        ;;
    prep)
        init
        sudo_init || exit 1
        cmd_prep "$@"
        ;;
    start)
        init
        sudo_init || exit 1
        cmd_start "$@"
        ;;
    _launch)
        init
        sudo_init || exit 1
        cmd_launch "$@"
        exit $?
        ;;
    teardown)
        init
        cmd_teardown "$@" || exit 1
        ;;
    *) usage ;;
esac
