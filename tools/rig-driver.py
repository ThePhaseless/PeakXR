#!/usr/bin/env python3
"""Drive the virtual headset for a self-test run: answer the game's rig-drive lines and record the runtime's haptics.

  tools/rig-driver.py serve OUT [--server CMD] [--log FILE]   start SteamVR, then follow the game until SIGINT/SIGTERM
  tools/rig-driver.py call TOOL ['{"json": "arguments"}']     run one SteamVR-MCP tool in that session, print its result
  tools/rig-driver.py --self-check                            no headset needed

Start `serve` from bash: zsh lowers the priority of its background jobs, SteamVR's too then, so a niced one refuses.

The headset lives inside the SteamVR-MCP process that started it, and that process holds the machine's SteamVR lease:
a second one is refused, and sees none of the first one's haptic events. So `serve` runs its own SteamVR-MCP for the
whole session; any other one (an agent's) must have run vr_stop or vr_release first, and uses `call` meanwhile.

OUT gets haptics.jsonl (the runtime's events, and from when to when they were recorded; tools/haptics-check.py reads
it), drives.jsonl (one line per rig-drive line run) and the images that `call` returns. Standard library only.
"""
import argparse, base64, datetime, json, os, re, shlex, signal, socket, subprocess, sys, threading, time

DRIVE = re.compile(r"\[selftest\] rig-drive (\d+) (\[.*\])\s*$")
RING = 1024  # events SteamVR-MCP keeps between two polls
SOCK = os.path.join(os.environ.get("XDG_RUNTIME_DIR") or "/tmp", "peakxr-rig.sock")


def now():
    return datetime.datetime.now(datetime.timezone.utc).isoformat(timespec="milliseconds")


class Refused(Exception):
    """The tool answered with an error."""


class Mcp:
    """One SteamVR-MCP process over stdio. Calls may overlap: a drive must not wait for a long `call`."""

    def __init__(self, cmd, log):
        # Its own process group: Ctrl+C must reach this script only, which then stops SteamVR through it.
        self.proc = subprocess.Popen(
            cmd, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=log, text=True, start_new_session=True
        )
        self.lock, self.waiting, self.last = threading.Lock(), {}, 0
        self.gone = threading.Event()
        threading.Thread(target=self._read, daemon=True).start()
        info = {"name": "peakxr-rig-driver", "version": "1"}
        self._request("initialize", {"protocolVersion": "2025-06-18", "capabilities": {}, "clientInfo": info})
        self._send({"jsonrpc": "2.0", "method": "notifications/initialized"})

    def _send(self, message):
        with self.lock:
            self.proc.stdin.write(json.dumps(message) + "\n")
            self.proc.stdin.flush()

    def _read(self):
        for line in self.proc.stdout:
            try:
                message = json.loads(line)
            except ValueError:
                print(f"SteamVR-MCP printed: {line.rstrip()}", file=sys.stderr)
                continue
            if "method" in message:
                if "id" in message:  # a request from the server; it needs an answer, and only ping has a real one
                    answer = {"result": {}} if message["method"] == "ping" else {"error": {"code": -32601, "message": "no"}}
                    self._send({"jsonrpc": "2.0", "id": message["id"], **answer})
            elif slot := self.waiting.pop(message["id"], None):
                slot[1] = message
                slot[0].set()
        self.gone.set()
        for slot in list(self.waiting.values()):
            slot[0].set()

    def _request(self, method, params):
        slot = [threading.Event(), None]
        with self.lock:
            self.last += 1
            number = self.last
            self.waiting[number] = slot
        self._send({"jsonrpc": "2.0", "id": number, "method": method, "params": params})
        while not slot[0].wait(1):
            if self.gone.is_set():
                break
        if slot[1] is None:
            raise ConnectionError("SteamVR-MCP exited")
        if "error" in slot[1]:
            raise Refused(slot[1]["error"].get("message", "error"))
        return slot[1]["result"]

    def call(self, tool, arguments=None):
        """(text, images); Refused when the tool failed."""
        result = self._request("tools/call", {"name": tool, "arguments": arguments or {}})
        content = result.get("content", [])
        text = "\n".join(c["text"] for c in content if c["type"] == "text")
        if result.get("isError"):
            raise Refused(text)
        return text, [base64.b64decode(c["data"]) for c in content if c["type"] == "image"]


