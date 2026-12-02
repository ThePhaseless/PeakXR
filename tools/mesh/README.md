# Mesh tools

These scripts read the game's item prefabs (drawn meshes, colliders, grips) offline and compare PeakXR's holds against what the player sees. They produced `docs/research/item-left-meshes.csv` and `docs/research/item-left-holds.md` (#254), and they build the drawn-surface table (#261, below).

The game files are only ever read. Extracted data goes to a scratch folder outside the repo: `$PEAKXR_MESH_DATA`, by default `peakxr-mesh` in the system temp folder (`/tmp/peakxr-mesh` on Linux). Commit only derived numbers (planes, depths, axes), never meshes or game data.

## Running

The tools need [uv](https://docs.astral.sh/uv/), UnityPy and numpy. Run them with `python -I` so nothing next to a data file can be imported. Try `--offline` first, and drop it only when uv has no cached copy of a package:

```sh
cd tools/mesh
py() { uv run --offline --no-project --with UnityPy --with numpy python -I "$@"; }

# 1. Read every item with grips from $PEAK_DIR/PEAK_Data/resources.assets (read-only, about 5 s).
py extract.py "$PEAK_DIR" ../../docs/research/hold-points.csv /tmp/peakxr-mesh/items
py check_extract.py ../.. /tmp/peakxr-mesh/items        # grips and bounds against item-grab-shapes.csv

# 2. Today's left hold per item and the mesh's own planes (about 15 min on 14 cores).
OMP_NUM_THREADS=1 py analyze.py ../.. /tmp/peakxr-mesh/items /tmp/peakxr-mesh/all.jsonl
OMP_NUM_THREADS=1 py cmp_all.py > /tmp/peakxr-mesh/cmp_all.txt
py summarize.py /tmp/peakxr-mesh/all.jsonl              # items whose left hold fails on the mesh

# 3. For each item you change, read its plane against today's: the second line becomes the CSV's new_* columns.
py cmp.py "Amulet_Clone" "1 0 0 0" "0.699 0.460 0.547 0.156" > /tmp/peakxr-mesh/fin_Amulet_Clone.txt

# 4. Rebuild the CSV. The decisions (CHANGED, OPEN, CANDIDATE, MOVED) are hand-checked tables in make_csv.py:
#    edit them first. Every CHANGED item needs its fin_<name>.txt from step 3.
py make_csv.py ../../docs/research/item-left-meshes.csv
```

`OMP_NUM_THREADS=1` keeps numpy from starting one thread per core in every worker process.

Without the `-I` flag a script would also see the current folder. Run the tools from `tools/mesh`, never from inside a data folder.

## Files

| File | What it does |
| --- | --- |
| `extract.py` | Writes `<item>.npz` (drawn vertices and triangles in the item root's frame, game size) and `<item>.json` (active colliders, `Hand_R` and `Hand_L`, runtime-style bounds). It follows the rules of `item-grab-shapes.md`: no preview hands, active objects only, skinned meshes posed by their bones. For the drawn-surface table it also writes every counted renderer, inactive ones included (json `parts_all`, `hand_r`, `pack`; npz `pa<i>_V`, `pa<i>_T` and, for skinned parts, `pa<i>_bi`, `pa<i>_bw`). `fingerprint(env, name)` and `pack_state(env, root)` are what `surfaces.py --check` calls. |
| `surfaces.py` | Fits the drawn-surface table: spheres that fill each item's drawn mesh, written to `src/PeakXR.Core/Data/drawn-surfaces.bin` and `docs/research/item-surfaces.csv`. `--dump` also writes `<item>.npz` (item-frame spheres per group, anchors) to `$PEAKXR_MESH_DATA/surfaces`, and `--check` compares the committed table with the game. See below. |
| `surface_check.py` | The offline re-measure on the table (#261): every item fitted on the colliders and on the table, both hands read with vr.504's gap clauses on each source and on the drawn mesh; the near-region coverage of every point a hold or a walked main line reads, interior pockets, vr.501 on the Compass, PIN, EXCLUDE, UNLIST or KEEP for each listed plane, KnownLeft, the BalloonBunch allowance, the box chess pieces, the named lines against a seeded walk, the Parasol and the far ends. Writes `docs/research/item-surface-holds.csv` and prints the decisions and any `EXTRA_ANCHORS` to add. Run it after `mise run surfaces`; after an `EXCLUDE`, `EXTRA_ANCHORS` or `SKIP_PARTS` change, run both again (the check takes a few minutes on 16 cores, `mise run surfaces` about 25). Packs and books are read on the generic `Hand_R` hold: their strap and `BookPoint` holds are not ported, so the script stops if one of them gets a full entry. |
| `geom.py` | Distance to a triangle mesh with a winding-number inside test, and closest points on box, sphere, capsule and convex-hull colliders (GJK). |
| `runtime.py` | An offline copy of `ItemHoldInfo.MeasureFit` at 9681e3e5: the `GripMove` grips with `ClearForearm`'s tilt, close-in, probes, `LeftHold.Choose` at the x0.75 decision size, `ItemMirror` (with the four mesh planes), `ShiftAcross`, `Clear`, the named-plane check, the second grip and `HoldGuard`'s straight forearm. `Item(..., source)` picks what `Gap` reads: `colliders` (today), `table` (the dumped spheres; an item without a full entry reads its colliders, as the runtime does; the fit's far end reads the spheres of a full or far-end-only entry, as `ItemHoldInfo.FarEndLocal` does) or `mesh` (the fitted parts at the held pose, for readings only). `fit(unlisted=True)` runs the collider rule on a listed item. `reading` gives vr.504's gap readings of a hold on any source, `judge` and `unlike` its gap clauses. Packs' strap holds and books' `BookPoint`s are not modelled. Keep it in step with the C# when those rules change. |
| `planes.py` | Symmetry planes of a point sample: a scan over 300 normals, then ICP on mirror pairs. |
| `analyze.py` | Runs the above for every item in parallel and writes `all.jsonl`. |
| `cmp_all.py`, `cmp.py`, `scan_c.py` | The look of each plane (the flipped-back left item against the right one) and the hold readings, for all items or for the planes you name. |
| `summarize.py`, `show.py`, `make_csv.py` | Flag failing items, print one item's planes, and write `item-left-meshes.csv`. `make_csv.py` holds the hand-checked decisions. |
| `render.py`, `batch_render.sh` | PNG point-splat renders of the right hold next to flipped-back left holds. `AXES=1` gives item-frame views. Check every plane change here: the look number misses small features such as a knight's head. |
| `books.py` | The Book of Bones and Guidebook grips (`docs/research/book-grips.md`): cover bones and bindposes, the `bookTransform` chain, the open clips decoded and sampled, the edge and tray hand points and the forearm depths. It reads `resources.assets` and `globalgamemanagers.assets` straight from `$PEAK_DIR`, needs no extracted data and takes about 5 s. It also needs TypeTreeGeneratorAPI: `uv run --offline --no-project --with UnityPy --with TypeTreeGeneratorAPI --with numpy python -I books.py "$PEAK_DIR" ../../docs/research/book-grips.csv` (it prints a report and a JSON dump). |
| `calib.py`, `ev.py`, `flips.py`, `hook.py`, `moved.py` | Calibration against known in-game numbers (the Compass fist, the knights' depth), vr.244's mid and far-end readings, a hook's plane, and the forearm depth of grip-points' moved grips. |

Plane specs are `"nx ny nz d"` in the item frame (`n·q = d`). Add `:none` to skip the runtime's shift, or leave it at the default `:runtime` (shift and clear).

## Limits

- The forearm is the straight model the fit uses, not the drawn arm vr.504 reads (up to 0.022 m apart).
- The front turn is not modelled.
- Grips come from the prefab pose, so an animated item (the ritual dagger) sits elsewhere in play.
- A convex mesh collider is taken as the hull of its vertices.

## The drawn-surface table (#261)

The hold fit, the forearm guards, the main-line walk and vr.504 measure an item's surface. The game's colliders are often a box or a hull around the drawn shape, so the table gives those readings a set of spheres that fill the drawn mesh instead. The runtime reads the spheres only when the item matches its fingerprint, and falls back to the colliders otherwise.

```sh
mise run surfaces      # extract, then fit every item (about 25 min on 16 cores); writes the .bin, the CSV and the dumps
```

The task needs `uv` on PATH. uv comes from your own mise config, not this repo's. Run the task twice and `cmp` the .bin: the output is deterministic (seed 261 per item, fixed sample counts, one numpy thread per worker).

### Which renderers count

A MeshRenderer or SkinnedMeshRenderer under the item root counts unless the root's child on its path is `Hand_R` or `Hand_L` (the preview hands), or its name starts with `PeakXR`. This is Core `DrawnSurface.Counted`, copied as `extract.counted`. Change both together.

Each counted renderer is judged at the item's held pose. That is the prefab's active flags, with two overrides:

- A pack (an item with a `Backpack` MonoBehaviour) gets what `Backpack.Update` does while it is held (Backpack.cs:37-45): `heldMesh` on and `groundMesh` off, except on the Rocketpack (`backpackType` 4), which switches neither. The script has no type tree, so `pack_state` reads the two PPtrs, `slotCount` and `backpackType` from the last 32 bytes of the MonoBehaviour's raw data, in the field order of Backpack.cs:12-22. It checks them (both GameObjects under the root, `slotCount` 0-16, `backpackType` within the enum) and falls back to the names `Mesh_Ground` and `Mesh_Worn`. The CSV records which method was used.
- `SKIP_PARTS` in `surfaces.py` switches off parts that are active in the prefab but off while held. Each entry needs a decompile citation.

Each renderer is one of three kinds:

| Kind | When | In the table |
| --- | --- | --- |
| fitted | has a mesh, active in the hierarchy and enabled at the held pose | groups with spheres |
| unfitted | has a mesh, but inactive, disabled, switched off by the pack override, or in `SKIP_PARTS` | one empty group in its own frame: while it is live, the item reads its colliders |
| meshless | no mesh (the text objects) | its path only |

An item with no fitted part gets no entry, unless it is in `FROM_MESH`.

### The fit

- 6000 surface samples and 4000 candidates per item, split across the fitted parts by area (at least 32 per part).
- Faces buried inside another closed shell of the same part (inside on both sides, as on the chess pieces' overlapping shells) are not drawn surface: they get no samples, and distances are measured to the other faces. The inside test still uses the whole part.
- Each candidate is the largest ball inside its part that touches the surface at a sample: the radius is bisected against the mesh distance to 0.5 mm. A sample with no clean inside side within 1 mm, or a part where most samples have none (an open sheet), gets a 2 mm sphere on the surface instead. Every radius is at least 2 mm.
- A greedy set cover picks up to 512 spheres per item from one pool. A part's samples count as covered only by that part's spheres. A sample is covered within 5 mm when it lies within 0.35 m of an anchor, and within 20 mm elsewhere.
- Gates, per fitted part, on its own coverage samples: near p90 at most 5 mm, near max at most 20 mm, far p90 at most 20 mm. `NEAR_GATE_ALLOW` gives the box chess pieces 6 mm and 26 mm near (#254): they missed by under 1 mm at p90. Those are the samples the cover picked for, so the p90 reads about 1 mm lower than on fresh samples. A sphere may stick out of the mesh by at most 3 mm. An item that misses a gate, has more than 32 groups or is in `EXCLUDE` gets no entry. An item in `FAR_END_ONLY` keeps its groups in a far-end-only entry instead (below). An item in `FROM_MESH` still gets an entry, with its renderers and no groups ("fingerprint only").
- Interior underfill is reported, not gated: 2000 points inside each closed part, measured against that part's spheres.

Anchors, in the item frame at the held pose:

- `Hand_R`, `Hand_L` and the main fist from `hold-points.csv`.
- The copied grip tables: `GripMove` fists, `GripAlong` named lines, `ForeGrip` spans and `BookGrip` closed points. Each is copied at a commit named in `surfaces.py`. Re-copy them when the Core tables change.
- For every `GripAlong` item, its line across the whole drawn box.
- The pack strap top, from `ItemHoldInfo.PackTop`.
- `EXTRA_ANCHORS`.
- All of the above mirrored across the three axis planes and each plane in `MIRROR_PLANES`. That list only grows: it keeps every plane a left hold has used.

`FROM_MESH` must equal Core `ItemMirror.FromMesh`.

### Far-end-only entries (#263)

The left plane choice checks that a listed plane does not turn the item's far end round, and vr.244 judges that far end. Without a full entry the far end is a box face centre, which on the parasols and the checkpoint flag lies about 0.2 m off the tip. `FAR_END_ONLY` lists the long items with no full entry whose far end matters: the `ItemMirror` ritual dagger, checkpoint flag, FireWood, C_Knight and Pepper Berry, and both parasols, whose #263 plane stays unlisted. Such an item that misses a gate (or is in `EXCLUDE`) keeps its fingerprint and its groups, flagged far end only. At runtime it matches like any entry, its gaps read the colliders, and only `ItemHoldInfo.FarEndLocal` reads its spheres. A part with no spheres that shows is skipped there, never a fallback, so an open parasol's far end is its stem tip. Each name must be in `MIRROR_PLANES` (asserted); `DrawnSurfaceTests` pins the list. Packs and the items with no long axis keep their entry state.

### Groups and the byte format

A fitted MeshRenderer is one group in its own frame. A fitted skinned part gets one group per bone: each sphere goes to the bone with the most vertex weight within its radius plus 5 mm. If the item would then have more than 32 groups, the part falls back to its root bone. Centres are stored in the frame's local space. Radii are divided by the frame's largest column scale at the prefab pose, and the runtime multiplies them by the live one. The CSV's `nonorthogonal_frames` lists frames whose scale or shear makes that inexact.

Inside each group, spheres are written in cluster order. Sorting along the longest box axis and splitting at the multiple of 16 nearest the middle, recursively, makes every run of 16 a compact cluster. Each run of 16 is halved the same way down to 4, so clusters of 8 stay compact too.

Format v2, little-endian (`DrawnSurface.Parse` reads it; v1 had no `farEndOnly` byte):

```
file     := "PXDS" u16 version=2 u16 itemCount item*
item     := str name  u8 farEndOnly  u8 hasHandR f32[3] pos f32[4] rot(x,y,z,w)  u8 rendererCount renderer*  u8 groupCount group*
renderer := path u8 hasMesh [f32[3] boundsCentre f32[3] boundsExtents u32 vertexCount]   (only when hasMesh = 1)
group    := u8 rendererIndex path f32 unit u16 sphereCount (i16 x, i16 y, i16 z, i16 r)*  (value = i16 * unit)
path     := u8 depth u8[depth] childIndex str leafName     (GetChild chain from the root)
str      := u8 byteLength UTF-8 bytes
```

Entry names are prefab names. Bounds are the mesh's own `m_LocalAABB`, so the pose does not change them. The writer writes a temp file and renames it over the table.

### `--check`

`surfaces.py --check` reads `$PEAK_DIR/PEAK_Data/resources.assets` directly and never the extracted data. For each entry it compares the item with the table, using the runtime fingerprint's rules: `Hand_R` within 1 mm and 0.5 degrees, every renderer path and leaf, vertex count and bounds, every group frame, and the counted-renderer total. It prints the game version, `drawn surfaces: M of N entries match` and one line per mismatch. It exits 0 on mismatches, and non-zero only when it cannot run. `tools/compat-check.sh` runs it after a game update and prints a skip line when it fails to run. A mismatched item reads its colliders in game, and vr.504 fails it. The fix is `mise run surfaces`.
