"""docs/research/item-left-meshes.csv from all.jsonl (hold readings) and cmp_all.txt (look), with the hand-checked
decisions below. Usage: make_csv.py <out.csv>"""
import sys, json, csv, re, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from paths import DATA  # noqa: E402

rows = {json.loads(l)["name"]: json.loads(l) for l in open(DATA + "/all.jsonl", encoding="utf-8")}
look = {}
cur = None
for line in open(DATA + "/cmp_all.txt", encoding="utf-8"):
    if not line.startswith("  "):
        cur = line.split("  R ")[0].strip()
        continue
    m = re.search(r"^\s+(\S+)\s+\(([-0-9.]+),([-0-9.]+),([-0-9.]+)\)@([-0-9.]+).*look ([0-9.]+)/([0-9.]+)", line)
    if m:
        look.setdefault(cur, {})[m.group(1)] = (tuple(float(m.group(i)) for i in range(2, 6)), float(m.group(6)), float(m.group(7)))

# decisions, checked against axis renders of the right hold and the flipped-back left hold
CHANGED = {
    "Amulet_Clone": ((0.699, 0.460, 0.547), 0.156),
    "Pepper Berry": ((0.142, -0.263, 0.954), 0.013),
    "Mushroom Glow": ((-0.838, -0.086, 0.539), 0.024),
    "Shell Big": ((-0.170, 0.859, 0.482), 0.146),
}
CHANGED_NOTE = {
    "Shell Big": "a spiral shell has no mirror plane: this plane keeps the shell's point the way it faces in the right hand (the x plane aimed it back); closer, not mirrored",
}
OPEN = {
    "C_Knight B": "collider hull reaches the left forearm (vr.504 0.061 against 0.019); the mesh does not (0.038 against 0.028); today's plane is the mirror, the mesh's own plane turns the head",
    "C_Knight W": "as C_Knight B",
    "C_Knight Variant": "as C_Knight B",
    "C_Knight": "box collider narrower than the drawn piece: the collider shift pulls the left fist into the mesh; no plane passes both the mesh and vr.504",
    "C_Bishop_m": "on the drawn-surface table",
    "C_Bishop_m Variant": "on the drawn-surface table",
    "C_Pawn_f": "on the drawn-surface table",
    "C_Pawn_f Variant": "on the drawn-surface table",
    "C_Queen": "on the drawn-surface table",
    "RitualDagger": "the mesh plane (-0.501 -0.011 0.866 @ -0.064) mirrors the prefab, but the live item is animated off the prefab pose (collider asymmetry 0.030/0.026 offline against 0.056/0.002 in run 5); needs a live-pose measure",
    "FireWood": "the planes that put the forearm right turn the branch; today's keeps the look",
    "Mandrake": "the planes that clear the forearm show its back",
    "AncientIdol": "the game's right hold is inside the idol (fist 0.003, collider depth 0.100); no plane holds it like the right",
    "CactusBall": "plane right (look 0.016); the fist differs by the spikes under it",
    "Parasol": "mesh plane through the stem and hook (-0.056 0.297 0.953 @ 0.040) mirrors to 1 mm and flips nothing on the table's far end (#263), but the unlisted rule passes vr.504 and flips nothing too, so it stays unlisted; the hook still curls the other way",
    "Parasol_Roots Variant": "as Parasol",
    "EarlyWorm": "skinned with no bones: the stored mesh is not the drawn pose; vr.504 skips it",
}
CANDIDATE = {"Glizzy", "Glizzy_CattailVariant", "Marshmallow", "Berrynana Peel Blue Variant", "Berrynana Peel Brown Variant",
             "Berrynana Peel Pink Variant", "Berrynana Peel Yellow", "Dynamite", "Bandages", "AloeVera", "WarpFungus", "BingBong"}

