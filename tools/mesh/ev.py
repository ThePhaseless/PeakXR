import sys
sys.path.insert(0, __import__("os").path.dirname(__import__("os").path.abspath(__file__)))
from paths import REPO, DATA, ITEMS  # noqa: E402
import csv, json, numpy as np
from runtime import Item, Plane
repo = REPO; data = ITEMS
hp = {r["name"]: r for r in csv.DictReader(open(repo + "/docs/research/hold-points.csv", encoding="utf-8"))}
fr = {r["name"]: r for r in csv.DictReader(open(repo + "/docs/research/item-fronts.csv", encoding="utf-8"))}
def mk(n):
    f = fr[n]; F = np.array([float(f["front_x"]), float(f["front_y"]), float(f["front_z"])]) if f["kind"] == "front" else None
    it = Item(data, n, float(hp[n]["drawn_scale"]), F, hp[n]["family"] == "launcher" or n == "ClimbingSpike"); it.fit(); return it
def show(it, pl, mode="runtime"):
    sh = np.zeros(3) if mode == "none" else it.shift_across(pl)
    if mode == "runtime": sh, _ = it.clear(pl, sh)
    m = it.mesh_reading(pl, sh); r = it.mesh_reading()
    print(f"  {pl} {mode:7s} sh={np.round(sh,3)} mesh fist {m['fist']:.3f}/{r['fist']:.3f} wrist {m['wrist']:.3f}/{r['wrist']:.3f} depth {m['depth']:.3f}/{r['depth']:.3f} | col fist {m['cfist']:.3f}/{r['cfist']:.3f} depth {m['cdepth']:.3f}/{r['cdepth']:.3f} lim {it.lim:.3f}")
if __name__ == "__main__":
    for n in sys.argv[1].split(","):
        it = mk(n); print(n, [c.kind for c in it.col.cs])
        for spec in sys.argv[2:]:
            a = [float(x) for x in spec.split(":")[0].split()]; mode = spec.split(":")[1] if ":" in spec else "runtime"
            show(it, Plane(a[:3], a[3]), mode)
