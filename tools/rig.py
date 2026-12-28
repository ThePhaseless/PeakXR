#!/usr/bin/env python3
"""PeakXR's VR self-test on XRMimic, an OpenXR runtime that simulates the headset (#474). Direct3D 11, one client.

  rig.py N NAME MAX [game args]   one run of at most MAX seconds with this checkout's dist/ (mise run package), in its
                                  own copy of the game; the results land in <RIG_XR_HOME>/i<N>/runs/NAME
  rig.py --self-check

On Linux each run is a podman container, peakxr-rig-N with N from 1 to 3 (2 on Direct3D 12), and `podman rm -f
peakxr-rig-N` stops it. A number is in use until its results are written. On Windows the game runs as it is, one at a time
(N is 1). Steam has to run, offline. Exit status 0: the self-test reached its summary on XRMimic (failed steps are in the summary).
Env: RIG_XRMIMIC (XRMimic's package, default <RIG_XR_HOME>/xrmimic), RIG_XR_HOME, PEAK_DIR, STEAM_DIR, RIG_BEPINEX (folder
that holds BepInEx/ and winhttp.dll; an r2modman profile, say), RIG_PROTON, RIG_API (-force-d3d11, -force-d3d12 or
-force-vulkan). docs/testing.md. Standard library only.
"""
import datetime, hashlib, http.client, importlib, json, math, os, re, shutil, signal, subprocess, sys, threading, time
from pathlib import Path

remote = importlib.import_module("rig2-remote")  # the virtual wearer and the loop that follows the game's log

WINDOWS = os.name == "nt"
HERE = Path(__file__).resolve().parent
DIST = HERE.parent / "dist/PeakXR/BepInEx"
HOME = Path.home()
RIG_XR_HOME = Path(os.environ.get("RIG_XR_HOME") or (HOME / ("AppData/Local" if WINDOWS else ".local/share") / "peakxr-rig")).absolute()
STEAM = Path(os.environ.get("STEAM_DIR") or ("C:/Program Files (x86)/Steam" if WINDOWS else HOME / ".local/share/Steam"))
PEAK_DIR = Path(os.environ.get("PEAK_DIR") or STEAM / "steamapps/common/PEAK")
BEPINEX = Path(os.environ.get("RIG_BEPINEX") or PEAK_DIR)
PROTON = Path(os.environ.get("RIG_PROTON") or STEAM / "compatibilitytools.d/Proton-CachyOS Latest-x86_64_v3")
XRMIMIC = Path(os.environ.get("RIG_XRMIMIC") or RIG_XR_HOME / "xrmimic").resolve()  # through a link, to the build's name
APP = "3527290"
API = os.environ.get("RIG_API", "-force-d3d11")
# Three fill an 8 GB card (measured with tools/rig2.sh, docs/testing.md). On Direct3D 12 a game takes 3.1 GB, and on a full
# card the game can freeze for good in NVIDIA's Linux driver. Windows has one set of game settings.
MOST = 1 if WINDOWS else 2 if API == "-force-d3d12" else 3
SILENT = 300  # s without a BepInEx log are a hang (#361); a first run makes its Proton prefix before that log

# rig2's headset, so pictures and frame times compare. preset resets the rest, so it comes first.
HEADSET = """preset=index
refresh_rates=72
eye_width=1536
eye_height=1720
fov_left=-55.03
fov_right=49.96
fov_up=55.03
fov_down=-55.03
extensions=XR_EXT_eye_gaze_interaction,XR_EXT_local_floor,XR_EXT_palm_pose,XR_EXT_user_presence,XR_KHR_visibility_mask,XR_KHR_composition_layer_depth
"""
# XRMimic is told the aim pose and tilts the grip up from it by GRIP_TILT_DEG (its sim.rs); rig-drive poses are grips.
TILT = (-math.sin(math.radians(20)), 0, 0, math.cos(math.radians(20)))


def text(path):
    return path.read_text("utf-8", "replace") if path.exists() else ""


