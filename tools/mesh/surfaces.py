"""The drawn-surface table (#261): spheres that fill each item's drawn mesh at its held pose, for the hold fit to read
instead of the colliders. Reads extract.py's output, writes src/PeakXR.Core/Data/drawn-surfaces.bin and
docs/research/item-surfaces.csv. See README.md (The drawn-surface table).

Usage:
  surfaces.py [--dump]   fit every item in docs/research/hold-points.csv from $PEAKXR_MESH_DATA/items; --dump also
                         writes $PEAKXR_MESH_DATA/surfaces/<item>.npz (item-frame spheres per fitted group, anchors)
  surfaces.py --check    compare the committed table with the game in $PEAK_DIR (never the extracted data)
"""
import os

os.environ.setdefault("OMP_NUM_THREADS", "1")  # before numpy: one thread per pool worker
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from paths import REPO, DATA, ITEMS  # noqa: E402
import csv, json, struct  # noqa: E402
import numpy as np  # noqa: E402
from multiprocessing import Pool  # noqa: E402
from geom import Mesh, tri_dist  # noqa: E402

NAMES_CSV = os.path.join(REPO, "docs", "research", "hold-points.csv")
BIN = os.path.join(REPO, "src", "PeakXR.Core", "Data", "drawn-surfaces.bin")
CSV_OUT = os.path.join(REPO, "docs", "research", "item-surfaces.csv")
DUMP = os.path.join(DATA, "surfaces")

# MAX_SPHERES and MAX_GROUPS equal Core DrawnSurface's (src/PeakXR.Core/DrawnSurface.cs): change both. CLUSTER_SIZE
# is the ordering block, 16 on purpose: it must be a multiple of Core's ClusterSize (8), whose runs stay compact.
MAX_SPHERES, MAX_GROUPS, CLUSTER_SIZE = 512, 32, 16
RUNTIME_CLUSTER = 8  # Core DrawnSurface.ClusterSize: the CSV's clusters column counts the runtime's
NEAR_RADIUS = 0.35  # a forearm (0.26) from the fist plus LeftHold.ClearMax (0.08)
NEAR_TOL, FAR_TOL = 0.005, 0.020  # cover tolerance near the grips and elsewhere (user decision, #261)
GATE_NEAR_P90, GATE_NEAR_MAX, GATE_FAR_P90, GATE_PROTRUSION = 0.005, 0.020, 0.020, 0.003
MIN_RADIUS, BISECT_TOL, SKIN_REACH = 0.002, 0.0005, 0.005
COVER_SAMPLES, CANDIDATES, INTERIOR_SAMPLES, PART_MIN_SAMPLES = 6000, 4000, 2000, 32
ANCHOR_STEP = 0.05
SEED = 261

# ---------- hand-kept lists ----------

# Item name -> renderer leaf names off while held, each with its decompile citation: their GameObjects are set
# inactive at the held pose (U3 fills it).
SKIP_PARTS = {}

# Item name -> reason: an item that passes the gates but regresses a hold (U3).
EXCLUDE = {
    # surface_check.py round 1: a vr.504 clause that passes on the colliders fails on the table (the mesh fails it too:
    # the colliders hide a real difference). docs/research/item-surface-holds.csv has the readings.
    "C_Knight": "the table's left forearm reads 0.059 m deep against the game's -0.001 (mesh 0.060): vr.504 forearm and mirror clauses",
    "HealingPuffShroom": "the table moves its plane Origin -> CentreZ, which turns its far end round (vr.244); PlanesOut today, so no PIN",
    "Pepper Berry": "on the table its listed plane's left forearm reads 0.036 m deeper and the wrist 0.035 m off the right (mesh alike): vr.504 mirror clauses",
    "RitualDagger": "on the table the left fist reads 0.029 m and the wrist 0.031 m off the right (mesh alike): vr.504 mirror clauses",
    # Round 2, the same clauses at x1 (vr.504 runs at x0.75 and x1; #254's knights failed only at x1).
    "Amulet_Clone": "at x1 the table's right fist reads 0.020 m off against the left's 0.000 (mesh 0.018 and 0.000): vr.504 mirror fist clause",
    "Amulet_InfiniteStamina": "at x1 the table's left fist reads 0.037 m off against the right's 0.063 (mesh 0.035 and 0.062): vr.504 mirror fist clause",
    "CloudFungus": "at x1 the table's left wrist reads 0.116 m off against the right's 0.084 (mesh 0.115 and 0.082): vr.504 mirror wrist clause",
    "FireWood": "at x1 the table's left forearm reads -0.009 against the right's -0.047 and the wrist 0.080 against 0.115 (mesh alike): vr.504 mirror clauses",
}

# Item name -> (near p90, near max) gates in place of GATE_NEAR_P90 and GATE_NEAR_MAX: the box chess pieces miss the
# near gate by under 1 mm at p90 (#254), and on the table their left fist reads the figure the box is narrower than.
NEAR_GATE_ALLOW = {n: (0.006, 0.026) for n in ("C_Bishop_m", "C_Bishop_m Variant", "C_Pawn_f", "C_Pawn_f Variant", "C_Queen")}

