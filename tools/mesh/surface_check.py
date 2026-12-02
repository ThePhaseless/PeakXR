"""The offline re-measure of the hold workarounds on the drawn-surface table (#261, plan step 4).

For every item and both hands it fits the hold twice with runtime.py, on the colliders (today) and on the table (the
spheres surfaces.py --dump wrote, as the runtime reads them at the held pose), reads both holds with vr.504's gap
clauses on their own source and on the drawn mesh of the fitted parts, and prints the decisions: PIN, EXCLUDE,
UNLIST or KEEP, KnownLeft, the BalloonBunch allowance, the box chess pieces, the named lines, the Parasol and the far
ends. It also checks that every point a hold asks the table for lies in the fit's near region (EXTRA_ANCHORS) and
lists hold points in an interior pocket of the table. Writes docs/research/item-surface-holds.csv.

Usage: surface_check.py [names...]   (run `mise run surfaces` first; reads $PEAKXR_MESH_DATA/items and /surfaces)
"""
import os

os.environ.setdefault("OMP_NUM_THREADS", "1")
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from paths import REPO, DATA, ITEMS  # noqa: E402
import csv, json, io  # noqa: E402
import numpy as np  # noqa: E402
from multiprocessing import Pool  # noqa: E402
import runtime  # noqa: E402
from runtime import Plane, judge, unlike, far_end, far_end_spheres, MIRROR_GAP, MIRROR_DEPTH, MIRROR_FACING  # noqa: E402
import surfaces  # noqa: E402
from planes import nn_dist  # noqa: E402

OUT = os.path.join(REPO, "docs", "research", "item-surface-holds.csv")
NEAR = surfaces.NEAR_RADIUS
POCKET = 0.005  # a hold point inside the mesh that the table reads this far off: an interior pocket
WORSE = 0.005  # a mesh clause's excess must grow by this much to count as worse
CLIP, FIST, WRIST = 0.02, 0.02, 0.03  # summarize.py: the mesh's left-against-right clauses
LOOK_SLACK = 0.005  # the unlisted plane's look may be this much worse than the listed one's
FLIP_CLEAR = 0.03  # vr.244's Flipped: opposite sides, each clear of the hand by more than this
PARASOL_263 = Plane((-0.056, 0.297, 0.953), 0.040)
CHESS_BOX = ["C_Knight", "C_Bishop_m", "C_Bishop_m Variant", "C_Pawn_f", "C_Pawn_f Variant", "C_Queen"]
KNIGHTS = ["C_Knight B", "C_Knight W", "C_Knight Variant"]  # HoldSweep.KnownLeft
NAMED_LINES = ["Glizzy", "Glizzy_CattailVariant", "Marshmallow", "Parasol", "Parasol_Roots Variant"]
# Items the runtime never fits: no solid collider once held (CanFit needs one), so neither source is read.
NO_SOLID = {"EarlyWorm": "never fitted: no solid collider once held (docs/testing.md vr.504)"}
# Planes a listing was made to replace because they turn the item in a way no gap reads, seen in game (#254: "their
# colliders read even every way, so the probes chose the half turn, which put the muzzle on the other side").
TURNED = {k: {"CentreZ"} for k in ("C_Knight", "C_Knight B", "C_Knight W", "C_Knight Variant")}
MESH_PLANES = ["Amulet_Clone", "Pepper Berry", "Mushroom Glow", "Shell Big"]


def entry_of(name):
    p = os.path.join(DATA, "surfaces", name.replace("/", "_") + ".npz")
    if not os.path.exists(p):
        return "no", None
    z = np.load(p)
    return str(z["entry"]), z["anchors"]


def mesh_excess(R, L):
    """The drawn mesh judged with vr.504's clauses (the right hold against the game's, the left against the right):
    how far past each limit, metres (positive fails)."""
    e = dict(clip=L["depth"] - R["depth"] - CLIP, fist=abs(L["fist"] - R["fist"]) - FIST,
             wrist=abs(L["wrist"] - R["wrist"]) - WRIST)
    for h, r in (("R", R), ("L", L)):
        e[h + " fist"] = r["fist"] - max(runtime.MAX_ITEM_GAP, r["game_fist"] + runtime.GAP_SLACK)
        g0 = 0.0 if np.isnan(r["game_depth"]) else r["game_depth"]
        e[h + " forearm"] = r["depth"] - max(runtime.MAX_DEPTH, g0 + runtime.MAX_DEPTH)
        if not np.isnan(r["second"]):
            e[h + " second"] = r["second"] - max(runtime.MAX_ITEM_GAP, r["game_second"] + runtime.GAP_SLACK)
    return {k: float(v) for k, v in e.items() if not np.isnan(v)}


def worse(new, old):
    """The mesh clauses `new` fails that `old` passes, or fails by WORSE more."""
    return [k for k, v in new.items() if v > 0 and (old.get(k, -1) <= 0 or v > old[k] + WORSE)]


