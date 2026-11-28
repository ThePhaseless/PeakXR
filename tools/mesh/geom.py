"""Geometry for the left-hold mesh check: mesh surface distance with an inside test, and convex collider distance."""
import numpy as np


# ---------- triangle mesh ----------

def tri_dist(P, A, B, C):
    """Distance from each of P (Q,3) to each triangle (T,3 each): (Q,T). Ericson, Real-Time Collision Detection 5.1.5."""
    P = P[:, None, :]
    ab, ac = (B - A)[None], (C - A)[None]
    ap = P - A[None]
    d1, d2 = (ab * ap).sum(-1), (ac * ap).sum(-1)
    bp = P - B[None]
    d3, d4 = (ab * bp).sum(-1), (ac * bp).sum(-1)
    cp = P - C[None]
    d5, d6 = (ab * cp).sum(-1), (ac * cp).sum(-1)
    va = d3 * d6 - d5 * d4
    vb = d5 * d2 - d1 * d6
    vc = d1 * d4 - d3 * d2
    denom = va + vb + vc
    with np.errstate(divide="ignore", invalid="ignore"):
        v = np.where(np.abs(denom) > 1e-30, vb / denom, 0.0)
        w = np.where(np.abs(denom) > 1e-30, vc / denom, 0.0)
    Q = A[None] + ab * v[..., None] + ac * w[..., None]  # interior
    # regions
    def setq(mask, val):
        nonlocal Q
        Q = np.where(mask[..., None], val, Q)
    with np.errstate(divide="ignore", invalid="ignore"):
        # edge BC
        m = (va <= 0) & ((d4 - d3) >= 0) & ((d5 - d6) >= 0)
        t = np.clip((d4 - d3) / ((d4 - d3) + (d5 - d6)), 0, 1)
        setq(m, B[None] + (C - B)[None] * np.nan_to_num(t)[..., None])
        # edge AC
        m = (vb <= 0) & (d2 >= 0) & (d6 <= 0)
        t = np.clip(d2 / (d2 - d6), 0, 1)
        setq(m, A[None] + ac * np.nan_to_num(t)[..., None])
        # edge AB
        m = (vc <= 0) & (d1 >= 0) & (d3 <= 0)
        t = np.clip(d1 / (d1 - d3), 0, 1)
        setq(m, A[None] + ab * np.nan_to_num(t)[..., None])
    # vertices
    setq((d6 >= 0) & (d5 <= d6), np.broadcast_to(C[None], Q.shape))
    setq((d3 >= 0) & (d4 <= d3), np.broadcast_to(B[None], Q.shape))
    setq((d1 <= 0) & (d2 <= 0), np.broadcast_to(A[None], Q.shape))
    return np.linalg.norm(P - Q, axis=-1)


def winding(P, A, B, C):
    """Generalised winding number of each point of P against the triangle soup: ~1 inside a closed mesh."""
    a, b, c = A[None] - P[:, None], B[None] - P[:, None], C[None] - P[:, None]
    la, lb, lc = np.linalg.norm(a, axis=-1), np.linalg.norm(b, axis=-1), np.linalg.norm(c, axis=-1)
    det = (a * np.cross(b, c)).sum(-1)
    den = la * lb * lc + (a * b).sum(-1) * lc + (b * c).sum(-1) * la + (c * a).sum(-1) * lb
    return (2 * np.arctan2(det, den)).sum(-1) / (4 * np.pi)


class Mesh:
    def __init__(self, V, T):
        self.V, self.T = V, T
        self.A, self.B, self.C = V[T[:, 0]], V[T[:, 1]], V[T[:, 2]]
        self.lo, self.hi = V.min(0), V.max(0)

    def dist(self, P, chunk=64):
        P = np.atleast_2d(P)
        out = np.empty(len(P))
        for i in range(0, len(P), chunk):
            out[i:i + chunk] = tri_dist(P[i:i + chunk], self.A, self.B, self.C).min(1)
        return out

    def inside(self, P, chunk=64):
        P = np.atleast_2d(P)
        out = np.zeros(len(P), bool)
        for i in range(0, len(P), chunk):
            q = P[i:i + chunk]
            box = np.all((q >= self.lo) & (q <= self.hi), axis=1)
            if box.any():
                w = winding(q[box], self.A, self.B, self.C)
                out[i:i + chunk][box] = np.abs(w) > 0.5
        return out

    def gap(self, P):
        """Distance off the drawn surface, 0 inside (as Collider.ClosestPoint reads a point in a solid)."""
        P = np.atleast_2d(P)
        d = self.dist(P)
        d[self.inside(P)] = 0.0
        return d

    def sample(self, n, rng):
        e1, e2 = self.B - self.A, self.C - self.A
        area = 0.5 * np.linalg.norm(np.cross(e1, e2), axis=1)
        if area.sum() <= 0:
            return self.V.copy()
        idx = rng.choice(len(area), size=n, p=area / area.sum())
        u, v = rng.random(n), rng.random(n)
        flip = u + v > 1
        u[flip], v[flip] = 1 - u[flip], 1 - v[flip]
        return self.A[idx] + e1[idx] * u[:, None] + e2[idx] * v[:, None]


