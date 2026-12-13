#!/usr/bin/env python3
"""Which screenshots of a self-test run does somebody have to open? (#334)

  mise run shots-check -- RUN [PREVIOUS ...] [--out FILE] [--sample PERCENT]
  mise run shots-check -- --self-check

RUN and PREVIOUS are PeakXR-selftest folders (a-shots.jsonl and b-shots.jsonl of the two-client test work too). Every
image is compared with the same step, tag and view of each previous run, and the closest one counts: spawns, weather
and walks differ between any two runs, so two or three previous runs leave about half as many false changes as one.

Writes a ranked list (default: shots-review.tsv next to RUN), worst first, and prints what must be explained:

  missing  the manifest says the shot failed, its file is gone or unreadable, or a step has no shot at all
  black    nothing in the picture is brighter than BLACK
  flat     one even colour

A black or flat picture is listed but not an error when the manifest says why (the fade or the loading room was up), or
when the same shot was black or flat in a previous run (the steps that prove a fade). After them come, for a reader:
shots of FAIL steps, "gone" ones (a shot the previous run had, of a step both ran), "odd" ones (farther from every
previous run than those are from one another: needs two of them), "changed" ones by how much, shots of SKIP steps, witness
shots whose body is hidden, and a share of the rest that moves with each run, so every shot comes up in turn.

This finds an empty or very different picture, and with "odd" a big thing gone from a steady view, such as the own hands
(#355). It names no cause, and a small or fine fault, such as a wrong label, stays the reader's part
(docs/testing.md, "Reviewing the shots"). The images can show Steam names: keep them, and the list, off public issues.

Exit status: 0 nothing to explain, 1 something missing, black or flat, 2 no previous run, so changes went unchecked.
"""
import argparse, collections, concurrent.futures, itertools, json, os, re, sys, tempfile, zlib

import numpy as np
from PIL import Image

SIZE = 64  # both sides of the grey thumbnail the pictures are judged on
BLACK = 16  # 0-255; the 99th percentile. The darkest real picture of three full runs had 54, a 97 % fade 40
FLAT = 2.5  # standard deviation, 0-255. The flattest real picture had 3.1, the loading white 0.7
CHANGED = 0.5  # 1 - correlation with the closest previous picture; 4 % of a full run's shots against two others
# How much farther from the previous runs than those are apart. Own hands gone (#355) read 0.15 to 0.45 in 13 of
# 17 steps against two runs; against four the weakest of those fell to 0.09, since more runs lie farther apart.
ODD = 0.14
MANIFESTS = ("shots.jsonl", "a-shots.jsonl", "b-shots.jsonl")


def thumb(path):
    """The picture as a small grey square, or None when it cannot be read."""
    try:
        with Image.open(path) as image:
            image.draft("L", (SIZE * 4, SIZE * 4))  # a JPEG decodes at a fraction of its size: 10 times faster
            small = image.convert("L").resize((SIZE, SIZE), Image.Resampling.BOX)
        return np.asarray(small, np.float32)
    except (OSError, SyntaxError):  # Pillow raises SyntaxError for a broken PNG
        return None


def load(folder):
    """The run's shots, each with its key (step, tag, view, and its place among equals) and thumbnail."""
    manifests = [p for n in MANIFESTS if os.path.exists(p := os.path.join(folder, n))]
    if not manifests:
        sys.exit(f"no {' or '.join(MANIFESTS)} in {folder}")
    shots = []
    for manifest in manifests:
        with open(manifest) as f:
            shots += [json.loads(line) for line in f if line.strip()]
    seen = collections.Counter()
    for shot in shots:
        key = (shot["step"], shot["tag"], shot["view"])
        seen[key] += 1
        shot["key"] = (*key, seen[key])
        shot["path"] = os.path.join(folder, shot["file"]) if shot.get("file") else None
    with concurrent.futures.ProcessPoolExecutor() as pool:
        paths = [shot["path"] for shot in shots if shot["path"]]
        pictures = dict(zip(paths, pool.map(thumb, paths, chunksize=32)))
    for shot in shots:
        shot["picture"] = pictures.get(shot["path"])
    return shots


def blank(picture):
    if picture is None:
        return None
    if np.percentile(picture, 99) < BLACK:
        return "black"
    return "flat" if picture.std() < FLAT else None