def win(path):
    """The path as the game sees it: Wine shows / as drive Z."""
    return str(path) if WINDOWS else "Z:" + str(path).replace("/", "\\")


def user(rig):
    """The wearer as XRMimic's POST /v1/user takes them, whole each time, so nothing stays held by accident."""

    def look(q):
        x, y, z = remote.turn(q, (0, 0, -1))
        return [math.atan2(-x, -z), math.asin(max(-1.0, min(1.0, y)))]

    def hand(h):
        held = {"thumbstick_click": "thumbstick", "button_lower": "a", "button_upper": "b", "menu": "system"}
        touch = {"trigger": "trigger", "thumbstick": "thumbstick", "button_lower": "a", "button_upper": "b", "trackpad": "trackpad"}
        return {
            "put": {"position": h.at, "orientation": remote.times(h.turned, TILT)},
            "input": {"trigger": h.trigger, "squeeze": h.grip, "thumbstick": h.stick, "trackpad_click": h.pad > 0}
            | {key: name in h.down for key, name in held.items()}
            | {key + "_touch": name in h.touched for key, name in touch.items()},
        }

    yaw, pitch = look(rig.turned)
    return {"head": rig.head, "yaw": yaw, "pitch": pitch, "eyes": look(rig.gaze), "eyes_tracked": rig.gazing,
            "present": rig.worn, "left": hand(rig.hands["left"]), "right": hand(rig.hands["right"])}


class Driver(threading.Thread):
    """Wears the headset: does what the game's log asks for, through XRMimic's control API."""

    def __init__(self, out, log):
        super().__init__(daemon=True)
        self.address, self.log, self.out = out / "control.txt", log, open(out / "remote.log", "w")
        self.rig, self.said, self.met = remote.Rig(), None, False

    def run(self):
        remote.obey(self.log, self.rig, self.send, self.again, self.out)

    def again(self):
        if self.said != "headset connected":
            self.send()

    def send(self):
        # XRMimic keeps the wearer from one VR session to the next, so a VR restart needs nothing here.
        try:
            link = http.client.HTTPConnection(self.address.read_text(), timeout=5)
            link.request("POST", "/v1/user", json.dumps(user(self.rig)))
            answer = link.getresponse()
            said = "headset connected" if answer.status == 200 else f"{answer.status} {answer.read().decode()}"
            link.close()
        except (OSError, http.client.HTTPException) as e:
            said = f"no headset: {type(e).__name__}"
        self.met |= said == "headset connected"
        if said != self.said:
            print(said, file=self.out, flush=True)
        self.said = said


def clocks():
    """The time of day, and the clock XRMimic's log counts on, which nothing keeps in step with it."""
    return time.time(), time.perf_counter() if WINDOWS else time.clock_gettime(time.CLOCK_MONOTONIC_RAW)


def haptics(log, pace=1):
    """The pulses in XRMimic's log as rows for tools/haptics-check.py. The log counts from its first line, and its last
    one is as old as the file; pace is the time of day that passes in a second of the log (over an hour, 17 millionths
    put the pulses 60 ms off, and the check allows 20)."""
    lines = re.findall(r"^\[ *([\d.]+)\] (.*)$", text(log), re.M)
    if not lines:
        return []
    start = log.stat().st_mtime - float(lines[-1][0]) * pace

    def row(at, **fields):
        at = datetime.datetime.fromtimestamp(start + float(at) * pace, datetime.timezone.utc)
        return {"at": at.isoformat(timespec="milliseconds"), **fields}

    rows = [row(lines[0][0], recording=True)]
    for at, line in lines:
        m = re.fullmatch(r"haptic: (left|right) hand ([\d.]+) at (any|\d+) Hz (?:for (\d+) ms|until stopped)", line)
        if m and float(m[2]):
            hz = 0 if m[3] == "any" else int(m[3])
            rows.append(row(at, hand=m[1], duration_s=int(m[4] or 0) / 1000, frequency=hz, amplitude=float(m[2])))
    return rows + [row(lines[-1][0], recording=False)]