# ---------- colliders (convex) ----------

def closest_on_hull(p, V, iters=64):
    """Closest point of the convex hull of V to p (GJK with a brute-force sub-simplex step)."""
    def support(d):
        return V[np.argmax(V @ d)]

    def closest_simplex(S):
        best, bestd, bestS = None, np.inf, None
        n = len(S)
        for mask in range(1, 1 << n):
            sub = [S[i] for i in range(n) if mask >> i & 1]
            x0 = sub[0]
            if len(sub) == 1:
                q, lam = x0, np.array([1.0])
            else:
                E = np.array([s - x0 for s in sub[1:]]).T
                G = E.T @ E
                try:
                    c = np.linalg.solve(G, E.T @ (p - x0))
                except np.linalg.LinAlgError:
                    continue
                lam = np.r_[1 - c.sum(), c]
                if (lam < -1e-12).any():
                    continue
                q = x0 + E @ c
            d = np.dot(q - p, q - p)
            if d < bestd:
                best, bestd, bestS = q, d, sub
        return best, bestS

    v = V[np.argmin(((V - p) ** 2).sum(1))]
    S = [v]
    for _ in range(iters):
        d = p - v
        dn = np.dot(d, d)
        if dn < 1e-18:
            return p.copy()
        w = support(d)
        if np.dot(w - v, d) <= 1e-10 * max(1.0, np.sqrt(dn)) or any(np.allclose(w, s) for s in S):
            return v
        S.append(w)
        v, S = closest_simplex(S)
        if len(S) == 4:
            return p.copy()  # p inside the tetrahedron
    return v


class Collider:
    def __init__(self, d):
        M = np.array(d["M"])
        self.kind = d["type"]
        A, t = M[:3, :3], M[:3, 3]
        scale = np.linalg.norm(A, axis=0)
        if self.kind == "BoxCollider":
            c, s = np.array(d["center"]), np.array(d["size"])
            self.c = A @ c + t
            self.axes = A * s  # columns: full edge vectors
        elif self.kind == "SphereCollider":
            self.c = A @ np.array(d["center"]) + t
            self.r = d["radius"] * scale.max()
        elif self.kind == "CapsuleCollider":
            k = d["direction"]
            others = [i for i in range(3) if i != k]
            self.r = d["radius"] * scale[others].max()
            half = max(d["height"] * 0.5 * scale[k] - self.r, 0.0)
            ax = A[:, k] / scale[k]
            c = A @ np.array(d["center"]) + t
            self.a, self.b = c - ax * half, c + ax * half
        else:
            self.V = np.array(d["verts"])
            self.convex = d.get("convex", True)

    def closest(self, p):
        if self.kind == "BoxCollider":
            u = np.linalg.solve(self.axes, p - self.c)
            return self.c + self.axes @ np.clip(u, -0.5, 0.5)
        if self.kind == "SphereCollider":
            d = p - self.c
            n = np.linalg.norm(d)
            return p.copy() if n <= self.r else self.c + d * (self.r / n)
        if self.kind == "CapsuleCollider":
            ab = self.b - self.a
            L = np.dot(ab, ab)
            t = 0.0 if L < 1e-12 else np.clip(np.dot(p - self.a, ab) / L, 0, 1)
            q = self.a + ab * t
            d = p - q
            n = np.linalg.norm(d)
            return p.copy() if n <= self.r else q + d * (self.r / n)
        return closest_on_hull(p, self.V)


class Colliders:
    def __init__(self, ds):
        self.cs = [Collider(d) for d in ds if d["type"] != "MeshCollider" or d.get("verts")]

    def gap(self, p):
        """(distance, closest point) as ItemHoldInfo.Gap reads the item's solid colliders."""
        best, bq = np.inf, p
        for c in self.cs:
            q = c.closest(p)
            d = np.linalg.norm(q - p)
            if d < best:
                best, bq = d, q
        return best, bq
