"""Right-hand forearm depth of grip-points' moved grips against the drawn mesh and the collider hull (HoldGuard's straight
forearm). Grip frame: fingers -Y, forearm +Y, thumb side +Z; the hand bone 0.07 m back along the forearm from the fist."""
import sys
sys.path.insert(0, __import__("os").path.dirname(__import__("os").path.abspath(__file__)))
from paths import REPO, DATA, ITEMS  # noqa: E402
import numpy as np
from ev import mk
from runtime import forearm_points, FOREARM_R, F_BONE

TUBE_BONE = np.array([0.030, -0.030, 0.999])
UP = np.array([0.0, 1.0, 0.0])


def grip_in_bone():
    y = -F_BONE
    z = TUBE_BONE - (TUBE_BONE @ y) * y; z /= np.linalg.norm(z)
    x = np.cross(y, z)
    return np.c_[x, y, z]  # columns: grip axes in bone coords


def from_to(a, b):
    a, b = a / np.linalg.norm(a), b / np.linalg.norm(b)
    v, c = np.cross(a, b), a @ b
    if c < -0.999999:
        p = np.cross(a, [1, 0, 0]) if abs(a[0]) < 0.9 else np.cross(a, [0, 1, 0])
        p /= np.linalg.norm(p)
        return 2 * np.outer(p, p) - np.eye(3)
    K = np.array([[0, -v[2], v[1]], [v[2], 0, -v[0]], [-v[1], v[0], 0]])
    return np.eye(3) + K + K @ K / (1 + c)


def axis_angle(ax, ang):
    ax = ax / np.linalg.norm(ax)
    K = np.array([[0, -ax[2], ax[1]], [ax[2], 0, -ax[0]], [-ax[1], ax[0], 0]])
    return np.eye(3) + np.sin(ang) * K + (1 - np.cos(ang)) * K @ K


def palm_up(front):
    f = front - (front @ UP) * UP
    f = -np.array([0, 0, 1.0]) if f @ f < 1e-8 else f / np.linalg.norm(f)
    z = np.cross(UP, f); z /= np.linalg.norm(z)  # LookRotation(forward=z, up=-f)
    y = -f; x = np.cross(y, z)
    return np.c_[x, y, z]


def depths(it, fist, R):
    wrist = fist + 0.07 * (R @ UP)
    arm = forearm_points(wrist, R @ UP)
    s = it.s
    m = it.mesh.gap(wrist + (arm - wrist) / s) * s
    c = min(it.drawn_cgap(p, wrist) for p in arm)
    return FOREARM_R - m.min(), FOREARM_R - c, it.mesh.gap(wrist + (np.atleast_2d(fist) - wrist) / s)[0] * s


def tilts(R):
    yield 0, R
    for a in range(10, int(__import__("os").environ.get("TMAX", "40")) + 1, 10):
        for ax in (np.array([1.0, 0, 0]), np.array([0, 0, 1.0])):
            for sg in (1, -1):
                Q = R @ axis_angle(ax, np.radians(sg * a))
                if (Q @ [0, 0, 1.0]) @ (R @ [0, 0, 1.0]) >= np.cos(np.radians(30)) - 1e-5:
                    yield a, Q


NECK = {"Antidote": (0, 0.37, 0.24), "Cure-All": (0, 0.19, 0.18), "Balloon": (0, -0.40, 0), "BalloonBunch": (0, -0.30, 0.04),
        "C_Pawn B": (0, -0.155, 0.015), "C_Pawn W": (0, -0.155, 0.015), "C_Pawn_m Variant": (0, -0.155, 0.015),
        "Lantern_Faerie": (0, 0.50, 0)}
SKULL_FRONT = None
B = grip_in_bone()
for name in sys.argv[1:] or list(NECK) + ["Cursed Skull"]:
    it = mk(name)
    gameGrip = it.rotR @ B  # the game hold's grip frame in the item frame
    gfist = it.fistR
    gm, gc, gf = depths(it, gfist, gameGrip)
    if name == "Cursed Skull":
        import csv
        fr = {r["name"]: r for r in csv.DictReader(open(REPO + "/docs/research/item-fronts.csv", encoding="utf-8"))}["Cursed Skull"]
        F = np.array([float(fr["front_x"]), float(fr["front_y"]), float(fr["front_z"])])
        ahead = -0.25 if F[2] < 0 else 0.25
        fist = np.array([0.0, it.lo[1] + 0.05, (it.lo[2] + it.hi[2]) / 2 + ahead * (it.hi[2] - it.lo[2])])
        R = palm_up(F)
        tag = "jaw"
    else:
        fist = np.array(NECK[name], float)
        R = from_to(gameGrip @ [0, 0, 1.0], UP) @ gameGrip
        tag = "moved"
    dm, dc, fm = depths(it, fist, R)
    best = min(((depths(it, fist, Q), a) for a, Q in tilts(R)), key=lambda t: t[0][0])
    bestc = min(((depths(it, fist, Q), a) for a, Q in tilts(R)), key=lambda t: t[0][1])
    print(f"{name:17s} game grip: mesh {gm:+.3f} col {gc:+.3f} | {tag}: mesh {dm:+.3f} col {dc:+.3f} fist-to-mesh {fm:.3f} s={it.s}"
          f" | best tilt (mesh) {best[1]:2d}deg mesh {best[0][0]:+.3f} col {best[0][1]:+.3f} | best tilt (col) {bestc[1]:2d}deg col {bestc[0][1]:+.3f}", flush=True)
