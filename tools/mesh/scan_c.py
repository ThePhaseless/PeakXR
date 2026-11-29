import sys
sys.path.insert(0, __import__("os").path.dirname(__import__("os").path.abspath(__file__)))
from paths import REPO, DATA, ITEMS  # noqa: E402
import numpy as np
from ev import mk
from runtime import Plane
for name in sys.argv[1].split(","):
    it = mk(name); R = it.mesh_reading()
    print(name, f"R fist {R['fist']:.3f} wrist {R['wrist']:.3f} depth {R['depth']:.3f} | col fist {R['cfist']:.3f} depth {R['cdepth']:.3f} lim {it.lim:.3f}", flush=True)
    for c in np.arange(-0.04, 0.081, 0.01):
        pl = Plane((1, 0, 0), c); sh = it.shift_across(pl); sh, cl = it.clear(pl, sh); m = it.mesh_reading(pl, sh)
        print(f"   x={c:+.3f} sh {np.round(sh,3)} mesh fist {m['fist']:.3f} wrist {m['wrist']:.3f} depth {m['depth']:.3f} | col fist {m['cfist']:.3f} depth {m['cdepth']:.3f}", flush=True)
