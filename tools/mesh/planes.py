"""Symmetry planes of a point sample: coarse scan over normals, then ICP on mirror pairs."""
import numpy as np
from runtime import Plane


def fib_hemisphere(n):
    i = np.arange(n) + 0.5
    phi = np.arccos(1 - i / n)  # z >= 0 hemisphere
    th = np.pi * (1 + 5 ** 0.5) * i
    v = np.c_[np.cos(th) * np.sin(phi), np.sin(th) * np.sin(phi), np.cos(phi)]
    return v


def nn_dist(P, S, chunk=512):
    out = np.empty(len(P)); idx = np.empty(len(P), np.int64)
    s2 = (S * S).sum(1)
    for i in range(0, len(P), chunk):
        q = P[i:i + chunk]
        d2 = (q * q).sum(1)[:, None] - 2 * q @ S.T + s2[None]
        j = d2.argmin(1)
        idx[i:i + chunk] = j
        out[i:i + chunk] = np.sqrt(np.maximum(d2[np.arange(len(q)), j], 0))
    return out, idx


def asym(plane, pts, surf):
    """Mean distance from the reflected points to the surface sample, metres."""
    return float(nn_dist(plane.reflect(pts), surf)[0].mean())


def icp(plane, pts, surf, iters=20, trim=0.8):
    for _ in range(iters):
        d, j = nn_dist(plane.reflect(pts), surf)
        keep = d <= np.quantile(d, trim)
        p, q = pts[keep], surf[j[keep]]
        # q is p's mirror image: p - q along n, (p + q)/2 on the plane
        D = p - q
        D = D[np.linalg.norm(D, axis=1) > 1e-4]
        if len(D) < 10:
            break
        w, v = np.linalg.eigh(D.T @ D)
        n = v[:, -1]
        if n @ plane.n < 0:
            n = -n
        m = (p + q) / 2
        new = Plane(n, float(np.median(m @ n)))
        if np.abs(new.n @ plane.n) > 1 - 1e-7 and abs(new.d - plane.d) < 1e-5:
            plane = new
            break
        plane = new
    return plane


def best_planes(pts, surf, extra=(), coarse=300, keep=6, rng=None, sub=400, centre=None):
    """Planes the points are most even about, best first: [(asym, plane)]."""
    rng = rng or np.random.default_rng(0)
    q = pts if len(pts) <= sub else pts[rng.choice(len(pts), sub, replace=False)]
    c = pts.mean(0) if centre is None else centre
    cands = [Plane.through(n, c) for n in fib_hemisphere(coarse)] + list(extra)
    sc = np.array([asym(p, q, surf) for p in cands])
    order = np.argsort(sc)
    chosen = []
    for k in order:
        p = cands[k]
        if all(abs(p.n @ o.n) < 0.97 for o in chosen):
            chosen.append(p)
        if len(chosen) >= keep:
            break
    for p in extra:
        chosen.append(p)
    refined = []
    for p in chosen:
        r = icp(p, pts, surf)
        refined.append((asym(r, pts, surf), r))
    refined.sort(key=lambda t: t[0])
    return refined