class Lines:
    """Whole lines added to a log from now on. The game truncates it at each launch: then from its start."""

    def __init__(self, path):
        self.path, self.rest = path, b""
        self.at = os.path.getsize(path) if os.path.exists(path) else 0

    def read(self):
        try:
            with open(self.path, "rb") as f:
                if os.fstat(f.fileno()).st_size < self.at:
                    self.at, self.rest = 0, b""
                f.seek(self.at)
                new = f.read()
        except FileNotFoundError:
            return []
        self.at += len(new)
        *whole, self.rest = (self.rest + new).split(b"\n")
        return [line.decode("utf-8", "replace") for line in whole]


class Out:
    """A JSON Lines file, flushed per line."""

    def __init__(self, path):
        self.file = open(path, "a", buffering=1)

    def line(self, **fields):
        self.file.write(json.dumps(fields) + "\n")


def record(mcp, out, stop, every=0.5):
    """Moves the runtime's haptic events into haptics.jsonl. The recording true/false lines bound what it can have seen,
    so the check never takes an unrecorded pulse for a dropped one."""
    on, last = False, now()
    while True:
        final = stop.is_set()
        asked = now()
        try:
            events = json.loads(mcp.call("get_haptics", {"clear": True})[0])
        except (Refused, ConnectionError) as e:
            if on:
                out.line(recording=False, at=last, why=str(e))
            on = False
            if mcp.gone.is_set():
                return
        else:
            if on and len(events) >= RING:
                out.line(recording=False, at=last, why=f"{RING} events in one poll: older ones were lost")
                on = False
            if not on:
                out.line(recording=True, at=events[0]["at"] if len(events) >= RING else asked)
                on = True
            for event in events:
                out.line(**event)
            last = asked
        if final:
            break
        stop.wait(every)
    if on:
        out.line(recording=False, at=last, why="stopped")


def drive(mcp, lines, out, stop):
    """Runs each rig-drive line once, in log order. Reading one file, no number repeats within a launch."""
    while not stop.is_set() and not mcp.gone.is_set():
        for line in lines.read():
            if not (m := DRIVE.search(line)):
                continue
            number, started, clock, error = int(m[1]), now(), time.monotonic(), None
            try:
                report = json.loads(mcp.call("run_sequence", {"steps": json.loads(m[2])})[0])
                error = "; ".join(str(s.get("error")) for s in report["steps"] if not s["ok"]) or None
            except (Refused, ConnectionError, ValueError) as e:
                error = str(e)
            out.line(n=number, at=started, seconds=round(time.monotonic() - clock, 2), error=error)
            print(f"rig-drive {number}: {error or 'ok'}", flush=True)
        stop.wait(0.05)


def close_dashboard(mcp, tries=3):
    """The tool's answer once the dashboard is closed. One call clicks once, and SteamVR has missed that click (b61): an
    app started then gets no focus. A repeat is safe, since the tool clicks only on a dashboard it sees open."""
    for _ in range(tries):
        text = mcp.call("close_dashboard")[0]
        report = json.loads(text)
        if report.get("closed") or report.get("was_visible") is False:
            return text
    raise Refused(f"the dashboard is not known to be closed after {tries} tries: {text}")


def answer(conn, mcp, folder, shot):
    with conn:
        try:
            request = json.loads(conn.makefile().readline())
            if request["tool"] == "close_dashboard":
                text, images = close_dashboard(mcp), []
            else:
                text, images = mcp.call(request["tool"], request["arguments"])
            if request["tool"] == "launch_app":  # it clicks once itself; the app runs, whatever comes of this
                try:
                    close_dashboard(mcp)
                except (Refused, ValueError) as e:
                    text += f"\nWARNING: {e}"
            for image in images:
                with shot["lock"]:
                    shot["n"] += 1
                    path = os.path.join(folder, f"{shot['n']:03d}-{request['tool']}.png")
                with open(path, "wb") as f:
                    f.write(image)
                text += f"\n{path}"
            reply = {"text": text}
        except (Refused, ConnectionError, ValueError, KeyError) as e:
            reply = {"error": str(e)}
        try:
            conn.sendall(json.dumps(reply).encode())
        except OSError:
            pass  # the caller gave up waiting


