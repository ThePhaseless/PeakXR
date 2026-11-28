"""Per item: today's left hold (offline copy of the runtime fit) and the mesh's own symmetry planes, read against the
drawn mesh. Usage: analyze.py <repo> <data dir> <out.jsonl> [names...]"""
import sys
sys.path.insert(0, __import__("os").path.dirname(__import__("os").path.abspath(__file__)))
from paths import REPO, DATA, ITEMS  # noqa: E402
import csv, json, os
import numpy as np
from multiprocessing import Pool
from runtime import Item, Plane, axis_plane, turns_end
from planes import best_planes, asym

repo, data, out = sys.argv[1], sys.argv[2], sys.argv[3]
hp = {r["name"]: r for r in csv.DictReader(open(repo + "/docs/research/hold-points.csv", encoding="utf-8"))}
fr = {r["name"]: r for r in csv.DictReader(open(repo + "/docs/research/item-fronts.csv", encoding="utf-8"))}
names = sys.argv[4:] or sorted(hp)
REGION = 0.10


def seg_dist(P, a, b):
    ab = b - a
    t = np.clip(((P - a) @ ab) / (ab @ ab), 0, 1)
    return np.linalg.norm(P - (a + t[:, None] * ab), axis=1)


def one(name):
    f = fr[name]
    F = np.array([float(f["front_x"]), float(f["front_y"]), float(f["front_z"])]) if f["kind"] == "front" else None
    it = Item(data, name, float(hp[name]["drawn_scale"]), F, hp[name]["family"] == "launcher" or name == "ClimbingSpike")
    if it.mesh is None or not it.col.cs:
        return {"name": name, "skip": "no mesh or collider"}
    today, shift, info = it.fit()
    rng = np.random.default_rng(1)
    surf = it.mesh.sample(4000, rng)
    pts = it.mesh.sample(1500, rng)
    size = it.hi - it.lo
    fist = it.fistR
    tip = fist + 0.03 * (fist - it.gripR) / np.linalg.norm(fist - it.gripR)
    reg = pts[seg_dist(pts, it.gripR, tip) <= REGION]
    if len(reg) < 60:
        reg = pts[np.argsort(np.linalg.norm(pts - fist, axis=1))[:200]]
    centre = (it.lo + it.hi) / 2
    axes = [axis_plane(k, centre) for k in ("Origin", "CentreX", "CentreZ")]
    whole = best_planes(pts, surf, extra=[today] + axes, rng=rng)
    region = best_planes(reg, surf, extra=[today] + axes, rng=rng, centre=reg.mean(0))

    def read(plane, sh=None, clear=True):
        if sh is None:
            sh = it.shift_across(plane)
            if clear:
                sh, _ = it.clear(plane, sh)
        m = it.mesh_reading(plane, sh)
        tz = 1 - 2 * plane.n[2] ** 2  # Turn's +Z component: > 0 keeps the front within a right angle
        return dict(plane=[*map(float, plane.n), plane.d], shift=[*map(float, sh)], mesh=m,
                    asym_whole=asym(plane, pts, surf), asym_region=asym(plane, reg, surf),
                    front_cos=None if F is None else plane.front_cos(F / np.linalg.norm(F)),
                    keeps_z=bool(tz > 0), turns_end=bool(it.long_axis and turns_end(plane, it.gripR, it.end)))

    res = dict(name=name, scale=it.s, front=None if F is None else F.tolist(), barrel=it.barrel, flags=it.flags,
               size=size.tolist(), longest=float(size.max()), region_n=int(len(reg)), info={k: (v.tolist() if isinstance(v, np.ndarray) else v) for k, v in info.items()},
               right=it.mesh_reading(), today=read(today, shift), today_kind=info["kind"],
               whole=[dict(a=a, **read(p)) for a, p in whole[:3]],
               region=[dict(a=a, **read(p)) for a, p in region[:3]])
    return res


if __name__ == "__main__":
    with Pool(min(14, os.cpu_count())) as pool, open(out, "w", encoding="utf-8") as fh:
        for r in pool.imap_unordered(one, names):
            fh.write(json.dumps(r, default=lambda o: o.tolist() if hasattr(o, "tolist") else str(o)) + "\n")
            fh.flush()
            print(r["name"], flush=True)
