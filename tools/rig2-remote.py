#!/usr/bin/env python3
"""The virtual headset and Index controllers of one rig2 instance, through Monado's "remote" driver.

  rig2-remote.py follow LOG       put them at rest, print "ready", then run the game's rig-drive lines from LOG
  rig2-remote.py haptics LOG      Monado's haptic lines from its LOG as tools/haptics-check.py reads them
  rig2-remote.py --self-check

Runs inside the instance's network namespace (rig2.sh starts it there). The packet is struct r_remote_data of Monado's
src/xrt/drivers/remote/r_interface.h, with the gaze and wear sensor that tools/rig2-monado.patch adds. The rig-drive steps are SteamVR-MCP's run_sequence steps (docs/testing.md,
"Controllers through the real sampler"); only the actions the self-test logs are here. tools/rig.py imports Rig and obey for XRMimic.
Standard library only.
"""
import datetime, json, math, os, re, socket, struct, sys, time

PORT = 4242
HEADER = b"mndrmt3\0"
WEAR = {b"take the headset off now": False, b"put it back on": True}  # vr.260's own lines ask for it in words
DRIVE = re.compile(rb"\[selftest\] rig-drive (\d+) (\[.*\])\s*$")
# Tangents of the SteamVR rig's eyes (ALVR's headset), as PeakXR logs them: outer, inner, up and down.
OUTER, INNER, VERTICAL = math.atan(1.43), math.atan(1.19), math.atan(1.43)
IPD = 0.063


def times(a, b):
    """Quaternion product, (x, y, z, w)."""
    ax, ay, az, aw = a
    bx, by, bz, bw = b
    return (
        aw * bx + ax * bw + ay * bz - az * by,
        aw * by - ax * bz + ay * bw + az * bx,
        aw * bz + ax * by - ay * bx + az * bw,
        aw * bw - ax * bx - ay * by - az * bz,
    )


def turn(q, v):
    x, y, z, _ = times(times(q, (*v, 0)), (-q[0], -q[1], -q[2], q[3]))
    return (x, y, z)


def angles(args):
    """Yaw about +Y, then pitch about +X, then roll about +Z, in degrees."""
    y, p, r = (math.radians(args.get(k, 0)) / 2 for k in ("yaw", "pitch", "roll"))
    yaw = (0, math.sin(y), 0, math.cos(y))
    return times(times(yaw, (math.sin(p), 0, 0, math.cos(p))), (0, 0, math.sin(r), math.cos(r)))


class Hand:
    def __init__(self, x):
        self.at, self.turned = (x, 1.3, -0.35), (0, 0, 0, 1)
        self.trigger = self.grip = self.force = self.pad = 0.0
        self.stick = (0.0, 0.0)
        self.down, self.touched = set(), set()

    def packet(self):
        down, touched = self.down, self.down | self.touched
        bools = [True, True]  # hand_tracking_active, active
        bools += ["system" in down, "system" in touched, "a" in down, "a" in touched, "b" in down, "b" in touched]
        bools += [self.trigger >= 0.95, self.trigger > 0 or "trigger" in touched]
        bools += ["thumbstick" in down, self.stick != (0, 0) or "thumbstick" in touched]
        bools += [self.pad > 0 or "trackpad" in touched, False, False, False]
        curls = (self.grip, self.grip, self.grip, self.trigger, 0.0)  # little, ring, middle, index, thumb
        return (
            struct.pack("<7f", *self.turned, *self.at)
            + bytes(24)  # no velocities
            + struct.pack("<5f", *curls)
            + struct.pack("<8f", self.trigger, self.grip, self.force, *self.stick, self.pad, 0, 0)
            + bytes(bools)
        )


class Rig:
    def __init__(self):
        self.head, self.turned = (0.0, 1.6, 0.0), (0, 0, 0, 1)
        self.hands = {"left": Hand(-0.2), "right": Hand(0.2)}
        self.gaze, self.gazing, self.worn = (0, 0, 0, 1), False, True

    def packet(self):
        eyes = b"".join(
            struct.pack("<4f", -left, right, VERTICAL, -VERTICAL) + struct.pack("<7f", 0, 0, 0, 1, x, 0, 0) + bytes(4)
            for left, right, x in ((OUTER, INNER, -IPD / 2), (INNER, OUTER, IPD / 2))
        )
        head = eyes + struct.pack("<7f", *self.turned, *self.head) + bytes([1, 0, 0, 0])  # per_view_data_valid
        extra = struct.pack("<4f2I", *self.gaze, self.gazing, self.worn)
        return HEADER + head + self.hands["left"].packet() + self.hands["right"].packet() + extra

    def apply(self, action, args):
        hand = self.hands.get(args.get("hand"))
        if action == "move_head":
            self.head = tuple(a + b for a, b in zip(self.head, args.get("offset", (0, 0, 0))))
            self.turned = times(self.turned, angles(args))
        elif action == "set_controller_pose":
            hand.at, hand.turned = tuple(args["position"]), angles(args)
            if args.get("relative_to") == "head":
                hand.at = tuple(a + b for a, b in zip(self.head, turn(self.turned, hand.at)))
                hand.turned = times(self.turned, hand.turned)
        elif action == "set_trigger":
            hand.trigger = args["value"]
        elif action == "set_grip":
            hand.grip, hand.force = args["value"], args.get("force", 0)
        elif action == "set_thumbstick":
            hand.stick = (args["x"], args["y"])
            (hand.down.add if args.get("click") else hand.down.discard)("thumbstick")
        elif action in ("press_button", "release_button"):
            on = action == "press_button"
            if args["button"] == "trackpad":
                hand.pad = float(on)
            else:
                (hand.down.add if on else hand.down.discard)(args["button"])
        elif action == "touch_button":
            (hand.touched.add if args["touched"] else hand.touched.discard)(args["button"])
        elif action == "set_eye_gaze":
            self.gaze, self.gazing = angles(args), args.get("tracked", True)
        elif action == "set_proximity":
            self.worn = args["on_head"]
        else:
            raise ValueError(f"unknown action {action}")