# Item name -> item-frame points added to the near region by the coverage check (U3).
EXTRA_ANCHORS = {
    # Round 1 (surface_check.py): hold points of the walked main line, drawn at x0.75, beyond 0.35 m of the anchors.
    "FireWood": [
        (-0.18, -0.48, 0.27), (-0.18, -0.48, 0.29), (-0.17, -0.46, 0.27), (-0.17, -0.46, 0.3), (-0.16, -0.45, 0.3),
        (-0.15, -0.43, 0.3), (-0.14, -0.41, 0.31), (-0.04, -0.44, -0.37), (-0.04, -0.44, -0.35), (-0.04, -0.24, 0.33),
        (-0.03, -0.44, -0.38), (-0.03, -0.42, -0.36), (-0.03, -0.22, 0.34), (-0.02, -0.44, -0.41), (-0.02, -0.43,
        -0.38), (-0.02, -0.21, 0.34), (-0.01, -0.44, -0.43), (-0.01, -0.43, -0.4), (-0.01, -0.41, -0.37), (-0.01, -0.19,
        0.34), (0, -0.43, -0.43), (0, -0.41, -0.4), (0, -0.39, -0.37), (0, -0.17, 0.32), (0, -0.17, 0.34), (0.01,
        -0.41, -0.43), (0.01, -0.39, -0.4), (0.01, -0.16, 0.35), (0.02, -0.39, -0.42), (0.02, -0.38, -0.39), (0.02,
        -0.14, 0.35), (0.03, -0.38, -0.42), (0.03, -0.36, -0.39), (0.04, -0.36, -0.42), (0.04, -0.34, -0.39), (0.05,
        -0.34, -0.42), (0.05, -0.32, -0.39), (0.06, -0.33, -0.41), (0.06, -0.31, -0.38), (0.07, -0.31, -0.41), (0.07,
        -0.29, -0.38), (0.08, -0.29, -0.41), (0.09, -0.27, -0.4), (0.1, -0.26, -0.4)
    ],
    "Glizzy_CattailVariant": [
        (0.15, -0.21, 0.36), (0.16, -0.21, 0.39), (0.17, -0.21, -0.36), (0.17, -0.21, 0.42), (0.17, -0.19, -0.33),
        (0.17, -0.19, 0.39), (0.18, -0.19, -0.36), (0.18, -0.19, 0.42), (0.19, -0.17, -0.36), (0.19, -0.17, 0.42),
        (0.19, -0.15, -0.36), (0.19, -0.15, 0.42), (0.36, 0.25, 0.43), (0.36, 0.27, 0.4), (0.37, 0.27, 0.43), (0.37,
        0.29, 0.4), (0.37, 0.31, 0.38), (0.37, 0.33, 0.38), (0.38, 0.29, 0.43), (0.38, 0.31, -0.34), (0.38, 0.31, 0.4),
        (0.38, 0.31, 0.43), (0.38, 0.33, 0.4), (0.38, 0.35, 0.38), (0.39, 0.33, -0.34), (0.39, 0.33, 0.43), (0.39, 0.35,
        0.4), (0.39, 0.37, 0.38), (0.4, 0.35, -0.34), (0.4, 0.35, 0.43), (0.4, 0.37, 0.41), (0.4, 0.39, 0.38), (0.4,
        0.4, 0.37), (0.4, 0.4, 0.38), (0.41, 0.36, -0.34), (0.41, 0.36, 0.43), (0.41, 0.38, -0.34), (0.41, 0.38, 0.41),
        (0.41, 0.38, 0.43), (0.41, 0.4, -0.31), (0.41, 0.4, 0.41), (0.41, 0.42, 0.37), (0.41, 0.42, 0.38), (0.42, 0.4,
        -0.34), (0.42, 0.4, 0.43), (0.42, 0.42, -0.31), (0.42, 0.42, 0.41), (0.42, 0.44, 0.37), (0.42, 0.44, 0.38),
        (0.42, 0.46, 0.35), (0.42, 0.46, 0.37), (0.43, 0.42, -0.34), (0.43, 0.42, 0.43), (0.43, 0.44, -0.31), (0.43,
        0.44, 0.41), (0.43, 0.46, 0.38), (0.43, 0.48, 0.36), (0.43, 0.48, 0.37), (0.43, 0.48, 0.38), (0.43, 0.5, 0.35),
        (0.43, 0.5, 0.36), (0.44, 0.44, -0.34), (0.44, 0.44, 0.43), (0.44, 0.46, -0.34), (0.44, 0.46, -0.31), (0.44,
        0.46, 0.41), (0.44, 0.46, 0.43), (0.44, 0.48, -0.31), (0.44, 0.48, 0.41), (0.44, 0.5, -0.28), (0.44, 0.5, 0.37),
        (0.44, 0.5, 0.38), (0.45, 0.48, -0.34), (0.45, 0.48, 0.44), (0.45, 0.5, -0.31), (0.45, 0.5, 0.41), (0.45, 0.51,
        -0.28), (0.46, 0.49, -0.34), (0.46, 0.49, 0.44), (0.46, 0.51, -0.31), (0.47, 0.51, -0.34)
    ],
}

# Items whose ItemMirror plane comes from the drawn mesh: they always get an entry, fingerprint only when they miss a
# gate. Must equal Core ItemMirror.FromMesh (src/PeakXR.Core/ItemMirror.cs), which cites this list.
FROM_MESH = ["Amulet_Clone", "Pepper Berry", "Mushroom Glow", "Shell Big", "C_Knight", "C_Knight B", "C_Knight W", "C_Knight Variant",
             "Parasol", "Parasol_Roots Variant"]

# Long-axis items with no full entry whose far end the left hold checks (#263), each with a Core ItemMirror plane (the
# parasols' was listed again after vr.244 read the plain mirror's tip leaning across the hand on these spheres). They
# keep their spheres in a far-end-only entry, which the runtime reads only for the far end (its gaps read the
# colliders). Each must be in MIRROR_PLANES; DrawnSurfaceTests pins the set.
FAR_END_ONLY = ["RitualDagger", "Flag_Plantable_Checkpoint", "FireWood", "C_Knight", "Pepper Berry", "Parasol",
                "Parasol_Roots Variant"]

# Grow-only: per item, the planes the left hold may mirror across, beyond the three axis planes every item gets
# (Origin, CentreX, CentreZ as runtime.axis_plane builds them). (normal, d) with n.q = d, item frame, game size.
# The ItemMirror planes are copied from src/PeakXR.Core/ItemMirror.cs at 9681e3e5.
_KNIGHT, _KNIGHT_MESH = ((1, 0, 0), 0.035), ((1, 0, 0), 0.018)
_BERRY = ((-0.122374, 0.024541, 0.992181), 0.009)
_PARASOL_263 = ((-0.056, 0.297, 0.953), 0.040)  # the #263 candidate
_PACK_X = ((1, 0, 0), 0.0)  # the strap hold's plain x mirror (PackStrap.StrapOf)
MIRROR_PLANES = {
    "RitualDagger": [((0.779268, -0.061321, -0.623684), -0.035)],
    "Flag_Plantable_Checkpoint": [((-0.167255, 0.207111, 0.963914), 0.020)],
    "FireWood": [((0.230780, 0.049068, -0.971768), 0.037)],
    "Berrynana Blue": [_BERRY], "Berrynana Brown": [_BERRY], "Berrynana Pink": [_BERRY], "Berrynana Yellow": [_BERRY],
    "Amulet_Healing": [((0.132779, 0.732654, 0.667524), 0.178)],
    "MagicBean": [((0.446872, 0.110222, 0.887782), -0.002)],
    "Mushroom Lace": [((0.863908, -0.012272, 0.503501), -0.003)],
    "Mushroom Lace Poison": [((0.863908, -0.012272, 0.503501), -0.003)],
    "C_Knight": [_KNIGHT], "C_Knight B": [_KNIGHT_MESH], "C_Knight W": [_KNIGHT_MESH], "C_Knight Variant": [_KNIGHT_MESH],
    "Amulet_Clone": [((0.699, 0.460, 0.547), 0.156)],
    "Pepper Berry": [((0.142, -0.263, 0.954), 0.013)],
    "Mushroom Glow": [((-0.838, -0.086, 0.539), 0.024)],
    "Shell Big": [((-0.170, 0.859, 0.482), 0.146)],
    "Parasol": [_PARASOL_263], "Parasol_Roots Variant": [_PARASOL_263],
    "Backpack": [_PACK_X], "Fannypack": [_PACK_X], "Jetpack": [_PACK_X], "Rocketpack": [_PACK_X],
}
assert all(n in MIRROR_PLANES for n in FAR_END_ONLY), "FAR_END_ONLY names a plane MIRROR_PLANES lacks"