def install(game):
    """The installed game and BepInEx with this checkout's build and no other mod, anew for every run."""
    if WINDOWS:  # copies only what changed
        quiet = ["/MT", "/R:1", "/W:1", "/NFL", "/NDL", "/NJH", "/NJS", "/NP"]
        if subprocess.run(["robocopy", PEAK_DIR, game, "/MIR", "/XD", "BepInEx", *quiet]).returncode >= 8:
            sys.exit("robocopy failed")
        shutil.rmtree(game / "BepInEx", ignore_errors=True)
    else:  # copy on write: free on btrfs
        shutil.rmtree(game)
        game.mkdir()
        files = [p for p in PEAK_DIR.iterdir() if p.name != "BepInEx"]
        subprocess.run(["cp", "-a", "--reflink=auto", "-t", game, *files], check=True)
    for name in ("winhttp.dll", "doorstop_config.ini"):
        shutil.copy2(BEPINEX / name, game)
    for name in ("core", "config"):
        shutil.copytree(BEPINEX / "BepInEx" / name, game / "BepInEx" / name)
    shutil.copytree(DIST, game / "BepInEx", dirs_exist_ok=True)


def nvidia():
    """podman arguments for the host's NVIDIA driver, whatever its version: libraries, Vulkan and EGL files, devices."""
    version = text(Path("/sys/module/nvidia/version")).strip() or sys.exit("no NVIDIA driver is loaded")
    libraries = [f for d in ("/usr/lib64", "/usr/lib") for f in Path(d).glob("*.so*")]
    files = [f for f in libraries if f.exists() and ("nvidia" in f.name or f.resolve().name.endswith(version))]
    icds = sorted(Path("/usr/share/vulkan/icd.d").glob("nvidia_icd*.json"))
    files += [*icds, *Path("/usr/share/glvnd/egl_vendor.d").glob("*nvidia.json")]
    devices = [d for d in Path("/dev").glob("nvidia*") if d.is_char_device()] + ["/dev/dri"]
    return [*(f"--device={d}" for d in devices), *(f"-v={f.resolve()}:{f}:ro" for f in files),
            "-e=VK_DRIVER_FILES=" + ":".join(map(str, icds))]


def claim(here):
    """The instance's lock, held while the returned file is open. The container's name is free as soon as the game quits,
    but the results still have to come out of the game folder, which the next run deletes."""
    import fcntl  # not on Windows

    lock = open(here / "run.lock", "w")
    try:
        fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
    except BlockingIOError:
        sys.exit(f"instance {here.name[1:]} is in use: its rig.py runs or still collects the results")
    return lock


def create(box, here, limit, env, args):
    """Makes the container without starting it. A second one of that name fails: a run with another RIG_XR_HOME or a killed rig.py has it."""
    with open(HERE / "rig.Dockerfile") as recipe:  # a second when the layers are there
        subprocess.run(["podman", "build", "-q", "-t", "peakxr-rig", "-"], stdin=recipe, stdout=subprocess.DEVNULL, check=True)
    # Of Steam only what the game's API connects through. Without the files legacycompat links to, SteamAPI_Init fails.
    old = STEAM / "legacycompat"
    steam = [old, *(STEAM / d for d in ("linux32", "linux64", "steamrt32", "steamrt64")), HOME / ".steam"]
    steam += [f.resolve() for f in old.iterdir() if f.is_symlink()]
    env |= {"HOME": HOME, "XDG_RUNTIME_DIR": "/tmp", "STEAM_COMPAT_DATA_PATH": here / "compat",
            "STEAM_COMPAT_CLIENT_INSTALL_PATH": STEAM, "WINEDLLOVERRIDES": "winhttp=n,b", "PROTON_ENABLE_WAYLAND": 0}
    # The OpenXR loader finds the runtime in the prefix's registry; the first call makes the prefix.
    start = r'"$0" run reg add "HKLM\SOFTWARE\Khronos\OpenXR\1" /v ActiveRuntime /d "$1" /f; shift; exec "$0" waitforexitandrun "$@"'
    made = subprocess.run(
        # Steam is reached by process id, shared memory and loopback, hence the host's. If this script is killed, the
        # container ends at its timeout.
        ["podman", "create", "--rm", f"--name={box}", f"--timeout={limit + 120}", "--userns=keep-id",
         "--security-opt=label=disable", "--ipc=host", "--pid=host", "--network=host", *nvidia(),
         f"--tmpfs={HOME}:mode=0777", f"-v={here}:{here}", f"-w={here / 'game'}",
         *(f"-v={p}:{p}:ro" for p in dict.fromkeys([*steam, PROTON, XRMIMIC]) if p.exists()),
         *(f"-e={key}={value}" for key, value in env.items()),
         "peakxr-rig", "gamescope", "--backend", "headless", "-W", "1280", "-H", "720", "--",
         "sh", "-c", start, PROTON / "proton", win(XRMIMIC / "xrmimic.json"), here / "game/PEAK.exe", *args],
        stdout=subprocess.DEVNULL)
    if made.returncode:
        sys.exit(f"no container {box}. If the name is taken, a run with another RIG_XR_HOME has it, or its rig.py was killed: podman rm -f {box}")