def clauses(R, L, allowance):
    """vr.504's gap clauses on a hold's own source, keyed."""
    out = {f"R {x.split()[0]}": x for x in judge(R, allowance)}
    out.update({f"L {x.split()[0]}": x for x in judge(L, allowance)})
    out.update({f"unlike {x.split()[0]}": x for x in unlike(R, L)})
    return out


def flips(it, mirror, shift, end):
    """vr.244's Flipped on the far end and the middle (flips.py): the right hold's grip-frame offsets against the
    flipped-back left hold's, on opposite sides of the hand by more than FLIP_CLEAR."""
    f, R = it.fistR, it.rotR
    out = []
    for lab, q in (("middle", it.centre), ("far end", end)):
        r = R.T @ (q - f)
        l = R.T @ (mirror.reflect(q - shift) - f)
        if np.any((r * l < 0) & (np.abs(r) > FLIP_CLEAR) & (np.abs(l) > FLIP_CLEAR)):
            out.append(lab)
    return out


def facing_ok(it, mirror):
    """vr.504's MirrorFacing, offline: the left front within MirrorFacing of the right as a cosine (front_cos)."""
    return it.front is None or mirror.front_cos(it.front / np.linalg.norm(it.front)) >= 1 - MIRROR_FACING


def hold(name, source, scale=None, **kw):
    it = runtime.load(name, source)
    if scale is not None:
        it.s = scale
    mirror, shift, info = it.fit(**kw)
    R, L = it.reading(source, log=True), it.reading(source, mirror, shift, log=True)
    Rm, Lm = it.reading("mesh"), it.reading("mesh", mirror, shift)
    return dict(it=it, mirror=mirror, shift=shift, info=info, R=R, L=L, Rm=Rm, Lm=Lm, excess=mesh_excess(Rm, Lm),
                clauses=clauses(R, L, info["allowance"]))


LINE_STEP, LINE_MAX_RUN, LINE_GAP_SLACK, LINE_MIN, LINE_MAX_GAP = 0.02, 0.6, 0.01, 0.06, 0.10  # Core TwoHandPose
FIST_HALF_WIDTH, NAMED_SLACK = 0.04, 1e-4  # GripAlong.FistHalfWidth, ItemHoldInfo.NamedSlack
LINE_FOUND_DEG, LINE_FOUND_SLACK, LINE_FOUND_SHARE = 5.0, 0.02, 0.8  # plan step 4.8: a seeded walk finds the named line


def line_extent(ok):
    """TwoHandPose.LineExtent: from 0 out each way in LineStep steps up to LineMaxRun."""
    if not ok(0.0):
        return 0.0, 0.0
    lo = hi = 0.0
    n = int(round(LINE_MAX_RUN / LINE_STEP))
    for i in range(1, n + 1):
        if not ok(i * LINE_STEP):
            break
        hi = i * LINE_STEP
    for i in range(1, n + 1):
        if not ok(-i * LINE_STEP):
            break
        lo = -i * LINE_STEP
    return lo, hi


def line_fist_ok(gap, gap0):
    return gap0 <= LINE_MAX_GAP and gap <= gap0 + LINE_GAP_SLACK and (gap > 0 or gap0 <= 0.001)


def named_range(e, fist):
    """GripAlong.NamedRange for surfaces.GRIP_ALONG's ("named", low, u, length)."""
    low, u = np.asarray(e[1], float), np.asarray(e[2], float)
    at = (fist - low) @ (u / np.linalg.norm(u))
    return min(0.0, FIST_HALF_WIDTH - at), max(0.0, e[3] - FIST_HALF_WIDTH - at)


def box_diagonal(size, toward):
    s = np.abs(size)
    keep = np.array([0, 1, 1.0]) if s[0] <= s[1] and s[0] <= s[2] else np.array([1, 0, 1.0]) if s[1] <= s[2] else np.array([1, 1, 0.0])
    d = s * keep
    e = d * (np.array([1, -1, 1.0]) if keep[2] == 0 else np.array([1, 1, -1.0]))
    pick = d if abs(d @ toward) >= abs(e @ toward) else e
    n = np.linalg.norm(pick)
    return np.zeros(3) if n == 0 or pick @ toward == 0 else np.sign(pick @ toward) * pick / n