def change(a, b):
    """0 the same picture, 1 nothing in common. Brightness and contrast as a whole do not count."""
    a, b = (p.reshape(SIZE // 2, 2, SIZE // 2, 2).mean((1, 3)) for p in (a, b))
    a, b = a - a.mean(), b - b.mean()
    size = float(np.sqrt((a * a).sum() * (b * b).sum()))
    return 1 - float((a * b).sum()) / size if size > 1 else 0.0


def steps_of(folder):
    """Steps with a verdict in the run's results file, when it lies next to the folder."""
    for name in ("PeakXR-selftest.log", "../PeakXR-selftest.log", "a-mptest.log"):
        path = os.path.join(folder, name)
        if os.path.exists(path):
            with open(path, errors="replace") as f:
                return re.findall(r"^(?!judge )(\S.*?) (?:PASS|FAIL|SKIP) \d+\.\d\ds", f.read(), re.M)
    return []


def review(shots, previous, steps=(), sample=15):
    """(rows, errors): rows are (rank, why, shot, previous path), worst first; errors how many need an explanation."""
    old = [{shot["key"]: shot for shot in run} for run in previous]
    # The share moves on with every run: the first shot's time picks which one it is.
    turns = max(1, round(100 / sample)) if sample else 0
    turn = int(shots[0].get("unix", 0)) if shots else 0
    rows = []
    for shot in shots:
        picture, before = shot["picture"], [o[shot["key"]] for o in old if shot["key"] in o]
        before = [b for b in before if b["picture"] is not None]
        closest, path, odd = 0.0, "", 0.0
        if picture is not None and before:
            closest, path = min((change(picture, b["picture"]), b["path"]) for b in before)
            seen = [b["picture"] for b in before if not blank(b["picture"])]  # a black one is far from everything
            if len(seen) > 1:
                odd = min(change(picture, b) for b in seen) - max(change(*pair) for pair in itertools.combinations(seen, 2))
        kind = blank(picture)
        if picture is None:
            rows.append((0, "missing: " + (shot.get("error") or "no readable file"), shot, ""))
        elif kind:
            why = (
                f"the fade was up ({shot['faded']})" if shot.get("faded", 0) >= 0.9
                else "the loading room was up" if shot.get("loadingRoom")
                else "as in a previous run" if any(blank(b["picture"]) == kind for b in before)
                else None
            )
            rows.append((4 if why else 1, f"{kind}: {why}" if why else kind, shot, path))
        elif shot.get("result") == "FAIL":
            rows.append((2, "FAIL", shot, path))
        elif odd > ODD:
            rows.append((3 - odd / 4, f"odd: {odd:.2f} past what it varies", shot, path))
        elif shot.get("result") == "SKIP":
            rows.append((5, "SKIP", shot, path))
        elif closest > CHANGED:
            rows.append((3.5 - closest / 4, f"changed: {closest:.2f}", shot, path))
        elif shot.get("occluded"):
            rows.append((6, "body hidden: " + shot.get("blocked", ""), shot, path))
        elif turns and (zlib.crc32(repr(shot["key"]).encode()) + turn) % turns == 0:
            rows.append((7, "this run's share", shot, path))
    ran = {shot["step"] for shot in shots}
    for step in dict.fromkeys(steps):
        if step not in ran:
            rows.append((0, "missing: the step has no shot", {"step": step}, ""))
    keys = {shot["key"] for shot in shots}
    if old:
        for key, shot in old[0].items():
            if key not in keys and key[0] in ran:
                rows.append((2.5, "gone: the previous run had it", {**shot, "path": None, "result": ""}, shot["path"] or ""))
    rows.sort(key=lambda row: row[0])
    return rows, sum(row[0] <= 1 for row in rows)


def self_check():
    rng = np.random.default_rng(1)
    scenes = {f"vr.{n}": np.kron(rng.integers(40, 220, (8, 8)), np.ones((40, 40))).astype(np.uint8) for n in range(12)}

    def run(folder, skip=(), lose=(), extra=None, **paint):
        os.makedirs(folder)
        lines = []
        for step, scene in scenes.items():
            if step in skip:
                continue
            noisy = np.clip(scene + rng.normal(0, 6, scene.shape), 0, 255)
            picture = paint.get(step.replace(".", ""), noisy)
            Image.fromarray(picture.astype(np.uint8)).save(os.path.join(folder, step + ".jpg"))
            if step in lose:
                os.unlink(os.path.join(folder, step + ".jpg"))
            lines.append({"step": step, "tag": "end", "view": "eye", "file": step + ".jpg", "result": "PASS", "unix": 5})
            lines[-1].update((extra or {}).get(step, {}))
        with open(os.path.join(folder, "shots.jsonl"), "w") as f:
            f.writelines(json.dumps(line) + "\n" for line in lines)
        return load(folder)

    dark, grey = np.full((320, 320), 5.0), np.full((320, 320), 120.0)
    with tempfile.TemporaryDirectory() as top:
        fade = {"vr.4": {"faded": 1}}
        before = run(top + "/1", vr3=dark)
        found = lambda shots, **more: [(why, shot["step"]) for _, why, shot, _ in review(shots, [before], sample=0, **more)[0]]
        same = run(top + "/2", vr3=dark, vr4=dark, extra=fade)
        # Nothing to explain: a step that is always black, and one shot under the fade.
        assert review(same, [before], sample=0)[1] == 0
        assert found(same) == [("black: as in a previous run", "vr.3"), ("black: the fade was up (1)", "vr.4")], found(same)
        # Seeded faults, worst first.
        bad = run(top + "/3", skip=["vr.9"], lose=["vr.5"], vr3=dark, vr0=dark, vr1=grey, vr2=scenes["vr.7"],
                  extra={"vr.6": {"result": "FAIL"}, "vr.8": {"file": None, "error": "not taken before quit"}})
        assert review(bad, [before], steps=["vr.0", "vr.9"], sample=0)[1] == 5
        got = [(why.split(":")[0], step) for why, step in found(bad, steps=["vr.0", "vr.9"])]
        assert got == [("missing", "vr.5"), ("missing", "vr.8"), ("missing", "vr.9"), ("black", "vr.0"), ("flat", "vr.1"),
                       ("FAIL", "vr.6"), ("changed", "vr.2"), ("black", "vr.3")], got
        # A small thing gone from a steady view: too little to count as changed, but more than the runs differ.
        again = run(top + "/4", vr3=dark)
        gone = scenes["vr.7"].copy()
        gone[200:] = 130
        small = run(top + "/5", vr3=dark, vr7=gone)
        one, two = review(small, [before], sample=0)[0], review(small, [before, again], sample=0)[0]
        assert "vr.7" not in [shot["step"] for _, _, shot, _ in one], one
        assert [(why.split(":")[0], shot["step"]) for _, why, shot, _ in two] == [("odd", "vr.7"), ("black", "vr.3")], two
        # A shot dropped from a step that still ran is listed; a share of the rest covers every shot in turn.
        more = [{**before[0], "key": ("vr.0", "mid", "eye", 1)}, *before]
        assert [why for _, why, _, _ in review(same, [more], sample=0)[0]].count("gone: the previous run had it") == 1
        turns = [{s["step"] for _, w, s, _ in review([{**x, "unix": t} for x in same], [], sample=25)[0] if "share" in w} for t in range(4)]
        assert set.union(*turns) == set(scenes) - {"vr.3", "vr.4"}, turns
    print("shots-check self-check ok: missing, black, flat, odd, changed and gone shots found")


def main():
    if sys.argv[1:] == ["--self-check"]:
        return self_check()
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("run")
    parser.add_argument("previous", nargs="*")
    parser.add_argument("--out")
    parser.add_argument("--sample", type=float, default=15)
    a = parser.parse_args()
    shots = load(a.run)
    rows, errors = review(shots, [load(p) for p in a.previous], steps_of(a.run), a.sample)
    out = a.out or os.path.join(os.path.dirname(os.path.abspath(a.run)), "shots-review.tsv")
    with open(out, "w") as f:
        f.write("why\tstep\ttag\tview\tresult\timage\tprevious\tnote\n")
        for _, why, shot, path in rows:
            cells = [why, *(shot.get(k) or "" for k in ("step", "tag", "view", "result", "path")), path, shot.get("note") or ""]
            f.write("\t".join(re.sub(r"\s+", " ", str(cell)) for cell in cells) + "\n")
    for _, why, shot, _ in rows[:errors]:
        print(f"{why}\t{shot['step']}\t{shot.get('tag', '')}\t{shot.get('view', '')}")
    kinds = collections.Counter(why.split(":")[0] for _, why, _, _ in rows)
    print(f"{len(shots)} shots, {errors} to explain, {len(rows)} to open ({', '.join(f'{n} {k}' for k, n in kinds.items())}): {out}")
    if not a.previous:
        print("UNTESTED: no previous run given, so nothing was compared")
    return 1 if errors else 0 if a.previous else 2


if __name__ == "__main__":
    sys.exit(main())