# ---------- grip tables, copied at 9681e3e5: re-copy when the Core tables change ----------

# src/PeakXR.Core/GripMove.cs Moves: the moved fist targets (the spools keep the game grip). + Passport (#286).
GRIP_MOVE_FISTS = {"BalloonBunch": (0.0, -0.30, 0.04), "Lantern_Faerie": (0.0, 0.50, 0.0), "Passport": (0.141, 0.0, 0.0)}

# src/PeakXR.Core/GripAlong.cs Lines: ("named", low, u, length), ("span",) or ("stick",).
_SKEWER = ((-0.076, -0.200, 0.009), (0.379, 0.925, 0.027))
_PARASOL = ((0.002, -0.093, 0.068), (0.061, 0.955, -0.292))
GRIP_ALONG = {
    "Glizzy": ("named", *_SKEWER, 0.746),
    "Glizzy_CattailVariant": ("named", *_SKEWER, 0.877),
    "Marshmallow": ("named", *_SKEWER, 0.672),
    "Flag_Plantable_Checkpoint": ("span",),
    "Parasol": ("named", *_PARASOL, 0.274),
    "Parasol_Roots Variant": ("named", *_PARASOL, 0.274),
    "Torch": ("stick",),
    "FireWood": ("stick",),
}
STICK_RATIO = 2.0  # src/PeakXR.Core/HoldSweep.cs StickRatio, for HoldSweep.StickAxis

# src/PeakXR.Core/ForeGrip.cs Grips: (aheadNear, aheadFar) along +z from the main fist.
FORE_GRIP = {
    "AntiZooka": (0.25, 0.60), "RescueHook": (0.24, 0.50), "RescueHook_Infinite": (0.24, 0.50),
    "RopeShooter": (0.12, 0.40), "RopeShooterAnti": (0.12, 0.40), "ChainShooter": (0.18, 0.48),
    "HealingDart Variant": (0.16, 0.71),
}

# src/PeakXR.Core/BookGrip.cs Books: ClosedRight, ClosedCentre, ClosedTray (the left point is ClosedRight's x mirror,
# which the Origin plane adds).
BOOKS = {
    "BookOfBones": [(0.2093, -0.0626, 0.1627), (0.0078, -0.0590, 0.1558), (0.0078, -0.2860, 0.0347)],
    "Guidebook": [(0.2093, 0.0102, 0.0078), (0.0078, 0.0102, 0.0), (0.0078, -0.2471, 0.0)],
}


# ---------- geometry ----------

def sample(m, n, rng):
    """n area-weighted surface points of m with their triangles' unit normals."""
    e1, e2 = m.B - m.A, m.C - m.A
    cr = np.cross(e1, e2)
    area = 0.5 * np.linalg.norm(cr, axis=1)
    idx = rng.choice(len(area), size=n, p=area / area.sum())
    u, v = rng.random(n), rng.random(n)
    flip = u + v > 1
    u[flip], v[flip] = 1 - u[flip], 1 - v[flip]
    P = m.A[idx] + e1[idx] * u[:, None] + e2[idx] * v[:, None]
    return P, cr[idx] / np.linalg.norm(cr[idx], axis=1)[:, None]


def dist_within(m, X, reach, chunk=64):
    """Each X's distance to m wherever it is below reach, and some value at least reach elsewhere: Mesh.dist over only
    the triangles whose box comes within the chunk's largest reach (the rest are farther than that)."""
    tlo, thi = np.minimum(np.minimum(m.A, m.B), m.C), np.maximum(np.maximum(m.A, m.B), m.C)
    out = np.empty(len(X))
    order = np.lexsort(np.floor(X / 0.05).T)
    for i in range(0, len(X), chunk):
        idx = order[i:i + chunk]
        x, rr = X[idx], reach[idx].max()
        sel = np.all((tlo <= x.max(0) + rr) & (thi >= x.min(0) - rr), axis=1)
        out[idx] = tri_dist(x, m.A[sel], m.B[sel], m.C[sel]).min(1) if sel.any() else reach[idx]
    return out


def visible(m):
    """m with the triangles buried inside another closed shell of the same part dropped (their centre is inside on both
    sides: sides 2): the surface to cover and to measure against. The inside test stays the whole part's."""
    cr = np.cross(m.B - m.A, m.C - m.A)
    n = np.linalg.norm(cr, axis=1)
    N = cr / np.where(n > 0, n, 1.0)[:, None]
    keep = (n > 0) & (sides(m, (m.A + m.B + m.C) / 3, N) != 2)
    if not keep.any():
        return m
    v = Mesh(m.V, m.T[keep])
    v.inside, v.lo, v.hi = m.inside, m.lo, m.hi
    return v


def sides(m, P, N):
    """Where each surface point's inside lies, from the union's inside test 1 mm off each side: -1 or 1 (the normal's
    sign), 0 for neither (an open sheet or a part thinner than 2 mm) and 2 for both: a face buried inside another
    closed shell of the same part (the chess pieces' overlapping shells), which nobody sees."""
    eps = 0.001
    a, b = m.inside(P - N * eps), m.inside(P + N * eps)
    return np.where(a & b, 2.0, np.where(a, -1.0, np.where(b, 1.0, 0.0)))


