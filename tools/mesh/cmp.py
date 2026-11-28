"""cmp.py name 'nx ny nz d[:mode]'... : look (whole-mesh mirror error mean/p90 incl. shift) and hold readings per plane."""
import sys
sys.path.insert(0, __import__("os").path.dirname(__import__("os").path.abspath(__file__)))
from paths import REPO, DATA, ITEMS  # noqa: E402
import numpy as np
from ev import mk
from runtime import Plane
from planes import nn_dist
name = sys.argv[1]
it = mk(name)
rng = np.random.default_rng(5)
surf = it.mesh.sample(6000, rng); pts = it.mesh.sample(2500, rng)
r = it.mesh_reading()
print(name, f"R cwrist {r['cwrist']:.3f} fist {r['fist']:.3f} wrist {r['wrist']:.3f} depth {r['depth']:.3f} cdepth {r['cdepth']:.3f} cfist {r['cfist']:.3f} lim {it.lim:.3f}")
for spec in sys.argv[2:]:
    a = [float(x) for x in spec.split(":")[0].split()]; mode = spec.split(":")[1] if ":" in spec else "runtime"
    pl = Plane(a[:3], a[3])
    sh = np.zeros(3) if mode == "none" else it.shift_across(pl)
    if mode == "runtime": sh, _ = it.clear(pl, sh)
    # flipped-back left item S(q - shift) against the right item
    d, _ = nn_dist(pl.reflect(pts - sh), surf)
    m = it.mesh_reading(pl, sh)
    print(f"  {pl} {mode:7s} |sh| {np.linalg.norm(sh):.3f} look mean {d.mean():.3f} p90 {np.quantile(d, .9):.3f} | fist {m['fist']:.3f} wrist {m['wrist']:.3f} depth {m['depth']:.3f} cdepth {m['cdepth']:.3f} cfist {m['cfist']:.3f} cwrist {m['cwrist']:.3f}")