def main_walk(it, source, named):
    """ItemHoldInfo.MainSteps at game size on `source`: the main line's u and each hand's guarded range (R the right
    hold, L the mirrored left hold), on the fitted hold `it`. `named` walks the named entry; else the seeded walk
    (LineSeed.StickAxis) with its seat and fallback order. Every point read is logged in it.queries."""
    e = surfaces.GRIP_ALONG[it.name]
    gap = lambda p: it.gap(np.asarray(p, float), source)
    log = lambda p: it.queries.append(np.asarray(p, float)) or gap(p)
    fistR, gripR, arm = it.fistR, it.gripR, it.armR
    limit = runtime.limit_of(it.depth_at(runtime.forearm_points(it.gameR, it.toward_elbow(it.gameRotR)), it.gameR, 1.0, source))
    size = it.hi - it.lo
    if named:
        u = np.asarray(e[2], float) / np.linalg.norm(e[2])
    else:
        gap0 = log(fistR)[0]
        if np.isinf(gap0):
            return None
        toward = far_end(it.lo.copy(), it.hi.copy(), gripR) - gripR
        seat = lambda d: line_extent(lambda t: line_fist_ok(log(fistR + t * d)[0], gap0))
        seed = surfaces.stick_axis(size)
        lo1 = hi1 = 0.0
        if seed.any():
            lo1, hi1 = seat(seed)
        if hi1 - lo1 < LINE_MIN:
            seatAt, tip = gap(fistR)[1], gap(gripR + toward)[1]
            along = tip - seatAt
            for d in (along / np.linalg.norm(along) if along @ along > 1e-6 else np.zeros(3), toward / np.linalg.norm(toward),
                      surfaces.stick_axis(size), box_diagonal(size, toward)):
                if not d.any():
                    continue
                lo, hi = seat(d)
                if hi - lo > hi1 - lo1:
                    seed, lo1, hi1 = d, lo, hi
                if hi1 - lo1 >= LINE_MIN:
                    break
        if not seed.any():
            return None
        a, b = gap(fistR + lo1 * seed)[1], gap(fistR + hi1 * seed)[1]
        d = b - a
        u = d / np.linalg.norm(d) if np.linalg.norm(d) >= LINE_MIN else seed
        if u @ toward < 0:
            u = -u

    def extent(fist, pivot, mirrored):
        g0 = log(fist)[0]
        A = it.mirror.reflect(arm) + it.shift if mirrored else arm
        depth = lambda t: it.depth_at(A + t * u, pivot + t * u, 1.0, source, log=True)
        lim = max(limit, depth(0.0)) if not np.isnan(depth(0.0)) else limit
        seg = named_range(e, fist) if named else None

        def ok(t):
            if named:
                if t < seg[0] - NAMED_SLACK or t > seg[1] + NAMED_SLACK:
                    return False
            elif not line_fist_ok(log(fist + t * u)[0], g0):
                return False
            return not depth(t) > lim

        lo, hi = line_extent(ok)
        return (0.0, 0.0) if hi - lo < LINE_MIN else (lo, hi)

    R = extent(fistR, gripR, False)
    L = extent(it.mirror.reflect(fistR) + it.shift, it.mirror.reflect(gripR) + it.shift, True)
    return u, R, L


def walk_points(it, walk):
    """The hold slid along its walked range (each hand), drawn about its grip: the points a chosen grip reads."""
    if walk is None:
        return np.zeros((0, 3))
    u, R, L = walk
    pts = []
    for (lo, hi), hp in ((R, it.hold_points()), (L, it.hold_points(it.mirror, it.shift))):
        for t in np.arange(lo, hi + 1e-9, LINE_STEP):
            p = hp["grip"] + t * u
            for q in np.vstack([hp["fist"], hp["grip"], hp["arm"]]) + t * u:
                pts.append(p + (q - p) / it.s)
    return np.array(pts).reshape(-1, 3)


def line_found(it, walk, e):
    """Plan step 4.8: the seeded walk found the named line in both hands, or why not."""
    if walk is None:
        return "no line"
    u, R, L = walk
    U = np.asarray(e[2], float) / np.linalg.norm(e[2])
    why = []
    ang = np.degrees(np.arccos(min(1.0, abs(float(u @ U)))))
    if ang > LINE_FOUND_DEG:
        why.append(f"u {ang:.1f} deg off U")
    low = np.asarray(e[1], float)
    for hand, (lo, hi), fist in (("R", R, it.fistR), ("L", L, it.mirror.reflect(it.fistR) + it.shift)):
        nlo, nhi = named_range(e, fist)
        a, b = ((fist + lo * u) - low) @ U, ((fist + hi * u) - low) @ U
        if min(a, b) < -LINE_FOUND_SLACK or max(a, b) > e[3] + LINE_FOUND_SLACK:
            why.append(f"{hand} runs {min(a, b):.3f} to {max(a, b):.3f} off the segment 0 to {e[3]:.3f}")
        if hi - lo < LINE_FOUND_SHARE * (nhi - nlo):
            why.append(f"{hand} spans {hi - lo:.3f} of {nhi - nlo:.3f}")
    return "; ".join(why) or None