# grip-points' moved main grips (moved.py): grip, depth mesh, depth collider, best tilt deg, tilted mesh, tilted collider
MOVED = {
    "Antidote": ("neck", 0.062, 0.075, 20, 0.056, 0.069),
    "Cure-All": ("neck", 0.047, 0.074, 0, 0.047, 0.074),
    "Balloon": ("knot", 0.034, 0.064, 10, 0.034, 0.063),
    "BalloonBunch": ("knot", 0.073, 0.090, 20, 0.042, 0.063),
    "C_Pawn B": ("neck", 0.081, 0.100, 10, 0.074, 0.100),
    "C_Pawn W": ("neck", 0.081, 0.100, 10, 0.074, 0.100),
    "C_Pawn_m Variant": ("neck", 0.081, 0.100, 10, 0.074, 0.100),
    "Cursed Skull": ("jaw", 0.094, 0.094, 20, 0.046, 0.049),
    "Lantern_Faerie": ("bail", -0.002, 0.024, 20, -0.003, 0.053),
}
f3 = lambda v: "" if v is None else f"{v:.3f}"
vec = lambda p: " ".join(f"{x:.3f}" for x in p)
with open(sys.argv[1], "w", newline="", encoding="utf-8") as fh:
    w = csv.writer(fh)
    w.writerow(["name", "today_plane", "today_normal", "today_offset", "mesh_normal", "mesh_offset",
                "look_today", "look_today_p90", "look_mesh", "look_mesh_p90",
                "fist_r", "fist_l", "wrist_r", "wrist_l", "depth_r", "depth_l", "col_depth_r", "col_depth_l", "front_cos",
                "status", "new_normal", "new_offset", "new_fist_l", "new_wrist_l", "new_depth_l", "new_col_depth_l", "note",
                "moved_grip", "moved_depth", "moved_col_depth", "moved_tilt_deg", "moved_tilt_depth", "moved_tilt_col_depth"])
    for name in sorted(rows):
        r = rows[name]
        if "skip" in r:
            w.writerow([name] + [""] * 18 + ["skip", "", "", "", "", "", "", r["skip"]] + [""] * 6); continue
        t, R = r["today"], r["right"]
        L = look.get(name, {})
        lt = L.get("today")
        best = min((v for k, v in L.items() if k != "today"), key=lambda v: v[2], default=None)
        status, note, new = "ok", "", None
        if name in CHANGED:
            status, new = "changed", CHANGED[name]
            note = CHANGED_NOTE.get(name, "")
        elif name in OPEN:
            status, note = "open", OPEN[name]
        elif name in CANDIDATE:
            status, note = "candidate", "a mesh plane looks closer, the hold already passes; not changed without an in-game shot"
        nr = None
        if new:
            # the chosen plane's readings, from cmp.py (fin_<name>.txt, second plane line)
            line = [l for l in open(f"{DATA}/fin_{name}.txt", encoding="utf-8") if l.startswith("  (")][1]
            g = lambda k: float(re.search(k + r" ([-0-9.]+)", line).group(1))
            nr = dict(fist=g("fist"), wrist=g(" wrist"), depth=g(" depth"), cdepth=g("cdepth"))
        w.writerow([name, r["today_kind"], vec(t["plane"][:3]), f3(t["plane"][3]),
                    vec(best[0][:3]) if best else "", f3(best[0][3]) if best else "",
                    f3(lt[1]) if lt else "", f3(lt[2]) if lt else "", f3(best[1]) if best else "", f3(best[2]) if best else "",
                    f3(R["fist"]), f3(t["mesh"]["fist"]), f3(R["wrist"]), f3(t["mesh"]["wrist"]), f3(R["depth"]), f3(t["mesh"]["depth"]),
                    f3(R["cdepth"]), f3(t["mesh"]["cdepth"]), f3(t["front_cos"]),
                    status, vec(new[0]) if new else "", f3(new[1]) if new else "",
                    f3(nr["fist"]) if nr else "", f3(nr["wrist"]) if nr else "", f3(nr["depth"]) if nr else "", f3(nr["cdepth"]) if nr else "", note]
                   + ([MOVED[name][0], f3(MOVED[name][1]), f3(MOVED[name][2]), MOVED[name][3], f3(MOVED[name][4]), f3(MOVED[name][5])] if name in MOVED else [""] * 6))
print("written")
