"""Read-only: every holdable item's drawn mesh and active colliders in the item root's frame, plus its grips, and
every drawn part's fingerprint and held-pose state (fingerprint, pack_state) for the drawn-surface table (#261).
Usage: extract.py <PEAK_DIR> <names.csv (column name)> <out dir>"""
import sys, os, csv, json, struct
import numpy as np
import UnityPy
from UnityPy.helpers.MeshHelper import MeshHandler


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




HANDS = ("Hand_R", "Hand_L")
ROCKETPACK = 4  # BackpackSlot.BackpackType: None, Backpack, Fannypack, Jetpack, Rocketpack (BackpackSlot.cs:6-13)


def counted(top_child, name):
    """Whether a MeshRenderer or SkinnedMeshRenderer counts as a drawn part: not under the depth-1 preview hands
    (top_child is the root's direct child on its path, None on the root) and not one PeakXR adds. Copy of Core
    DrawnSurface.Counted (src/PeakXR.Core/DrawnSurface.cs, written with it on feat/mesh-surfaces): change both."""
    return top_child not in HANDS and not name.startswith("PeakXR")


def tree(tf):
    """Every transform under the root tf, inactive subtrees included, in GetChild pre-order: its transform, GameObject,
    child-index path, names from depth 1 and matrix in the root's frame (root's own TRS excluded)."""
    out = []

    def walk(t, path, names, M):
        go = t.m_GameObject.read()
        names = names + (go.m_Name,) if path else ()
        out.append({"tf": t, "go": go, "go_id": t.m_GameObject.path_id, "path": path, "names": names, "M": M})
        for i, ch in enumerate(t.m_Children):
            ct = ch.read()
            walk(ct, path + (i,), names, M @ trs(ct))

    walk(tf, (), (), np.eye(4))
    return out


_roots = {}


def roots(env):
    """Item root GameObjects by name: a root transform with a MonoBehaviour, the first of a name wins."""
    if id(env) not in _roots:
        found = {}
        for o in env.objects:
            if o.type.name != "GameObject":
                continue
            go = o.read()
            if go.m_Name in found:
                continue
            comps = [c.component for c in go.m_Component]
            tf = [c for c in comps if c.type.name == "Transform"]
            if not tf or tf[0].read().m_Father.path_id != 0 or not any(c.type.name == "MonoBehaviour" for c in comps):
                continue
            found[go.m_Name] = (go, tf[0].read())
        _roots[id(env)] = found
    return _roots[id(env)]


def pack_state(env, root, nodes=None):
    """A pack's (an item with a Backpack MonoBehaviour) groundMesh and heldMesh GameObjects and backpackType, or None.
    The asset carries no type tree for scripts, so the fields come from the raw data's last 32 bytes: Backpack's own
    fields follow all of Item's, in Backpack.cs:12-22 order (backpackSlots, openRadialMenuTime, groundMesh, heldMesh,
    slotCount, backpackType), every one fixed-size and 4-byte aligned. The read is kept when both PPtrs (file 0) are
    GameObjects under the root, slotCount is 0-16 (the Jetpack and Rocketpack have 0) and backpackType is in the enum;
    otherwise the parts are found by name (Mesh_Ground, Mesh_Worn) and only the item named Rocketpack is type 4."""
    if nodes is None:
        nodes = tree([c.component for c in root.m_Component if c.component.type.name == "Transform"][0].read())
    by_go = {n["go_id"]: n for n in nodes if n["path"]}
    for c in root.m_Component:
        if c.component.type.name != "MonoBehaviour":
            continue
        ob = c.component.deref()
        mb = ob.read(check_read=False)
        if not mb.m_Script.path_id or mb.m_Script.read().m_ClassName != "Backpack":
            continue
        raw = ob.get_raw_data()
        gf, gp, hf, hp, slots, kind = struct.unpack("<iqiqii", raw[-32:]) if len(raw) >= 32 else (1, 0, 1, 0, -1, -1)
        if gf == 0 and hf == 0 and gp in by_go and hp in by_go and 0 <= slots <= 16 and 0 <= kind <= ROCKETPACK:
            ground, held, method = by_go[gp], by_go[hp], "pptr"
        else:
            named = lambda leaf: next((n for n in nodes if n["path"] and n["go"].m_Name == leaf), None)
            ground, held, method = named("Mesh_Ground"), named("Mesh_Worn"), "names"
            kind = ROCKETPACK if root.m_Name == "Rocketpack" else None
        part = lambda n: ("/".join(n["names"]), list(n["path"])) if n else (None, None)
        (gn, gpath), (hn, hpath) = part(ground), part(held)
        return {"ground": gn, "held": hn, "ground_path": gpath, "held_path": hpath, "type": kind, "method": method}
    return None