def listen(path):
    """The session's socket. A live one belongs to another serve; a dead one is left from a killed one."""
    server = socket.socket(socket.AF_UNIX)
    try:
        with socket.socket(socket.AF_UNIX) as probe:
            probe.connect(path)
        sys.exit(f"another rig-driver already serves {path}")
    except FileNotFoundError:
        pass
    except ConnectionRefusedError:
        os.unlink(path)
    server.bind(path)
    os.chmod(path, 0o600)
    server.listen()
    return server


def serve(folder, command, log, sock=SOCK):
    # SteamVR and the game inherit it, no one can lower it again without root, and the frame times read too long.
    if (nice := os.nice(0)) > 0:
        print(f"rig-driver: started at nice {nice}; zsh lowers its background jobs: start it from bash", file=sys.stderr)
        return 1
    os.makedirs(folder, exist_ok=True)
    stop = threading.Event()
    for sig in (signal.SIGINT, signal.SIGTERM):
        signal.signal(sig, lambda *_: stop.set())
    server = listen(sock)
    mcp, threads = None, []
    try:
        with open(os.path.join(folder, "steamvr-mcp.log"), "ab") as err:
            mcp = Mcp(command, err)
        mcp.call("vr_acquire", {"owner": "peakxr-rig-driver", "ttl_s": 14400})
        mcp.call("vr_start")
        shot = {"lock": threading.Lock(), "n": 0}

        def accept():
            while True:
                try:
                    conn, _ = server.accept()
                except OSError:
                    return
                threading.Thread(target=answer, args=(conn, mcp, folder, shot), daemon=True).start()

        threading.Thread(target=accept, daemon=True).start()
        for target, args in (
            (record, (mcp, Out(os.path.join(folder, "haptics.jsonl")), stop)),
            (drive, (mcp, Lines(log), Out(os.path.join(folder, "drives.jsonl")), stop)),
        ):
            threads.append(threading.Thread(target=target, args=args))
            threads[-1].start()
        print(f"ready: following {log}", flush=True)
        while not stop.is_set() and not mcp.gone.is_set():
            stop.wait(0.5)
        return 1 if mcp.gone.is_set() else 0
    except (Refused, ConnectionError) as e:
        print(f"rig-driver: {e}", file=sys.stderr)
        return 1
    finally:
        stop.set()
        for thread in threads:
            thread.join()
        server.close()
        os.unlink(sock)
        if mcp:
            if not mcp.gone.is_set():
                try:
                    print(mcp.call("vr_stop")[0])
                except (Refused, ConnectionError) as e:
                    print(f"vr_stop: {e}", file=sys.stderr)
            mcp.proc.stdin.close()
            mcp.proc.wait()


def call(tool, arguments, sock=SOCK):
    with socket.socket(socket.AF_UNIX) as conn:
        try:
            conn.connect(sock)
        except (FileNotFoundError, ConnectionRefusedError):
            print("no rig-driver serve is running", file=sys.stderr)
            return 1
        conn.sendall((json.dumps({"tool": tool, "arguments": json.loads(arguments)}) + "\n").encode())
        reply = json.loads(conn.makefile().read() or '{"error": "the rig-driver stopped"}')
    print(reply.get("text", reply.get("error")), file=sys.stderr if "error" in reply else sys.stdout)
    return int("error" in reply)


FAKE = r"""
import json, sys
fired, clicks = [], 0
print("not json", flush=True)
for line in sys.stdin:
    m = json.loads(line)
    if "id" not in m: continue
    p = m["params"]; tool = p.get("name"); args = p.get("arguments", {}); out, bad = "{}", False
    if tool == "run_sequence":
        bad = args["steps"][0]["action"] == "no_such_tool"
        out = "step 0 refused" if bad else json.dumps({"steps": [{"ok": True}]})
        if not bad: fired.append({"at": "2026-01-01T00:00:00.000Z", "hand": "left", "duration_s": 0.03, "amplitude": 0.5})
    if tool == "get_haptics": out, fired = json.dumps(fired), []
    if tool == "close_dashboard":  # the first click is missed, the second closes it, then there is nothing to close
        clicks += 1
        out = json.dumps({"closed": clicks == 2, "was_visible": clicks <= 2, "clicks": clicks})
    print(json.dumps({"jsonrpc": "2.0", "id": m["id"], "result": {"content": [{"type": "text", "text": out}], "isError": bad}}), flush=True)
"""


