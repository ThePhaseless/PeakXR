# Mesh tools

These scripts read the game's item prefabs (drawn meshes, colliders, grips) offline and compare PeakXR's holds against what the player sees. They produced `docs/research/item-left-meshes.csv` and `docs/research/item-left-holds.md` (#254). The drawn-surface table in #261 will build on them.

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
| `extract.py` | Writes `<item>.npz` (drawn vertices and triangles in the item root's frame, game size) and `<item>.json` (active colliders, `Hand_R` and `Hand_L`, runtime-style bounds). It follows the rules of `item-grab-shapes.md`: no preview hands, active objects only, skinned meshes posed by their bones. |
| `geom.py` | Distance to a triangle mesh with a winding-number inside test, and closest points on box, sphere, capsule and convex-hull colliders (GJK). |
| `runtime.py` | An offline copy of `ItemHoldInfo.MeasureFit` at master 07e0abd3: close-in, probes, `LeftHold.Choose`, `ItemMirror`, `ShiftAcross`, `Clear` and `HoldGuard`'s straight forearm. Also reads a hold against the mesh (`mesh_reading`). Keep it in step with the C# when those rules change. |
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
