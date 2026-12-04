"""Offline copy of ItemHoldInfo.MeasureFit's left-hold fit, and readings of a hold on any gap source.
Constants and rules mirror src/PeakXR.Core/LeftHold.cs, HoldGuard.cs, GripFit.cs, GripMove.cs, ItemMirror.cs,
HoldSweep.cs and src/PeakXR/Avatar/ItemHoldInfo.cs (MeasureFit, MovedRotation, MoveShift, CloseIn) at 9681e3e5,
plus batch 7's clear limit (LeftHold.ClearLimit, #254): a left hold clears to the lower of the guard limit and the
right hold's depth plus FOREARM_MATCH, and the Passport's GripMove entry (#286).

A gap source is what Gap reads: "colliders" (the prefab's active colliders, today's runtime), "table" (the
drawn-surface spheres from surfaces.py --dump, the runtime on #261; an item without a full entry reads its colliders,
as the runtime does) or "mesh" (the drawn mesh of the item's fitted parts at the held pose: the judge, readings only)."""
import json, csv, os
import numpy as np
from geom import Mesh, Colliders
from paths import DATA

F_BONE = np.array([-0.457, 0.889, 0.041]); F_BONE /= np.linalg.norm(F_BONE)
# The left rig is the right one mirrored in the bone's own x (GripMove.MirrorAcross's fixed M_x).
F_BONE_L = F_BONE * np.array([-1.0, 1.0, 1.0])
WRIST_BACK = 0.07
FOREARM_LEN, FOREARM_R, FOREARM_SHARE, FOREARM_N = 0.211, 0.10, 0.8, 9
JUDGE_MAX_DEPTH, DEPTH_SLACK = 0.02, 0.01
TOL, NEAR_TOL, MARGIN = 0.01, 0.02, 0.02
LONG_RATIO, FRONT_ASYM = 1.15, 0.06
CLEAR_MAX, CLEAR_STEP, CLEAR_GAP = 0.08, 0.005, 0.02
FOREARM_MATCH = 0.015  # LeftHold.ForearmMatch
CLOSE_IN_GAP, CLOSE_IN_EXCESS, WRIST_CLEAR, FOREARM_GRACE = 0.03, 0.02, 0.005, 0.005
DECIDE_SCALE = 0.75  # LeftPlaneCache.DecideScale: the plane is chosen at this drawn size and kept at every size
CLOSE_IN = {"ScoutsHonor", "ScoutmasterSoul", "Stone", "ClimbingChalk", "C_Pawn B", "C_Pawn W", "C_Pawn_m Variant", "C_Knight", "ScoutCookies_Vanilla"}

# vr.504's judge (Core HoldSweep, ArmPoseJudge).
MAX_ITEM_GAP, GAP_SLACK, MAX_DEPTH = 0.06, 0.02, 0.02
MIRROR_GAP, MIRROR_DEPTH, MIRROR_FACING = 0.02, 0.03, 0.5

# GripMove.cs Moves (the spools keep the game grip): fist target, allowance (none since the table, #261), second grip kind.
MOVES = {"BalloonBunch": ((0.0, -0.30, 0.04), 0.0, "Game"), "Lantern_Faerie": ((0.0, 0.50, 0.0), 0.0, "MirroredHandR"),
         "Passport": ((0.141, 0.0, 0.0), 0.0, "Game")}
TILT_STEP, TILT_MAX, MOVE_KEEP = 10, 40, 30
# The grip frame's tube (GripFrame.ThumbSide) in the right hand bone's frame (moved.py): the rig's ControllerToBone turn.
TUBE_BONE = np.array([0.030, -0.030, 0.999])