mesh_infos = {}


def mesh_info(pp):
    """A Mesh's own serialized vertex count and bounds (m_LocalAABB, what sharedMesh.bounds returns), mesh space."""
    if pp.path_id not in mesh_infos:
        m = pp.read()
        a = m.m_LocalAABB
        n = m.m_VertexData.m_VertexCount if m.m_VertexData is not None else 0
        mesh_infos[pp.path_id] = (int(n) or len(mesh(pp)[0]), [a.m_Center.x, a.m_Center.y, a.m_Center.z], [a.m_Extent.x, a.m_Extent.y, a.m_Extent.z])
    return mesh_infos[pp.path_id]


def fingerprint(env, name, geometry=False):
    """Item `name`'s drawn parts as the drawn-surface table records them, or None when no such item root exists.
    Every counted renderer (counted) in hierarchy order, inactive subtrees included, with its kind at the held pose:
    every GameObject's prefab m_IsActive, except a pack's heldMesh set active and groundMesh inactive unless it is the
    Rocketpack (Backpack.Update, Backpack.cs:37-45). SKIP_PARTS is applied by surfaces.py. With geometry, a part with a
    mesh also carries its vertices posed in the item frame and triangles, and a skinned one its bones."""
    r = roots(env).get(name)
    return None if r is None else _fingerprint(*r, geometry)


def _fingerprint(go, tf, geometry):
    nodes = tree(tf)
    pack = pack_state(None, go, nodes)
    override = {}
    if pack and pack["type"] != ROCKETPACK:
        if pack["held_path"] is not None:
            override[tuple(pack["held_path"])] = True
        if pack["ground_path"] is not None:
            override[tuple(pack["ground_path"])] = False
    by_path = {}
    for n in nodes:
        own = bool(n["go"].m_IsActive)
        parent = by_path.get(n["path"][:-1])
        n["active_prefab"] = True if parent is None else parent["active_prefab"] and own
        n["active_held"] = True if parent is None else parent["active_held"] and override.get(n["path"], own)
        by_path[n["path"]] = n
    hand = next((n for n in nodes if len(n["path"]) == 1 and n["go"].m_Name == "Hand_R"), None)
    hand_r = None
    if hand:
        p, q = hand["tf"].m_LocalPosition, hand["tf"].m_LocalRotation
        hand_r = {"pos": [p.x, p.y, p.z], "rot": [q.x, q.y, q.z, q.w]}
    tf_path = {}
    for n in nodes:
        for c in n["go"].m_Component:
            if c.component.type.name in ("Transform", "RectTransform"):
                tf_path[c.component.path_id] = n
    rends = []
    for n in nodes:
        leaf = n["go"].m_Name
        if not counted(n["names"][0] if n["names"] else None, leaf):
            continue
        comps = {c.component.type.name: c.component for c in n["go"].m_Component}
        for t in ("MeshRenderer", "SkinnedMeshRenderer"):
            if t not in comps:
                continue
            rend = comps[t].read()
            pp = rend.m_Mesh if t == "SkinnedMeshRenderer" else (comps["MeshFilter"].read().m_Mesh if "MeshFilter" in comps else None)
            has = pp is not None and pp.path_id != 0
            enabled = bool(rend.m_Enabled)
            if not has:
                kind, why = "meshless", ""
            elif n["active_held"] and enabled:
                kind, why = "fitted", ""
            else:
                kind = "unfitted"
                why = ("held-pose override" if n["active_prefab"] else "inactive") if not n["active_held"] else "disabled"
            d = {"path": list(n["path"]), "names": list(n["names"]), "leaf": leaf, "type": t, "hasMesh": has,
                 "enabled": enabled, "active_prefab": n["active_prefab"], "active_held": n["active_held"],
                 "kind": kind, "why": why, "M": n["M"].tolist()}
            if has:
                d["vertexCount"], d["bounds_centre"], d["bounds_extents"] = mesh_info(pp)
            if has and geometry:
                V, T, bw, bi, bind = mesh(pp)
                d["V"], d["T"] = apply(n["M"], V), T
                bones = [tf_path.get(b.path_id) for b in getattr(rend, "m_Bones", None) or []]
                if t == "SkinnedMeshRenderer" and bones and all(bones) and bw is not None and bind:
                    P = np.zeros_like(V)
                    for j, b in enumerate(bones):
                        w = (bw * (bi == j)).sum(1)
                        if w.any():
                            P += w[:, None] * apply(b["M"] @ bind[j], V)
                    d["V"], d["bi"], d["bw"] = P, bi, bw
                    d["bone_paths"] = [list(b["path"]) for b in bones]
                    d["bone_names"] = [list(b["names"]) for b in bones]
                    d["bone_M"] = [b["M"].tolist() for b in bones]
                    rb = tf_path.get(rend.m_RootBone.path_id) if rend.m_RootBone.path_id else None
                    d["root_bone"] = list(rb["path"]) if rb else None
                    d["root_bone_names"] = list(rb["names"]) if rb else None
                    d["root_bone_M"] = rb["M"].tolist() if rb else None
            rends.append(d)
    return {"name": go.m_Name, "hand_r": hand_r, "renderers": rends, "pack": pack,
            "nodes": {n["path"]: n["go"].m_Name for n in nodes}}