def one(name):
    row = {"name": name}
    try:
        js = json.load(open(os.path.join(ITEMS, name.replace("/", "_") + ".json"), encoding="utf-8"))
    except FileNotFoundError:
        return dict(row, action="not extracted"), None
    entry, anchors = entry_of(name)
    row["entry"] = entry
    pack, book = bool(js.get("pack")), name in surfaces.BOOKS or name.startswith("Guidebook")
    row["kind"] = "pack" if pack else "book" if book else "item"
    row["listed"] = name in runtime.NAMED
    if "Hand_R" not in js["grips"]:
        return dict(row, action="no Hand_R"), None
    if name in NO_SOLID:
        return dict(row, action=NO_SOLID[name]), None
    c = hold(name, "colliders")
    it = c["it"]
    if it.mesh is None:
        return dict(row, action="no fitted part"), None
    t = hold(name, "table") if entry == "yes" else c
    notes, actions = [], []
    allowance_t = None
    if entry == "yes" and name in runtime.MOVES and runtime.MOVES[name][1] > 0:
        # The allowance makes up for a hull that reads deeper than the mesh: the table hold without it, at the drawn
        # size and at game size (vr.504 fails a move the guard drops there too). When it stands, it is this row's
        # table hold: the entry is then valid only together with the allowance's removal.
        allowance_t = hold(name, "table", allowance=0.0)
        game = hold(name, "table", scale=1.0, allowance=0.0)
        a_new = [k for k in allowance_t["clauses"] if k not in c["clauses"]]
        a_bad = worse(allowance_t["excess"], c["excess"])
        dropped = [x for x, h in (("drawn", allowance_t), ("game size", game)) if h["info"].get("move_dropped")]
        notes.append(f"without the allowance: dropped {dropped or 'nowhere'}, tilt {allowance_t['info']['tilt']} (game size {game['info']['tilt']}), "
                     f"plane {allowance_t['info']['kind']}, new vr.504 {a_new or 'none'}, mesh worse than today {a_bad or 'none'}")
        if not a_new and not a_bad and not dropped:
            t = allowance_t
            notes.append("row shows the hold without the allowance (ALLOWANCE REMOVE: valid only with U5's removal)")
        for h in (game,):
            h["it"].__dict__.pop("shift_across", None)
            h["it"].__dict__.pop("depth_across", None)
    f3 = lambda v: "" if v is None or (isinstance(v, float) and np.isnan(v)) else f"{v:.3f}"
    for tag, h in (("c", c), ("t", t)):
        row[f"plane_{tag}"] = f"{h['info']['kind']} {h['mirror']}"
        row[f"planes_out_{tag}"] = h["info"]["planes_out"]
        for hand in ("R", "L"):
            for k in ("fist", "wrist", "depth", "second"):
                row[f"{tag}_{hand}_{k}"] = f3(h[hand][k])
                row[f"{tag}_{hand}_mesh_{k}"] = f3(h[hand + "m"][k])
        row[f"vr504_{tag}"] = "; ".join(h["clauses"].values())
        row[f"mesh_fails_{tag}"] = "; ".join(f"{k} +{v:.3f}" for k, v in h["excess"].items() if v > 0)
    extra = None
    if entry != "yes":
        row["action"] = ("colliders, far end on the table (far end only)" if entry == "far end only" else
                         "colliders (" + ("fingerprint only" if entry == "fingerprint only" else "no entry") + ")") + ": unchanged"
        for k in ("shift_across", "depth_across"):
            c["it"].__dict__.pop(k, None)
        return row, {"c": c, "t": t}
    # 1. Near-region coverage and pockets: every point the table was asked for by either hold, and the walk range.
    walks = {}
    if name in surfaces.GRIP_ALONG:
        e = surfaces.GRIP_ALONG[name]
        walks["now"] = main_walk(t["it"], "table", e[0] == "named")
        if e[0] == "named":
            walks["seeded"] = main_walk(t["it"], "table", False)
            why = line_found(t["it"], walks["seeded"], e)
            nw = walks["now"]
            row["named_line"] = (("REMOVE" if why is None else "KEEP: " + why)
                                 + f" | named R {nw[1][0]:.2f} to {nw[1][1]:.2f} L {nw[2][0]:.2f} to {nw[2][1]:.2f}"
                                 + ("" if walks["seeded"] is None else
                                    f"; seeded u {np.round(walks['seeded'][0], 3)} R {walks['seeded'][1][0]:.2f} to {walks['seeded'][1][1]:.2f}"
                                    f" L {walks['seeded'][2][0]:.2f} to {walks['seeded'][2][1]:.2f}"))
    Q = np.array(t["it"].queries + c["it"].queries)
    for w_ in walks.values():
        W = walk_points(t["it"], w_)
        Q = np.vstack([Q, W]) if len(W) else Q
    dn = np.min(np.linalg.norm(Q[:, None, :] - anchors[None, :, :], axis=2), axis=1)
    outside = Q[dn > NEAR]
    row["outside_near"] = len(outside)
    if len(outside):
        extra = sorted({tuple(np.round(p, 2)) for p in outside})
    tq = np.array(t["it"].queries)
    inside = t["it"].mesh.inside(tq)
    pocket = []
    if inside.any():
        g = np.array([t["it"].gap(q, "table")[0] for q in tq[inside]])
        pocket = tq[inside][g > POCKET]
    row["in_pocket"] = len(pocket)
    if len(pocket):
        diff = max(abs(t[h]["depth"] - t[h + "m"]["depth"]) for h in ("R", "L"))
        notes.append(f"{len(pocket)} hold points in a pocket, forearm table-mesh {diff:.3f}")
        if diff > MIRROR_DEPTH:
            actions.append(f"EXCLUDE: forearm reads {diff:.3f} m off the mesh at an interior pocket")
    # 2. Both hands against vr.504's gap clauses and the mesh.
    new_fail = [k for k in t["clauses"] if k not in c["clauses"]]
    bad = worse(t["excess"], c["excess"])
    changed = not c["mirror"].same(t["mirror"])
    row["plane_changed"] = changed
    row["new_vr504"] = "; ".join(t["clauses"][k] for k in new_fail)
    row["mesh_worse"] = "; ".join(f"{k} {c['excess'].get(k, float('nan')):+.3f} -> {t['excess'][k]:+.3f}" for k in bad)
    # vr.504 also runs at x1, where the knights failed in game while x0.75 passed (#254): the same clauses at game size,
    # on the plane decided at x0.75.
    c1 = hold(name, "colliders", scale=1.0)
    t1 = hold(name, "table", scale=1.0, **({"allowance": 0.0} if t is allowance_t else {}))
    new1 = [k for k in t1["clauses"] if k not in c1["clauses"]]
    bad1 = worse(t1["excess"], c1["excess"])
    row["x1"] = "; ".join([t1["clauses"][k] for k in new1] + [f"mesh {k} {c1['excess'].get(k, float('nan')):+.3f} -> {t1['excess'][k]:+.3f}" for k in bad1]) or "ok"
    if row["kind"] == "item" and (new1 or bad1):
        actions.append(f"EXCLUDE: reads worse on the table at x1 ({row['x1']})")
    for h in (c1, t1):
        h["it"].__dict__.pop("shift_across", None)
        h["it"].__dict__.pop("depth_across", None)
    if name == "Compass":
        # vr.501's item-gap clause stays on the colliders: the table-fit fist against the game's own grip gap.
        v = []
        for hand in ("R", "L"):
            hp = t["it"].hold_points(None if hand == "R" else t["mirror"], None if hand == "R" else t["shift"])
            fist = t["it"].drawn_gap(hp["fist"], hp["grip"], source="colliders")
            lim = max(runtime.MAX_ITEM_GAP, t["it"].drawn_gap(hp["grip"], hp["grip"], source="colliders"))
            v.append(f"{hand} {fist:.3f}/{lim:.3f}" + ("" if fist <= lim else " FAIL"))
        row["vr501_t"] = "; ".join(v)
        if any("FAIL" in x for x in v):
            actions.append("EXCLUDE: vr.501's collider clause fails on the table-fit hold")
    if changed and row["kind"] == "item" and not row["listed"]:
        # A plane change no gap reads: a turned far end or middle (vr.244) or a look less like the right hold.
        it_t = t["it"]
        end = far_end_spheres(it_t.sph, it_t.lo, it_t.hi, it_t.gripR)
        fc, ft = flips(c["it"], c["mirror"], c["shift"], end), flips(it_t, t["mirror"], t["shift"], end)
        lc, lt = look(it_t, c["mirror"], c["shift"]), look(it_t, t["mirror"], t["shift"])
        row["look_c"], row["look_t"] = f"{lc:.3f}", f"{lt:.3f}"
        bad = bad + [f"vr.244 flips its {x}" for x in ft if x not in fc]
        if lt > lc + LOOK_SLACK:
            bad.append(f"look p90 {lc:.3f} -> {lt:.3f}")
    if row["kind"] == "item" and not row["listed"]:
        if changed and (bad or new_fail):
            if c["info"]["planes_out"]:
                actions.append(f"EXCLUDE: the plane moves {c['info']['kind']} -> {t['info']['kind']} and reads worse ({', '.join(bad + new_fail)}); PlanesOut today, no PIN")
            else:
                p = hold(name, "table", named=c["mirror"])
                p_bad = worse(p["excess"], c["excess"])
                p_new = [k for k in p["clauses"] if k not in c["clauses"]]
                if p["info"]["named_problem"] is None and not p_bad and not p_new:
                    actions.append(f"PIN {c['info']['kind']} {c['mirror']}: the table's {t['info']['kind']} reads worse ({', '.join(bad + new_fail)})")
                else:
                    why = p["info"]["named_problem"] or ", ".join(p_bad + p_new)
                    actions.append(f"EXCLUDE: the plane moves {c['info']['kind']} -> {t['info']['kind']} and reads worse ({', '.join(bad + new_fail)}); a PIN fails ({why})")
        elif bad or new_fail:
            actions.append(f"EXCLUDE: reads worse on the table ({', '.join(bad + new_fail)})")
    elif row["kind"] == "item" and (bad or new_fail):
        # A listed plane does not move: a clause that passes today and fails on the table is a reading failure.
        actions.append(f"EXCLUDE: reads worse on the table ({', '.join(bad + new_fail)})")
    for h in (c, t, allowance_t):
        if h is not None:  # the fit's closures do not pickle across the pool; main refits where it needs them
            h["it"].__dict__.pop("shift_across", None)
            h["it"].__dict__.pop("depth_across", None)
    row["action"] = "; ".join(actions) or ("table" if row["kind"] == "item" else f"table ({row['kind']}: no plane decision)")
    row["note"] = "; ".join(notes)
    return row, {"c": c, "t": t, "a": allowance_t, "extra": extra}