KNIGHT = ((1, 0, 0), 0.035)
KNIGHT_MESH = ((1, 0, 0), 0.018)
BERRY = ((-0.122374, 0.024541, 0.992181), 0.009)
NAMED = {
    "RitualDagger": ((0.779268, -0.061321, -0.623684), -0.035),
    "Flag_Plantable_Checkpoint": ((-0.167255, 0.207111, 0.963914), 0.020),
    "FireWood": ((0.230780, 0.049068, -0.971768), 0.037),
    "Berrynana Blue": BERRY, "Berrynana Brown": BERRY, "Berrynana Pink": BERRY, "Berrynana Yellow": BERRY,
    "Amulet_Healing": ((0.132779, 0.732654, 0.667524), 0.178),
    "MagicBean": ((0.446872, 0.110222, 0.887782), -0.002),
    "Mushroom Lace": ((0.863908, -0.012272, 0.503501), -0.003),
    "Mushroom Lace Poison": ((0.863908, -0.012272, 0.503501), -0.003),
    "C_Knight": KNIGHT, "C_Knight B": KNIGHT_MESH, "C_Knight W": KNIGHT_MESH, "C_Knight Variant": KNIGHT_MESH,
    # From the drawn mesh (ItemMirror.FromMesh).
    "Amulet_Clone": ((0.699, 0.460, 0.547), 0.156),
    "Pepper Berry": ((0.142, -0.263, 0.954), 0.013),
    "Mushroom Glow": ((-0.838, -0.086, 0.539), 0.024),
    "Shell Big": ((-0.170, 0.859, 0.482), 0.146),
    "Parasol": ((-0.056, 0.297, 0.953), 0.040),
    "Parasol_Roots Variant": ((-0.056, 0.297, 0.953), 0.040),
}


class Plane:
    def __init__(self, n, d):
        n = np.asarray(n, float)
        self.n = n / np.linalg.norm(n)
        self.d = float(d)

    @staticmethod
    def through(n, p):
        n = np.asarray(n, float) / np.linalg.norm(n)
        return Plane(n, n @ p)

    def reflect(self, p):
        p = np.asarray(p, float)
        return p - 2 * ((p @ self.n) - self.d)[..., None] * self.n if p.ndim > 1 else p - 2 * (p @ self.n - self.d) * self.n

    def front_cos(self, F):
        """Cosine between the right hold's front and the left hold's, both as the player sees them (1 - 2 (n.F)^2)."""
        return 1 - 2 * float(self.n @ F) ** 2

    def same(self, o, tol=1e-4):
        return np.abs(self.n - o.n).max() < tol and abs(self.d - o.d) < tol

    def __repr__(self):
        return f"({self.n[0]:.3f},{self.n[1]:.3f},{self.n[2]:.3f})@{self.d:.3f}"


def axis_plane(kind, centre):
    if kind == "CentreX":
        return Plane.through((1, 0, 0), centre)
    if kind == "CentreZ":
        return Plane.through((0, 0, 1), centre)
    return Plane((1, 0, 0), 0.0)


def forearm_points(wrist, toward):
    toward = toward / np.linalg.norm(toward)
    return np.array([wrist + (1 - FOREARM_SHARE * i / (FOREARM_N - 1)) * FOREARM_LEN * toward for i in range(FOREARM_N)])


def limit_of(game_depth):
    g = 0.0 if np.isnan(game_depth) else game_depth
    return max(JUDGE_MAX_DEPTH, g + JUDGE_MAX_DEPTH) - DEPTH_SLACK


def has_long_axis(size):
    a = sorted(np.abs(size), reverse=True)
    return a[0] >= LONG_RATIO * a[1]


def far_end(lo, hi, frm):
    size, end = hi - lo, (lo + hi) / 2
    if size[0] >= size[1] and size[0] >= size[2]:
        end[0] = lo[0] if frm[0] > end[0] else hi[0]
    elif size[1] >= size[2]:
        end[1] = lo[1] if frm[1] > end[1] else hi[1]
    else:
        end[2] = lo[2] if frm[2] > end[2] else hi[2]
    return end


def far_end_spheres(sph, lo, hi, frm):
    """Core DrawnSurface.FarEnd: the box's longest axis pointed away from frm, and the sphere point farthest along it;
    the box face centre without spheres."""
    if sph is None or not len(sph):
        return far_end(lo.copy(), hi.copy(), frm)
    size, mid = hi - lo, (lo + hi) / 2
    k = 0 if size[0] >= size[1] and size[0] >= size[2] else 1 if size[1] >= size[2] else 2
    a = np.zeros(3)
    a[k] = -1.0 if frm[k] > mid[k] else 1.0
    i = int(np.argmax(sph[:, :3] @ a + sph[:, 3]))
    return sph[i, :3] + sph[i, 3] * a


def turns_end(plane, grip, end):
    return float((plane.reflect(end) - grip) @ (end - grip)) <= 0