def shrinking_balls(m, P, N, side, rmax):
    """The largest ball inside m tangent at each P on its inside side, by bisecting its radius to BISECT_TOL (the inner
    bound kept). Returns centres, radii, and whether each is a sheet sphere (side 0: MIN_RADIUS at P).
    The inside test runs only on the result: a centre that starts on the inside side and crosses the surface is nearer
    than r - BISECT_TOL to it, so the distance test refuses it, except through an opening in a mesh that is not
    closed; those few are bisected again with the inside test at every step."""
    D = N * side[:, None]
    sheet = side == 0
    lo, hi = np.zeros(len(P)), np.full(len(P), rmax)
    lo[sheet] = hi[sheet] = 0.0
    bisect(m, P, D, lo, hi, False)
    out = np.nonzero(lo > 0)[0]
    out = out[~m.inside(P[out] + D[out] * lo[out, None])]
    if len(out):
        lo[out], hi[out] = 0.0, rmax
        bisect(m, P, D, lo, hi, True, out)
    return P + D * lo[:, None], np.maximum(lo, MIN_RADIUS), sheet


def bisect(m, P, D, lo, hi, inside, only=None):
    while True:
        act = np.nonzero(hi - lo > BISECT_TOL)[0] if only is None else only[hi[only] - lo[only] > BISECT_TOL]
        if not len(act):
            return
        mid = (lo[act] + hi[act]) / 2
        c = P[act] + D[act] * mid[:, None]
        ok = dist_within(m, c, mid) >= mid - BISECT_TOL
        if inside:
            ok &= m.inside(c)
        lo[act] = np.where(ok, mid, lo[act])
        hi[act] = np.where(ok, hi[act], mid)


def gap_to(Q, C, R, chunk=512):
    """Each Q's distance outside the union of spheres (C, R), 0 inside; inf with no spheres."""
    out = np.full(len(Q), np.inf)
    if not len(C):
        return out
    for i in range(0, len(Q), chunk):
        q = Q[i:i + chunk]
        out[i:i + chunk] = (np.linalg.norm(q[:, None] - C[None], axis=-1) - R[None]).min(1)
    return np.maximum(out, 0.0)


def near_mask(Q, anchors, chunk=1024):
    out = np.zeros(len(Q), bool)
    if not len(anchors):
        return out
    for i in range(0, len(Q), chunk):
        q = Q[i:i + chunk]
        out[i:i + chunk] = (np.linalg.norm(q[:, None] - anchors[None], axis=-1) <= NEAR_RADIUS).any(1)
    return out


def segment_in_box(p, u, lo, hi):
    """Points every ANCHOR_STEP along the line p + t u where it lies inside the box [lo, hi]."""
    u = np.asarray(u, float)
    u = u / np.linalg.norm(u)
    t0, t1 = -np.inf, np.inf
    for k in range(3):
        if abs(u[k]) < 1e-12:
            if not lo[k] <= p[k] <= hi[k]:
                return np.zeros((0, 3))
            continue
        a, b = (lo[k] - p[k]) / u[k], (hi[k] - p[k]) / u[k]
        t0, t1 = max(t0, min(a, b)), min(t1, max(a, b))
    if t0 > t1:
        return np.zeros((0, 3))
    return line(np.asarray(p) + t0 * u, u, t1 - t0)


def line(p, u, length):
    u = np.asarray(u, float) / np.linalg.norm(u)
    t = np.r_[np.arange(0.0, length, ANCHOR_STEP), length]
    return np.asarray(p, float)[None] + t[:, None] * u[None]


def stick_axis(size):
    """HoldSweep.StickAxis: the box's longest axis when it is at least STICK_RATIO times the next, else zero."""
    s = np.abs(size)
    k = 0 if s[0] >= s[1] and s[0] >= s[2] else (1 if s[1] >= s[2] else 2)
    second = max(s[j] for j in range(3) if j != k)
    return np.eye(3)[k] if s[k] >= STICK_RATIO * second else np.zeros(3)


def reflect(P, n, d):
    n = np.asarray(n, float)
    n = n / np.linalg.norm(n)
    return P - 2 * ((P @ n) - d)[:, None] * n[None]


def apply(M, P):
    return P @ M[:3, :3].T + M[:3, 3]


# ---------- per item ----------

def classify(js, name):
    """The json's counted renderers with SKIP_PARTS applied on top of extract's held pose."""
    skip = set(SKIP_PARTS.get(name, ()))
    rends = js["parts_all"]
    for r in rends:
        if r["kind"] == "fitted" and skip.intersection(r["names"]):
            r["kind"], r["why"] = "unfitted", "skipped"
    return rends


def anchors_of(name, js, rends, fist):
    lo, hi = (np.array(js["bounds"][0]), np.array(js["bounds"][1])) if js["bounds"] else (np.zeros(3), np.zeros(3))
    centre = (lo + hi) / 2
    grips = {k: np.array(v["pos"]) for k, v in js["grips"].items()}
    pts = list(grips.values())
    if fist is not None:
        pts.append(fist)
    if name in GRIP_MOVE_FISTS:
        pts.append(np.array(GRIP_MOVE_FISTS[name]))
    seg = []
    if name in GRIP_ALONG:
        e = GRIP_ALONG[name]
        if e[0] == "named":
            seg.append(line(e[1], e[2], e[3]))
            seg.append(segment_in_box(np.array(e[1]), e[2], lo, hi))
        elif e[0] == "span" and "Hand_R" in grips and "Hand_L" in grips:
            seg.append(segment_in_box(grips["Hand_R"], grips["Hand_L"] - grips["Hand_R"], lo, hi))
        else:
            ax = stick_axis(hi - lo)
            if ax.any():
                seg.append(segment_in_box(centre, ax, lo, hi))
    if name in FORE_GRIP:
        f = fist if fist is not None else grips.get("Hand_R", np.zeros(3))
        near, far = FORE_GRIP[name]
        seg.append(line(f + [0, 0, near], (0, 0, 1), far - near))
    if name in BOOKS:
        pts.extend(np.array(p) for p in BOOKS[name])
    base = np.vstack([np.array(pts).reshape(-1, 3)] + seg)
    planes = [((1, 0, 0), 0.0), ((1, 0, 0), centre[0]), ((0, 0, 1), centre[2])] + MIRROR_PLANES.get(name, [])
    out = [base] + [reflect(base, n, d) for n, d in planes]
    if js.get("pack"):
        top = strap_top(js, rends, lo, hi)
        out.append(np.array([top, top * [-1, 1, 1]]))
    if name in EXTRA_ANCHORS:
        out.append(np.array(EXTRA_ANCHORS[name], float).reshape(-1, 3))
    return np.vstack(out)