def look(it, mirror, shift):
    """item-left-holds.md's look: the left-held item flipped back into the right hand's frame, S(q - shift), against the
    right-held item; the 90th percentile of the nearest-surface distance over 1500 samples. A knight's head turned
    round reads here, not in any gap."""
    rng = np.random.default_rng(5)
    surf, pts = it.mesh.sample(4000, rng), it.mesh.sample(1500, rng)
    d, _ = nn_dist(mirror.reflect(pts - shift), surf)
    return float(np.quantile(d, 0.9))


def listed_decision(name, res):
    """Step 4: the unlisted rule on the table against the listed plane: UNLIST or KEEP."""
    t = res["t"]
    u = hold(name, "table", unlisted=True)
    it = u["it"]
    sph = it.sph
    end = far_end_spheres(sph, it.lo, it.hi, it.gripR)
    why = []
    if u["info"]["planes_out"]:
        why.append("PlanesOut")
    if u["clauses"]:
        why.append("vr.504 " + "; ".join(u["clauses"].values()))
    fl = flips(it, u["mirror"], u["shift"], end)
    if fl:
        why.append("vr.244 flips its " + " and ".join(fl))
    if not facing_ok(it, u["mirror"]):
        why.append(f"shows another side (front cos {u['mirror'].front_cos(it.front / np.linalg.norm(it.front)):.2f})")
    if u["info"]["kind"] in TURNED.get(name, ()):
        why.append(f"{u['info']['kind']} is the plane its listing replaced (#254: it turns the muzzle round)")
    lu, lt = look(it, u["mirror"], u["shift"]), look(it, t["mirror"], t["shift"])
    if lu > lt + LOOK_SLACK:
        why.append(f"looks less like the right hold (look p90 {lu:.3f} against the listed {lt:.3f})")
    match = (abs(u["L"]["fist"] - t["L"]["fist"]) <= MIRROR_GAP and u["L"]["depth"] - t["L"]["depth"] <= MIRROR_DEPTH
             and abs(u["L"]["wrist"] - t["L"]["wrist"]) <= MIRROR_DEPTH)
    mesh_bad = worse(u["excess"], t["excess"])
    if not match and mesh_bad:
        why.append("reads worse on the mesh: " + ", ".join(mesh_bad))
    summary = (f"unlisted {u['info']['kind']} {u['mirror']}: L fist {u['L']['fist']:.3f} wrist {u['L']['wrist']:.3f} depth {u['L']['depth']:.3f}"
               f" (listed {t['L']['fist']:.3f} {t['L']['wrist']:.3f} {t['L']['depth']:.3f}); mesh L fist {u['Lm']['fist']:.3f} wrist {u['Lm']['wrist']:.3f}"
               f" depth {u['Lm']['depth']:.3f} (listed {t['Lm']['fist']:.3f} {t['Lm']['wrist']:.3f} {t['Lm']['depth']:.3f})")
    return ("KEEP: " + "; ".join(why) if why else "UNLIST"), summary, u


