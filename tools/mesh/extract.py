"""Read-only: every holdable item's drawn mesh and active colliders in the item root's frame, plus its grips.
Usage: extract.py <PEAK_DIR> <names.csv (column name)> <out dir>"""
import sys, os, csv, json
import numpy as np
import UnityPy
from UnityPy.helpers.MeshHelper import MeshHandler

peak, names_csv, out = sys.argv[1], sys.argv[2], sys.argv[3]
names = {r["name"] for r in csv.DictReader(open(names_csv, encoding="utf-8"))}
env = UnityPy.load(peak + "/PEAK_Data/resources.assets")


def qmat(q):
    x, y, z, w = q.x, q.y, q.z, q.w
    return np.array([
        [1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
        [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
        [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)],
    ])


def trs(tf):
    M = np.eye(4)
    s, p = tf.m_LocalScale, tf.m_LocalPosition
    M[:3, :3] = qmat(tf.m_LocalRotation) @ np.diag([s.x, s.y, s.z])
    M[:3, 3] = [p.x, p.y, p.z]
    return M


meshes = {}


def mesh(pp):
    if pp.path_id not in meshes:
        m = pp.read()
        h = MeshHandler(m)
        h.process()
        V = np.array(h.m_Vertices, dtype=float).reshape(-1, 3)
        T = np.array([t for sub in h.get_triangles() for t in sub], dtype=np.int64).reshape(-1, 3)
        bi = np.array(h.m_BoneIndices, dtype=np.int64).reshape(len(V), -1) if h.m_BoneIndices is not None and len(h.m_BoneIndices) else None
        bw = np.array(h.m_BoneWeights, dtype=float).reshape(len(V), -1) if h.m_BoneWeights is not None and len(h.m_BoneWeights) else None
        if bw is None and bi is not None:
            bw = np.zeros(bi.shape); bw[:, 0] = 1.0  # one bone a vertex, weight 1
        bind = [np.array([[getattr(b, f"e{r}{c}") for c in range(4)] for r in range(4)]) for b in (m.m_BindPose or [])]
        meshes[pp.path_id] = (V, T, bw, bi, bind)
    return meshes[pp.path_id]


def world_of(tf):
    """Transform matrix of tf in the root's frame (root's own TRS excluded)."""
    chain = []
    t = tf
    while t.m_Father.path_id != 0:
        chain.append(t)
        t = t.m_Father.read()
    M = np.eye(4)
    for c in reversed(chain):
        M = M @ trs(c)
    return M


def apply(M, V):
    return (np.c_[V, np.ones(len(V))] @ M.T)[:, :3]


def collect(tf, M, depth, acc, under_hand):
    go = tf.m_GameObject.read()
    if depth > 0 and not go.m_IsActive:
        return
    name = go.m_Name
    hand = under_hand or (depth == 1 and name in ("Hand_R", "Hand_L"))
    for c in go.m_Component:
        t = c.component.type.name
        if t == "Transform":
            continue
        if hand:
            continue  # preview hands (HandVisual.Awake hides them)
        if t == "MeshFilter":
            mf = c.component.read()
            rend = [x.component for x in go.m_Component if x.component.type.name == "MeshRenderer"]
            if mf.m_Mesh.path_id and rend and rend[0].read().m_Enabled:
                V, T, *_ = mesh(mf.m_Mesh)
                acc["parts"].append((name, apply(M, V), T))
                lo, hi = V.min(0), V.max(0)
                corners = np.array([[(lo, hi)[i >> k & 1][k] for k in range(3)] for i in range(8)])
                acc["bounds"].append(apply(M, corners))
        elif t == "SkinnedMeshRenderer":
            r = c.component.read()
            if not r.m_Enabled or not r.m_Mesh.path_id:
                continue
            V, T, bw, bi, bind = mesh(r.m_Mesh)
            bones = [b.read() for b in r.m_Bones]
            frame = world_of(r.m_RootBone.read()) if r.m_RootBone.path_id else M
            c0, e0 = r.m_AABB.m_Center, r.m_AABB.m_Extent
            lo, hi = np.array([c0.x - e0.x, c0.y - e0.y, c0.z - e0.z]), np.array([c0.x + e0.x, c0.y + e0.y, c0.z + e0.z])
            corners = np.array([[(lo, hi)[i >> k & 1][k] for k in range(3)] for i in range(8)])
            acc["bounds"].append(apply(frame, corners))
            if bones and bw is not None and bind:
                P = np.zeros_like(V)
                for j, b in enumerate(bones):
                    Bj = world_of(b) @ bind[j]
                    w = (bw * (bi == j)).sum(1)
                    if w.any():
                        P += w[:, None] * apply(Bj, V)
                acc["parts"].append((name + "#skinned", P, T))
                acc["flags"].add("skinned")
            else:
                acc["parts"].append((name, apply(M, V), T))
        elif t in ("BoxCollider", "SphereCollider", "CapsuleCollider", "MeshCollider"):
            col = c.component.read()
            d = {"type": t, "name": name, "M": M.tolist(), "enabled": bool(col.m_Enabled), "trigger": bool(col.m_IsTrigger)}
            if t == "BoxCollider":
                d.update(center=[col.m_Center.x, col.m_Center.y, col.m_Center.z], size=[col.m_Size.x, col.m_Size.y, col.m_Size.z])
            elif t == "SphereCollider":
                d.update(center=[col.m_Center.x, col.m_Center.y, col.m_Center.z], radius=col.m_Radius)
            elif t == "CapsuleCollider":
                d.update(center=[col.m_Center.x, col.m_Center.y, col.m_Center.z], radius=col.m_Radius, height=col.m_Height, direction=col.m_Direction)
            else:
                d.update(convex=bool(col.m_Convex))
                if col.m_Mesh.path_id:
                    V, *_ = mesh(col.m_Mesh)
                    d["verts"] = apply(M, V).tolist()
            acc["colliders"].append(d)
    if depth == 1 and name in ("Hand_R", "Hand_L"):
        acc["grips"][name] = {"pos": M[:3, 3].tolist(), "rot": M[:3, :3].tolist()}
    for ch in tf.m_Children:
        ct = ch.read()
        collect(ct, M @ trs(ct), depth + 1, acc, hand)


os.makedirs(out, exist_ok=True)
found = set()
for o in env.objects:
    if o.type.name != "GameObject":
        continue
    go = o.read()
    if go.m_Name not in names or go.m_Name in found:
        continue
    comps = [c.component for c in go.m_Component]
    tf = [c for c in comps if c.type.name == "Transform"]
    if not tf or tf[0].read().m_Father.path_id != 0 or not any(c.type.name == "MonoBehaviour" for c in comps):
        continue
    found.add(go.m_Name)
    acc = {"parts": [], "colliders": [], "grips": {}, "flags": set(), "bounds": []}
    collect(tf[0].read(), np.eye(4), 0, acc, False)
    safe = go.m_Name.replace("/", "_")
    np.savez_compressed(
        os.path.join(out, safe + ".npz"),
        V=np.vstack([p[1] for p in acc["parts"]]) if acc["parts"] else np.zeros((0, 3)),
        T=np.vstack([p[2] + sum(len(q[1]) for q in acc["parts"][:i]) for i, p in enumerate(acc["parts"])]) if acc["parts"] else np.zeros((0, 3), np.int64),
        part_sizes=np.array([len(p[1]) for p in acc["parts"]]),
    )
    json.dump({"name": go.m_Name, "parts": [p[0] for p in acc["parts"]], "colliders": acc["colliders"], "grips": acc["grips"], "flags": sorted(acc["flags"]), "bounds": [np.vstack(acc["bounds"]).min(0).tolist(), np.vstack(acc["bounds"]).max(0).tolist()] if acc["bounds"] else None},
              open(os.path.join(out, safe + ".json"), "w", encoding="utf-8"))
print(len(found), "items;", "missing:", sorted(names - found))