def strap_top(js, rends, lo, hi):
    """ItemHoldInfo.PackTop: the top centre of the heldMesh's mesh box (inactive parts included) with x = 0, else of
    the item's drawn box."""
    held = js["pack"]["held_path"]
    box = []
    for r in rends:
        if held is not None and r["hasMesh"] and r["type"] == "MeshRenderer" and r["path"][:len(held)] == held:
            c, e = np.array(r["bounds_centre"]), np.array(r["bounds_extents"])
            corners = np.array([[c[k] + e[k] * (1 if i >> k & 1 else -1) for k in range(3)] for i in range(8)])
            box.append(apply(np.array(r["M"]), corners))
    if box:
        b = np.vstack(box)
        lo, hi = b.min(0), b.max(0)
    return np.array([0.0, hi[1], (lo[2] + hi[2]) / 2])


def allot(total, areas):
    a = np.asarray(areas, float)
    return [max(PART_MIN_SAMPLES, int(round(total * x / a.sum()))) for x in a]


def cluster_order(idx, C, block=CLUSTER_SIZE):
    """Runs of `block` consecutive spheres that are spatial clusters: sort along the longest box axis (stable), split
    at the multiple of block nearest the middle (at least block a side), recurse; inside a run halve again to 4."""
    n = len(idx)
    if n <= 1:
        return list(idx)
    if n <= block:
        if block <= 4:
            pts = C[idx]
            return list(np.asarray(idx)[np.argsort(pts[:, np.argmax(np.ptp(pts, 0))], kind="stable")])
        return cluster_order(idx, C, block // 2)
    pts = C[idx]
    s = list(np.asarray(idx)[np.argsort(pts[:, np.argmax(np.ptp(pts, 0))], kind="stable")])
    k = block if n < 2 * block else min(max(block * int(round(n / 2 / block)), block), n - block)
    return cluster_order(s[:k], C, block) + cluster_order(s[k:], C, block)


def frame_ok(M):
    A = np.asarray(M)[:3, :3]
    norms = np.linalg.norm(A, axis=0)
    if norms.max() / norms.min() - 1 > 0.01:
        return False
    U = A / norms
    off = np.abs(U.T @ U - np.eye(3)).max()
    return off <= np.sin(np.radians(0.5))


def build(args):
    name, fist = args
    rng = np.random.default_rng(SEED)
    safe = name.replace("/", "_")
    try:
        js = json.load(open(os.path.join(ITEMS, safe + ".json"), encoding="utf-8"))
        z = np.load(os.path.join(ITEMS, safe + ".npz"))
    except FileNotFoundError:
        return {"name": name, "row": {"name": name, "entry": "no", "reason": "not extracted"}, "entry": None}
    rends = classify(js, name)
    for i, r in enumerate(rends):
        if r["kind"] == "fitted" and "bone_paths" in r:
            r["_V"], r["_bi"], r["_bw"] = z[f"pa{i}_V"], z[f"pa{i}_bi"], z[f"pa{i}_bw"]
    pack = js.get("pack")
    row = {
        "name": name,
        "fitted": "; ".join("/".join(r["names"]) or name for r in rends if r["kind"] == "fitted"),
        "unfitted": "; ".join(f"{'/'.join(r['names']) or name} ({r['why']})" for r in rends if r["kind"] == "unfitted"),
        "meshless": sum(r["kind"] == "meshless" for r in rends),
        "renderer_count": len(rends),
        "pack_type": pack["type"] if pack else "",
        "pack_method": pack["method"] if pack else "",
    }
    fitted = [i for i, r in enumerate(rends) if r["kind"] == "fitted"]
    entry = {"name": name, "hand_r": js["hand_r"], "renderers": rends, "groups": []}
    reasons = []
    dump = None
    if not fitted:
        reasons.append("no fitted part")
    else:
        anchors = anchors_of(name, js, rends, fist)
        row["anchors"] = len(anchors)
        meshes = [visible(Mesh(z[f"pa{i}_V"], z[f"pa{i}_T"])) for i in fitted]
        areas = [0.5 * np.linalg.norm(np.cross(m.B - m.A, m.C - m.A), axis=1).sum() for m in meshes]
        n_cover, n_cand = allot(COVER_SAMPLES, areas), allot(CANDIDATES, areas)
        parts = []
        for m, nc, nk in zip(meshes, n_cover, n_cand):
            Q, QN = sample(m, nc, rng)
            P, N = sample(m, nk, rng)
            side = sides(m, P, N)
            Q = Q[sides(m, Q, QN) != 2]  # buried faces are inside the drawn solid: not surface to cover
            P, N, side = P[side != 2], N[side != 2], side[side != 2]
            near = near_mask(Q, anchors)
            C, R, sheet = shrinking_balls(m, P, N, side, 0.5 * np.linalg.norm(m.hi - m.lo))
            part_sheet = sheet.mean() > 0.5
            if part_sheet:  # an open sheet: MIN_RADIUS spheres centred on it
                C, R, sheet = P, np.full(len(P), MIN_RADIUS), np.ones(len(P), bool)
            parts.append({"m": m, "Q": Q, "near": near, "tol": np.where(near, NEAR_TOL, FAR_TOL), "C": C, "R": R,
                          "sheet": sheet, "part_sheet": part_sheet})
        chosen = cover(parts)
        row["sheet"] = "; ".join("/".join(rends[fitted[k]]["names"]) for k, p in enumerate(parts) if p["part_sheet"])
        stats, prot = [], []
        for k, p in enumerate(parts):
            sel = chosen[k]
            C, R = p["C"][sel], p["R"][sel]
            u = gap_to(p["Q"], C, R)
            st = {"near_p90": pct(u[p["near"]], 90), "near_max": pct(u[p["near"]], 100),
                  "far_p90": pct(u[~p["near"]], 90), "far_max": pct(u[~p["near"]], 100)}
            if not p["part_sheet"]:
                I = interior(p["m"], rng)
                g = gap_to(I, C, R)
                ni = near_mask(I, anchors)
                st.update(int_near_p90=pct(g[ni], 90), int_near_max=pct(g[ni], 100),
                          int_far_p90=pct(g[~ni], 90), int_far_max=pct(g[~ni], 100))
            if len(sel):
                sh = p["sheet"][sel]
                d = p["m"].dist(C)
                inside = p["m"].inside(C)
                prot.append(np.where(sh, R, np.where(inside, np.maximum(0.0, R - d), R + d)))
            stats.append(st)
            leaf = "/".join(rends[fitted[k]]["names"]) or name
            near_p90, near_max = NEAR_GATE_ALLOW.get(name, (GATE_NEAR_P90, GATE_NEAR_MAX))
            if st["near_p90"] > near_p90 or st["near_max"] > near_max or st["far_p90"] > GATE_FAR_P90:
                reasons.append(f"underfill {leaf}: near p90 {mm(st['near_p90'])} max {mm(st['near_max'])}, far p90 {mm(st['far_p90'])} mm")
        for key in ("near_p90", "near_max", "far_p90", "far_max", "int_near_p90", "int_near_max", "int_far_p90", "int_far_max"):
            vals = [s[key] for s in stats if key in s]
            row[key + "_mm"] = mm(max(vals)) if vals else ""
        pr = np.concatenate(prot) if prot else np.zeros(0)
        row["protrusion_p90_mm"], row["protrusion_max_mm"] = mm(pct(pr, 90)), mm(pct(pr, 100))
        if pct(pr, 100) > GATE_PROTRUSION:
            reasons.append(f"protrusion {mm(pct(pr, 100))} mm")
        groups, skew = make_groups(rends, fitted, parts, chosen)
        row["nonorthogonal_frames"] = "; ".join(skew)
        if len(groups) > MAX_GROUPS:
            reasons.append("groups")
        entry["groups"] = groups
        dump = {"anchors": anchors, "groups": groups}
    if name in EXCLUDE:
        reasons.append("excluded: " + EXCLUDE[name])
    fitted_groups = [g for g in entry["groups"] if len(g["q"])]
    row["spheres"] = sum(len(g["q"]) for g in fitted_groups)
    row["clusters"] = sum(-(-len(g["q"]) // RUNTIME_CLUSTER) for g in fitted_groups)
    row["groups"] = len(entry["groups"])
    if reasons:
        row["reason"] = "; ".join(reasons)
        if name in FAR_END_ONLY and fitted_groups and len(entry["groups"]) <= MAX_GROUPS:
            row["entry"] = "far end only"
            entry["far_end_only"] = True
        elif name in FROM_MESH:
            row["entry"] = "fingerprint only"
            entry["groups"] = []
        else:
            row["entry"] = "no"
            entry = None
    else:
        row["entry"], row["reason"] = "yes", ""
    return {"name": name, "row": row, "entry": entry, "dump": dump}


def pct(v, q):
    return float(np.percentile(v, q)) if len(v) else 0.0


def mm(x):
    return "inf" if not np.isfinite(x) else f"{x * 1000:.1f}"


def interior(m, rng):
    """Up to INTERIOR_SAMPLES uniform points inside a closed part (rejection in its box)."""
    got = []
    for _ in range(8):
        X = m.lo + rng.random((4000, 3)) * (m.hi - m.lo)
        got.append(X[m.inside(X)])
        if sum(len(g) for g in got) >= INTERIOR_SAMPLES:
            break
    return np.vstack(got)[:INTERIOR_SAMPLES]


def cover(parts):
    """Greedy set cover over one pool of every fitted part's candidates, each scored by the uncovered samples of its own
    part, until every sample is covered or MAX_SPHERES are chosen. Returns the chosen candidate indices per part."""
    cov, off = [], [0]
    for p in parts:
        rows = []
        for i in range(0, len(p["C"]), 256):
            c, r = p["C"][i:i + 256], p["R"][i:i + 256]
            rows.append(np.linalg.norm(p["Q"][None] - c[:, None], axis=-1) - r[:, None] <= p["tol"][None])
        cov.append(np.vstack(rows))
        off.append(off[-1] + len(p["C"]))
    counts = np.concatenate([c.sum(1) for c in cov]).astype(np.int64)
    uncovered = [np.ones(c.shape[1], bool) for c in cov]
    chosen = [[] for _ in parts]
    for _ in range(MAX_SPHERES):
        i = int(np.argmax(counts))
        if counts[i] <= 0:
            break
        k = int(np.searchsorted(off, i, side="right") - 1)
        j = i - off[k]
        new = cov[k][j] & uncovered[k]
        uncovered[k] &= ~new
        counts[off[k]:off[k + 1]] -= cov[k][:, new].sum(1)
        chosen[k].append(j)
    return [np.array(c, dtype=np.int64) for c in chosen]


def make_groups(rends, fitted, parts, chosen):
    """Groups in renderer order: a fitted MeshRenderer one group in its own frame, a fitted skinned part one per bone
    (each sphere on the bone with the most weight within r + SKIN_REACH, the root bone or its own frame past
    MAX_GROUPS), an unfitted part one empty group in its own frame. Spheres are frame-local, radii over s0."""
    per = {}
    for k, i in enumerate(fitted):
        p, sel = parts[k], chosen[k]
        per[i] = (p["C"][sel], p["R"][sel])
    plans = {}
    for i in fitted:
        r = rends[i]
        C, R = per[i]
        if "bone_paths" in r and len(C):
            plans[i] = bone_split(r, C, R, i)
        else:
            plans[i] = [frame_group(i, r["path"], r["names"], r["M"], C, R)]
    total = lambda: sum(len(v) for v in plans.values()) + sum(r["kind"] == "unfitted" for r in rends)
    for i in sorted(plans, key=lambda i: -len(plans[i])):
        if total() <= MAX_GROUPS:
            break
        r = rends[i]
        if len(plans[i]) > 1:
            C, R = per[i]
            if r.get("root_bone_M"):
                plans[i] = [frame_group(i, r["root_bone"], r["root_bone_names"], r["root_bone_M"], C, R)]
            else:
                plans[i] = [frame_group(i, r["path"], r["names"], r["M"], C, R)]
    groups, skew = [], []
    for i, r in enumerate(rends):
        if i in plans:
            groups.extend(plans[i])
        elif r["kind"] == "unfitted":
            groups.append(frame_group(i, r["path"], r["names"], r["M"], np.zeros((0, 3)), np.zeros(0)))
    for g in groups:
        if not frame_ok(g["M"]):
            skew.append("/".join(g["names"]))
    return groups, skew


def bone_split(r, C, R, i):
    V, bi, bw = r.pop("_V"), r.pop("_bi"), r.pop("_bw")
    nb = len(r["bone_paths"])
    owner = np.empty(len(C), np.int64)
    for s in range(len(C)):
        d = np.linalg.norm(V - C[s], axis=1)
        sel = d <= R[s] + SKIN_REACH
        if not sel.any():
            sel = d == d.min()
        w = np.zeros(nb + 1)
        np.add.at(w, np.clip(bi[sel], 0, nb).ravel(), bw[sel].ravel())
        owner[s] = int(np.argmax(w[:nb]))
    return [frame_group(i, r["bone_paths"][b], r["bone_names"][b], r["bone_M"][b], C[owner == b], R[owner == b])
            for b in range(nb) if (owner == b).any()]


def frame_group(i, path, names, M, C, R):
    """A group in frame M: cluster-ordered spheres, frame-local, radii over s0, quantized to i16 * unit."""
    M = np.asarray(M, float)
    order = cluster_order(list(range(len(C))), C) if len(C) else []
    C, R = C[order], R[order]
    s0 = np.linalg.norm(M[:3, :3], axis=0).max()
    L = apply(np.linalg.inv(M), C) if len(C) else np.zeros((0, 3))
    vals = np.c_[L, R / s0] if len(C) else np.zeros((0, 4))
    top = np.abs(vals).max() if len(vals) else 0.0
    unit = top / 32767 if top > 0 else 1.0
    q = np.clip(np.round(vals / unit), -32767, 32767).astype(np.int16) if len(vals) else np.zeros((0, 4), np.int16)
    return {"renderer": i, "path": list(path), "names": list(names), "M": M.tolist(), "unit": unit, "q": q, "s0": s0}


# ---------- byte format v2 (DrawnSurface.Parse) ----------

def u8(v):
    assert 0 <= v <= 255, v
    return struct.pack("<B", v)


def text(s):
    b = s.encode("utf-8")
    return u8(len(b)) + b


def path_bytes(path, leaf):
    return u8(len(path)) + b"".join(u8(i) for i in path) + text(leaf)


def leaf_of(names, item):
    return names[-1] if names else item


def encode(entries):
    out = [b"PXDS", struct.pack("<HH", 2, len(entries))]
    assert len(entries) <= 0xFFFF
    for e in entries:
        out.append(text(e["name"]) + u8(1 if e.get("far_end_only") else 0))
        h = e["hand_r"]
        out.append(u8(1) + struct.pack("<7f", *h["pos"], *h["rot"]) if h else u8(0) + struct.pack("<7f", *[0.0] * 7))
        out.append(u8(len(e["renderers"])))
        for r in e["renderers"]:
            out.append(path_bytes(r["path"], leaf_of(r["names"], e["name"])))
            if r["hasMesh"]:
                out.append(u8(1) + struct.pack("<6fI", *r["bounds_centre"], *r["bounds_extents"], r["vertexCount"]))
            else:
                out.append(u8(0))
        out.append(u8(len(e["groups"])))
        for g in e["groups"]:
            assert len(g["q"]) <= 0xFFFF
            out.append(u8(g["renderer"]) + path_bytes(g["path"], leaf_of(g["names"], e["name"])))
            out.append(struct.pack("<fH", g["unit"], len(g["q"])) + np.ascontiguousarray(g["q"], "<i2").tobytes())
    return b"".join(out)


def decode(data):
    """The table's entries; ValueError on anything DrawnSurface.Parse rejects."""
    pos = 0

    def take(fmt):
        nonlocal pos
        n = struct.calcsize(fmt)
        if pos + n > len(data):
            raise ValueError("truncated")
        v = struct.unpack_from(fmt, data, pos)
        pos += n
        return v

    def string():
        nonlocal pos
        (n,) = take("<B")
        if pos + n > len(data):
            raise ValueError("truncated")
        s = data[pos:pos + n].decode("utf-8")
        pos += n
        return s

    def path():
        (d,) = take("<B")
        idx = list(take(f"<{d}B")) if d else []
        return idx, string()

    if data[:4] != b"PXDS":
        raise ValueError("bad magic")
    pos = 4
    version, count = take("<HH")
    if version != 2:
        raise ValueError(f"version {version}")
    entries = []
    for _ in range(count):
        e = {"name": string()}
        (fo,) = take("<B")
        e["far_end_only"] = bool(fo)
        has, *pose = take("<B7f")
        e["hand_r"] = {"pos": pose[:3], "rot": pose[3:]} if has else None
        (nr,) = take("<B")
        e["renderers"] = []
        for _ in range(nr):
            p, leaf = path()
            (hm,) = take("<B")
            r = {"path": p, "leaf": leaf, "hasMesh": bool(hm)}
            if hm:
                v = take("<6fI")
                r.update(bounds_centre=v[:3], bounds_extents=v[3:6], vertexCount=v[6])
            e["renderers"].append(r)
        (ng,) = take("<B")
        e["groups"] = []
        for _ in range(ng):
            (ri,) = take("<B")
            p, leaf = path()
            unit, ns = take("<fH")
            q = np.array(take(f"<{4 * ns}h"), np.int16).reshape(-1, 4)
            if ri >= nr:
                raise ValueError(f"{e['name']}: renderer index {ri} of {nr}")
            if ns and not e["renderers"][ri]["hasMesh"]:
                raise ValueError(f"{e['name']}: spheres on a meshless renderer")
            e["groups"].append({"renderer": ri, "path": p, "leaf": leaf, "unit": unit, "q": q})
        entries.append(e)
    if pos != len(data):
        raise ValueError("trailing bytes")
    return entries


def write_atomic(path, data, mode="wb"):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    tmp = path + ".tmp"
    with open(tmp, mode, **({} if "b" in mode else {"encoding": "utf-8", "newline": ""})) as f:
        f.write(data)
    os.replace(tmp, path)


# ---------- --check ----------

def same(a, b):
    return all(abs(x - y) <= 1e-3 * max(1.0, abs(x)) for x, y in zip(a, b))


def compare(e, fp):
    """Why entry e does not match the game's item (fp from extract.fingerprint), or None: the C# fingerprint's rules."""
    if fp is None:
        return "no such item in the game"
    h, g = e["hand_r"], fp["hand_r"]
    if (h is None) != (g is None):
        return "Hand_R " + ("gone" if g is None else "added")
    if h:
        if np.linalg.norm(np.subtract(h["pos"], g["pos"])) > 0.001:
            return "Hand_R moved"
        dot = min(1.0, abs(float(np.dot(h["rot"], g["rot"]))))
        if np.degrees(2 * np.arccos(dot)) > 0.5:
            return "Hand_R turned"
    live = {tuple(r["path"]): r for r in fp["renderers"]}
    for r in e["renderers"]:
        where = "/".join(map(str, r["path"]))
        leaf = fp["nodes"].get(tuple(r["path"]))
        if leaf is None or leaf != r["leaf"]:
            return f"part {r['leaf']} ({where}) not found"
        g = live.get(tuple(r["path"]))
        if g is None:
            return f"part {r['leaf']} has no mesh renderer"
        if r["hasMesh"]:
            if not g["hasMesh"]:
                return f"part {r['leaf']} lost its mesh"
            if g["vertexCount"] != r["vertexCount"]:
                return f"part {r['leaf']} vertex count {g['vertexCount']} (table {r['vertexCount']})"
            if not same(r["bounds_centre"], g["bounds_centre"]) or not same(r["bounds_extents"], g["bounds_extents"]):
                return f"part {r['leaf']} bounds changed"
    for gr in e["groups"]:
        if fp["nodes"].get(tuple(gr["path"])) != gr["leaf"]:
            return f"frame {gr['leaf']} not found"
    if len(fp["renderers"]) != len(e["renderers"]):
        have = {tuple(r["path"]) for r in e["renderers"]}
        extra = next((r for r in fp["renderers"] if tuple(r["path"]) not in have), None)
        return f"untabled part {'/'.join(extra['names'])}" if extra else "parts changed"
    return None


def check():
    peak = os.environ.get("PEAK_DIR", "")
    version = "unknown"
    try:
        with open(os.path.join(peak, "version.txt"), encoding="utf-8") as f:
            version = f.readline().strip() or "unknown"
    except OSError:
        pass
    print(f"drawn surfaces: game {version}")
    assets = os.path.join(peak, "PEAK_Data", "resources.assets")
    if not peak or not os.path.isfile(assets):
        print(f"drawn surfaces: no {assets}", file=sys.stderr)
        return 2
    try:
        entries = decode(open(BIN, "rb").read())
    except (OSError, ValueError) as ex:
        print(f"drawn surfaces: bad table {BIN}: {ex}", file=sys.stderr)
        return 2
    import UnityPy
    import extract

    env = UnityPy.load(assets)
    if not extract.roots(env):
        print(f"drawn surfaces: no items in {assets}", file=sys.stderr)
        return 2
    bad = []
    for e in entries:
        why = compare(e, extract.fingerprint(env, e["name"]))
        if why:
            bad.append((e["name"], why))
    print(f"drawn surfaces: {len(entries) - len(bad)} of {len(entries)} entries match")
    for name, why in bad:
        print(f"  {name}: {why}; run mise run surfaces")
    return 0


# ---------- main ----------

COLUMNS = ["name", "entry", "reason", "spheres", "groups", "clusters", "fitted", "unfitted", "meshless", "renderer_count",
           "pack_type", "pack_method", "sheet", "near_p90_mm", "near_max_mm", "far_p90_mm", "far_max_mm",
           "int_near_p90_mm", "int_near_max_mm", "int_far_p90_mm", "int_far_max_mm", "protrusion_p90_mm",
           "protrusion_max_mm", "nonorthogonal_frames", "anchors"]


def main(dump):
    rows = list(csv.DictReader(open(NAMES_CSV, encoding="utf-8")))
    seen, tasks = set(), []
    for r in rows:
        if r["name"] in seen:
            continue
        seen.add(r["name"])
        fist = np.array([float(x) for x in r["fist"].split()]) if r.get("fist", "").strip() else None
        tasks.append((r["name"], fist))
    with Pool() as pool:
        results = pool.map(build, tasks, chunksize=1)
    entries = [res["entry"] for res in results if res["entry"] is not None]
    data = encode(entries)
    assert len(decode(data)) == len(entries)
    write_atomic(BIN, data)
    import io

    buf = io.StringIO()
    w = csv.DictWriter(buf, COLUMNS, lineterminator="\n")
    w.writeheader()
    for res in results:
        w.writerow({k: res["row"].get(k, "") for k in COLUMNS})
    write_atomic(CSV_OUT, buf.getvalue(), "w")
    if dump:
        os.makedirs(DUMP, exist_ok=True)
        for res in results:
            if res.get("dump"):
                save_dump(res)
    yes = sum(r["row"]["entry"] == "yes" for r in results)
    fp_only = [r["name"] for r in results if r["row"]["entry"] == "fingerprint only"]
    far_only = [r["name"] for r in results if r["row"]["entry"] == "far end only"]
    out = [(r["name"], r["row"]["reason"]) for r in results if r["row"]["entry"] == "no"]
    print(f"{len(entries)} entries ({yes} with spheres, {len(far_only)} far end only, {len(fp_only)} fingerprint only),"
          f" {len(out)} left out, {len(data)} bytes")
    for n in far_only:
        print(f"  far end only: {n}")
    for n in fp_only:
        print(f"  fingerprint only: {n}")
    for n, why in out:
        print(f"  left out: {n}: {why}")


def save_dump(res):
    """Item-frame spheres per group as the runtime reads them (dequantized), and the anchors."""
    groups = res["dump"]["groups"]
    sph, gi, leaves = [], [], []
    for k, g in enumerate(groups):
        leaves.append("/".join(g["names"]))
        if not len(g["q"]):
            continue
        v = g["q"].astype(float) * g["unit"]
        M = np.array(g["M"])
        sph.append(np.c_[apply(M, v[:, :3]), v[:, 3] * g["s0"]])
        gi.append(np.full(len(v), k))
    np.savez_compressed(os.path.join(DUMP, res["name"].replace("/", "_") + ".npz"),
                        spheres=np.vstack(sph) if sph else np.zeros((0, 4)),
                        group=np.concatenate(gi) if gi else np.zeros(0, np.int64),
                        group_leaf=np.array(leaves), anchors=res["dump"]["anchors"],
                        entry=np.array(res["row"]["entry"]))


if __name__ == "__main__":
    if "--check" in sys.argv[1:]:
        sys.exit(check())
    main("--dump" in sys.argv[1:])