def self_check():
    import contextlib, io, tempfile

    def wait(what, condition):
        end = time.monotonic() + 10
        while not condition():
            assert time.monotonic() < end, f"timed out: {what}"
            time.sleep(0.02)

    with tempfile.TemporaryDirectory() as folder:
        log, sock = os.path.join(folder, "game.log"), os.path.join(folder, "s")
        with open(log, "w") as f:
            f.write('[selftest] rig-drive 1 [{"action":"old_run"}]\n' * 50)
        command = [sys.executable, os.path.abspath(__file__), "serve", folder, "--log", log, "--sock", sock]
        command += ["--server", shlex.join([sys.executable, "-c", FAKE])]
        run = subprocess.Popen(command, stdout=subprocess.PIPE, text=True)
        assert run.stdout.readline().startswith("ready")
        drives = os.path.join(folder, "drives.jsonl")

        def ran():
            return [(d["n"], d["error"]) for d in map(json.loads, open(drives))]

        # A new launch truncates the log, a drive line arrives in two writes, and a refused one does not stop the rest.
        with open(log, "w", buffering=1) as f:
            f.write('[Info   :    PeakXR] [selftest] rig-drive 1 [{"action":"set_')
            f.flush()
            time.sleep(0.2)
            assert ran() == [], "half a line must wait"
            f.write('grip"}]\n[selftest] vr.650: drive 2\n[selftest] rig-drive 2 [{"action":"no_such_tool"}]\n')
            f.write('[selftest] rig-drive 3 [{"action":"set_grip"}]\n')
            f.flush()
            wait("three drives", lambda: len(ran()) == 3)
        assert ran() == [(1, None), (2, "step 0 refused"), (3, None)], ran()
        with contextlib.redirect_stdout(io.StringIO()) as printed:
            assert call("vr_status", "{}", sock) == 0
        assert printed.getvalue() == "{}\n"
        for clicks in (2, 3):  # clicked again until closed; a closed one is asked once
            with contextlib.redirect_stdout(io.StringIO()) as printed:
                assert call("close_dashboard", "{}", sock) == 0
            assert json.loads(printed.getvalue())["clicks"] == clicks, printed.getvalue()
        run.send_signal(signal.SIGTERM)
        assert run.wait(10) == 0
        events = [json.loads(line) for line in open(os.path.join(folder, "haptics.jsonl"))]
        assert [e.get("recording") for e in events] == [True, None, None, False], events
        assert not os.path.exists(sock)
        niced = subprocess.run(["nice", "-n", "5", *command], capture_output=True, text=True, timeout=10)
        assert niced.returncode == 1 and "nice 5" in niced.stderr, niced
    print("rig-driver self-check ok")


def main():
    if sys.argv[1:] == ["--self-check"]:
        return self_check()
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    commands = parser.add_subparsers(dest="command", required=True)
    s = commands.add_parser("serve")
    s.add_argument("out")
    s.add_argument("--server", default=os.environ.get("STEAMVR_MCP", "SteamVR-MCP"), help="command, or $STEAMVR_MCP")
    s.add_argument("--log", help="default: $PEAK_DIR/BepInEx/LogOutput.log")
    c = commands.add_parser("call")
    c.add_argument("tool")
    c.add_argument("arguments", nargs="?", default="{}")
    for p in (s, c):
        p.add_argument("--sock", default=SOCK, help=argparse.SUPPRESS)
    a = parser.parse_args()
    if a.command == "call":
        return call(a.tool, a.arguments, a.sock)
    log = a.log or (os.environ.get("PEAK_DIR") and os.path.join(os.environ["PEAK_DIR"], "BepInEx", "LogOutput.log"))
    if not log:
        parser.error("set PEAK_DIR (mise does) or pass --log")
    return serve(a.out, shlex.split(a.server), log, a.sock)


if __name__ == "__main__":
    sys.exit(main())