def refuse(out):
    """Why a run cannot start now."""

    def runs(name):
        ask = ["tasklist", "/NH", "/FI", f"IMAGENAME eq {name}.exe"] if WINDOWS else ["pgrep", "-lx", name]
        return name.encode() in subprocess.run(ask, capture_output=True).stdout  # bytes: tasklist writes in the OEM code page

    if not (XRMIMIC / "xrmimic_runtime.dll").exists() or not (XRMIMIC / "xrmimic.json").exists():
        return f"no XRMimic package in {XRMIMIC}: see docs/testing.md"
    if not (DIST / "plugins/PeakXR/PeakXR.dll").exists():
        return f"no build in {DIST}: mise run package"
    if out.exists():
        return f"{out} exists"
    if not runs("steam"):
        return "Steam does not run"
    if not re.search(r'"WantsOfflineMode"\s+"1"', text(STEAM / "config/loginusers.vdf")):
        return "Steam is online: a test would hold the account's library. Switch it to offline mode"
    if any(text(p).strip() == "0" for p in Path("/sys/class/power_supply").glob("A*/online")):
        return "not on AC power"
    if WINDOWS and runs("PEAK"):
        return "PEAK runs already"


def run(n, name, limit, args):
    here, box = RIG_XR_HOME / f"i{n}", f"peakxr-rig-{n}"
    game, out = here / "game", here / "runs" / name
    if why := refuse(out):
        sys.exit(why)
    env = {"SteamAppId": APP, "SteamGameId": APP, "XRMIMIC_WINDOW": "off", "XRMIMIC_LOG": win(out / "xrmimic.log"),
           "XRMIMIC_DEVICE_FILE": win(out / "headset.ini"), "XRMIMIC_CONTROL": "127.0.0.1:0",  # any free port
           "XRMIMIC_CONTROL_FILE": win(out / "control.txt")}
    args = [API, "-peakxr-openxr", "-peakxr-selftest", *args]
    for folder in (game, here / "compat"):
        folder.mkdir(parents=True, exist_ok=True)
    if WINDOWS:
        # No -screen-* options: Unity saves them with the player's own game settings.
        start = [game / "PEAK.exe", *args]
        env = os.environ | env | {"XR_RUNTIME_JSON": str(XRMIMIC / "xrmimic.json")}
    else:
        lock = claim(here)  # open until this function returns, results included
        create(box, here, limit, env, args)
        start, env = ["podman", "start", "--attach", box], None
    signal.signal(signal.SIGTERM, lambda *_: sys.exit(1))  # so that finally runs
    selftest, log, playing = game / "BepInEx/PeakXR-selftest.log", game / "BepInEx/LogOutput.log", None
    try:
        install(game)
        out.mkdir(parents=True)
        (out / "headset.ini").write_text(HEADSET)
        driver = Driver(out, log)
        driver.start()
        with open(out / "game.log", "w") as console:
            playing = subprocess.Popen(start, cwd=game, env=env, stdin=subprocess.DEVNULL, stdout=console, stderr=subprocess.STDOUT)
        begun, end, before = time.monotonic(), None, clocks()
        while not end:
            time.sleep(1)
            gone, took = playing.poll() is not None, time.monotonic() - begun  # before the log: it may end in between
            if re.search("^summary:", text(selftest), re.M):
                end = "SUMMARY"
            elif gone:
                end = "GONE"
            elif "No XR runtime started" in text(log):
                end = "FLAT"
            elif took > SILENT and not text(log):
                end = "HUNG"
            elif took > limit:
                end = "TIMEOUT"
        if end == "SUMMARY":  # the game quits by itself; its last log lines come then
            try:
                playing.wait(60)
            except subprocess.TimeoutExpired:
                pass
    finally:
        if not WINDOWS:
            subprocess.run(["podman", "rm", "-f", "-t", "2", box], stdout=subprocess.DEVNULL)
        elif playing:
            playing.kill()
        if playing:
            playing.wait()

    profile = HOME if WINDOWS else here / "compat/pfx/drive_c/users/steamuser"
    for file in (selftest, log, profile / "AppData/LocalLow/LandCrab/PEAK/Player.log"):
        if file.exists():
            shutil.copy2(file, out)
    if (shots := game / "BepInEx/PeakXR-selftest").exists():
        shutil.copytree(shots, out / "shots")
    day, count = (now - then for now, then in zip(clocks(), before))
    (out / "haptics.jsonl").write_text("".join(json.dumps(row) + "\n" for row in haptics(out / "xrmimic.log", day / count)))
    sha = lambda file: hashlib.sha256(file.read_bytes()).hexdigest()[:8]
    lines = [f"{end} after {took:.0f} s, PeakXR.dll {sha(game / 'BepInEx/plugins/PeakXR/PeakXR.dll')}, "
             f"XRMimic {XRMIMIC.name} (DLL {sha(XRMIMIC / 'xrmimic_runtime.dll')}), args: {' '.join(args)}"]
    ran_on = re.search(r"VR active: OpenXR runtime '([^']*)'", text(log))
    if not ran_on or ran_on[1] != "XRMimic":
        lines.append(f"VOID: the game ran on {ran_on[1] if ran_on else 'no OpenXR runtime'}, not on XRMimic")
    if not driver.met or not driver.is_alive():
        lines.append("VOID: nobody wore the headset, see remote.log and xrmimic.log")
    lines += re.findall("^summary:.*", text(selftest), re.M)
    (out / "result.txt").write_text("\n".join(lines) + "\n")
    print(*lines, sep="\n")
    return end != "SUMMARY" or any(line.startswith("VOID") for line in lines)