def probes(lo, hi):
    c, h = (lo + hi) / 2, (hi - lo) * 0.6
    return np.array([c + h * np.array([a, b, cc]) for a in (-1, 0, 1) for b in (-1, 0, 1) for cc in (-1, 0, 1) if (a, b, cc) != (0, 0, 0)])


def choose(rightGap, plainGap, aO, aX, aZ, keepFwd, oT, xT, zT, lim, dO, dX, dZ):
    gt = lambda a, b: (not np.isnan(a)) and (not np.isnan(b)) and a > b
    o = (not oT) or aO <= MARGIN
    x = (not xT) or aX <= MARGIN
    z = (not keepFwd) and ((not zT) or aZ <= MARGIN)
    oi, xi, zi = o and not gt(dO, lim), x and not gt(dX, lim), z and not gt(dZ, lim)
    out = not (oi or xi or zi) and (o or x or z or gt(dO, lim))
    if out:
        plane, least = "Origin", (dO if o else np.inf)
        if x and dX < least:
            plane, least = "CentreX", dX
        if z and dZ < least:
            plane = "CentreZ"
        return plane, True
    o, x, z = oi, xi, zi
    if o and rightGap - NEAR_TOL <= plainGap <= rightGap + TOL:
        return "Origin", False
    ties = plainGap >= rightGap - NEAR_TOL
    best = np.inf
    if o: best = aO
    if x: best = min(best, aX)
    if z: best = min(best, aZ)
    if o and (aO <= best + MARGIN if ties else aO <= best):
        return "Origin", False
    if x and aX <= best + MARGIN:
        return "CentreX", False
    return ("CentreZ" if z else "Origin"), False


def close_in_shift(fist_gap, allowed):
    """GripFit.CloseInShift: an 8-step scan from 0, then 6 bisections after the first refused step."""
    if not fist_gap > CLOSE_IN_GAP + CLOSE_IN_EXCESS:
        return 0.0
    mx, lo = fist_gap - CLOSE_IN_GAP, 0.0
    for i in range(1, 9):
        s = mx * i / 8
        if not allowed(s):
            hi = s
            for _ in range(6):
                mid = (lo + hi) / 2
                lo, hi = (mid, hi) if allowed(mid) else (lo, mid)
            return lo
        lo = s
    return lo


def axis_angle(ax, ang):
    ax = np.asarray(ax, float) / np.linalg.norm(ax)
    K = np.array([[0, -ax[2], ax[1]], [ax[2], 0, -ax[0]], [-ax[1], ax[0], 0]])
    return np.eye(3) + np.sin(ang) * K + (1 - np.cos(ang)) * K @ K


def from_to(a, b):
    a, b = a / np.linalg.norm(a), b / np.linalg.norm(b)
    v, c = np.cross(a, b), a @ b
    if c < -0.999999:
        p = np.cross(a, [1, 0, 0]) if abs(a[0]) < 0.9 else np.cross(a, [0, 1, 0])
        p /= np.linalg.norm(p)
        return 2 * np.outer(p, p) - np.eye(3)
    K = np.array([[0, -v[2], v[1]], [v[2], 0, -v[0]], [-v[1], v[0], 0]])
    return np.eye(3) + K + K @ K / (1 + c)


def grip_in_bone():
    """The grip frame's axes (columns) in the right hand bone's frame: forearm +Y, thumb side (tube) +Z."""
    y = -F_BONE
    z = TUBE_BONE - (TUBE_BONE @ y) * y; z /= np.linalg.norm(z)
    return np.c_[np.cross(y, z), y, z]


def surface_table(name):
    """(item-frame spheres, entry kind) the runtime reads for the item (surfaces.py --dump): a full entry's ("yes") or a
    far-end-only one's ("far end only"); (None, None) otherwise."""
    path = os.path.join(DATA, "surfaces", name.replace("/", "_") + ".npz")
    if not os.path.exists(path):
        return None, None
    z = np.load(path)
    entry = str(z["entry"])
    return (z["spheres"], entry) if entry in ("yes", "far end only") and len(z["spheres"]) else (None, None)