def connect(size):
    s = socket.create_connection(("127.0.0.1", PORT), 5)
    have = b""
    while len(have) < 2 * size:  # Monado greets with its reset and latest packets
        more = s.recv(4096)
        if not more:
            sys.exit("Monado closed the connection")
        have += more
    if have[:8] != HEADER or have[size : size + 8] != HEADER:
        sys.exit(f"packet size or version differs from this Monado's ({size} bytes expected)")
    return s


def follow(path):
    rig = Rig()
    link = connect(len(rig.packet()))
    link.sendall(rig.packet())
    print("ready", flush=True)
    obey(path, rig, lambda: link.sendall(rig.packet()))


def obey(path, rig, send, idle=lambda: None, out=None):
    """Does what the game's log asks for; send passes the rig's state on, idle runs after every look at the log."""
    at, rest = 0, b""
    while True:
        try:
            with open(path, "rb") as f:
                if os.fstat(f.fileno()).st_size < at:  # the game starts its log anew when it relaunches itself
                    at, rest = 0, b""
                f.seek(at)
                new = f.read()
        except FileNotFoundError:
            new = b""
        at += len(new)
        *lines, rest = (rest + new).split(b"\n")
        for line in lines:
            for words, worn in WEAR.items():
                if b"[selftest] vr.260" in line and words in line:
                    rig.worn = worn
                    send()
                    print(f"headset {'worn' if worn else 'off'}", file=out, flush=True)
            if not (m := DRIVE.search(line)):
                continue
            begun, error = time.monotonic(), "ok"
            try:
                for step in sorted(json.loads(m[2]), key=lambda s: s["at_s"]):
                    time.sleep(max(0, begun + step["at_s"] - time.monotonic()))
                    rig.apply(step["action"], step["args"])
                    send()
            except (ValueError, KeyError, AttributeError) as e:
                error = repr(e)
            print(f"rig-drive {m[1].decode()}: {error}", file=out, flush=True)
        idle()
        time.sleep(0.05)


def haptics(path):
    """The patched driver prints: haptic <hand> <unix time> <seconds> <Hz> <strength>. It prints every pulse, so the
    whole log counts as recorded."""

    def line(at, **fields):
        at = datetime.datetime.fromtimestamp(at, datetime.timezone.utc).isoformat(timespec="milliseconds")
        print(json.dumps({"at": at, **fields}))

    line(0, recording=True)
    with open(path, errors="replace") as f:
        for text in f:
            if m := re.match(r"haptic (left|right) ([\d.]+) (\S+) (\S+) (\S+)$", text):
                sec, hz, amp = map(float, m.groups()[2:])
                if amp == 0:  # a stop, not a pulse
                    continue
                line(float(m[2]), hand=m[1], duration_s=sec, frequency=hz, amplitude=amp)
    line(time.time(), recording=False, why="stopped")


def self_check():
    rig = Rig()
    assert len(rig.packet()) == 400
    rig.apply("move_head", {"yaw": 90})
    rig.apply("set_controller_pose", {"hand": "right", "position": [0, 0, -1], "relative_to": "head"})
    assert all(abs(a - b) < 1e-6 for a, b in zip(rig.hands["right"].at, (-1, 1.6, 0))), rig.hands["right"].at
    rig.apply("move_head", {"yaw": -90})
    assert abs(rig.turned[3]) > 0.999999
    rig.apply("set_trigger", {"hand": "left", "value": 0.37})
    left = rig.packet()[136:256]
    assert abs(struct.unpack_from("<f", left, 72)[0] - 0.37) < 1e-6  # left.trigger_value at 208
    assert left[104:106] == b"\1\1" and left[113] == 1 and left[112] == 0  # active, trigger touched, not clicked
    print("ok")


if __name__ == "__main__":
    if sys.argv[1:] == ["--self-check"]:
        self_check()
    elif len(sys.argv) == 3 and sys.argv[1] == "follow":
        follow(sys.argv[2])
    elif len(sys.argv) == 3 and sys.argv[1] == "haptics":
        haptics(sys.argv[2])
    else:
        sys.exit(__doc__)
