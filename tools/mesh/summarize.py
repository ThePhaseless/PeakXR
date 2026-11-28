"""Flags left holds that clip the drawn mesh more than the right or face otherwise, and picks a mesh plane that fixes
them. Usage: summarize.py <all.jsonl> [--csv out.csv]"""
import json, sys, csv

rows = [json.loads(l) for l in open(sys.argv[1], encoding="utf-8")]
rows.sort(key=lambda r: r["name"])

CLIP = 0.02      # left forearm deeper into the mesh than the right by more than this: clips more
FIST = 0.02      # left fist off the mesh unlike the right by more than this (vr.504's MirrorGap)
WRIST = 0.03     # left wrist off the mesh unlike the right (vr.504's MirrorDepth)
FACE = 0.7       # front cosine below this (45 degrees): faces otherwise
COL_DEPTH = 0.02  # a fix must leave the collider forearm within this of the right (vr.504 fails past 0.03)
COL_GAP = 0.015   # and the collider fist within this of the right (vr.504 fails past 0.02)


def problems(r, t):
    R, L = r["right"], t["mesh"]
    p = []
    if L["depth"] - R["depth"] > CLIP:
        p.append(f"clips {L['depth'] - R['depth']:+.3f}")
    if abs(L["fist"] - R["fist"]) > FIST:
        p.append(f"fist {L['fist'] - R['fist']:+.3f}")
    if abs(L["wrist"] - R["wrist"]) > WRIST:
        p.append(f"wrist {L['wrist'] - R['wrist']:+.3f}")
    if t["front_cos"] is not None and t["front_cos"] < FACE:
        p.append(f"faces {t['front_cos']:.2f}")
    return p


def fixable(r, t):
    """A candidate plane the runtime can take as a named plane: front kept, far end kept, the collider judge passed,
    and the mesh hold like the right."""
    R, L = r["right"], t["mesh"]
    if t["front_cos"] is not None and t["front_cos"] < 0.9:
        return False
    if r["barrel"] and not t["keeps_z"]:
        return False
    if t["turns_end"]:
        return False
    if L["cdepth"] - R["cdepth"] > COL_DEPTH or L["cdepth"] > r["info"]["limit"]:
        return False
    if abs(L["cfist"] - R["cfist"]) > COL_GAP:
        return False
    return not problems(r, t)


def score(r, t):
    R, L = r["right"], t["mesh"]
    return t["asym_region"] + abs(L["fist"] - R["fist"]) + max(0, L["depth"] - R["depth"]) + 0.5 * abs(L["wrist"] - R["wrist"])


out = []
for r in rows:
    if "skip" in r:
        out.append(dict(name=r["name"], status="skip: " + r["skip"]))
        continue
    t = r["today"]
    p = problems(r, t)
    cands = [("whole", c) for c in r["whole"]] + [("region", c) for c in r["region"]]
    best = min(cands, key=lambda kc: score(r, kc[1]))
    fix = [kc for kc in cands if fixable(r, kc[1])]
    fix.sort(key=lambda kc: score(r, kc[1]))
    status = "ok" if not p else ("fix" if fix else "open")
    pick = fix[0] if fix else None
    out.append(dict(r=r, name=r["name"], status=status, problems=p, pick=pick, best=best))

if "--csv" in sys.argv:
    path = sys.argv[sys.argv.index("--csv") + 1]
    with open(path, "w", newline="", encoding="utf-8") as fh:
        w = csv.writer(fh)
        w.writerow(["name", "today_plane", "today_normal", "today_offset", "mesh_plane_normal", "mesh_plane_offset", "mesh_plane_from",
                    "asym_today", "asym_mesh", "grip_asym_today", "grip_asym_mesh",
                    "fist_r", "fist_l", "wrist_r", "wrist_l", "depth_r", "depth_l", "col_depth_r", "col_depth_l",
                    "front_cos", "status", "problems", "fix_normal", "fix_offset", "fix_fist_l", "fix_depth_l", "fix_col_depth_l", "fix_front_cos"])
        for o in out:
            if "r" not in o:
                w.writerow([o["name"]] + [""] * 19 + [o["status"]] + [""] * 7)
                continue
            r, t = o["r"], o["r"]["today"]
            m = r["whole"][0]
            f3 = lambda v: "" if v is None else f"{v:.3f}"
            vec = lambda p: " ".join(f"{x:.3f}" for x in p[:3])
            fx = o["pick"][1] if o["status"] == "fix" else None
            w.writerow([r["name"], r["today_kind"], vec(t["plane"]), f3(t["plane"][3]), vec(m["plane"]), f3(m["plane"][3]), "whole",
                        f3(t["asym_whole"]), f3(m["asym_whole"]), f3(t["asym_region"]), f3(m["asym_region"]),
                        f3(r["right"]["fist"]), f3(t["mesh"]["fist"]), f3(r["right"]["wrist"]), f3(t["mesh"]["wrist"]),
                        f3(r["right"]["depth"]), f3(t["mesh"]["depth"]), f3(r["right"]["cdepth"]), f3(t["mesh"]["cdepth"]),
                        f3(t["front_cos"]), o["status"], "; ".join(o["problems"]),
                        vec(fx["plane"]) if fx else "", f3(fx["plane"][3]) if fx else "",
                        f3(fx["mesh"]["fist"]) if fx else "", f3(fx["mesh"]["depth"]) if fx else "",
                        f3(fx["mesh"]["cdepth"]) if fx else "", f3(fx["front_cos"]) if fx else ""])

for o in out:
    if o["status"] in ("ok",):
        continue
    if "r" not in o:
        print(o["name"], o["status"]); continue
    r = o["r"]
    print(f"{o['name']:28s} {o['status']:4s} today={r['today_kind']:7s} {', '.join(o['problems'])}")
    if o["pick"]:
        k, c = o["pick"]
        L = c["mesh"]
        print(f"      pick {k} {[round(x, 3) for x in c['plane']]} fist {L['fist']:.3f}/{r['right']['fist']:.3f} wrist {L['wrist']:.3f}/{r['right']['wrist']:.3f} depth {L['depth']:.3f}/{r['right']['depth']:.3f} cdepth {L['cdepth']:.3f}/{r['right']['cdepth']:.3f} ar {c['asym_region']:.3f} fc {c['front_cos']}")
print({s: sum(1 for o in out if o["status"] == s) for s in set(o["status"] for o in out)})
