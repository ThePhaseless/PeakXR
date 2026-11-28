import sys, csv, numpy as np, time
sys.path.insert(0, __import__("os").path.dirname(__import__("os").path.abspath(__file__)))
from paths import REPO, DATA, ITEMS  # noqa: E402
from runtime import Item, Plane
repo, data = sys.argv[1], sys.argv[2]
hp = {r["name"]: r for r in csv.DictReader(open(repo + "/docs/research/hold-points.csv", encoding="utf-8"))}
fr = {r["name"]: r for r in csv.DictReader(open(repo + "/docs/research/item-fronts.csv", encoding="utf-8"))}
def mk(n):
    f = fr[n]; F = np.array([float(f["front_x"]), float(f["front_y"]), float(f["front_z"])]) if f["kind"] == "front" else None
    return Item(data, n, float(hp[n]["drawn_scale"]), F, hp[n]["family"] == "launcher" or n == "ClimbingSpike")
for n in sys.argv[3].split(","):
    t = time.time(); it = mk(n); m, sh, info = it.fit()
    print(n, "fist", np.round(it.fistR, 3), "plane", info["kind"], m, "shift", np.round(sh, 3))
    print("   col: R depth %.3f L depth %.3f lim %.3f gapR %.3f gapL %.3f cleared %s" % (info["col_depth_right"], info["col_depth_left"], info["limit"], info["col_gap_right"], info["col_gap_left"], info["cleared"]))
    r, l = it.mesh_reading(), it.mesh_reading(m, sh)
    print("   mesh R", {k: round(v, 3) for k, v in r.items()}); print("   mesh L", {k: round(v, 3) for k, v in l.items()}, "%.1fs" % (time.time() - t))