def fitted_mesh(data, name, js):
    """The drawn mesh of the item's fitted parts at the held pose (surfaces.classify), or None."""
    from surfaces import classify  # noqa: PLC0415 (surfaces imports geom and paths only)
    z = np.load(f"{data}/{name}.npz")
    if "parts_all" not in js:
        return Mesh(z["V"], z["T"]) if len(z["T"]) else None
    V, T, n = [], [], 0
    for i, r in enumerate(classify(js, name)):
        if r["kind"] == "fitted" and f"pa{i}_V" in z:
            V.append(z[f"pa{i}_V"]); T.append(z[f"pa{i}_T"] + n); n += len(z[f"pa{i}_V"])
    return Mesh(np.vstack(V), np.vstack(T)) if T and sum(len(t) for t in T) else None


class Item:
    def __init__(self, data, name, scale, front, barrel, source="colliders"):
        j = json.load(open(f"{data}/{name}.json", encoding="utf-8"))
        self.name, self.s, self.front, self.barrel = name, scale, front, barrel
        self.mesh = fitted_mesh(data, name, j)
        self.col = Colliders(j["colliders"])
        self.sph, entry = surface_table(name)
        self.far_only = entry == "far end only"  # its spheres give the far end only; gaps read the colliders
        self.source = source
        g = j["grips"]
        self.gameR, self.rotR = np.array(g["Hand_R"]["pos"]), np.array(g["Hand_R"]["rot"])
        self.rotR = self.rotR / np.linalg.norm(self.rotR, axis=0)
        self.gameRotR = self.rotR.copy()
        if "Hand_L" in g:
            self.gameL, self.gameRotL = np.array(g["Hand_L"]["pos"]), np.array(g["Hand_L"]["rot"])
            self.gameRotL = self.gameRotL / np.linalg.norm(self.gameRotL, axis=0)
        else:
            self.gameL = self.gameRotL = None
        self.lo, self.hi = np.array(j["bounds"][0]), np.array(j["bounds"][1])
        self.flags = j["flags"]
        self.queries = []  # every item-frame point a reading asked the source for (the coverage check)

    # --- the gap source ---
    def gap(self, p, source=None):
        """(gap, closest) as ItemHoldInfo.Gap reads `source` (default this item's own). The mesh gives no closest."""
        source = source or self.source
        p = np.asarray(p, float)
        if source == "table" and self.sph is not None and not self.far_only:
            d = np.linalg.norm(self.sph[:, :3] - p, axis=1) - self.sph[:, 3]
            i = int(np.argmin(d))
            if d[i] <= 0:
                return 0.0, p
            c = self.sph[i, :3]
            return float(d[i]), c + self.sph[i, 3] * (p - c) / np.linalg.norm(p - c)
        if source == "mesh":
            return float(self.mesh.gap(p)[0]), None
        return self.col.gap(p)

    def cgap(self, p):
        return self.gap(p)

    def drawn_gap(self, local, pivot, s=None, source=None, log=False):
        s = self.s if s is None else s
        q = pivot + (np.asarray(local, float) - pivot) / s
        if log:
            self.queries.append(q)
        return self.gap(q, source)[0] * s

    def drawn_cgap(self, local, pivot):
        return self.drawn_gap(local, pivot)

    def depth_at(self, pts, pivot, s=None, source=None, log=False):
        least = min(self.drawn_gap(p, pivot, s, source, log) for p in pts)
        return np.nan if np.isinf(least) else FOREARM_R - least

    def cdepth(self, pts, pivot):
        return self.depth_at(pts, pivot)

    def fist_of(self, grip, rot=None):
        return grip + (self.rotR if rot is None else rot) @ (WRIST_BACK * F_BONE)

    def fist_left_rig(self, grip, rot):
        return grip + rot @ (WRIST_BACK * F_BONE_L)

    def toward_elbow(self, rot=None):
        return (self.rotR if rot is None else rot) @ -F_BONE

    def game_depth(self, s=None):
        return self.depth_at(forearm_points(self.gameR, self.toward_elbow(self.gameRotR)), self.gameR, s)

    def close_in(self, grip=None, rot=None, s=None, cap="right", left_rig=False):
        """ItemHoldInfo.CloseIn: the grip's shift along the fist-to-nearest direction (cap "right" is
        GripFit.ForearmCap of the game depth, None is no cap)."""
        grip = self.gameR if grip is None else grip
        rot = self.gameRotR if rot is None else rot
        fist = self.fist_left_rig(grip, rot) if left_rig else self.fist_of(grip, rot)
        gap, closest = self.gap(fist)
        if np.isinf(gap) or closest is None:
            return np.zeros(3)
        d = closest - fist
        if d @ d < 1e-10:
            return np.zeros(3)
        d /= np.linalg.norm(d)
        wmin = min(self.gap(grip)[0], WRIST_CLEAR)
        if cap == "right":
            gd = self.game_depth(s)
            cap = np.nan if np.isnan(gd) else max(gd + FOREARM_GRACE, 0.0)
        te = (rot @ -F_BONE_L) if left_rig else self.toward_elbow(rot)

        def ok(m):
            g = grip + m * d
            if not self.gap(g)[0] >= wmin:
                return False
            if cap is None or np.isnan(cap):
                return True
            return not (self.depth_at(forearm_points(g, te), g, s) > cap)

        return close_in_shift(gap, ok) * d

    # --- GripMove ---
    def move_shift(self, rot):
        target = np.array(MOVES[self.name][0])
        gap, closest = self.gap(target)
        fist = target
        if not np.isinf(gap) and gap > CLOSE_IN_GAP:
            fist = closest + (target - closest) * (CLOSE_IN_GAP / gap)
        return fist - rot @ (WRIST_BACK * F_BONE) - self.gameR

    def moved_depth(self, rot, s, limit):
        grip = self.gameR + self.move_shift(rot)
        arm = forearm_points(grip, self.toward_elbow(rot))
        right = self.depth_at(arm, grip, s)
        if right > limit:
            return right
        X = Plane((1, 0, 0), 0.0)
        left = self.depth_at(X.reflect(arm), X.reflect(grip), s)
        return left if np.isnan(right) else right if np.isnan(left) else max(right, left)

    def moved_rotation(self, s, allowance):
        """ItemHoldInfo.MovedRotation: the move's tube along item +y, tilted by GripMove.ClearForearm. Returns the
        bone rotation, the tilt in degrees (None when no tilt clears)."""
        B = grip_in_bone()
        G = self.gameRotR @ B
        G = from_to(G @ [0, 0, 1.0], np.array([0, 1.0, 0])) @ G
        limit = limit_of(self.game_depth(s)) + allowance
        if not self.moved_depth(G @ B.T, s, limit) > limit:
            return G @ B.T, 0
        key = G @ [0, 0, 1.0]
        keep = np.cos(np.radians(MOVE_KEEP)) - 1e-5
        for a in range(TILT_STEP, TILT_MAX + 1, TILT_STEP):
            for i in range(4):
                ax = [1.0, 0, 0] if i < 2 else [0, 0, 1.0]
                Q = G @ axis_angle(ax, np.radians(a if i % 2 == 0 else -a))
                if (Q @ [0, 0, 1.0]) @ key < keep:
                    continue
                if not self.moved_depth(Q @ B.T, s, limit) > limit:
                    return Q @ B.T, a
        return G @ B.T, None

    # --- the fit ---
    def fit(self, unlisted=False, named=None, use_move=None, allowance=None):
        """The left hold the runtime takes: (plane, shift, info dict). `unlisted` runs the collider rule even on a
        listed item, `named` (a Plane) takes that plane as if listed, `allowance` overrides the move's."""
        info = {}
        move = MOVES.get(self.name)
        if use_move is None:
            use_move = move is not None
        allow = (move[1] if move else 0.0) if allowance is None else allowance
        s = self.s
        rotR, tilt = self.gameRotR, 0
        if use_move:
            rotR, tilt = self.moved_rotation(s, allow)
            shiftR = self.move_shift(rotR)
        elif self.name in CLOSE_IN:
            shiftR = self.close_in(s=s)
        else:
            shiftR = np.zeros(3)
        self.rotR = rotR
        gripR = self.gameR + shiftR
        self.gripR = gripR
        # The second grip (SecondBase), and its close-in on the close-in items (no cap).
        second = self.gameL is not None or (move is not None and move[2] != "Game")
        gripL = rotL = None
        if second:
            if use_move and move[2] == "MirroredHandR":
                X = Plane((1, 0, 0), 0.0)
                gripL, rotL = X.reflect(self.gameR), np.diag([-1.0, 1, 1]) @ rotR @ np.diag([-1.0, 1, 1])
            else:
                gripL, rotL = self.gameL, self.gameRotL
            if self.name in CLOSE_IN:
                gripL = gripL + self.close_in(gripL, rotL, s, cap=None, left_rig=True)
        self.gripL, self.rotL = gripL, rotL
        size = self.hi - self.lo
        longest = size.max()
        centre = (self.lo + self.hi) / 2
        fistR = self.fist_of(gripR, rotR)
        self.fistR = fistR
        rightGap = self.gap(fistR)[0]
        rightDrawn = self.drawn_gap(fistR, gripR, s)
        P = probes(self.lo, self.hi)
        pg = np.array([self.gap(p)[0] for p in P])

        def asym(pl):
            rg = np.array([self.gap(q)[0] for q in pl.reflect(P)])
            return np.abs(pg - rg).mean() / longest

        listed = named is not None or (self.name in NAMED and not unlisted)
        # ItemHoldInfo.FarEndLocal (the fit's end, ItemHoldInfo.cs:1878): the spheres of a full entry read as such or of a
        # far-end-only entry, else the box face.
        end = (far_end_spheres(self.sph, self.lo, self.hi, gripR) if self.sph is not None and (self.far_only or self.source == "table")
               else far_end(self.lo.copy(), self.hi.copy(), gripR))
        long_axis = has_long_axis(size)
        aZ = asym(axis_plane("CentreZ", centre))
        front = aZ > FRONT_ASYM or self.front is not None
        armR = forearm_points(gripR, self.toward_elbow(rotR))
        self.armR = armR
        lim = limit_of(self.game_depth(s))

        def shift_across(pl, fist=None, gap=None):
            fist = fistR if fist is None else fist
            gap = rightGap if gap is None else gap
            lf = pl.reflect(fist)
            g, cl = self.gap(lf)
            if np.isinf(g) or cl is None:
                return np.zeros(3)
            tw = cl - lf
            g = np.linalg.norm(tw)
            if g <= gap + TOL or g < 1e-6:
                return np.zeros(3)
            return tw * ((g - gap) / g)

        def depth_across(pl, sh, arm=None, grip=None, sc=None):
            arm = armR if arm is None else arm
            grip = gripR if grip is None else grip
            return self.depth_at(pl.reflect(arm) + sh, pl.reflect(grip) + sh, sc)

        planes = {k: axis_plane(k, centre) for k in ("Origin", "CentreX", "CentreZ")}
        out = False
        if not listed:
            # Decide at DecideScale: the grip as fitted at that size, that size's limit and depths.
            sc = DECIDE_SCALE
            gD, rD = gripR, rotR
            if s != sc and use_move:
                rD, _ = self.moved_rotation(sc, allow)
                gD = self.gameR + self.move_shift(rD)
            elif s != sc and self.name in CLOSE_IN:
                gD = self.gameR + self.close_in(s=sc)
            fD = self.fist_of(gD, rD)
            armD = forearm_points(gD, self.toward_elbow(rD))
            limD = limit_of(self.game_depth(sc))
            gapD = self.gap(fD)[0]
            dp = {k: depth_across(p, shift_across(p, fD, gapD), armD, gD, sc) for k, p in planes.items()}
            farD = far_end(self.lo.copy(), self.hi.copy(), gD)
            O = planes["Origin"]
            kind, out = choose(self.drawn_gap(fD, gD, sc), self.drawn_gap(O.reflect(fD), O.reflect(gD), sc),
                               asym(O), asym(planes["CentreX"]), aZ, self.barrel or front,
                               long_axis and turns_end(O, gD, farD),
                               long_axis and turns_end(planes["CentreX"], gD, farD),
                               long_axis and turns_end(planes["CentreZ"], gD, farD),
                               limD, dp["Origin"], dp["CentreX"], dp["CentreZ"])
            mirror = planes[kind]
        else:
            kind = "Named"
            mirror = named if named is not None else Plane(*NAMED[self.name])
        shift = shift_across(mirror)
        depth = depth_across(mirror, shift)
        # LeftHold.ClearLimit: a NaN on either side keeps the guard limit.
        depthR = self.depth_at(armR, gripR, s)
        clear_to = lim if np.isnan(lim) or np.isnan(depthR) else min(lim, depthR + FOREARM_MATCH)
        self.clear_to = clear_to
        cleared = None
        if depth > clear_to:
            mid = mirror.reflect(armR[FOREARM_N // 2]) + shift
            off = mid - centre
            if off @ off > 1e-8:
                away = off / np.linalg.norm(off)
                k = 1
                while k * CLEAR_STEP <= CLEAR_MAX + 1e-5:
                    v = shift + away * (k * CLEAR_STEP)
                    k += 1
                    if self.drawn_gap(mirror.reflect(fistR) + v, mirror.reflect(gripR) + v, s) > rightDrawn + CLEAR_GAP:
                        continue
                    if not depth_across(mirror, v) > clear_to:
                        cleared = v
                        break
                if cleared is not None:
                    shift, depth = cleared, depth_across(mirror, cleared)
        named_problem = None
        if listed:
            turns = long_axis and turns_end(mirror, gripR, end)
            deep = depth > lim
            if turns or deep:
                named_problem = ", ".join(x for x in ("turns its far end round" if turns else "",
                                                      f"reaches {depth:.3f} m into the forearm (limit {lim:.3f})" if deep else "") if x)
        if use_move:
            if depthR > lim + allow or depth > lim + allow:
                r = self.fit(unlisted, named, use_move=False, allowance=allowance)
                r[2]["move_dropped"] = True
                return r
        fistL = self.fist_left_rig(gripL, rotL) if second else None
        self.fistL = fistL
        second_shift = shift_across(mirror, fistL, self.gap(fistL)[0]) if second else np.zeros(3)
        info.update(kind=kind, planes_out=out, limit=lim, col_depth_left=depth, col_depth_right=self.depth_at(armR, gripR),
                    col_gap_right=rightDrawn, col_gap_left=self.drawn_gap(mirror.reflect(fistR) + shift, mirror.reflect(gripR) + shift),
                    cleared=cleared is not None, front=front, long_axis=long_axis, right_shift=shiftR,
                    turns_end=bool(long_axis and turns_end(mirror, gripR, end)), named_problem=named_problem,
                    moved=use_move, tilt=tilt, second_shift=second_shift, second=second, allowance=allow if use_move else 0.0)
        self.lim, self.rightDrawn, self.end, self.long_axis, self.centre = lim, rightDrawn, end, long_axis, centre
        self.shift_across, self.depth_across = shift_across, depth_across
        self.mirror, self.shift, self.second_shift = mirror, shift, second_shift
        return mirror, shift, info

    def clear(self, mirror, shift):
        """LeftHold.Clear for a plane whose depth passes the clear limit (LeftHold.ClearLimit), as the runtime runs it."""
        depth = self.depth_across(mirror, shift)
        if not depth > self.clear_to:
            return shift, False
        mid = mirror.reflect(self.armR[FOREARM_N // 2]) + shift
        off = mid - self.centre
        away = off / np.linalg.norm(off)
        k = 1
        while k * CLEAR_STEP <= CLEAR_MAX + 1e-5:
            v = shift + away * (k * CLEAR_STEP)
            k += 1
            if self.drawn_cgap(mirror.reflect(self.fistR) + v, mirror.reflect(self.gripR) + v) > self.rightDrawn + CLEAR_GAP:
                continue
            if not self.depth_across(mirror, v) > self.clear_to:
                return v, True
        return shift, False

    # --- readings ---
    def hold_points(self, mirror=None, shift=None):
        """A fitted hold's points (item frame, game size): fist, grip (the wrist and pivot), forearm, second fist and
        its pivot. The right hold with no mirror; the left is reflected across `mirror` and moved by `shift` (the
        second hand by the fit's SecondShift)."""
        tf = (lambda p: np.asarray(p, float)) if mirror is None else (lambda p: mirror.reflect(np.asarray(p, float)) + shift)
        sf = (lambda p: np.asarray(p, float)) if mirror is None else (lambda p: mirror.reflect(np.asarray(p, float)) + self.second_shift)
        pts = dict(fist=tf(self.fistR), grip=tf(self.gripR), arm=tf(self.armR))
        if self.fistL is not None:
            pts.update(second=sf(self.fistL), second_pivot=sf(self.gripL))
        return pts

    def reading(self, source, mirror=None, shift=None, log=False):
        """vr.504's gap readings of a hold on `source`, drawn at the item's size about its grip (straight forearm):
        fist gap, wrist gap, forearm depth, second fist gap; and the game baselines (game fist, game forearm, game
        second fist), which vr.504 takes from the right hold for both hands."""
        h = self.hold_points(mirror, shift)
        s, pv = self.s, h["grip"]
        r = dict(fist=self.drawn_gap(h["fist"], pv, s, source, log), wrist=self.drawn_gap(h["grip"], pv, s, source, log),
                 depth=self.depth_at(h["arm"], pv, s, source, log))
        r["second"] = self.drawn_gap(h["second"], h["second_pivot"], s, source, log) if "second" in h else np.nan
        r["game_fist"] = self.drawn_gap(self.fist_of(self.gameR, self.gameRotR), self.gameR, s, source)
        r["game_depth"] = self.depth_at(forearm_points(self.gameR, self.toward_elbow(self.gameRotR)), self.gameR, s, source)
        r["game_second"] = (self.drawn_gap(self.fist_left_rig(self.gameL, self.gameRotL), self.gameL, s, source)
                            if self.gameL is not None and "second" in h else np.nan)
        return r

    def mesh_reading(self, mirror=None, shift=None):
        """The drawn mesh against a hold's fist, wrist and forearm (drawn size, straight forearm), and the colliders'
        own (c*). Right hold with no mirror; the left hold is the right one reflected across `mirror` and moved by
        `shift`."""
        tf = (lambda p: p) if mirror is None else (lambda p: mirror.reflect(p) + shift)
        pivot = tf(self.gripR)
        m = self.drawn_gap
        r = dict(fist=m(tf(self.fistR), pivot, source="mesh"), wrist=m(tf(self.gripR), pivot, source="mesh"),
                 depth=self.depth_at(tf(self.armR), pivot, source="mesh"),
                 cdepth=float(self.depth_at(tf(self.armR), pivot, source="colliders")),
                 cfist=m(tf(self.fistR), pivot, source="colliders"), cwrist=m(tf(self.gripR), pivot, source="colliders"))
        return r


def judge(r, allowance=0.0):
    """vr.504's gap clauses on one hold's reading (HoldSweep.Judge's Off and forearm clauses): the failures."""
    fails = []
    lim = max(MAX_ITEM_GAP, (0.0 if np.isnan(r["game_fist"]) else r["game_fist"]) + GAP_SLACK)
    if not r["fist"] <= lim:
        fails.append(f"fist {r['fist']:.3f} > {lim:.3f}")
    d = r["depth"] - allowance
    g0 = 0.0 if np.isnan(r["game_depth"]) else r["game_depth"]
    if d > MAX_DEPTH and d > g0 + MAX_DEPTH:
        fails.append(f"forearm {d:.3f} > game {g0:.3f} + {MAX_DEPTH}")
    if not np.isnan(r["second"]):
        lim2 = max(MAX_ITEM_GAP, (0.0 if np.isnan(r["game_second"]) else r["game_second"]) + GAP_SLACK)
        if not r["second"] <= lim2:
            fails.append(f"second {r['second']:.3f} > {lim2:.3f}")
    return fails


def unlike(R, L):
    """HoldSweep.Unlike's gap clauses: how the left hold differs from the right."""
    why = []
    if abs(L["fist"] - R["fist"]) > MIRROR_GAP:
        why.append(f"fist L {L['fist']:.3f} R {R['fist']:.3f}")
    if L["depth"] - R["depth"] > MIRROR_DEPTH:
        why.append(f"forearm L {L['depth']:.3f} R {R['depth']:.3f}")
    if abs(L["wrist"] - R["wrist"]) > MIRROR_DEPTH:
        why.append(f"wrist L {L['wrist']:.3f} R {R['wrist']:.3f}")
    return why


def load(name, source="colliders"):
    """The Item for `name` as ev.mk builds it (drawn scale, front, barrel), not yet fitted."""
    from paths import REPO, ITEMS  # noqa: PLC0415
    hp = {r["name"]: r for r in csv.DictReader(open(REPO + "/docs/research/hold-points.csv", encoding="utf-8"))}
    fr = {r["name"]: r for r in csv.DictReader(open(REPO + "/docs/research/item-fronts.csv", encoding="utf-8"))}
    f = fr[name]
    F = np.array([float(f["front_x"]), float(f["front_y"]), float(f["front_z"])]) if f["kind"] == "front" else None
    return Item(ITEMS, name, float(hp[name]["drawn_scale"]), F, hp[name]["family"] == "launcher" or name == "ClimbingSpike", source)
