#!/usr/bin/env python3
"""Labelled pictures and numbers of how the elbows move in a self-test run, for somebody to look at.

  python3 tools/elbow-sheet.py SHOTS OUT [--poses LOG] [--only NAME,...] [--swapped NAME,...]
  python3 tools/elbow-sheet.py --self-check

SHOTS is the PeakXR-selftest folder of a run. Its elbows.csv (every watched frame) gives one table line per movement
and arm; with the run's `-peakxr-selftest-elbow-shots` pictures each movement also becomes a contact sheet (eight
moments of one cycle, side view over front view, with each arm's numbers) and, where a still cannot show it, a video
in real time. --poses LOG adds sheets of vr.500's still poses from the same folder, numbered from the run's
LogOutput.log. --swapped names the movements that began in the middle of a turn, so that the camera's "side" is the body's
front and the other way round: look at the sheets once, then run again with it. The labels are Polish: the sheets are for the maintainer.

Numbers under a picture, per arm (L, R): how the elbow hangs round the shoulder-hand line (0 straight under it, 90 out
to its own side, 180 over it, negative in across the body) / how far it is bent (0 is straight).
"""
import argparse, collections, csv, json, os, re, subprocess, sys, tempfile

from PIL import Image, ImageDraw, ImageFont

CROP = (320, 10, 960, 710)  # the body in the witness camera's 1280x720
CELL = (320, 350)
FONT = "/usr/share/fonts/dejavu-sans-fonts/DejaVuSans.ttf"

# name: label, step, phases (a regular expression on the whole name), seconds of one cycle (None: all of it, negative:
# the last ones), seconds kept before and after, video
MOVES = {
    "chod-rece-w-gorze": ("Chód drążkiem, ręce nieruchomo z przodu", r"vr\.395", r"walk", 1.0, 0, False),
    "chod-rece-sie-kolysza": ("Chód drążkiem, opuszczone ręce się kołyszą", r"vr\.655", r"walk-swing", 1.0, 0, True),
    "sprint-rece-pracuja": ("Sprint, zgięte ręce pracują", r"vr\.655", r"sprint-swing", 0.625, 0, True),
    "sprint-machanie": ("Sprint włączony machaniem rąk", r"vr\.41", r"sprint", 0.625, 0, False),
    "kroki-po-pokoju": ("Prawdziwe kroki po pokoju", r"vr\.396", r"walk", None, 0, False),
    "skok": ("Skok: wybicie, szczyt, lądowanie", r"vr\.144", r"air", None, 0.2, True),
    "skok-ze-sprintu": ("Skok ze sprintu", r"vr\.257", r"air", None, 0.2, False),
    "chod-w-kucki": ("Chód w kucki", r"vr\.143", r"crouch", 1.0, 0, False),
    "spadanie": ("Spadanie z 12 m i lądowanie", r"vr\.145", r"air", None, 0.3, True),
    "zlapanie-sciany": ("Złapanie ściany w locie", r"vr\.51b", r"air|wall", None, 0, False),
    "wspinanie": ("Wspinanie po ścianie, ręka za ręką", r"vr\.15", r"wall", None, 0.2, True),
    "lina": ("Wspinanie po linie, ręka za ręką", r"vr\.42-", r"rope", None, 0.2, True),
    "rzut": ("Rzut przedmiotem", r"vr\.13", r"stand|walk", -1.6, 0, True),
    "rece-w-gore-bokiem": ("Ręce bokiem w górę i przodem w dół", r"vr\.655", r"up-(to|at)-.*", None, 0, True),
    "rece-w-gore-przodem": ("Ręce przodem w górę i bokiem w dół", r"vr\.655", r"down-(to|at)-.*", None, 0, True),
    "rece-szybko-bokiem": ("To samo szybko: bokiem w górę", r"vr\.655", r"up-fast-(to|at)-.*", None, 0, True),
    "rece-szybko-przodem": ("To samo szybko: przodem w górę", r"vr\.655", r"down-fast-(to|at)-.*", None, 0, True),
    "rece-skrzyzowane": ("Ręce skrzyżowane przed sobą", r"vr\.655", r"arms-crossed", None, 0, False),
    "szybki-obrot": ("Szybki obrót o pół koła", r"vr\.655", r"half-turn", None, 0, True),
    "ksiazka-oburacz": ("Książka w obu rękach, krok po pokoju", r"vr\.628", r"walk", None, 0.6, False),
}