def main(names):
    rows = list(csv.DictReader(open(surfaces.NAMES_CSV, encoding="utf-8")))
    seen = []
    for r in rows:
        if r["name"] not in seen and (not names or r["name"] in names):
            seen.append(r["name"])
    with Pool() as pool:
        results = pool.map(one, seen, chunksize=1)
    by = {r[0]["name"]: r for r in results}
    out = []

    def say(line):
        print(line, flush=True)
        out.append(line)

    excluded = {r["name"]: r["action"] for r, _ in results if r.get("action", "").startswith("EXCLUDE") or "EXCLUDE" in r.get("action", "")}
    extra = {r["name"]: res["extra"] for r, res in results if res and res.get("extra")}
    say(f"items {len(results)}, with a full entry {sum(r.get('entry') == 'yes' for r, _ in results)}")
    say("outside the near region (EXTRA_ANCHORS): " + ("; ".join(f"{n} {len(p)}" for n, p in extra.items()) or "none"))
    say("pockets: " + ("; ".join(f"{r['name']} {r['in_pocket']} ({r.get('note', '')})" for r, _ in results if r.get("in_pocket")) or "none"))
    for r, _ in results:
        if r.get("entry") == "yes" and r["action"] != "table" and not r["action"].startswith("table ("):
            say(f"  {r['name']}: {r['action']}")
    for r, _ in results:
        if r.get("note") and r.get("entry") == "yes":
            say(f"  note {r['name']}: {r['note']}")

    for r, _ in results:
        if r.get("vr501_t"):
            say(f"vr.501 {r['name']} (collider clause, table-fit hold): {r['vr501_t']}")
    # Packs and books hold on their strap and BookPoint models, which this script does not port: assert none has a full
    # entry, so they read their colliders either way.
    with_entry = [r["name"] for r, _ in results if r.get("kind") in ("pack", "book") and r.get("entry") == "yes"]
    say("packs and books with a full entry (their strap and BookPoint holds are not modelled here): " + (", ".join(with_entry) or "none"))
    if with_entry:
        sys.exit("surface_check.py: a pack or book has a full entry; port its strap or BookPoint hold to runtime.py before judging it")
    # 4. Listed planes.
    say("listed planes:")
    final = {}
    for n in runtime.NAMED:
        if n not in by or by[n][1] is None:
            continue
        r, res = by[n]
        if r.get("entry") != "yes" or n in excluded:
            dec = f"KEEP: {'excluded' if n in excluded else r.get('entry', 'no') + ' entry'} (colliders)"
            r["unlist"] = dec
            final[n] = (res["c"], dec)
            say(f"  {n}: {dec}")
            continue
        dec, summary, u = listed_decision(n, res)
        r["unlist"] = dec
        r["unlist_readings"] = summary
        final[n] = (u if dec == "UNLIST" else res["t"], dec)
        say(f"  {n}: {dec} | {summary}")

    # 5. Knights' KnownLeft, on the final plane.
    say("KnownLeft:")
    for n in KNIGHTS:
        if n not in final:
            continue
        h, dec = final[n]
        d = h["L"]["depth"] - h["R"]["depth"]
        ok = d <= MIRROR_DEPTH and abs(h["L"]["fist"] - h["R"]["fist"]) <= MIRROR_GAP and abs(h["L"]["wrist"] - h["R"]["wrist"]) <= MIRROR_DEPTH
        src = "table" if by[n][0].get("entry") == "yes" and n not in excluded else "colliders"
        v = f"{'REMOVE' if ok else 'KEEP'} ({src}, {dec.split(':')[0]}): L-R forearm {d:+.3f}, fist L {h['L']['fist']:.3f} R {h['R']['fist']:.3f}, wrist L {h['L']['wrist']:.3f} R {h['R']['wrist']:.3f}"
        by[n][0]["knownleft"] = v
        say(f"  {n}: {v}")

    # 6. BalloonBunch's allowance.
    if "BalloonBunch" in by and by["BalloonBunch"][1]:
        r, res = by["BalloonBunch"]
        a = res.get("a")
        if a is None or r.get("entry") != "yes" or "BalloonBunch" in excluded:
            v = "KEEP (no table hold)"
        else:
            it, info = a["it"], a["info"]
            dR = it.depth_at(it.armR, it.gripR)
            lim = info["limit"]
            ok = not info.get("move_dropped") and dR <= lim and info["col_depth_left"] <= lim
            v = (f"{'REMOVE' if ok else 'KEEP'}: no allowance on the table, moved {not info.get('move_dropped', False)}, tilt {info['tilt']} deg,"
                 f" R forearm {dR:.3f} L {info['col_depth_left']:.3f} against the limit {lim:.3f}; mesh R {a['Rm']['depth']:.3f} L {a['Lm']['depth']:.3f}")
        r["allowance"] = v
        say(f"BalloonBunch allowance: {v}")

    # 7. Box chess pieces: the left fist off the drawn figure against the right's.
    say("box chess pieces (mesh fist L against R, on the source each reads):")
    for n in CHESS_BOX:
        if n not in by or by[n][1] is None:
            continue
        r, res = by[n]
        h = final[n][0] if n in final else (res["t"] if r.get("entry") == "yes" and n not in excluded else res["c"])
        d = h["Lm"]["fist"] - h["Rm"]["fist"]
        v = f"{'within' if abs(d) <= MIRROR_GAP else 'OUT'} MirrorGap: L {h['Lm']['fist']:.3f} R {h['Rm']['fist']:.3f} ({'table' if h is not res['c'] else 'colliders'})"
        r["chess"] = v
        say(f"  {n}: {v}")

    # 8. Named lines.
    say("named lines:")
    for n in NAMED_LINES:
        if n not in by:
            continue
        r = by[n][0]
        v = r.get("named_line") or "KEEP: no entry, the walk reads the colliders"
        r["named_line"] = v
        say(f"  {n}: {v}")

    # 9. The Parasol, far ends, half turns, kept mesh planes.
    say("Parasol (#263):")
    for n in ("Parasol", "Parasol_Roots Variant"):
        if n not in by or by[n][1] is None:
            continue
        r, res = by[n]
        src = "table" if r.get("entry") == "yes" else "colliders"
        it = runtime.load(n, src)
        m, sh, info = it.fit(named=PARASOL_263)
        sph = it.sph if src == "table" or it.far_only else None
        end_rt = far_end_spheres(sph, it.lo, it.hi, it.gripR)
        rt = dict(turns=runtime.turns_end(PARASOL_263, it.gripR, end_rt), deep=info["col_depth_left"] > info["limit"],
                  flips=flips(it, m, sh, end_rt))
        # The same with the dumped spheres the gate left out: what an entry would give.
        dp = os.path.join(DATA, "surfaces", n + ".npz")
        end_d = far_end_spheres(np.load(dp)["spheres"] if os.path.exists(dp) else None, it.lo, it.hi, it.gripR)
        hyp = dict(turns=runtime.turns_end(PARASOL_263, it.gripR, end_d), flips=flips(it, m, sh, end_d))
        un = hold(n, src, unlisted=True)  # once listed, res["c"] is the named fit, not the rule
        un_ok = not un["clauses"] and not flips(un["it"], un["mirror"], un["shift"], end_rt)
        add = not un_ok and not rt["turns"] and not rt["deep"] and not rt["flips"]
        # Listed after the in-game vr.244 (#263): its sideways read of the plain mirror's tip crosses the hand, which
        # flips() (grip-frame signs) does not see.
        verdict = "LISTED" if n in runtime.NAMED else "ADD" if add else "STAYS UNLISTED"
        v = (f"{verdict} ({src}): unlisted rule {un['info']['kind']} vr.504 {list(un['clauses'].values()) or 'ok'};"
             f" #263 plane far end {np.round(end_rt, 3)} turns {rt['turns']} deep {rt['deep']} ({info['col_depth_left']:.3f}/{info['limit']:.3f}) flips {rt['flips'] or 'none'};"
             f" with the gate-failed spheres the far end would be {np.round(end_d, 3)}, turns {hyp['turns']}, flips {hyp['flips'] or 'none'}")
        r["parasol"] = v
        say(f"  {n}: {v}")

    say("far ends (vr.244 on the final plane, box face against the table's far point):")
    added = []
    for n, (r, res) in by.items():
        if res is None or r.get("entry") not in ("yes", "far end only") or n in excluded:
            continue
        h = final[n][0] if n in final else res["t"]
        it = h["it"]
        if not it.long_axis:
            continue
        box = flips(it, h["mirror"], h["shift"], far_end(it.lo.copy(), it.hi.copy(), it.gripR))
        tab = flips(it, h["mirror"], h["shift"], far_end_spheres(it.sph, it.lo, it.hi, it.gripR))
        r["far_end"] = f"box {box or 'ok'}, table {tab or 'ok'}"
        if [x for x in tab if x not in box]:
            added.append(n)
    say("  flips the table's far end adds: " + (", ".join(added) or "none"))

    say("half turns (the planes vr.244 catches on the box far end, still caught on the table's):")
    for n in ("Flag_Plantable_Checkpoint", "FireWood"):
        if n not in by or by[n][1] is None:
            continue
        r, res = by[n]
        if r.get("entry") not in ("yes", "far end only"):
            v = "no entry: unchanged"
        else:
            it = runtime.load(n, "table" if r.get("entry") == "yes" else "colliders")
            it.fit()
            lost = []
            for k in ("Origin", "CentreX", "CentreZ"):
                pl = runtime.axis_plane(k, it.centre)
                sh = it.shift_across(pl)
                b = flips(it, pl, sh, far_end(it.lo.copy(), it.hi.copy(), it.gripR))
                tb = flips(it, pl, sh, far_end_spheres(it.sph, it.lo, it.hi, it.gripR))
                if "far end" in b and "far end" not in tb:
                    lost.append(k)
            v = "still caught" if not lost else "LOST on " + ", ".join(lost)
        r["half_turn"] = v
        say(f"  {n}: {v}")

    say("kept mesh planes on the table:")
    for n in MESH_PLANES:
        if n in final:
            h, dec = final[n]
            v = f"{dec.split(':')[0]}: vr.504 {list(h['clauses'].values()) or 'ok'}"
            by[n][0]["mesh_plane"] = v
            say(f"  {n}: {v}")

    cols = ["name", "entry", "kind", "listed", "plane_c", "planes_out_c", "plane_t", "planes_out_t", "plane_changed"]
    cols += [f"{t}_{h}_{m}{k}" for t in ("c", "t") for h in ("R", "L") for m in ("", "mesh_") for k in ("fist", "wrist", "depth", "second")]
    cols += ["vr504_c", "vr504_t", "new_vr504", "mesh_fails_c", "mesh_fails_t", "mesh_worse", "x1", "outside_near", "in_pocket",
             "vr501_t", "look_c", "look_t", "action", "unlist", "unlist_readings", "knownleft", "allowance", "chess", "named_line", "parasol",
             "far_end", "half_turn", "mesh_plane", "note"]
    buf = io.StringIO()
    w = csv.DictWriter(buf, cols, lineterminator="\n", extrasaction="ignore")
    w.writeheader()
    for n in seen:
        w.writerow({k: by[n][0].get(k, "") for k in cols})
    if not names:
        surfaces.write_atomic(OUT, buf.getvalue(), "w")
    if extra:
        say("EXTRA_ANCHORS to add:")
        for n, p in extra.items():
            say(f"  {n!r}: {[list(map(float, q)) for q in p]},")


if __name__ == "__main__":
    main(sys.argv[1:])
