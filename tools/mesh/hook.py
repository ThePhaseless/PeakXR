import sys
sys.path.insert(0, __import__("os").path.dirname(__import__("os").path.abspath(__file__)))
from paths import REPO, DATA, ITEMS  # noqa: E402
import numpy as np, json
z = np.load(f"{ITEMS}/{sys.argv[1]}.npz"); V = z["V"]
j = json.load(open(f"{ITEMS}/{sys.argv[1]}.json", encoding="utf-8"))
grip = np.array(j["grips"]["Hand_R"]["pos"])
c = V.mean(0); U, S, Vt = np.linalg.svd(V - c, full_matrices=False); ax = Vt[0]
t = (V - c) @ ax
lo, hi = t.min(), t.max(); tg = (grip - c) @ ax
print("axis", np.round(ax, 3), "len", hi - lo, "grip at", tg)
# hook: the end nearer the grip, past the grip
end = (t < tg - 0.02) if tg - lo < hi - tg else (t > tg + 0.02)
H = V[end]; hc = H.mean(0)
u, s, vt = np.linalg.svd(H - hc, full_matrices=False)
n = vt[2]
# the plane through the stem axis containing the hook: normal ⟂ axis and ⟂ hook's in-plane offset
off = hc - (c + ax * ((hc - c) @ ax)); off -= ax * (off @ ax)
n2 = np.cross(ax, off / np.linalg.norm(off))
print("hook pts", len(H), "pca normal", np.round(n, 3), "sv", np.round(s, 3), "axis-hook normal", np.round(n2, 3), "d", round(float(n2 @ c), 4), "pca d", round(float(n @ hc), 4))