POSES = [
    ("rece-z-przodu", "Ręce z przodu", "vr.500-arm-poses", [("forward", "Wyciągnięte przed siebie"), ("front", "Przed klatką"), ("face", "Przy twarzy"), ("cross-chest-R", "Prawa w poprzek klatki")]),
    ("rece-na-dole", "Ręce na dole", "vr.500-arm-poses", [("sides", "Opuszczone wzdłuż ciała"), ("sides-lean", "Opuszczone, skłon w przód"), ("hips", "Przy biodrach"), ("feet", "Przy stopach")]),
    ("rece-bok-gora-tyl", "Ręce na boki, w górę i z tyłu", "vr.500-arm-poses", [("out-side", "Rozłożone na boki"), ("overhead", "Nad głową"), ("behind-head", "Za głową"), ("own-back", "Za plecami")]),
    ("rece-nadgarstek", "Obrót i zgięcie dłoni", "vr.500-arm-poses", [("roll_90", "Obrót dłoni 90° do środka"), ("roll-90", "Obrót dłoni 90° na zewnątrz"), ("pitch-up", "Dłoń zgięta w górę"), ("pitch-down", "Dłoń zgięta w dół")]),
    ("kompas-w-rece", "Kompas w prawej ręce", "vr.501-arm-poses-held", [("front-R", "Kompas przed klatką"), ("face-R", "Kompas przy twarzy"), ("cross-chest-R", "Kompas w poprzek klatki"), ("hips-R", "Kompas przy biodrze")]),
]


def font(size):
    try:
        return ImageFont.truetype(FONT, size)
    except OSError:
        return ImageFont.load_default(size)


def rows(folder):
    with open(os.path.join(folder, "elbows.csv"), encoding="utf-8") as f:
        out = list(csv.DictReader(f))
    for r in out:
        for k in ("frame", "ticks"):
            r[k] = int(r[k])
        for k in r:
            if k not in ("step", "phase", "state", "arm", "frame", "ticks"):
                r[k] = float(r[k])
    return out


def shots(folder):
    """{step: [{view: path, t, frame}]} of the elbow pictures, in order."""
    out = collections.defaultdict(dict)
    try:
        with open(os.path.join(folder, "shots.jsonl"), encoding="utf-8") as f:
            lines = [json.loads(x) for x in f if '"elbow-' in x]
    except OSError:
        return {}
    for x in lines:
        if x.get("file") and x["tag"].startswith("elbow-"):
            s = out[x["step"]].setdefault(x["tag"], {"t": x["t"], "frame": x["frame"], "hidden": [], "turned": {}})
            s["back" if x["view"] == "back" else x["view"]] = os.path.join(folder, x["file"])
            # The camera takes another heading where something stands in the asked one's way.
            s["turned"][x["view"]] = abs(x.get("heading", 0))
            if x.get("occluded"):
                s["hidden"].append(x["view"])
    return {k: sorted(v.values(), key=lambda s: s["t"]) for k, v in out.items()}


def window(data, cycle, pad):
    """The longest unbroken stretch of the phase's rows, (start, end): one cycle from its middle when asked for."""
    if not data:
        return None
    times = sorted({r["t"] for r in data})
    best = run = (times[0], times[0])
    for t in times[1:]:
        run = (run[0], t) if t - run[1] < 0.35 else (t, t)
        if run[1] - run[0] > best[1] - best[0]:
            best = run
    a, b = best
    if cycle and cycle < 0:
        return times[-1] + cycle, times[-1]
    if cycle and b - a > cycle:
        mid = (a + b) / 2
        return mid - cycle / 2, mid + cycle / 2
    return a - pad, b + pad


def even(items, n):
    if len(items) <= n:
        return items
    return [items[round(i * (len(items) - 1) / (n - 1))] for i in range(n)]


def from_where(s):
    """The second view as it was really taken, from its heading off the body's front."""
    turned = s["turned"].get("back", s["turned"].get("front", 0))
    return "z przodu" if turned < 60 else "z boku (przód zasłonięty)" if turned < 120 else "z tyłu"


def number(v):
    return "–" if v != v else f"{v:.0f}"


def cell(path, caption, red=False):
    im = Image.new("RGB", (CELL[0], CELL[1] + 18), "white")
    if path:
        with Image.open(path) as p:
            im.paste(p.convert("RGB").crop(CROP).resize(CELL), (0, 18))
    ImageDraw.Draw(im).text((4, 2), caption, fill="#b00020" if red else "black", font=font(12))
    return im


