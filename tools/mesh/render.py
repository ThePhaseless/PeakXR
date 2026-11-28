"""Side-by-side point-splat renders of a hold: the right hold and left holds flipped back into the right hand's frame,
so a good left hold looks like the right one. Usage: render.py <item> <out.png> [plane spec 'nx ny nz d[:mode]']..."""
import sys
sys.path.insert(0, __import__("os").path.dirname(__import__("os").path.abspath(__file__)))
from paths import REPO, DATA, ITEMS  # noqa: E402
import zlib, struct
import numpy as np
from ev import mk
from runtime import Plane, F_BONE, forearm_points

W = 260


def png(path, img):
    h, w, _ = img.shape
    raw = b"".join(b"\x00" + img[y].tobytes() for y in range(h))
    chunk = lambda t, d: struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d) & 0xFFFFFFFF)
    open(path, "wb").write(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 2, 0, 0, 0)) + chunk(b"IDAT", zlib.compress(raw, 6)) + chunk(b"IEND", b""))


def view(P, N, cam_dir, up, centre, scale, colour, hand_pts):
    f = cam_dir / np.linalg.norm(cam_dir)
    r = np.cross(up, f); r /= np.linalg.norm(r)
    u = np.cross(f, r)
    img = np.full((W, W, 3), 245, np.uint8)
    zb = np.full((W, W), np.inf)
    def splat(Q, cols, rad):
        d = Q - centre
        x = ((d @ r) / scale * 0.5 + 0.5) * W
        y = (0.5 - (d @ u) / scale * 0.5) * W
        z = d @ f
        xs, ys, zs, cs = [], [], [], []
        for dx in range(-rad, rad + 1):
            for dy in range(-rad, rad + 1):
                xs.append((x + dx).astype(int)); ys.append((y + dy).astype(int)); zs.append(z); cs.append(cols)
        xs, ys, zs, cs = np.concatenate(xs), np.concatenate(ys), np.concatenate(zs), np.concatenate(cs)
        ok = (xs >= 0) & (xs < W) & (ys >= 0) & (ys < W)
        xs, ys, zs, cs = xs[ok], ys[ok], zs[ok], cs[ok]
        o = np.argsort(-zs)
        img[ys[o], xs[o]] = cs[o]
        # the z-buffer for later layers: nearest z per pixel
        zmin = np.full((W, W), np.inf); np.minimum.at(zmin, (ys, xs), zs)
        zb[:] = np.minimum(zb, zmin)
    shade = np.clip(np.abs(N @ f), 0.2, 1.0)[:, None]
    splat(P, (np.array(colour)[None] * shade).astype(np.uint8), 1)
    hp, hc = hand_pts
    splat(hp, hc, 2)
    return img


def main():
    name, out = sys.argv[1], sys.argv[2]
    it = mk(name)
    rng = np.random.default_rng(3)
    m = it.mesh
    e1, e2 = m.B - m.A, m.C - m.A
    area = 0.5 * np.linalg.norm(np.cross(e1, e2), axis=1)
    idx = rng.choice(len(area), size=40000, p=area / area.sum())
    uu, vv = rng.random(40000), rng.random(40000)
    fl = uu + vv > 1; uu[fl], vv[fl] = 1 - uu[fl], 1 - vv[fl]
    P = m.A[idx] + e1[idx] * uu[:, None] + e2[idx] * vv[:, None]
    N = np.cross(e1, e2)[idx]; N /= np.linalg.norm(N, axis=1, keepdims=True) + 1e-12
    # the hand in the right hold, item frame: grip (wrist) red, fist blue, forearm grey
    arm = forearm_points(it.gripR, it.toward_elbow())
    hand = np.vstack([np.linspace(it.gripR, it.fistR, 8), arm])
    hc = np.array([[200, 30, 30]] * 4 + [[30, 60, 220]] * 4 + [[90, 90, 90]] * len(arm), np.uint8)
    holds = [("right", None, None)]
    for spec in sys.argv[3:]:
        a = [float(x) for x in spec.split(":")[0].split()]
        mode = spec.split(":")[1] if ":" in spec else "runtime"
        pl = Plane(a[:3], a[3])
        sh = np.zeros(3) if mode == "none" else it.shift_across(pl)
        if mode == "runtime":
            sh, _ = it.clear(pl, sh)
        holds.append((spec, pl, sh))
    centre = it.fistR
    scale = max(0.35, float(np.linalg.norm(it.hi - it.lo)) * 0.6)
    toward = it.toward_elbow()
    side = np.cross(toward, it.rotR @ np.array([0, 0, 1.0]))
    if np.linalg.norm(side) < 1e-3:
        side = np.cross(toward, [0, 1, 0])
    cams = [(toward + 0.4 * it.rotR @ np.array([0, 0, 1.0]), it.rotR @ np.array([0, 0, 1.0])), (side, toward)]
    import os
    if os.environ.get('AXES'):
        cams = [(np.array([0, 0, 1.0]), np.array([0, 1.0, 0])), (np.array([1.0, 0, 0]), np.array([0, 1.0, 0])), (np.array([0, 1.0, 0]), np.array([0, 0, 1.0]))]
        centre = (it.lo + it.hi) / 2
    rows = []
    for cam, up in cams:
        tiles = []
        for _, pl, sh in holds:
            if pl is None:
                Q, NQ = P, N
            else:
                # item as the left hand holds it, flipped back into the right hand's frame: S(q - shift)
                Q = pl.reflect(P - sh)
                NQ = N - 2 * (N @ pl.n)[:, None] * pl.n
            tiles.append(view(Q, NQ, np.asarray(cam, float), np.asarray(up, float), centre, scale, (230, 170, 60), (hand, hc)))
            tiles.append(np.full((W, 4, 3), 0, np.uint8))
        rows.append(np.hstack(tiles))
        rows.append(np.full((4, rows[-1].shape[1], 3), 0, np.uint8))
    png(out, np.vstack(rows))
    print("wrote", out, [h[0] for h in holds])


if __name__ == "__main__":
    main()
