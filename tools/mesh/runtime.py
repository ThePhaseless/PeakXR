"""Offline copy of ItemHoldInfo.MeasureFit's left-hold plane choice (colliders), and mesh readings of a hold.
Constants and rules mirror src/PeakXR.Core/LeftHold.cs, HoldGuard.cs, GripFit.cs at master 07e0abd3."""
import json, csv
import numpy as np
from geom import Mesh, Colliders

F_BONE = np.array([-0.457, 0.889, 0.041]); F_BONE /= np.linalg.norm(F_BONE)
WRIST_BACK = 0.07
FOREARM_LEN, FOREARM_R, FOREARM_SHARE, FOREARM_N = 0.211, 0.10, 0.8, 9
JUDGE_MAX_DEPTH, DEPTH_SLACK = 0.02, 0.01
TOL, NEAR_TOL, MARGIN = 0.01, 0.02, 0.02
LONG_RATIO, FRONT_ASYM = 1.15, 0.06
CLEAR_MAX, CLEAR_STEP, CLEAR_GAP = 0.08, 0.005, 0.02
CLOSE_IN = {"ScoutsHonor", "ScoutmasterSoul", "Stone", "ClimbingChalk", "C_Pawn B", "C_Pawn W", "C_Pawn_m Variant", "C_Knight", "ScoutCookies_Vanilla"}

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


