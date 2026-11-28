"""Look (flipped-back left item against the right one: mean and p90 of the mirror error, shift included) for every
candidate plane of the named items, beside the hold readings already in all.jsonl."""
import sys, json, os
sys.path.insert(0, __import__("os").path.dirname(__import__("os").path.abspath(__file__)))
from paths import REPO, DATA, ITEMS  # noqa: E402
import numpy as np
from multiprocessing import Pool
from geom import Mesh
from runtime import Plane
from planes import nn_dist

ROWS = {}
for l in open(DATA + "/all.jsonl", encoding="utf-8"):
    r = json.loads(l)
    ROWS[r["name"]] = r


def one(name):
    r = ROWS[name]
    z = np.load(f"{ITEMS}/{name}.npz")
    mesh = Mesh(z["V"], z["T"])
    rng = np.random.default_rng(5)
    surf = mesh.sample(6000, rng); pts = mesh.sample(2500, rng)
    R = r["right"]
    lines = [f"{name}  R fist {R['fist']:.3f} wrist {R['wrist']:.3f} depth {R['depth']:.3f} cd {R['cdepth']:.3f} cf {R['cfist']:.3f} lim {r['info']['limit']:.3f}"]
    cands = [("today", r["today"])] + [(f"w{i}", c) for i, c in enumerate(r["whole"])] + [(f"r{i}", c) for i, c in enumerate(r["region"])]
    seen = []
    for k, c in cands:
        key = tuple(np.round(c["plane"], 3))
        if key in seen:
            continue
        seen.append(key)
        pl = Plane(c["plane"][:3], c["plane"][3]); sh = np.array(c["shift"])
        d, _ = nn_dist(pl.reflect(pts - sh), surf); m = c["mesh"]
        fc = c["front_cos"]
        lines.append(f"  {k:5s} {pl} |sh| {np.linalg.norm(sh):.3f} look {d.mean():.3f}/{np.quantile(d, .9):.3f} | fist {m['fist']:.3f} wrist {m['wrist']:.3f} depth {m['depth']:.3f} cd {m['cdepth']:.3f} cf {m['cfist']:.3f} fc {'-' if fc is None else round(fc, 2)} te {c['turns_end']} kz {c['keeps_z']}")
    return "\n".join(lines)


if __name__ == "__main__":
    with Pool(min(14, os.cpu_count() or 1)) as p:
        for s in p.map(one, [n for n in (sys.argv[1:] or sorted(ROWS)) if n in ROWS and "skip" not in ROWS[n]]):
            print(s)
