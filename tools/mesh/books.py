"""Read-only: the two books' cover bones, bind poses, bookTransform chain and open clips, and the edge and tray hand
points measured on the drawn mesh (docs/research/book-grips.md, #221, #185).
Usage: books.py <PEAK_DIR> [out.csv]   prints the report; with out.csv also writes the table.

Frames: "item" is the item root at game size (root TRS excluded), "book" is the frame U3/U4 read points in (the item
root for BookOfBones, `Guidebook.bookTransform`'s own local frame for the Guidebook), "bone" is a cover bone's own
local frame. The mesh helpers (qmat, trs, mesh) are extract.py's, copied because extract.py runs at import."""
import sys, os, csv, struct, zlib, json
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import numpy as np
import UnityPy
from UnityPy.helpers.MeshHelper import MeshHandler
from geom import Mesh
from runtime import forearm_points, FOREARM_R, F_BONE, WRIST_BACK

BOOKS = ("BookOfBones", "Guidebook")
OPEN_CLIP = {"BookOfBones": "BookOfBonesOpen", "Guidebook": "Guidebook_Open"}
CLOSED_CLIP = {"BookOfBones": "BookOfBonesClosed", "Guidebook": "Guidebook_Closed"}
# HeldItemScale.Bind (src/PeakXR/Avatar/HeldItemScale.cs:91-103) exempts these classes (and glider holds); every other
# held item is drawn at AvatarConfig's HeldItemScale (default 0.75, AvatarConfig.cs:55). Read on the root's components.
EXEMPT = {"Action_Passport", "Action_Guidebook", "Guidebook", "Action_ShowBinocularOverlay", "Parasol", "Lantern", "Candle",
          "Flare", "Action_Torch"}
DEFAULT_SCALE = 0.75
SEAT_GAP = 0.01  # the fist seats this far off the drawn surface
TUBE_BONE = np.array([0.030, -0.030, 0.999])  # moved.py: the grip tube in bone coordinates
FIST_IN_BONE = WRIST_BACK * F_BONE  # runtime.py: the fist 0.07 m from the hand bone
ATTR = {1: "position", 2: "rotation", 3: "scale", 4: "euler"}


# ---------- extract.py's helpers ----------

