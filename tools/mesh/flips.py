import sys
sys.path.insert(0, __import__("os").path.dirname(__import__("os").path.abspath(__file__)))
from paths import REPO, DATA, ITEMS  # noqa: E402
import numpy as np
from ev import mk
from runtime import Plane, far_end
for spec in sys.argv[1:]:
    name, p = spec.split("=")
    a = [float(x) for x in p.split()]
    it = mk(name); pl = Plane(a[:3], a[3]); sh, _ = it.clear(pl, it.shift_across(pl))
    mid = (it.lo + it.hi) / 2; end = far_end(it.lo.copy(), it.hi.copy(), it.gripR)
    f = it.fistR
    for lab, q in (("mid", mid), ("end", end)):
        r = it.rotR.T @ (q - f); l = it.rotR.T @ (pl.reflect(q - sh) - f)
        print(f"{name:22s} {lab}: grip-frame R {np.round(r,3)} L(flipped) {np.round(l,3)}", "FLIP" if any((r * l < 0) & (np.abs(r) > 0.03) & (np.abs(l) > 0.03)) else "")