class Item:
    def __init__(self, data, name, scale, front, barrel):
        j = json.load(open(f"{data}/{name}.json", encoding="utf-8"))
        z = np.load(f"{data}/{name}.npz")
        self.name, self.s, self.front, self.barrel = name, scale, front, barrel
        self.mesh = Mesh(z["V"], z["T"]) if len(z["T"]) else None
        self.col = Colliders(j["colliders"])
        g = j["grips"]
        self.gameR, self.rotR = np.array(g["Hand_R"]["pos"]), np.array(g["Hand_R"]["rot"])
        self.rotR = self.rotR / np.linalg.norm(self.rotR, axis=0)
        self.lo, self.hi = np.array(j["bounds"][0]), np.array(j["bounds"][1])
        self.flags = j["flags"]

    # --- collider reads, as ItemHoldInfo ---
    def cgap(self, p):
        return self.col.gap(np.asarray(p, float))

    def drawn_cgap(self, local, pivot):
        return self.cgap(pivot + (local - pivot) / self.s)[0] * self.s

    def cdepth(self, pts, pivot):
        least = min(self.drawn_cgap(p, pivot) for p in pts)
        return np.nan if np.isinf(least) else FOREARM_R - least

    def fist_of(self, grip):
        return grip + self.rotR @ (WRIST_BACK * F_BONE)

    def toward_elbow(self):
        return self.rotR @ -F_BONE

    def game_depth(self):
        return self.cdepth(forearm_points(self.gameR, self.toward_elbow()), self.gameR)

    def close_in(self):
        fist = self.fist_of(self.gameR)
        gap, closest = self.cgap(fist)
        d = closest - fist
        if np.isinf(gap) or d @ d < 1e-10:
            return np.zeros(3)
        d /= np.linalg.norm(d)
        wmin = min(self.cgap(self.gameR)[0], 0.005)
        gd = self.game_depth()
        cap = np.nan if np.isnan(gd) else max(gd + 0.005, 0.0)
        te = self.toward_elbow()

        def ok(m):
            g = self.gameR + m * d
            if not self.cgap(g)[0] >= wmin:
                return False
            dep = self.cdepth(forearm_points(g, te), g)
            return not (dep > cap)

        if not gap > 0.03 + 0.02:
            return np.zeros(3)
        mx, lo = gap - 0.03, 0.0
        for i in range(1, 9):
            s = mx * i / 8
            if not ok(s):
                hi = s
                for _ in range(6):
                    mid = (lo + hi) / 2
                    lo, hi = (mid, hi) if ok(mid) else (lo, mid)
                return lo * d
            lo = s
        return lo * d

    def fit(self):
        """The left hold the runtime takes today: (plane, shift, info dict)."""
        info = {}
        shiftR = self.close_in() if self.name in CLOSE_IN else np.zeros(3)
        gripR = self.gameR + shiftR
        self.gripR = gripR
        size = self.hi - self.lo
        longest = size.max()
        centre = (self.lo + self.hi) / 2
        fistR = self.fist_of(gripR)
        self.fistR = fistR
        rightGap = self.cgap(fistR)[0]
        rightDrawn = self.drawn_cgap(fistR, gripR)
        O = axis_plane("Origin", centre)
        plainDrawn = self.drawn_cgap(O.reflect(fistR), O.reflect(gripR))
        P = probes(self.lo, self.hi)
        pg = np.array([self.cgap(p)[0] for p in P])

        def asym(pl):
            rg = np.array([self.cgap(q)[0] for q in pl.reflect(P)])
            return np.abs(pg - rg).mean() / longest

        listed = self.name in NAMED
        end = far_end(self.lo.copy(), self.hi.copy(), gripR)
        long_axis = has_long_axis(size)
        aZ = asym(axis_plane("CentreZ", centre))
        front = aZ > FRONT_ASYM or self.front is not None
        armR = forearm_points(gripR, self.toward_elbow())
        self.armR = armR
        lim = limit_of(self.game_depth())

        def shift_across(pl):
            lf = pl.reflect(fistR)
            _, cl = self.cgap(lf)
            tw = cl - lf
            g = np.linalg.norm(tw)
            if g <= rightGap + TOL or g < 1e-6:
                return np.zeros(3)
            return tw * ((g - rightGap) / g)

        def depth_across(pl, sh):
            return self.cdepth(pl.reflect(armR) + sh, pl.reflect(gripR) + sh)

        planes = {k: axis_plane(k, centre) for k in ("Origin", "CentreX", "CentreZ")}
        sh = {k: shift_across(p) for k, p in planes.items()}
        dp = {k: depth_across(planes[k], sh[k]) for k in planes}
        kind, out = choose(rightDrawn, plainDrawn, asym(planes["Origin"]), asym(planes["CentreX"]), aZ,
                           self.barrel or front,
                           long_axis and turns_end(planes["Origin"], gripR, end),
                           long_axis and turns_end(planes["CentreX"], gripR, end),
                           long_axis and turns_end(planes["CentreZ"], gripR, end),
                           lim, dp["Origin"], dp["CentreX"], dp["CentreZ"])
        if listed:
            n, d = NAMED[self.name]
            mirror = Plane(n, d)
            kind = "Named"
            shift = shift_across(mirror)
        else:
            mirror = planes[kind]
            shift = sh[kind]
        depth = depth_across(mirror, shift)
        cleared = None
        if depth > lim:
            mid = mirror.reflect(armR[FOREARM_N // 2]) + shift
            off = mid - centre
            if off @ off > 1e-8:
                away = off / np.linalg.norm(off)
                k = 1
                while k * CLEAR_STEP <= CLEAR_MAX + 1e-5:
                    v = shift + away * (k * CLEAR_STEP)
                    k += 1
                    if self.drawn_cgap(mirror.reflect(fistR) + v, mirror.reflect(gripR) + v) > rightDrawn + CLEAR_GAP:
                        continue
                    if not depth_across(mirror, v) > lim:
                        cleared = v
                        break
                if cleared is not None:
                    shift, depth = cleared, depth_across(mirror, cleared)
        info.update(kind=kind, planes_out=out, limit=lim, col_depth_left=depth, col_depth_right=self.cdepth(armR, gripR),
                    col_gap_right=rightDrawn, col_gap_left=self.drawn_cgap(mirror.reflect(fistR) + shift, mirror.reflect(gripR) + shift),
                    cleared=cleared is not None, front=front, long_axis=long_axis, right_shift=shiftR,
                    turns_end=bool(long_axis and turns_end(mirror, gripR, end)))
        self.lim, self.rightDrawn, self.end, self.long_axis, self.centre = lim, rightDrawn, end, long_axis, centre
        self.shift_across, self.depth_across = shift_across, depth_across
        return mirror, shift, info

    def clear(self, mirror, shift):
        """LeftHold.Clear for a plane whose depth passes the limit, as the runtime runs it."""
        depth = self.depth_across(mirror, shift)
        if not depth > self.lim:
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
            if not self.depth_across(mirror, v) > self.lim:
                return v, True
        return shift, False

    # --- mesh reads ---
    def mesh_reading(self, mirror=None, shift=None):
        """The drawn mesh against a hold's fist, wrist and forearm (drawn size, straight forearm). Right hold with no
        mirror; the left hold is the right one reflected across `mirror` and moved by `shift`."""
        tf = (lambda p: p) if mirror is None else (lambda p: mirror.reflect(p) + shift)
        pivot = tf(self.gripR)
        drawn = lambda pts: self.mesh.gap(pivot + (np.atleast_2d(pts) - pivot) / self.s) * self.s
        arm = drawn(tf(self.armR))
        r = dict(fist=float(drawn(tf(self.fistR))[0]), wrist=float(drawn(tf(self.gripR))[0]), depth=float(FOREARM_R - arm.min()),
                 cdepth=float(self.cdepth(tf(self.armR), pivot)), cfist=float(self.drawn_cgap(tf(self.fistR), pivot)), cwrist=float(self.drawn_cgap(tf(self.gripR), pivot)))
        return r
