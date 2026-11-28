import sys, csv, json, numpy as np
repo, data = sys.argv[1], sys.argv[2]
hp = {r["name"]: r for r in csv.DictReader(open(repo + "/docs/research/hold-points.csv", encoding="utf-8"))}
gs = {r["name"]: r for r in csv.DictReader(open(repo + "/docs/research/item-grab-shapes.csv", encoding="utf-8"))}
v3 = lambda s: np.array([float(x) for x in s.split()])
bad = []
for n in hp:
    j = json.load(open(f"{data}/{n}.json", encoding="utf-8")); z = np.load(f"{data}/{n}.npz")
    e1 = np.abs(np.array(j["grips"]["Hand_R"]["pos"]) - v3(hp[n]["hand_r"])).max()
    V = z["V"]
    e2 = max(np.abs(V.min(0) - v3(gs[n]["vis_lo"])).max(), np.abs(V.max(0) - v3(gs[n]["vis_hi"])).max()) if len(V) else -1
    if e1 > 0.002 or e2 > 0.005: bad.append((n, round(e1, 3), round(float(e2), 3), j["flags"], len(V)))
print(len(hp), "checked; off:", bad)
