import json, sys
for l in open(sys.argv[1], encoding="utf-8"):
    r = json.loads(l)
    if len(sys.argv) > 2 and r["name"] not in sys.argv[2:]: continue
    if "skip" in r: print(r["name"], "SKIP", r["skip"]); continue
    f = lambda d: " ".join(f"{k}={v:.3f}" for k, v in d.items())
    print(r["name"], r["today_kind"], "front", r["front"], "size", [round(x, 3) for x in r["size"]], "R:", f(r["right"]))
    for k in ("today", "whole", "region"):
        for t in ([r[k]] if k == "today" else r[k]):
            fc = t["front_cos"]
            print(f"  {k:6s} {[round(x, 3) for x in t['plane']]} sh={[round(x, 3) for x in t['shift']]} L: {f(t['mesh'])} aw={t['asym_whole']:.3f} ar={t['asym_region']:.3f} fc={'-' if fc is None else round(fc, 2)} te={t['turns_end']} kz={t['keeps_z']}")