def self_check():
    import http.server, tempfile

    rig = remote.Rig()
    rig.apply("move_head", {"yaw": 90})
    rig.apply("set_controller_pose", {"hand": "right", "position": [0, 0, -1], "relative_to": "head"})
    rig.apply("press_button", {"hand": "right", "button": "trackpad"})
    rig.apply("touch_button", {"hand": "left", "button": "a", "touched": True})
    rig.apply("set_eye_gaze", {"yaw": -10, "pitch": 5})
    near = lambda got, want: all(abs(a - b) < 1e-6 for a, b in zip(got, want, strict=True)) or sys.exit(f"{got} is not {want}")
    wearer = user(rig)
    near([wearer["yaw"], wearer["pitch"], *wearer["eyes"]], [math.pi / 2, 0, math.radians(-10), math.radians(5)])
    near(wearer["right"]["put"]["position"], (-1, 1.6, 0))
    near(wearer["left"]["put"]["orientation"], (-0.3420201433, 0, 0, 0.9396926208))  # as XRMimic itself reported it (#474)
    assert wearer["right"]["input"]["trackpad_click"] and wearer["left"]["input"]["button_lower_touch"], wearer
    assert not wearer["left"]["input"]["button_lower"] and wearer["eyes_tracked"], wearer

    # The driver gets through a game that is not there yet, one with no session, a refusal and a lost answer.
    answers, sent = [409, 200, 400, None, 200], []

    class Headset(http.server.BaseHTTPRequestHandler):
        def do_POST(self):
            sent.append(json.loads(self.rfile.read(int(self.headers["Content-Length"]))))
            if code := answers.pop(0) if answers else 200:
                self.send_response(code)
                self.end_headers()
                self.wfile.write(b"{}")

        log_message = lambda *_: None

    # The driver still holds its log open at the end, and Windows does not delete open files.
    with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as folder, http.server.HTTPServer(("127.0.0.1", 0), Headset) as server:
        threading.Thread(target=server.serve_forever, daemon=True).start()
        out = Path(folder)
        driver = Driver(out, out / "LogOutput.log")
        driver.send()
        assert not driver.met and "no headset" in driver.said, driver.said
        (out / "control.txt").write_text(f"127.0.0.1:{server.server_port}")
        driver.start()
        end = time.monotonic() + 10
        while not driver.met and time.monotonic() < end:  # a log that is there at once would use up the first answers
            time.sleep(0.05)
        drive = '[{"at_s": 0, "action": "set_trigger", "args": {"hand": "left", "value": 0.37}}]'
        (out / "LogOutput.log").write_text(f"[selftest] vr.260: take the headset off now\n[selftest] rig-drive 1 {drive}\n")
        while (answers or not sent[-1]["left"]["input"]["trigger"]) and time.monotonic() < end:
            time.sleep(0.05)
        assert driver.met and driver.is_alive() and not answers, (driver.said, answers)
        assert sent[-1]["present"] is False and sent[-1]["left"]["input"]["trigger"] == 0.37, sent[-1]
        assert "rig-drive 1: ok" in (out / "remote.log").read_text()
        server.shutdown()

        log = out / "xrmimic.log"
        log.write_text("""[    0.0000] ---- xrmimic 0.1.0 loaded in pid 1 (Z:\\PEAK.exe)
[    5.0000] haptic: left hand 0.20 at any Hz for 25 ms
[    5.1000] haptic: left hand stopped
[    6.0000] haptic: right hand 0.50 at 160 Hz until stopped
[    7.0000] haptic: right hand 0.00 at any Hz for 10 ms
[   10.0000] xrDestroyInstance -> SUCCESS
""")
        os.utime(log, (1010, 1010))
        rows = haptics(log)
        assert [r.get("recording") for r in rows] == [True, None, None, False], rows
        assert rows[1] == {"at": "1970-01-01T00:16:45.000+00:00", "hand": "left", "duration_s": 0.025, "frequency": 0, "amplitude": 0.2}
        pulse = {"step": "vr.1", "hand": "left", "unix": 1005.0, "at": 5}
        game = [{**pulse, "kind": "sent", "amp": 0.2, "sec": 0.025, "prio": "Cue"}, {**pulse, "kind": "judged", "cue": "Tick"}]
        assert importlib.import_module("haptics-check").check(game, rows)[1] == 0
        assert haptics(log, 0.99)[1]["at"] == "1970-01-01T00:16:45.050+00:00", "the log's clock runs fast"
        assert haptics(out / "none.log") == []

        if not WINDOWS:
            with claim(out):
                try:
                    claim(out)
                except SystemExit:
                    pass
                else:
                    sys.exit("two runs hold one instance")
            claim(out).close()
    print("ok")


def main():
    if sys.argv[1:] == ["--self-check"]:
        return self_check()
    if len(sys.argv) < 4 or not re.fullmatch(r"[1-9]", sys.argv[1]) or not re.fullmatch(r"[\w.-]+", sys.argv[2]) or not sys.argv[3].isdigit():
        sys.exit(__doc__)
    if int(sys.argv[1]) > MOST:
        sys.exit(f"at most {MOST} at once here: N is 1 to {MOST}")
    return run(int(sys.argv[1]), sys.argv[2], int(sys.argv[3]), sys.argv[4:])


if __name__ == "__main__":
    sys.exit(main())