def sheet(title, grid, path):
    """grid: rows of cells, as wide as the widest."""
    w = max(len(r) for r in grid) * CELL[0]
    h = CELL[1] + 18
    im = Image.new("RGB", (w, 34 + h * len(grid)), "white")
    ImageDraw.Draw(im).text((6, 6), title, fill="black", font=font(20))
    for y, r in enumerate(grid):
        for x, c in enumerate(r):
            im.paste(c, (x * CELL[0], 34 + y * h))
    im.save(path, quality=88)
    print(path)


def video(label, frames, path):
    """Side and front next to each other, each picture shown for as long as it lasted."""
    with tempfile.TemporaryDirectory() as tmp:
        listing = []
        for i, s in enumerate(frames):
            a, b = s.get("side"), s.get("front") or s.get("back")
            if not a or not b:
                continue
            im = Image.new("RGB", (1280, 700))
            for k, p in enumerate((a, b)):
                with Image.open(p) as q:
                    im.paste(q.convert("RGB").crop(CROP), (640 * k, 0))
            ImageDraw.Draw(im).text((10, 8), label, fill="white", stroke_width=2, stroke_fill="black", font=font(24))
            name = os.path.join(tmp, f"{i:04}.jpg")
            im.save(name, quality=92)
            last = frames[i + 1]["t"] - s["t"] if i + 1 < len(frames) else 0.07
            listing.append(f"file '{name}'\nduration {min(last, 0.5):.4f}\n")
        if len(listing) < 5:
            return
        with open(os.path.join(tmp, "list"), "w", encoding="utf-8") as f:
            f.write("".join(listing))
        subprocess.run(
            ["ffmpeg", "-v", "error", "-y", "-f", "concat", "-safe", "0", "-i", os.path.join(tmp, "list"),
             "-vf", "fps=30,format=yuv420p", "-c:v", "libx264", "-crf", "20", "-movflags", "+faststart", path],
            check=True,
        )
    print(path)


def moves(folder, out, only, swapped):
    data, pictures = rows(folder), shots(folder)
    table = []
    for name, (label, step, phase, cycle, pad, film) in MOVES.items():
        if only and name not in only:
            continue
        mine = [r for r in data if re.match(step, r["step"]) and re.fullmatch(phase, r["phase"])]
        if not mine:
            print(f"{name}: not in this run")
            continue
        for arm in "LR":
            a = [r for r in mine if r["arm"] == arm]
            sided = [r["swivel"] for r in a if r["swivel"] == r["swivel"]]
            table.append([
                name, arm, len(a),
                number(min(sided, default=float("nan"))), number(max(sided, default=float("nan"))),
                f"{100 * sum(abs(v) > 120 for v in sided) / max(1, len(sided)):.0f}",
                number(min(r["fold"] for r in a)), number(max(r["fold"] for r in a)),
                f"{max(r['trunk'] for r in a):.3f}", f"{max(r['head'] for r in a):.3f}",
                f"{max(r['turn'] for r in a):.0f}", f"{max(r['excess'] for r in a):.0f}",
                number(max((r["off_driver"] for r in a if r["off_driver"] == r["off_driver"]), default=float("nan"))),
                f"{max(r['off_pose'] for r in a):.0f}",
            ])
        span = window(mine, cycle, pad)
        film_of = [s for k, v in pictures.items() if re.match(step, k) for s in v if span[0] <= s["t"] <= span[1]]
        if not film_of:
            continue
        by_frame = {(r["frame"], r["arm"]): r for r in data}
        grid = [[], []]
        clear = [s for s in film_of if not s["hidden"]]
        if name in swapped:
            for s in film_of:
                s["side"], s["front"] = s["front"], s["side"]
        for s in even(clear if len(clear) >= 6 else film_of, 8):
            l, r = by_frame.get((s["frame"], "L")), by_frame.get((s["frame"], "R"))
            said = "  ".join(f"{a} {number(q['swivel'])}°/{number(q['fold'])}°" for a, q in (("L", l), ("R", r)) if q)
            grid[0].append(cell(s.get("side"), f"{s['t'] - film_of[0]['t']:.2f} s  {said}", "side" in s["hidden"]))
            grid[1].append(cell(s.get("front") or s.get("back"), from_where(s), bool(s["hidden"])))
        sheet(label, grid, os.path.join(out, f"ruch-{name}.jpg"))
        if film:
            video(label, film_of, os.path.join(out, f"film-{name}.mp4"))
    head = "movement arm frames hang_min hang_max over_% bend_min bend_max trunk_m head_m turn excess off_driver off_pose".split()
    with open(os.path.join(out, "elbows.tsv"), "w", encoding="utf-8") as f:
        for r in [head, *table]:
            f.write("\t".join(map(str, r)) + "\n")
    print(os.path.join(out, "elbows.tsv"))