def qmat(q):
    x, y, z, w = q
    return np.array([
        [1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
        [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
        [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)],
    ])


def trs(p, q, s):
    M = np.eye(4)
    M[:3, :3] = qmat(q) @ np.diag(s)
    M[:3, 3] = p
    return M


def apply(M, V):
    return (np.c_[V, np.ones(len(V))] @ M.T)[:, :3]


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
            bw = np.zeros(bi.shape); bw[:, 0] = 1.0
        bind = [np.array([[getattr(b, f"e{r}{c}") for c in range(4)] for r in range(4)]) for b in (m.m_BindPose or [])]
        meshes[pp.path_id] = (V, T, bw, bi, bind)
    return meshes[pp.path_id]


# ---------- small maths ----------

def unit(v):
    v = np.asarray(v, float)
    return v / np.linalg.norm(v)


def euler_q(e):
    """Unity's Quaternion.Euler (degrees, applied z, then x, then y)."""
    def ax(a, i):
        h = np.radians(a) / 2
        q = np.zeros(4); q[i] = np.sin(h); q[3] = np.cos(h)
        return q
    return qmul(ax(e[1], 1), qmul(ax(e[0], 0), ax(e[2], 2)))


def qmul(a, b):
    ax, ay, az, aw = a; bx, by, bz, bw = b
    return np.array([aw * bx + ax * bw + ay * bz - az * by, aw * by - ax * bz + ay * bw + az * bx,
                     aw * bz + ax * by - ay * bx + az * bw, aw * bw - ax * bx - ay * by - az * bz])


def angle(a, b):
    return float(np.degrees(np.arccos(np.clip(unit(a) @ unit(b), -1, 1))))


def r3(v):
    return "(" + ", ".join(f"{x:+.4f}" for x in np.asarray(v, float)) + ")"


# ---------- assets ----------

def load(peak):
    env = UnityPy.load(peak + "/PEAK_Data/resources.assets", peak + "/PEAK_Data/globalgamemanagers.assets")
    res = next(f for f in env.files.values() if f.name.endswith("resources.assets"))
    ggm = next(f for f in env.files.values() if f.name.endswith("globalgamemanagers.assets"))
    return env, res, ggm


def script_name(o, ggm):
    """A MonoBehaviour's class from its raw header (m_GameObject, m_Enabled, m_Script): the generated typetree
    misreads m_Script, and the name must be known before the generator is attached."""
    fid, pid = struct.unpack_from("<iq", o.get_raw_data(), 16)
    f = o.assets_file if fid == 0 else (ggm if o.assets_file.externals[fid - 1].path.endswith("globalgamemanagers.assets") else None)
    return f.objects[pid].read().m_ClassName if f is not None else "?"


class Node:
    def __init__(self, tf, path, parent):
        self.tf, self.path, self.parent = tf, path, parent
        self.go = tf.m_GameObject.read()
        self.name = self.go.m_Name
        p, q, s = tf.m_LocalPosition, tf.m_LocalRotation, tf.m_LocalScale
        self.p, self.q, self.s = np.array([p.x, p.y, p.z]), np.array([q.x, q.y, q.z, q.w]), np.array([s.x, s.y, s.z])
        self.active = bool(self.go.m_IsActive)
        self.id = tf.object_reader.path_id
        self.children = []


def walk(tf, path="", parent=None, out=None):
    n = Node(tf, path, parent)
    out[path] = n
    for ch in tf.m_Children:
        c = ch.read()
        cn = walk(c, (path + "/" if path else "") + c.m_GameObject.read().m_Name, n, out)
        n.children.append(cn)
    return n


# ---------- animation clips ----------

class Clip:
    """A Mecanim clip decoded from its muscle clip: streamed (cubic segments), dense (linear samples) and constant
    curves, mapped onto (path hash, attribute, component) through the clip's generic bindings."""

    def __init__(self, cl):
        self.name = cl.m_Name
        mc = cl.m_MuscleClip
        self.start, self.stop = mc.m_StartTime, mc.m_StopTime
        cd = mc.m_Clip.data
        sc, dc, cc = cd.m_StreamedClip, cd.m_DenseClip, cd.m_ConstantClip
        self.keys = {}  # curve index -> sorted [(time, coeff[4])]
        buf = np.array(sc.data, dtype=np.uint32).tobytes()
        off = 0
        while off < len(buf):
            t, n = struct.unpack_from("<fi", buf, off); off += 8
            for _ in range(n):
                i, *co = struct.unpack_from("<i4f", buf, off); off += 20
                self.keys.setdefault(i, []).append((t, co))
        self.n_streamed = sc.curveCount
        self.dense = (dc.m_FrameCount, dc.m_CurveCount, dc.m_SampleRate, dc.m_BeginTime, np.array(dc.m_SampleArray, float))
        self.const = list(cc.data)
        self.bind = []  # per curve index: (path hash, typeID, attribute, component)
        for b in cl.m_ClipBindingConstant.genericBindings:
            if b.typeID == 4:
                comps = 4 if b.attribute == 2 else 3
            else:
                comps = 1
            for k in range(comps):
                self.bind.append((b.path, b.typeID, b.attribute, k))
        total = self.n_streamed + dc.m_CurveCount + len(self.const)
        assert total == len(self.bind), (self.name, total, len(self.bind))
        self.times = sorted({t for ks in self.keys.values() for t, _ in ks if np.isfinite(t) and t > -1e30})

    def value(self, i, t):
        if i < self.n_streamed:
            ks = self.keys[i]
            k = ks[0]
            for kk in ks:
                if kk[0] <= t:
                    k = kk
            dt = max(t - k[0], 0.0) if k[0] > -1e30 else 0.0
            a, b, c, d = k[1]
            return ((a * dt + b) * dt + c) * dt + d
        i -= self.n_streamed
        fc, ccount, rate, begin, arr = self.dense
        if i < ccount:
            f = np.clip((t - begin) * rate, 0, fc - 1)
            f0 = int(np.floor(f)); f1 = min(f0 + 1, fc - 1); w = f - f0
            return (1 - w) * arr[f0 * ccount + i] + w * arr[f1 * ccount + i]
        return self.const[i - ccount]

    def sample(self, t):
        """{(path hash, typeID, attribute): [values]} at time t."""
        out = {}
        for i, (h, ty, at, k) in enumerate(self.bind):
            out.setdefault((h, ty, at), [0.0] * (4 if ty == 4 and at == 2 else 3 if ty == 4 else 1))[k] = self.value(i, t)
        return out


class Book:
    def __init__(self, env, res, ggm, name):
        self.name = name
        root = None
        for o in env.objects:
            if o.type.name != "GameObject":
                continue
            go = o.read()
            if go.m_Name != name:
                continue
            tfs = [c.component for c in go.m_Component if c.component.type.name == "Transform"]
            if tfs and tfs[0].read().m_Father.path_id == 0 and any(c.component.type.name == "MonoBehaviour" for c in go.m_Component):
                root = go
                break
        assert root is not None, name
        self.go = root
        self.nodes = {}
        walk(next(c.component for c in root.m_Component if c.component.type.name == "Transform").read(), "", None, self.nodes)
        self.by_hash = {zlib.crc32(p.encode()): p for p in self.nodes}
        self.by_id = {n.id: n for n in self.nodes.values()}
        self.classes = []
        self.mb = {}
        for c in root.m_Component:
            t = c.component.type.name
            if t == "MonoBehaviour":
                k = script_name(c.component.deref(), ggm)
                self.classes.append(k)
                self.mb[k] = c.component
            else:
                self.classes.append(t)
        # every MonoBehaviour class below the root too: HeldItemScale reads some of its exemptions with GetComponentInChildren
        self.child_classes = {}
        for p, n in self.nodes.items():
            if n.parent is None:
                continue
            for c in n.go.m_Component:
                if c.component.type.name == "MonoBehaviour":
                    self.child_classes.setdefault(script_name(c.component.deref(), ggm), []).append(p)
        an = next(c.component for c in root.m_Component if c.component.type.name == "Animator")
        assert an.read().m_Enabled, (name, "the root Animator is disabled: the Closed state would not be drawn")
        self.animator_id = an.path_id
        ctl = an.read().m_Controller.read()
        self.clips = {cl.m_Name: Clip(cl) for cl in (cp.read() for cp in ctl.m_AnimationClips)}
        self.tos = dict(ctl.m_TOS)
        self.unbound = set()
        for clip in self.clips.values():
            for h, ty, at, _ in clip.bind:
                if h not in self.by_hash:
                    self.unbound.add((clip.name, h, ty, at))
        # Transform and GameObject bindings must resolve to a prefab path, or "every curve applied" is false.
        bad = {u for u in self.unbound if u[2] in (1, 4)}
        assert not bad, (name, bad)
        # the covers' renderer
        smrs = []
        for n in self.nodes.values():
            for c in n.go.m_Component:
                if c.component.type.name == "SkinnedMeshRenderer":
                    smrs.append((n, c.component.read()))
        assert len(smrs) == 1, (name, [s[0].path for s in smrs])
        self.smr_node, self.smr = smrs[0]
        self.V, self.T, self.bw, self.bi, self.bind = mesh(self.smr.m_Mesh)
        self.bones = [self.by_id[b.path_id] for b in self.smr.m_Bones]
        # which vertices each bone carries (weights are one bone a vertex on both books; checked below)
        self.weight = np.stack([(self.bw * (self.bi == j)).sum(1) for j in range(len(self.bones))], 1)

    # ----- poses -----
    def pose(self, clip=None, t=0.0):
        """{path: (local matrix, active)} with the clip's Transform and GameObject curves applied at time t."""
        loc = {p: [n.p.copy(), n.q.copy(), n.s.copy(), n.active, None] for p, n in self.nodes.items()}
        if clip is not None:
            for (h, ty, at), v in clip.sample(t).items():
                p = self.by_hash.get(h)
                if p is None:
                    continue
                if ty == 4:
                    if at == 1:
                        loc[p][0] = np.array(v)
                    elif at == 2:
                        loc[p][1] = unit(v)
                    elif at == 3:
                        loc[p][2] = np.array(v)
                    elif at == 4:
                        loc[p][1] = euler_q(v)
                elif ty == 23 and at == zlib.crc32(b"m_Enabled"):
                    loc[p][4] = v[0] > 0.5  # the Renderer's enabled flag
                elif ty == 1 and at == zlib.crc32(b"m_IsActive"):
                    loc[p][3] = v[0] > 0.5
        world, act = {}, {}
        for p in self.nodes:  # parents come before children in walk order
            n = self.nodes[p]
            M = trs(*loc[p][:3]) if n.parent is not None else np.eye(4)
            world[p] = M if n.parent is None else world[n.parent.path] @ M
            act[p] = loc[p][3] and (n.parent is None or act[n.parent.path])
        ren = {p: loc[p][4] for p in loc if loc[p][4] is not None}
        return world, (act, ren), loc

    def bone_mats(self, world):
        return [world[b.path] for b in self.bones]

    def drawn(self, world, state):
        """The drawn mesh in the item frame at a pose: enabled MeshRenderers under active objects and the skinned
        covers, without the preview hands (as extract.py)."""
        Vs, Ts, off = [], [], 0
        for p, n in self.nodes.items():
            act, ren = state
            if not act[p] or p.split("/")[0] in ("Hand_R", "Hand_L"):
                continue
            comps = {c.component.type.name: c.component for c in n.go.m_Component}
            if "MeshFilter" in comps and "MeshRenderer" in comps:
                mf, mr = comps["MeshFilter"].read(), comps["MeshRenderer"].read()
                if mf.m_Mesh.path_id and ren.get(p, bool(mr.m_Enabled)):
                    V, T, *_ = mesh(mf.m_Mesh)
                    Vs.append(apply(world[p], V)); Ts.append(T + off); off += len(V)
        B = self.bone_mats(world)
        P = np.zeros_like(self.V)
        for j, Bj in enumerate(B):
            P += self.weight[:, j:j + 1] * apply(Bj @ self.bind[j], self.V)
        Vs.append(P); Ts.append(self.T + off)
        return Mesh(np.vstack(Vs), np.vstack(Ts))

    def skinned(self, world):
        B = self.bone_mats(world)
        P = np.zeros_like(self.V)
        for j, Bj in enumerate(B):
            P += self.weight[:, j:j + 1] * apply(Bj @ self.bind[j], self.V)
        return P


# ---------- the measurement ----------

def grip_rot(tube, forearm):
    """The hand bone's rotation (item frame) whose grip tube lies along `tube` and whose forearm points toward
    `forearm`: GripMove.Orient's result in moved.py's grip frame (fingers -Y, forearm +Y, thumb side +Z)."""
    z = unit(tube)
    y = forearm - (forearm @ z) * z
    y = unit(y)
    G = np.c_[np.cross(y, z), y, z]  # grip axes in the item frame
    yb = -F_BONE
    zb = TUBE_BONE - (TUBE_BONE @ yb) * yb; zb = unit(zb)
    Bg = np.c_[np.cross(yb, zb), yb, zb]  # grip axes in bone coordinates
    return G @ Bg.T


def axis_rot(ax, deg):
    ax = unit(ax)
    K = np.array([[0, -ax[2], ax[1]], [ax[2], 0, -ax[0]], [-ax[1], ax[0], 0]])
    a = np.radians(deg)
    return np.eye(3) + np.sin(a) * K + (1 - np.cos(a)) * K @ K


def seat(mesh_, start, inward, s, pivot):
    """The fist moved from `start` along `inward` until the drawn mesh (shrunk by s about pivot) is SEAT_GAP away."""
    d = 0.0
    for _ in range(400):
        p = start + d * inward
        g = mesh_.gap(pivot + (p[None] - pivot) / s)[0] * s
        if g <= SEAT_GAP + 1e-4:
            lo, hi = d - 0.0025, d
            for _ in range(12):
                mid = (lo + hi) / 2
                gm = mesh_.gap(pivot + ((start + mid * inward)[None] - pivot) / s)[0] * s
                lo, hi = (mid, hi) if gm > SEAT_GAP else (lo, mid)
            return start + hi * inward
        d += 0.0025
    raise RuntimeError("no seat")


def depth(mesh_, bone, R, s):
    """The straight forearm's depth into the drawn mesh (runtime.py's HoldGuard model), the item drawn s times
    smaller about the hand bone (HeldItemScale's pivot is HoldPivot, the bone)."""
    toward = R @ -F_BONE
    arm = forearm_points(bone, toward)
    g = mesh_.gap(bone + (arm - bone) / s) * s
    return FOREARM_R - g.min()


def main():
    peak = sys.argv[1]
    out_csv = sys.argv[2] if len(sys.argv) > 2 else None
    env, res, ggm = load(peak)
    books = {n: Book(env, res, ggm, n) for n in BOOKS}
    # The Guidebook's bookTransform: read with the generated typetree (attached only now, after the class names).
    from UnityPy.helpers.TypeTreeGenerator import TypeTreeGenerator
    gen = TypeTreeGenerator("6000.3.15f1"); gen.load_local_game(peak); env.typetree_generator = gen
    gb = books["Guidebook"]
    d = gb.mb["Guidebook"].deref().read_typetree()
    # The generated tree misreads m_Script; the later fields are aligned, which `anim` pinning the root Animator proves.
    assert d["anim"]["m_PathID"] == gb.animator_id, d["anim"]
    gb.book_tf = gb.by_id[d["bookTransform"]["m_PathID"]]
    gb.single = bool(d["isSinglePage"])
    gb.reading_distance = d["readingDistance"]
    rows = []
    report = {}
    for name, bk in books.items():
        r = measure(bk)
        report[name] = r
        rows.append(r["row"])
    if out_csv:
        keys = list(rows[0].keys())
        with open(out_csv, "w", newline="", encoding="utf-8") as f:
            w = csv.DictWriter(f, keys)
            w.writeheader()
            for row in rows:
                w.writerow(row)
    print(json.dumps({n: r["json"] for n, r in report.items()}, indent=1, default=float))


def fit_grip(mesh_, anchor, inward, tube, forearm, s, limit):
    """One grip on the drawn mesh: the hand bone's rotation from (tube, forearm), the fist seated SEAT_GAP off the
    drawn surface along `inward` from 0.15 m out, the bone 0.07 m back along the forearm (both at drawn size, the
    item shrunk s times about the bone). Untilted first; when its forearm depth passes `limit`, tilted in 10-degree
    steps up to 40 about the palm axis, then the tube, as GripMove.ClearForearm does."""
    first = best = None
    R0 = grip_rot(tube, forearm)
    tries = [(0, "none")] + [(a * sg, ax) for a in range(10, 41, 10) for ax in ("palm", "tube") for sg in (1, -1)]
    for tilt, axis_name in tries:
        if axis_name == "palm":
            R = axis_rot(R0 @ np.cross(-F_BONE, unit(TUBE_BONE)), tilt) @ R0
        elif axis_name == "tube":
            R = axis_rot(R0 @ unit(TUBE_BONE), tilt) @ R0
        else:
            R = R0
        fist_dir = R @ FIST_IN_BONE
        start = anchor - 0.15 * inward
        bone = start - fist_dir
        for _ in range(8):  # the shrink pivot is the bone, which rides the seat: iterate to a fixed point
            fist = seat(mesh_, start, inward, s, bone)
            nb = fist - fist_dir
            done = np.linalg.norm(nb - bone) < 1e-5
            bone = nb
            if done:
                break
        dd = depth(mesh_, bone, R, s)
        cand = dict(tilt=tilt, axis=axis_name, R=R, fist=fist, bone=bone, depth=float(dd),
                    gap=float(mesh_.gap(bone + (fist[None] - bone) / s)[0] * s),
                    fist_game=bone + (fist - bone) / s)
        if first is None:
            first = cand
        if dd <= limit:
            best = cand
            break
    chosen = dict(best if best is not None else first)
    chosen["passes"] = best is not None
    chosen["first_depth"] = first["depth"]
    return chosen


def measure(bk):
    name = bk.name
    pr = lambda *a: print(f"[{name}]", *a)
    J = {}
    pr("classes", bk.classes)
    exempt = sorted(EXEMPT & (set(bk.classes) | set(bk.child_classes)))
    pr("MonoBehaviours below the root:", {k: v for k, v in bk.child_classes.items()})
    J["child_classes"] = bk.child_classes
    s = 1.0 if exempt else DEFAULT_SCALE
    scales = [s] if s == 1.0 else [s, 1.0]
    pr("HeldItemScale:", f"exempt by {exempt}" if exempt else f"shrunk, drawn at {DEFAULT_SCALE} (also measured at 1)")
    J["classes"] = bk.classes; J["drawn_scale"] = s
    pr("curves that bind no Transform or GameObject path (renderer material curves):", sorted({(c, ty, at) for c, h, ty, at in bk.unbound}))
    anim_paths = {}
    for c in bk.clips.values():
        for h, ty, at, _ in c.bind:
            anim_paths.setdefault(bk.by_hash.get(h), set()).add(f"{c.name}:{ATTR.get(at, at) if ty == 4 else 'active' if ty == 1 else 'renderer'}")
    for c in bk.clips.values():
        for i, (h, ty, at, _) in enumerate(c.bind):
            if ty == 23 and at == zlib.crc32(b"m_Enabled"):
                ts = sorted(set([0.0] + [t for t in c.times if 0 <= t <= c.stop] + [c.stop]))
                pr(f"renderer enable curve in {c.name}: {bk.by_hash.get(h)}:", [(round(t, 3), round(c.value(i, t), 2)) for t in ts])
    pr("animated paths:", {p: sorted(v) for p, v in anim_paths.items() if p is not None})
    J["animated"] = {p: sorted(v) for p, v in anim_paths.items() if p is not None}
    # ---- the book frame and its chain ----
    if name == "Guidebook":
        bt = bk.book_tf
        chain = []
        n = bt
        while n.parent is not None:
            chain.append(n)
            n = n.parent
        J["bookTransform"] = {"path": bt.path, "id": bt.id, "single_page": bk.single, "reading_distance": bk.reading_distance,
                              "chain": [{"path": c.path, "p": c.p.tolist(), "q": c.q.tolist(), "s": c.s.tolist(), "animated": sorted(anim_paths.get(c.path, []))} for c in chain]}
        rest = np.eye(4)
        for c in reversed(chain):
            rest = rest @ trs(c.p, c.q, c.s)
        lossy = np.prod([c.s for c in chain], axis=0)
        pr(f"bookTransform: {bt.path} (isSinglePage {bk.single}, readingDistance {bk.reading_distance}); chain to the root:",
           [(c.path, r3(c.p), r3(c.q), r3(c.s), sorted(anim_paths.get(c.path, [])) or "not animated") for c in chain])
        book_frame = bt.path
    else:
        rest, lossy, book_frame = np.eye(4), np.ones(3), "(item root)"
    J["BookRestInItem"] = rest.tolist(); J["book_lossy_scale"] = lossy.tolist()
    to_book = np.linalg.inv(rest)
    # ---- bones ----
    assert len(bk.bones) == 2 and len(bk.bind) == 2, (name, len(bk.bones), len(bk.bind))
    one_bone = bool(((bk.weight > 0.999) | (bk.weight < 0.001)).all())
    bind_pos = [np.linalg.inv(b)[:3, 3] for b in bk.bind]  # mesh-space rest position: inverse(bindpose).column 3
    pr("renderer", bk.smr_node.path, "bones", [(i, b.path) for i, b in enumerate(bk.bones)], "every vertex on one bone:", one_bone)
    for i in range(2):
        pr(f"  bone {i}: mesh-space bind position {r3(bind_pos[i])}, {int((bk.weight[:, i] > 0.5).sum())} vertices")
    same_bind = float(np.abs(bk.bind[0] - bk.bind[1]).max())
    same_rest = float(np.abs(trs(bk.bones[0].p, bk.bones[0].q, bk.bones[0].s) - trs(bk.bones[1].p, bk.bones[1].q, bk.bones[1].s)).max())
    side = [float((apply(bk.bind[i], bk.V[bk.weight[:, i] > 0.5])[:, 0]).mean()) for i in range(2)]
    pr(f"  bindposes differ by {same_bind:.2e}, bone rest TRS by {same_rest:.2e}; mean bone-frame x of each bone's vertices {side}")
    pr("  bindposes (rows):", [np.round(b, 4).tolist() for b in bk.bind])
    J["bindposes"] = [b.tolist() for b in bk.bind]
    J["bindposes_differ"] = same_bind; J["bone_rest_differ"] = same_rest; J["bone_frame_x_mean"] = side
    # ---- poses ----
    closed_clip, open_clip = bk.clips[CLOSED_CLIP[name]], bk.clips[OPEN_CLIP[name]]
    wc, ac, lc = bk.pose(closed_clip, 0.0)
    diffs = []
    for p, n in bk.nodes.items():
        dp = float(np.linalg.norm(lc[p][0] - n.p)); dq = float(1 - abs(lc[p][1] @ n.q)); ds = float(np.linalg.norm(lc[p][2] - n.s))
        if dp > 1e-4 or dq > 1e-6 or ds > 1e-4 or lc[p][3] != n.active:
            diffs.append(dict(path=p, dp=round(dp, 4), dq=round(dq, 6), ds=round(ds, 4), active_clip=bool(lc[p][3]), active_prefab=n.active,
                              p_clip=np.round(lc[p][0], 4).tolist(), p_prefab=np.round(n.p, 4).tolist()))
    pr(f"{closed_clip.name} against the prefab rest:", diffs or "identical")
    # The decoder's check: the Guidebook's Closed state is its prefab pose, so any difference there is a misread curve.
    assert name != "Guidebook" or not diffs, ("the decoded Guidebook_Closed differs from the prefab", diffs)
    J["closed_vs_prefab"] = diffs
    wo, ao, lo_ = bk.pose(open_clip, open_clip.stop)
    Pc, Po = bk.skinned(wc), bk.skinned(wo)
    on = [bk.weight[:, j] > 0.5 for j in range(2)]
    mx = [float(Po[on[j], 0].mean() - Pc[on[j], 0].mean()) for j in range(2)]
    iL = int(np.argmin(mx)); iR = 1 - iL
    # cover R's own move in its bone frame (the bone turning) apart from the Book/Book/Guidebook motion it rides
    local_R_c, local_R_o = lc[bk.bones[iR].path][1], lo_[bk.bones[iR].path][1]
    turnR = float(np.degrees(2 * np.arccos(min(1.0, abs(local_R_c @ local_R_o)))))
    moveR = float(np.abs(Po[on[iR]] - Pc[on[iR]]).max())
    pr(f"cover L = bone {iL} ({bk.bones[iL].name}): mean x {mx[iL]:+.3f} m over the open; cover R = bone {iR} ({bk.bones[iR].name}): mean x {mx[iR]:+.3f} m,"
       f" largest vertex move {moveR:.3f} m, its bone turns {turnR:.1f} deg locally")
    J["cover_L"] = {"index": iL, "bone": bk.bones[iL].path}; J["cover_R"] = {"index": iR, "bone": bk.bones[iR].path}
    J["cover_R_moves_m"] = moveR; J["cover_R_local_turn_deg"] = turnR
    J["bind_pos_mesh"] = {"L": bind_pos[iL].tolist(), "R": bind_pos[iR].tolist()}
    # ---- axes at the closed pose (item frame) ----
    BL, BR = bk.bone_mats(wc)[iL], bk.bone_mats(wc)[iR]
    BLo = bk.bone_mats(wo)[iL]
    Rrel = BLo[:3, :3] @ np.linalg.inv(BL[:3, :3])
    Rrel = Rrel / np.cbrt(np.linalg.det(Rrel))
    ev, vecs = np.linalg.eig(Rrel)
    hinge = unit(np.real(vecs[:, np.argmin(np.abs(ev - 1))]))
    VR, VL = Pc[on[iR]], Pc[on[iL]]
    # n: cover R's thin axis; v: up the spine (the hinge, made normal to n); u: spine to cover R's free edge
    _, evec = np.linalg.eigh(np.cov((VR - VR.mean(0)).T))
    n_ = unit(evec[:, 0])
    v = hinge - (hinge @ n_) * n_
    v = unit(v if v[1] > 0 else -v)
    u = unit(np.cross(v, n_))
    if (VR.mean(0) - BL[:3, 3]) @ u < 0:
        u = -u
    n_ = np.cross(u, v)
    J["axes_item"] = {"u": u.tolist(), "v": v.tolist(), "n": n_.tolist()}
    J["axes_book"] = {k: (to_book[:3, :3] @ a).tolist() for k, a in (("u", u), ("v", v), ("n", n_))}
    J["hinge_to_v_deg"] = angle(hinge, v) if angle(hinge, v) < 90 else 180 - angle(hinge, v)
    u_plane = angle(u, [1, 0, 0])
    open_deg = float(np.degrees(np.arccos(np.clip((np.trace(Rrel) - 1) / 2, -1, 1))))
    pr(f"axes (item, closed pose): u {r3(u)} v {r3(v)} n {r3(n_)}; hinge off v {J['hinge_to_v_deg']:.2f} deg;"
       f" u to the left-hold plane normal (1,0,0) {u_plane:.2f} deg; cover L turns {open_deg:.1f} deg over {open_clip.name}")
    J["u_to_plane_deg"] = u_plane; J["cover_L_open_deg"] = open_deg

    # ---- bone-frame points ----
    def cover_points(Bm, verts_item):
        inv = np.linalg.inv(Bm)
        Vb = apply(inv, verts_item)
        ub_, vb_, nb_ = (unit(inv[:3, :3] @ a) for a in (u, v, n_))
        cu, cv, cn = Vb @ ub_, Vb @ vb_, Vb @ nb_
        mu, mv, mn = (cu.min() + cu.max()) / 2, (cv.min() + cv.max()) / 2, (cn.min() + cn.max()) / 2
        at = lambda a, b_, c: a * ub_ + b_ * vb_ + c * nb_
        return {"spine": at(cu.min(), mv, mn), "edge": at(cu.max(), mv, mn), "bottom": at(mu, cv.min(), mn), "top": at(mu, cv.max(), mn),
                "u_extent": [float(cu.min()), float(cu.max())], "v_extent": [float(cv.min()), float(cv.max())], "n_extent": [float(cn.min()), float(cn.max())],
                "axes": {"u": ub_.tolist(), "v": vb_.tolist(), "n": nb_.tolist()}, "bone_scale": float(np.linalg.norm(Bm[:3, 0]))}
    cpL, cpR = cover_points(BL, VL), cover_points(BR, VR)
    for tag, cp in (("L", cpL), ("R", cpR)):
        pr(f"cover {tag} (bone frame, bone units; the bone's lossy scale is {cp['bone_scale']:.4f}): spine {r3(cp['spine'])} edge {r3(cp['edge'])}"
           f" bottom {r3(cp['bottom'])} top {r3(cp['top'])}; extents u {cp['u_extent']} v {cp['v_extent']} n {cp['n_extent']}; book axes in the bone frame {cp['axes']}")
    J["bone_points"] = {k: {q: (cp[q].tolist() if isinstance(cp[q], np.ndarray) else cp[q]) for q in cp} for k, cp in (("L", cpL), ("R", cpR))}

    def points(world):
        """Assumption 7's points at a pose (item frame): the two edges (EdgePoint), the live centre, the tray."""
        B = bk.bone_mats(world)
        P = {k: apply(B[i], cp[q][None])[0] for k, i, cp, q in (("sL", iL, cpL, "spine"), ("eL", iL, cpL, "edge"), ("sR", iR, cpR, "spine"),
                                                                 ("eR", iR, cpR, "edge"), ("bR", iR, cpR, "bottom"))}

        def edge_point(sp, ed, sign):
            w = ed - sp
            return sp + np.clip(sign * (w @ u) / np.linalg.norm(w), 0, 1) * w
        right, left = edge_point(P["sR"], P["eR"], 1), edge_point(P["sL"], P["eL"], -1)
        centre = (right + left) / 2
        drop = float(np.linalg.norm(P["sR"] - P["bR"] - ((P["sR"] - P["bR"]) @ unit(P["eR"] - P["sR"])) * unit(P["eR"] - P["sR"])))
        tray = centre - drop * v  # below the live centre by the cover's half height (U3's Tray(centre, v, drop))
        return dict(right=right, left=left, centre=centre, tray=tray, drop=drop, **P)

    pc = points(wc)
    pr("static closed points (item):", {k: r3(pc[k]) for k in ("right", "left", "centre", "tray")}, f"tray drop {pc['drop']:.4f}")
    J["closed_points_item"] = {k: pc[k].tolist() for k in ("right", "left", "centre", "tray")}
    J["closed_points_book"] = {k: apply(to_book, pc[k][None])[0].tolist() for k in ("right", "left", "centre", "tray")}
    J["tray_drop"] = pc["drop"]

    # ---- the grips ----
    mesh_c = bk.drawn(wc, ac)
    reader = unit(n_ if ((VL.mean(0) - VR.mean(0)) @ n_) > 0 else -n_)  # cover R's page side, facing cover L when closed
    J["reader_side_item"] = reader.tolist()
    hr = bk.nodes["Hand_R"]
    Mx = np.diag([-1.0, 1, 1])  # the driver's left mirror: the Origin plane, normal (1, 0, 0)
    per_scale = {}
    for sc in scales:
        gd = depth(mesh_c, hr.p, qmat(hr.q), sc)
        limit = gd + 0.02
        grips = {
            "edge": dict(tube=v, forearm=u, anchor=pc["right"], inward=-u),  # thumb up the edge, forearm out along +u
            "tray": dict(tube=u, forearm=unit(reader - v), anchor=pc["tray"], inward=v),  # palm under the bottom edge
        }
        G = {k: fit_grip(mesh_c, g["anchor"], g["inward"], g["tube"], g["forearm"], sc, limit) for k, g in grips.items()}
        off = {k: G[k]["bone"] - grips[k]["anchor"] for k in G}
        fist_off = {k: G[k]["fist"] - G[k]["bone"] for k in G}  # drawn size, item frame
        pr(f"x{sc}: game Hand_R forearm depth on the drawn mesh {gd:+.3f} m, limit {limit:+.3f}")
        for k, g in G.items():
            pr(f"  {k}: tube {r3(grips[k]['tube'])} forearm {r3(grips[k]['forearm'])} | fist (drawn) {r3(g['fist'])} gap {g['gap']:.4f} | hand bone {r3(g['bone'])},"
               f" bone - anchor {r3(off[k])} | forearm depth {g['depth']:+.3f} ({'passes' if g['passes'] else 'FAILS'}; tilt {g['tilt']} about {g['axis']}; untilted {g['first_depth']:+.3f})")
        # The left hand at the closed left edge (the spine): the right edge grip mirrored across x = 0 (assumption 8).
        bl0 = pc["left"] + Mx @ off["edge"]
        fl0 = bl0 + Mx @ fist_off["edge"]
        left_depth0 = depth_dir(mesh_c, bl0, Mx @ (G["edge"]["R"] @ -F_BONE), sc)
        left_gap0 = float(mesh_c.gap(bl0 + (fl0[None] - bl0) / sc)[0] * sc)
        # how far out along -u the left fist must go to seat SEAT_GAP off the drawn spine (0 when it already does)
        own = seat(mesh_c, fl0 - 0.15 * u, u, sc, bl0)
        left_shift = max(0.0, float((fl0 - own) @ u))
        # the same with the bone moved out by that seat (a spine standoff, game size = drawn / sc)
        left_depth_shift = depth_dir(mesh_c, bl0 - left_shift / sc * u, Mx @ (G["edge"]["R"] @ -F_BONE), sc)
        game_l = bk.nodes["Hand_L"]
        game_left_depth = depth(mesh_c, game_l.p, qmat(game_l.q) @ np.diag([-1.0, 1, 1]), sc)
        pr(f"  left edge seated off the spine (bone {left_shift / sc:.4f} m further out, game size): forearm depth {left_depth_shift:+.3f}"
           f" ({'passes' if left_depth_shift <= limit else 'FAILS'}); the game's Hand_L hold reads {game_left_depth:+.3f}")
        pr(f"  left edge at the closed spine (mirrored right grip): fist gap {left_gap0:.4f}, forearm depth {left_depth0:+.3f}"
           f" ({'passes' if left_depth0 <= limit else 'FAILS'}); the fist would seat {left_shift:.4f} m further out along -u (drawn)")
        # Round 9: the left hand on the right edge's mirror (BookGrip.LeftOf), with a spine standoff out along -u
        # (drawn metres; BookGrip.LeftSpineStandoff): forearm depth and fist gap on the drawn mesh per standoff.
        bm, fm = Mx @ (pc["right"] + off["edge"]), Mx @ fist_off["edge"]
        toward_l = Mx @ (G["edge"]["R"] @ -F_BONE)
        mirror_so = {}
        for so in (0.0, 0.003, 0.005, 0.006, 0.0075, 0.01):
            b = bm - so / sc * u
            mirror_so[so] = (float(depth_dir(mesh_c, b, toward_l, sc)), float(mesh_c.gap(b + (b + fm - b)[None] / sc)[0] * sc))
        pr("  left mirror with a spine standoff (drawn m: forearm depth, fist gap):"
           f" {({so: (round(d, 4), round(g, 4)) for so, (d, g) in mirror_so.items()})}")
        # one tilt for both edges: the shared right rotation tilted, the left its mirror, both within the limit
        both = None
        R0 = G["edge"]["R"]
        for tilt, axis_name in [(0, "none")] + [(a * sg, ax) for a in range(10, 41, 10) for ax in ("palm", "tube") for sg in (1, -1)]:
            Rt = R0 if axis_name == "none" else axis_rot(R0 @ (np.cross(-F_BONE, unit(TUBE_BONE)) if axis_name == "palm" else unit(TUBE_BONE)), tilt) @ R0
            gR = fit_grip(mesh_c, pc["right"], -u, Rt @ unit(TUBE_BONE), Rt @ -F_BONE, sc, np.inf)
            oR = gR["bone"] - pc["right"]
            dL = depth_dir(mesh_c, pc["left"] + Mx @ oR, Mx @ (gR["R"] @ -F_BONE), sc)
            if gR["depth"] <= limit and dL <= limit:
                both = dict(tilt=tilt, axis=axis_name, right=gR["depth"], left=dL)
                break
        pr(f"  both edges within the limit: {both if both else 'no tilt up to 40 deg'}")
        # the open clip, with each bone riding its live point and the rotation constant in the item frame
        samples, depths_ = [], {"edge_right": [], "edge_left": [], "tray": []}
        left_gap, other_gap = [], {"right": [], "tray": []}
        times = sorted(set([0.0] + [t for t in open_clip.times if 0 <= t <= open_clip.stop] + [open_clip.stop]))
        for t in times:
            wt, at_, _ = bk.pose(open_clip, t)
            m = bk.drawn(wt, at_)
            p = points(wt)
            bl = p["left"] + Mx @ off["edge"]
            fl = bl + Mx @ fist_off["edge"]
            depths_["edge_right"].append(depth(m, p["right"] + off["edge"], G["edge"]["R"], sc))
            depths_["edge_left"].append(depth_dir(m, bl, Mx @ (G["edge"]["R"] @ -F_BONE), sc))
            depths_["tray"].append(depth(m, p["tray"] + off["tray"], G["tray"]["R"], sc))
            left_gap.append(float(m.gap(bl + (fl[None] - bl) / sc)[0] * sc))
            for k, b in (("right", p["right"] + off["edge"]), ("tray", p["tray"] + off["tray"])):
                fk = b + fist_off["edge" if k == "right" else "tray"]
                other_gap[k].append(float(m.gap(b + (fk[None] - b) / sc)[0] * sc))
            samples.append(dict(t=t, **{k: p[k] for k in ("right", "left", "centre", "tray")}, half_w=float(np.linalg.norm(p["right"] - p["left"]) / 2)))
        end = samples[-1]
        # at the open end, how far each edge fist must go out along its own outward u to seat SEAT_GAP off the drawn mesh
        m_end = bk.drawn(*bk.pose(open_clip, open_clip.stop)[:2])
        open_shift = {}
        for k, b, fo, out in (("right", end["right"] + off["edge"], fist_off["edge"], u), ("left", end["left"] + Mx @ off["edge"], Mx @ fist_off["edge"], -u)):
            fk = b + fo
            own_k = seat(m_end, fk + 0.15 * out, -out, sc, b)
            open_shift[k] = max(0.0, float((own_k - fk) @ out))
        pr(f"  open end: the edge fists would seat this far further out (drawn m): {({k: round(x, 4) for k, x in open_shift.items()})}")
        bones_o = {"edge_right": end["right"] + off["edge"], "edge_left": end["left"] + Mx @ off["edge"], "tray": end["tray"] + off["tray"]}
        oo = {}
        cb = apply(to_book, end["centre"][None])[0]
        for k, b in bones_o.items():
            ob = cb - apply(to_book, b[None])[0]
            oo[k] = {"book": ob.tolist(), "item": (rest[:3, :3] @ ob).tolist()}
        inset = float(-(off["edge"] @ u))
        fist_inset = float(-((G["edge"]["fist_game"] - pc["right"]) @ u))
        for k, gg in (("left", left_gap), ("right", other_gap["right"]), ("tray", other_gap["tray"])):
            pr(f"  {k} fist gap to the drawn mesh over the open (drawn m): closed {gg[0]:.3f}, least {min(gg):.3f}, most {max(gg):.3f}, open {gg[-1]:.3f}")
        pr("  forearm depth over the open, closed / max: " + ", ".join(f"{k} {v[0]:+.3f} / {max(v):+.3f}" for k, v in depths_.items()))
        for k, o in oo.items():
            pr(f"  OpenOffset {k}: book {r3(o['book'])} item {r3(o['item'])}")
        pr(f"  edge inset (the hand bone inside the outer edge along u; negative is outside): {inset:+.4f} m; the fist at game size {fist_inset:+.4f} m")
        per_scale[sc] = dict(G=G, grips=grips, off=off, fist_off=fist_off, game_depth=gd, limit=limit, samples=samples, depths=depths_, left_gap=left_gap,
                             open_offsets=oo, inset=inset, fist_inset=fist_inset, left_depth0=left_depth0, left_gap0=left_gap0,
                             left_shift=left_shift, both=both, other_gap=other_gap, open_shift=open_shift, left_depth_shift=left_depth_shift, game_left_depth=game_left_depth)
    main_ = per_scale[s]
    J["left_hold"] = left_hold(bk, pr, open_clip, iL, iR, cpL, pc, wc, u, n_, per_scale, Mx, points)
    # the open spread against the closed axes: the rotation is constant in the item frame (assumption 8)
    BRo, BLo2 = bk.bone_mats(wo)[iR], bk.bone_mats(wo)[iL]
    pe = points(wo)
    u_open = unit(apply(BRo, cpR["edge"][None])[0] - apply(BRo, cpR["spine"][None])[0])
    uL_open = unit(apply(BLo2, cpL["edge"][None])[0] - apply(BLo2, cpL["spine"][None])[0])
    v_open = unit(BRo[:3, :3] @ (np.linalg.inv(BR[:3, :3]) @ v))
    spread = {"cover_R_u_vs_closed_u_deg": angle(u_open, u), "cover_L_u_vs_closed_minus_u_deg": angle(uL_open, -u),
              "covers_angle_deg": angle(u_open, uL_open), "spine_vs_closed_v_deg": angle(v_open, v),
              "left_point_short_of_free_edge_m": float(np.linalg.norm(pe["eL"] - pe["left"]))}
    pr("open spread against the closed axes:", {k: round(x, 3) for k, x in spread.items()})
    J["open_spread"] = spread
    J["scales"] = {str(sc): {
        "game_depth": d["game_depth"], "limit": d["limit"], "edge_inset": d["inset"], "fist_inset_game": d["fist_inset"],
        "grips": {k: {"tube": d["grips"][k]["tube"].tolist(), "forearm": d["grips"][k]["forearm"].tolist(), "fist_drawn": g["fist"].tolist(),
                      "fist_game": g["fist_game"].tolist(), "bone": g["bone"].tolist(), "bone_minus_anchor": d["off"][k].tolist(),
                      "rot_bone_item": g["R"].tolist(), "depth": g["depth"], "tilt": g["tilt"], "tilt_axis": g["axis"], "passes": g["passes"],
                      "fist_gap": g["gap"]} for k, g in d["G"].items()},
        "depth_over_open": d["depths"], "left_fist_gap_over_open": d["left_gap"], "right_fist_gap_over_open": d["other_gap"]["right"], "tray_fist_gap_over_open": d["other_gap"]["tray"], "open_offsets": d["open_offsets"],
        "left_closed": {"depth": d["left_depth0"], "fist_gap": d["left_gap0"], "seat_shift_drawn": d["left_shift"], "depth_seated": d["left_depth_shift"], "game_hand_l_depth": d["game_left_depth"]}, "both_edges_tilt": d["both"], "open_end_seat_shift_drawn": d["open_shift"]} for sc, d in per_scale.items()}
    # bone - anchor = A + B / f (two scales fix both): what U3 needs to place the bone at any HeldItemScale
    if len(scales) == 2:
        a0, a1 = per_scale[scales[0]]["off"], per_scale[1.0]["off"]
        f0 = scales[0]
        Bc = {k: (a0[k] - a1[k]) / (1 / f0 - 1) for k in a0}
        Ac = {k: a1[k] - Bc[k] for k in a0}
        J["offset_model"] = {k: {"A": Ac[k].tolist(), "B": Bc[k].tolist()} for k in a0}
        pr("bone - anchor = A + B / f:", {k: (r3(Ac[k]), r3(Bc[k])) for k in a0})
    # ---- the open clip, sampled ----
    samples = main_["samples"]
    pr(f"{open_clip.name} ({open_clip.stop:.3f} s, {len(samples)} keyframe samples, every Transform and GameObject curve applied):")
    for rec in samples:
        wt = bk.pose(open_clip, rec["t"])[2]
        extra = f" Book scale {r3(wt['Book'][2])}" if "Book" in J["animated"] else ""
        pr(f"  t {rec['t']:.3f} right {r3(rec['right'])} left {r3(rec['left'])} centre {r3(rec['centre'])} tray {r3(rec['tray'])} half-width {rec['half_w']:.3f}{extra}")
    J["open_samples"] = [{k: (v.tolist() if isinstance(v, np.ndarray) else v) for k, v in rec.items()} for rec in samples]
    steps = {}
    for rate in (None, 90):
        ts = [r["t"] for r in samples] if rate is None else list(np.arange(0, open_clip.stop + 1e-6, 1 / rate)) + [open_clip.stop]
        prev, st = None, {"right": 0.0, "left": 0.0, "centre": 0.0, "tray": 0.0}
        for t in ts:
            p = points(bk.pose(open_clip, float(t))[0])
            if prev is not None:
                for k in st:
                    st[k] = max(st[k], float(np.linalg.norm(p[k] - prev[k])))
            prev = p
        steps["keyframes" if rate is None else "90 Hz"] = st
    pr("largest step between samples (m):", {k: {q: round(x, 4) for q, x in v.items()} for k, v in steps.items()})
    J["open_steps"] = steps
    end = samples[-1]
    # other clips that end on the open spread: the page flips (Guidebook) and the unused Idle state
    others = {}
    for cn, cl in bk.clips.items():
        if cn in (open_clip.name, closed_clip.name):
            continue
        p = points(bk.pose(cl, cl.stop)[0])
        others[cn] = max(float(np.linalg.norm(p[k] - end[k])) for k in ("right", "left", "centre", "tray"))
    pr("other clips' end pose against the open end (largest point difference, m):", {k: round(v, 4) for k, v in others.items()})
    J["other_clip_ends_vs_open"] = others
    hw = end["half_w"]
    hh = pc["drop"]
    pr(f"open centre (item) {r3(end['centre'])} (book) {r3(apply(to_book, end['centre'][None])[0])}; open half-size (book frame) {hw:.4f} x {hh:.4f} m,"
       f" at bookTransform's lossy scale {r3(lossy)}: {hw * lossy[0]:.4f} x {hh * lossy[1]:.4f} m")
    J["open_centre_item"] = end["centre"].tolist(); J["open_centre_book"] = apply(to_book, end["centre"][None])[0].tolist()
    J["open_half_size_book"] = [hw, hh]
    trav = {k: float(np.linalg.norm(end[k] - samples[0][k])) for k in ("right", "left", "centre", "tray")}
    path_len = {k: sum(float(np.linalg.norm(b[k] - a[k])) for a, b in zip(samples, samples[1:])) for k in trav}
    pr("item-frame travel over the open, end - start:", {k: round(x, 3) for k, x in trav.items()}, "path:", {k: round(x, 3) for k, x in path_len.items()})
    J["travel"] = trav; J["travel_path"] = path_len
    mo = bk.drawn(wo, ao)
    J["drawn_bounds_closed"] = [mesh_c.lo.tolist(), mesh_c.hi.tolist()]; J["drawn_bounds_open"] = [mo.lo.tolist(), mo.hi.tolist()]
    pr("drawn bounds (item): closed", r3(mesh_c.lo), r3(mesh_c.hi), "open", r3(mo.lo), r3(mo.hi))
    f = lambda v: " ".join(f"{x:.4f}" for x in np.asarray(v, float).ravel())
    G, off, oo = main_["G"], main_["off"], main_["open_offsets"]
    row = {
        "name": name, "drawn_scale": s, "book_frame": book_frame,
        "bone_L_index": iL, "bone_R_index": iR, "bone_L": bk.bones[iL].name, "bone_R": bk.bones[iR].name,
        "bind_pos_L_mesh": f(bind_pos[iL]), "bind_pos_R_mesh": f(bind_pos[iR]),
        "spine_L_bone": f(cpL["spine"]), "edge_L_bone": f(cpL["edge"]), "spine_R_bone": f(cpR["spine"]), "edge_R_bone": f(cpR["edge"]),
        "bottom_R_bone": f(cpR["bottom"]), "top_R_bone": f(cpR["top"]),
        "closed_right_item": f(pc["right"]), "closed_left_item": f(pc["left"]), "closed_centre_item": f(pc["centre"]), "closed_tray_item": f(pc["tray"]),
        "tray_drop": f"{pc['drop']:.4f}",
        "u_item": f(u), "v_item": f(v), "n_item": f(n_), "reader_item": f(reader), "u_to_plane_deg": f"{u_plane:.3f}",
        "edge_tube": f(v), "edge_forearm": f(u), "tray_tube": f(u), "tray_forearm": f(unit(reader - v)),
        "edge_bone_minus_anchor_item": f(off["edge"]), "tray_bone_minus_anchor_item": f(off["tray"]),
        "edge_bone_minus_anchor_item_x1": f(per_scale[1.0]["off"]["edge"]), "tray_bone_minus_anchor_item_x1": f(per_scale[1.0]["off"]["tray"]),
        "edge_tilt_deg": G["edge"]["tilt"], "tray_tilt_deg": G["tray"]["tilt"],
        "game_depth": f"{main_['game_depth']:.4f}", "edge_depth": f"{G['edge']['depth']:.4f}", "tray_depth": f"{G['tray']['depth']:.4f}",
        "edge_right_depth_open_max": f"{max(main_['depths']['edge_right']):.4f}", "edge_left_depth_open_max": f"{max(main_['depths']['edge_left']):.4f}",
        "tray_depth_open_max": f"{max(main_['depths']['tray']):.4f}", "edge_left_depth_closed": f"{main_['left_depth0']:.4f}",
        "edge_left_depth_closed_x1": f"{per_scale[1.0]['left_depth0']:.4f}", "limit_x1": f"{per_scale[1.0]['limit']:.4f}", "limit": f"{main_['limit']:.4f}",
        "left_seat_shift_drawn": f"{main_['left_shift']:.4f}",
        "open_half_size_book": f([hw, hh]), "edge_inset": f"{main_['inset']:.4f}",
        "open_offset_edge_right_item": f(oo["edge_right"]["item"]), "open_offset_edge_left_item": f(oo["edge_left"]["item"]), "open_offset_tray_item": f(oo["tray"]["item"]),
        "book_rest_in_item": f(rest), "book_lossy_scale": f(lossy),
        "travel_right": f"{trav['right']:.4f}", "travel_left": f"{trav['left']:.4f}", "travel_centre": f"{trav['centre']:.4f}",
    }
    return {"row": row, "json": J}


CLOSE_CLIP = {"BookOfBones": "BookOfBonesClose", "Guidebook": "Guidebook_Close"}
# (out along -u, back along +n), metres at game size: round 7's standoff per book (book-grips.md, The left hand on the
# back cover) and the plain out-only one beside it. Round 8 holds the right edge's mirror instead; this stays as the record.
STANDOFFS = {"BookOfBones": ((0.054, 0.02), (0.054, 0.0)), "Guidebook": ((0.025, 0.0), (0.025, 0.02))}


def left_hold(bk, pr, open_clip, iL, iR, cpL, pc, wc, u, n_, per_scale, Mx, points):
    """The left hand's point rigid to cover R (#221 round 7): the closed spine point (cover L's, at the closed pose)
    moved `standoff` metres out along -u and `back` along +n, carried in bone R's frame, so the open and close never move it on the book's
    back cover. For each standoff and drawn scale: the fist's gap to the drawn mesh and the forearm depth, closed and over
    the open and close clips; the point's largest 90 Hz step against the right edge's and today's left edge's; and the
    fully open centre minus the point (OpenLeft)."""
    BR0 = bk.bone_mats(wc)[iR]
    inv_r = np.linalg.inv(BR0)
    close_clip = bk.clips.get(CLOSE_CLIP[bk.name])
    clips = [("open", open_clip)] + ([("close", close_clip)] if close_clip is not None else [])
    out = {}
    for so, back in STANDOFFS[bk.name]:
        bone_pt = apply(inv_r, (pc["sL"] - so * u + back * n_)[None])[0]  # bone R frame, bone units

        def at(world):
            return apply(bk.bone_mats(world)[iR], bone_pt[None])[0]
        rec = {"bone_R_point": bone_pt.tolist()}
        for sc, d in per_scale.items():
            off, fo, R = d["off"]["edge"], d["fist_off"]["edge"], d["G"]["edge"]["R"]
            arm = Mx @ (R @ -F_BONE)
            gaps, depths, behind, tags = [], [], [], []
            for tag, cl in [("closed", bk.clips[CLOSED_CLIP[bk.name]])] + clips:
                ts = [0.0] if tag == "closed" else sorted(set([0.0] + [t for t in cl.times if 0 <= t <= cl.stop] + [cl.stop]))
                for t in ts:
                    wt, at_, _ = bk.pose(cl, t)
                    m = bk.drawn(wt, at_)
                    bl = at(wt) + Mx @ off
                    fl = bl + Mx @ fo
                    gaps.append(float(m.gap(bl + (fl[None] - bl) / sc)[0] * sc))
                    depths.append(float(depth_dir(m, bl, arm, sc)))
                    # the fist's side of cover L's live plane: + is cover L's back (the side away from its pages)
                    B = bk.bone_mats(wt)[iL]
                    sp = apply(B, cpL["spine"][None])[0]
                    nl = unit(B[:3, :3] @ np.array([1.0, 0, 0]))
                    behind.append(float((fl - sp) @ nl))
                    tags.append((tag, t))
            rec[str(sc)] = {"closed_gap": gaps[0], "closed_depth": depths[0], "least_gap": min(gaps), "most_depth": max(depths),
                            "fist_off_cover_L_plane_least": min(behind), "fist_off_cover_L_plane_most": max(behind),
                            "depth_by_clip": {tg: max(dd for (k, _), dd in zip(tags, depths) if k == tg) for tg in dict(tags)},
                            "open_end_depth": [dd for (k, _), dd in zip(tags, depths) if k == "open"][-1]}
        # 90 Hz steps of the point, the right edge and today's left edge over each clip
        steps = {}
        for tag, cl in clips:
            prev, st = None, {"right": 0.0, "left_today": 0.0, "left_hold": 0.0}
            for t in list(np.arange(0, cl.stop + 1e-6, 1 / 90)) + [cl.stop]:
                wt = bk.pose(cl, float(t))[0]
                p = points(wt)
                cur = {"right": p["right"], "left_today": p["left"], "left_hold": at(wt)}
                if prev is not None:
                    for k in st:
                        st[k] = max(st[k], float(np.linalg.norm(cur[k] - prev[k])))
                prev = cur
            steps[tag] = st
        rec["steps_90hz"] = steps
        wo = bk.pose(open_clip, open_clip.stop)[0]
        rec["open_point"] = at(wo).tolist()
        rec["open_left"] = (points(wo)["centre"] - at(wo)).tolist()  # OpenLeft: the open centre minus the point
        rec["closed_point"] = at(wc).tolist()
        out[f"{so} {back}"] = rec
        pr(f"left hold on cover R, standoff {so:.3f} back {back:.3f}: closed point {r3(at(wc))}, open {r3(at(wo))}, OpenLeft {r3(rec['open_left'])};"
           f" 90 Hz steps {({k: {q: round(x, 4) for q, x in v.items()} for k, v in steps.items()})}")
        for sc in per_scale:
            r = rec[str(sc)]
            pr(f"  x{sc}: closed fist gap {r['closed_gap']:.4f} depth {r['closed_depth']:+.3f}; over the clips least gap {r['least_gap']:.4f},"
               f" most depth {r['most_depth']:+.3f} (by clip {({k: round(x, 3) for k, x in r['depth_by_clip'].items()})}, open end {r['open_end_depth']:+.3f}); fist off cover L's plane {r['fist_off_cover_L_plane_least']:+.3f}..{r['fist_off_cover_L_plane_most']:+.3f}")
    return out


def depth_dir(mesh_, bone, toward, s):
    arm = forearm_points(bone, toward)
    g = mesh_.gap(bone + (arm - bone) / s) * s
    return FOREARM_R - g.min()


if __name__ == "__main__":
    main()
