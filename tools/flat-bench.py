"""Judges a flat-bench run: frame times with PeakXR against without it (tools/flat-bench.sh report DIR).

Each launch counts once, by its median frame time: frames inside a launch are not independent. With three launches a
side, a difference is real when every launch with the mod is on the same side of every launch without it (1 in 20 by
chance for "slower") and the medians differ by more than either side's own spread. Exit: 0 no difference or faster, 1 slower, 2 not judged.
"""

import json
import pathlib
import statistics
import sys

# The spread two launches of one side may have; above it the run cannot see a small cost.
NOISY = 0.05
# Median GPU load (%) over the measured time from which the GPU, not the mod's side, sets the frame time.
GPU_BOUND = 90
# Median frame rates that mean a cap held the game, not its own speed.
CAPS = (60, 72, 120, 144, 240)


def quantile(values, q):
    return sorted(values)[min(len(values) - 1, int(q * len(values)))]


def load(folder):
    launch = json.loads((folder / "flat-bench.json").read_text())
    if "error" in launch:
        raise ValueError(launch["error"])
    ms = [float(x) for x in (folder / "flat-bench.csv").read_text().split()]
    if len(ms) < 1000:
        raise ValueError(f"only {len(ms)} frames")
    # One sample a second to the game's end: the last 40 hold the measured time and the quit.
    gpu = [float(x) for x in (folder / "gpu.txt").read_text().split()][-40:]
    if not gpu:
        raise ValueError("no GPU load in gpu.txt")
    return launch | {"gpu_load": statistics.median(gpu), "name": folder.name, "p50": statistics.median(ms), "p95": quantile(ms, 0.95), "p99": quantile(ms, 0.99)}


def faults(launches):
    """What makes the launches unfit to compare; empty when they are."""
    out = []
    first = launches[0]
    for a in launches:
        if a["mod"] != a["name"].endswith("m"):
            out.append(f"{a['name']}: PeakXR {'was' if a['mod'] else 'was not'} loaded")
        for key in ("width", "height", "scouts", "gpu", "api", "cap", "vsync", "incremental_gc"):
            if a[key] != first[key]:
                out.append(f"{a['name']}: {key} {a[key]}, {first['name']} had {first[key]}")
        if a["gpu_load"] >= GPU_BOUND:
            out.append(f"{a['name']}: GPU at {a['gpu_load']:.0f} %, it set the frame time")
        # The game stands a scout in a random idle, which moves its centre a little.
        if max(abs(x - y) for x, y in zip(a["at"], first["at"])) > 0.5:
            out.append(f"{a['name']}: stood at {a['at']}, {first['name']} at {first['at']}")
        if max(abs((x - y + 180) % 360 - 180) for x, y in zip(a["look"], first["look"])) > 1:
            out.append(f"{a['name']}: looked {a['look']}, {first['name']} {first['look']}")
    for cap in CAPS:
        if all(abs(a["p50"] * cap / 1000 - 1) < 0.005 for a in launches):
            out.append(f"every launch ran at {cap} fps: a cap held it")
    return out


def judge(mod, vanilla):
    """(exit code, verdict) from the median frame times (ms) of each side's launches."""
    if len(mod) < 3 or len(vanilla) < 3:
        return 2, f"NOT JUDGED: {len(mod)} launches with the mod and {len(vanilla)} without, 3 of each are needed"
    base = statistics.median(vanilla)
    diff = statistics.median(mod) - base
    spread = max(max(mod) - min(mod), max(vanilla) - min(vanilla))
    text = f"mod {diff:+.3f} ms ({diff / base:+.1%}) a frame, launches of one side differ by up to {spread:.3f} ms ({spread / base:.1%})"
    if min(mod) > max(vanilla) and diff > spread:
        return 1, "SLOWER: " + text
    if max(mod) < min(vanilla) and -diff > spread:
        return 0, "FASTER: " + text
    if spread / base > NOISY:
        return 2, "NOT JUDGED, too noisy: " + text
    return 0, "NO DIFFERENCE SEEN: " + text


def main(folder):
    launches = []
    bad = []
    for d in sorted(p for p in pathlib.Path(folder).iterdir() if p.is_dir()):
        try:
            launches.append(load(d))
        except (OSError, ValueError) as e:
            bad.append(f"{d.name}: {e}")
    print("launch    p50 ms   p95 ms   p99 ms    fps  title s  GCs  GPU %")
    for a in launches:
        print(f"{a['name']:6} {a['p50']:9.3f}{a['p95']:9.3f}{a['p99']:9.3f}{1000 / a['p50']:7.0f}{a['title_s']:9.1f}{a['collections']:5.0f}{a['gpu_load']:7.0f}")
    if launches:
        bad += faults(launches)
    for line in bad:
        print("unfit:", line)
    code, verdict = judge([a["p50"] for a in launches if a["mod"]], [a["p50"] for a in launches if not a["mod"]])
    if bad:
        code, verdict = 2, "NOT JUDGED (see unfit); " + verdict
    print(verdict)
    return code


def self_check():
    assert judge([2.10, 2.11, 2.12], [2.00, 2.01, 2.02])[0] == 1
    assert judge([2.00, 2.02, 2.01], [2.01, 2.00, 2.02]) == judge([2.00, 2.02, 2.01], [2.02, 2.01, 2.00])
    assert judge([2.00, 2.02, 2.01], [2.01, 2.00, 2.02])[1].startswith("NO DIFFERENCE")
    assert judge([2.0, 2.5, 2.2], [2.1, 2.0, 2.4])[0] == 2
    assert judge([1.9, 1.91, 1.92], [2.0, 2.01, 2.02])[1].startswith("FASTER")
    assert judge([2.0], [2.0])[0] == 2
    print("self-check ok")


if __name__ == "__main__":
    if sys.argv[1:] == ["--self-check"]:
        self_check()
    else:
        sys.exit(main(sys.argv[1]))