def poses(folder, log, out):
    """vr.500's and vr.501's still poses, side and front, with the elbow's place from the arm-geom lines."""
    said = collections.defaultdict(dict)
    vec = r"\((-?[\d.]+), (-?[\d.]+), (-?[\d.]+)\)"
    with open(log, encoding="utf-8", errors="replace") as f:
        for x in f:
            if m := re.search(rf"arm-geom (vr\.50[01]\S+) (\S+)\.([LR]) shoulder {vec} elbow {vec} hand {vec}.* fold (\d+) deg", x):
                v = list(map(float, m.groups()[3:12]))
                said[m[1], m[2]][m[3]] = (hang(v[:3], v[3:6], v[6:], m[3] == "L"), int(m[13]))
    files = os.listdir(folder)
    seen = list(said)
    for name, title, step, some in POSES:
        if not any(step == k[0] for k in seen):
            continue
        grid = [[], []]
        for pose, label in some:
            nums = "  ".join(f"{a} {number(h)}°/{d}°" for a, (h, d) in sorted(said[step, pose.replace("_", "+")].items()))
            for k, view in enumerate(("side", "front")):
                file = next((x for x in files if re.fullmatch(rf"\d+-{step.replace('.', '_')}-{re.escape(pose)}-{view}\.jpg", x)), None)
                grid[k].append(cell(file and os.path.join(folder, file), label if k == 0 else nums))
        sheet("Pozy: " + title, grid, os.path.join(out, f"pozy-{name}.jpg"))


def hang(s, e, h, left):
    """Core ArmPoseJudge.SwivelDegrees, for a log line."""
    import numpy as np

    s, e, h = map(np.array, (s, e, h))
    u = (h - s) / np.linalg.norm(h - s)
    off = (e - s) - u * np.dot(e - s, u)
    under = np.array([0, -1.0, 0]) + u * u[1]
    if np.linalg.norm(off) < 0.03 or np.linalg.norm(under) < 0.35:
        return float("nan")
    under /= np.linalg.norm(under)
    side = np.cross(u, under)
    sign = side[0] * (-1 if left else 1)
    if abs(sign) < 0.1:
        sign = side[2]
    side = side if sign >= 0 else -side
    return float(np.degrees(np.arctan2(np.dot(off, side), np.dot(off, under))))


def self_check():
    nan = float("nan")
    assert number(nan) == "–" and number(12.4) == "12"
    assert abs(hang((0, 0, 0), (0.15, 0, 0.25), (0, 0, 0.5), False) - 90) < 1e-6
    assert abs(hang((0, 0, 0), (-0.15, 0, 0.25), (0, 0, 0.5), True) - 90) < 1e-6
    assert hang((0, 0, 0), (0, -0.01, 0.25), (0, 0, 0.5), False) != hang((0, 0, 0), (0, -0.01, 0.25), (0, 0, 0.5), False)
    line = [{"t": t / 10} for t in (*range(5), *range(20, 41))]
    assert window(line, None, 0) == (2.0, 4.0) and window(line, 1.0, 0) == (2.5, 3.5) and window([], 1, 0) is None and window(line, -1.5, 0) == (2.5, 4.0)
    assert even(list(range(15)), 8) == [0, 2, 4, 6, 8, 10, 12, 14] and even([1, 2], 8) == [1, 2]
    assert [from_where({"turned": t}) for t in ({"front": 45}, {"front": 90}, {"back": 180})] == ["z przodu", "z boku (przód zasłonięty)", "z tyłu"]
    print("self-check ok")


if __name__ == "__main__":
    if "--self-check" in sys.argv:
        self_check()
        sys.exit()
    ap = argparse.ArgumentParser()
    ap.add_argument("shots")
    ap.add_argument("out")
    ap.add_argument("--poses", metavar="LOG")
    ap.add_argument("--only", default="")
    ap.add_argument("--swapped", default="")
    a = ap.parse_args()
    os.makedirs(a.out, exist_ok=True)
    if a.poses:
        poses(a.shots, a.poses, a.out)
    if os.path.exists(os.path.join(a.shots, "elbows.csv")):
        moves(a.shots, a.out, set(filter(None, a.only.split(","))), a.swapped.split(","))