if __name__ == "__main__":
    peak, names_csv, out = sys.argv[1], sys.argv[2], sys.argv[3]
    names = {r["name"] for r in csv.DictReader(open(names_csv, encoding="utf-8"))}
    env = UnityPy.load(peak + "/PEAK_Data/resources.assets")
    os.makedirs(out, exist_ok=True)
    found = set()
    census = {"counted": 0, "inactive": 0, "meshless": 0, "disabled": 0}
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
        fp = _fingerprint(go, tf[0].read(), True)
        safe = go.m_Name.replace("/", "_")
        extra = {}
        for i, r in enumerate(fp["renderers"]):
            census["counted"] += 1
            census["inactive"] += not r["active_prefab"]
            census["meshless"] += not r["hasMesh"]
            census["disabled"] += not r["enabled"]
            for k in ("V", "T", "bi", "bw"):
                if k in r:
                    extra[f"pa{i}_{k}"] = r.pop(k)
        np.savez_compressed(
            os.path.join(out, safe + ".npz"),
            V=np.vstack([p[1] for p in acc["parts"]]) if acc["parts"] else np.zeros((0, 3)),
            T=np.vstack([p[2] + sum(len(q[1]) for q in acc["parts"][:i]) for i, p in enumerate(acc["parts"])]) if acc["parts"] else np.zeros((0, 3), np.int64),
            part_sizes=np.array([len(p[1]) for p in acc["parts"]]),
            **extra,
        )
        json.dump({"name": go.m_Name, "parts": [p[0] for p in acc["parts"]], "colliders": acc["colliders"], "grips": acc["grips"], "flags": sorted(acc["flags"]), "bounds": [np.vstack(acc["bounds"]).min(0).tolist(), np.vstack(acc["bounds"]).max(0).tolist()] if acc["bounds"] else None,
                   "hand_r": fp["hand_r"], "parts_all": fp["renderers"], "pack": fp["pack"]},
                  open(os.path.join(out, safe + ".json"), "w", encoding="utf-8"))
        if fp["pack"]:
            p = fp["pack"]
            print(f"pack {go.m_Name}: type {p['type']}, ground {p['ground']}, held {p['held']} ({p['method']})")
    print("drawn parts:", " ".join(f"{k}={v}" for k, v in census.items()))
    print(len(found), "items;", "missing:", sorted(names - found))
