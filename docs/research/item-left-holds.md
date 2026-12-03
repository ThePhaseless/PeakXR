# Left holds against the drawn mesh

`item-left-meshes.csv` checks each of the 193 items with a `Hand_R` grip: does its left hold look like the right one mirrored, measured against the drawn mesh rather than the colliders the runtime fit reads? `item-left-holds.csv` is the older table from the `Palm` rule and is kept only for its history.

## Method

The meshes come from `resources.assets`, read with UnityPy (read-only). The rules are those of `item-grab-shapes.md`: active objects only, no preview hands, and bones posed for skinned meshes. Everything is in the item root's frame at game size. The scripts are in `tools/mesh` (see its README); the repo holds no mesh, only the derived numbers.

For each item:

1. Today's left hold: an offline copy of `ItemHoldInfo.MeasureFit`, run on the prefab's colliders:
   - the close-in shift, the probes and `LeftHold.Choose`;
   - the named planes in `ItemMirror`, `ShiftAcross` and `LeftHold.Clear`;
   - `LeftHold.Clear` clears to the lower of the guard limit and the right hold's own depth plus 0.015 m (`LeftHold.ClearLimit`, batch 7, #254);
   - the straight forearm (`HoldGuard`, 9 samples, radius 0.10 m);
   - drawn scale 0.75 about the grip, or 1 for items that keep their size.

   Its collider readings match the game's: the Compass fist at (0.231, -0.011, -0.068) and 0.070 m off; the knights' left forearm 0.066 m deep (the fit's own estimate); Amulet_Clone 0.053 right against 0.015 left.
2. Hold readings on the mesh, for both hands, under that model: the fist's gap, the wrist's gap and the forearm's depth.
   - A point inside the mesh (winding number) reads 0, as `Collider.ClosestPoint` reads a point inside a solid.
   - The left hold is the right hold reflected across its plane and moved by its shift.
3. Look: the left-held item mirrored back into the right hand's frame, `S(q - shift)`, compared with the right-held item. The table gives the mean and the 90th percentile of the distance from 2,500 surface samples to the surface.
4. Mesh planes: each candidate plane comes from a scan of 300 normals, refined by ICP on mirror pairs. Candidates are fitted twice: to the whole mesh, and to the region within 0.10 m of the hand. Each candidate is read as in step 2, with the runtime's shift and clear, the way a named plane would be.

An item changed only when all of these held:

- its left hold failed on the mesh: the forearm deeper than the right's by over 0.02 m, the fist gap off by over 0.02 m or the wrist gap by over 0.03 m, or an axis render showing the item turned;
- a candidate passed the same tests and every vr.504 clause on the colliders (gap, forearm, wrist, the forearm limit, the far end, and the front within the plane);
- axis renders of the right hold and the flipped-back left hold looked alike;
- in game, vr.504 and vr.244 passed it, and the right shot matched the flipped left shot better than the master run's left shot did (Pepper Berry had no master left shot; its before is the offline render).

The look number alone did not decide anything. It is an area average, so a knight's head or a parasol's hook barely moves it. On the knights, the mesh's best plane scored better than today's plane while it visibly turned the head.

## Changed

In game (vr.504, run on b85228bb) every changed item's left hold reads like its right one, and the numbers match the offline model to within 0.009 m. Amulet_Clone: gap 0.001 against 0.006, wrist 0.014 against 0.009, forearm 0.043 against 0.046. Mushroom Glow: gap 0.058 against 0.067, forearm 0.016 against 0.024. Pepper Berry: forearm -0.001 against -0.005, wrist 0.056 against 0.057. Shell Big: forearm 0.077 against 0.063, wrist 0.005 against 0.009. Against master's vr.504 left hold: Amulet_Clone's wrist 0.024 -> 0.014 and forearm 0.035 -> 0.043 (right 0.009 and 0.046); Mushroom Glow's gap 0.074 -> 0.058 and forearm 0.032 -> 0.016 (right 0.067 and 0.024); Shell Big's wrist 0.021 -> 0.005 (right 0.009) while its forearm went 0.063 -> 0.077 (right 0.063, within vr.504's 0.03). Shell Big is closer, not mirrored: in vr.244 its far end sits lower in the left hand (up -0.63 against -0.34). Next to the master run's shots, the left holds of Amulet_Clone (side-on before), Shell Big (its spiky end at the eyes before) and Mushroom Glow now look like the right ones. Pepper Berry had no left shot on master; its pair now matches.

| Item | Before (left hand) | After |
| --- | --- | --- |
| Amulet_Clone | wrist 0.062 m off the medallion against 0.006 in the right: the hand on another part, the figure turned | wrist 0.013, forearm 0.048 against 0.053; the face's normal lies in the plane |
| Pepper Berry | fist inside the pepper (0 against 0.062), the curve turned round | fist 0.048, look 0.049 -> 0.015 |
| Mushroom Glow | seen from behind, forearm 0.027 nearer the caps | forearm and fist within 0.005 of the right |
| Shell Big | the shell's point aimed back | the point aims as in the right hand; no plane mirrors a spiral shell exactly |

## Still off

- C_Knight B, W and Variant: vr.504 sees the convex collider 0.061 m into the left forearm against 0.019. The drawn knight reaches 0.038 against 0.028, so the player sees no clip. Today's plane is the mirror, and the mesh's own leaning plane turns the head. The `HoldSweep.KnownLeft` entries stayed, with this reason, until the drawn-surface table (below) let vr.504 judge the knights on the mesh; they are now gone.
- C_Knight, the box-collider knight: its box is narrower than the figure on the left hand's side, and `ShiftAcross` pulls the left fist onto the box and into the figure (0.043 m off the mesh against 0.086 in the right). On the drawn-surface table its left forearm fails vr.504 (below), so it keeps its colliders. The other box chess pieces (C_Bishop_m, C_Pawn_f, their Variants and C_Queen) read the table now (#254): their left fist sits 0.034 m off the figure against 0.043 in the right.
- RitualDagger: the prefab's mesh is even about (-0.501, -0.011, 0.866) at -0.064 (look 0.012 against 0.050). The live dagger, though, is animated off the prefab pose. Offline, the collider asymmetry is 0.030 at x = 0 and 0.026 on today's plane. Run 5 measured 0.056 and 0.002 on the live item. The plane needs measuring on the live pose.
- FireWood, Mandrake: the planes that fix the forearm turn the branch or show the root's back.
- AncientIdol: the game's right hold is already inside the idol.
- CactusBall: the plane is right; the fist gap differs because of the spikes under it.
- Parasol, Parasol_Roots Variant: the plain mirror curls the hook the other way, and the plane through the stem and the hook, (-0.056, 0.297, 0.953) at 0.040, mirrors the mesh to 1 mm with the same fist gap in game (0.022 in both hands). It was parked because vr.244 read its far end on a bounding-box face about 0.2 m off the tilted stem, which the plane moved across the hand. Their far-end-only table entries (#263) now put the far end on the stem tip, (0.113, 1.496, -0.417), where the plane flips nothing. On that tip the unlisted rule (Origin) fails vr.244 in game: the stem leans 0.13 m outward in the right hand and 0.06 m inward in the left. `surface_check.py`'s grip-frame flip check misses that (no axis changes sign; the tip moves 0.225 m), so the plane is listed again.
- Candidates, where a mesh plane looks closer but the hold passes today: Glizzy and its Cattail variant, Marshmallow, the Berrynana peels, Dynamite, Bandages, AloeVera, WarpFungus, BingBong. They stay unchanged until an in-game shot shows today's hold is wrong. #254 records the Glizzy as right under today's half turn.

## Limits

- The forearm is the straight model the runtime fit uses, not the drawn arm vr.504 reads. In #254 the two differed by up to 0.022 m.
- The front turn (`ItemFront.Turn`, capped by the forearm guard) is not modelled. On a front item, facing is read only from whether the front lies in the plane.
- Grips come from the prefab pose. An item whose `Hand_R` or model is animated in the hand, like the dagger, can sit elsewhere in play.
- A convex mesh collider is taken as the hull of its vertices. PhysX may simplify the hull, by millimetres.

## Moved main grips (grip-points)

The `moved_*` columns hold the right-hand forearm depth for the grips `GripMove` moves on `feat/grip-points`. Each grip is computed under the same straight forearm, with its untilted pose and the best `ClearForearm`-style tilt (palm axis or tube, thumb side kept within 30 degrees). The collider column reproduces the 0.063-0.100 m that branch logs.

The drawn mesh reads 0.01 to 0.03 m shallower than the hull, which is not enough:

- The bottles' and pawns' necks still put the 0.10 m forearm 0.05 to 0.08 m into the item's shoulder. The guard limit there is 0.01.
- The Balloon's knot reaches 0.034 against a limit of 0.026.
- Only two grips pass: the BalloonBunch tilted 20 degrees (0.042 against 0.058) and the Lantern_Faerie bail (-0.002).
- The Cursed Skull jaw reaches 0.046 within its 20-degree tilt.

## Proposal: a drawn-surface table for the fit and the guard

This is a proposal, not implemented. Today `ItemHoldInfo.Gap` reads the convex colliders, and every consumer inherits their errors:

- the left-hold fit (probes, `ShiftAcross`, `Clear`);
- `HoldGuard` (the front-turn share, the barrel slide);
- grip-points' `ClearForearm`;
- vr.504.

A hull fills the gap under a knight's head, and a box is narrower than a chess figure. A table of the drawn surface would replace both errors with the shape the player sees.

### Shape

Per item, keyed by prefab name, a set of spheres that fills the drawn mesh:

- Each sphere is a centre and a radius (4 floats) in the frame of the drawn part it belongs to. That part is a renderer object, named by its path under the item root. An animated part (the dagger's model, the parasol's canopy) then carries its spheres along at runtime.
- The gap to the surface is `max(0, min_i(|p - c_i| - r_i))`. The closest point, which `ShiftAcross` needs, lies along `p - c_i` of the sphere that wins.
- The fit budget is 5 ms. A fit reads about 1,000 points, so with 64 spheres that is 64k sphere tests, well under 1 ms. The loop allocates nothing, as `HoldGuard` already does.

### Size

Up to 64 spheres for an item, fitted to within 5 mm of the surface. That comes to 193 x 64 x 16 bytes, about 200 KB, held as one embedded binary resource in `PeakXR.Core` and loaded once. A part that is a thin sheet (a page, a flag's cloth) gets small spheres along its middle surface and is flagged as a sheet.

### Generation

A repo script under `tools/` runs as `mise run surfaces` through `uv run --with UnityPy`. It reads `$PEAK_DIR` read-only, exactly as this note's extraction did, and writes only derived numbers. Like the other derived numbers in this folder, no mesh is committed. The fit itself:

1. Sample the mesh surface and the inside (winding number).
2. Cover the inside greedily with the largest sphere at each point that stays inside the surface and within 5 mm of it.
3. Stop at 64 spheres or at full cover.

The script also writes a CSV of each item's fit error, so a coarse item shows.

### Sync with game updates

Each item's entry carries a fingerprint:

- the drawn bounds the runtime already computes (`ItemHoldInfo.LocalBounds`), within 5 mm;
- the `Hand_R` pose;
- the vertex count of each part.

At runtime, an item whose fingerprint differs falls back to its colliders and logs it once. vr.504 fails on any mismatch. `mise run compat-check` reruns the extraction after a game update and diffs the result against the committed table. An item the game adds has no entry and keeps the colliders.

### What changes with it

- `Gap` reads the table where the fingerprint matches.
- vr.504's `ItemSolidGap` must read the same surface. A judge on colliders would fail holds the fit made right. Its collider number stays in the log.
- The `KnownLeft` knights and the box-collider chess pieces would then be judged on what is drawn, and `ItemMirror`'s collider-measured planes could be rechecked against the table.
- The game's own physics, welds and grabs keep their colliders. Only PeakXR's placement and its judge move to the drawn surface.

## Re-measured on the drawn-surface table (#261)

The table (`src/PeakXR.Core/Data/drawn-surfaces.bin`, built by `mise run surfaces`) fills each item's drawn mesh with spheres. Where an item matches its fingerprint, the hold fit, the guards, the walk and vr.504 read the table. `tools/mesh/surface_check.py` fits every item twice with `runtime.py`, once on the colliders (today) and once on the table, at the held pose. It reads both hands with vr.504's gap clauses on each hold's own source and on the drawn mesh, at x0.75 and at x1, and writes `item-surface-holds.csv`. The model covers only the gap clauses. The in-game vr.504 run has the final say.

It took three rounds, each on a regenerated table:

1. On the first table, two walked main lines read beyond the fit's near region: FireWood (44 points) and Glizzy_CattailVariant (81), all on the line drawn at x0.75. Four items read worse on the table. They went to `EXTRA_ANCHORS` and `EXCLUDE` in `surfaces.py`.
2. Nothing fell outside the near region, but the x1 sweep found four more items that read worse on the table. They went to `EXCLUDE`.
3. Clean: nothing outside the near region, no pocket, and no exclusion at either size.

Two runs of the generator give byte-identical tables.

`SKIP_PARTS` stays empty. The decompile switches no fitted part off while the item is held. `Item.HideRenderers` runs only from `PutInBackpackRPC` (Item.cs:1315), `CursedSkullVFX` hides its part only in a backpack (CursedSkullVFX.cs:18), `BingBongAudioSwitch` switches audio objects, `WarpCompassVFX` switches post-process volumes, and `Guidebook` switches its canvas, colliders and page spreads (Guidebook.cs:104, 144, 241).

Of the 193 items, 86 have a full entry, 7 a far-end-only entry (RitualDagger, Flag_Plantable_Checkpoint, FireWood, C_Knight, Pepper Berry and both parasols, #263) and 2 a fingerprint-only entry (Amulet_Clone, Shell Big). The other 98 have none, because of the fit gates or `EXCLUDE`. The box chess pieces C_Bishop_m, C_Pawn_f, their Variants and C_Queen get a near-gate allowance (`NEAR_GATE_ALLOW`: 6 mm p90, 26 mm max), which they missed by under 1 mm at p90 (#254). Items without a full entry keep their colliders and every workaround; a far-end-only entry gives only the far end its spheres. 85 items read the table. EarlyWorm has an entry but is never fitted, because it has no solid collider once held.

### Coverage and pockets

- Every point that a hold or a walked main line asks the table for lies within 0.35 m of the fit's anchors (`outside_near` is 0 on every row).
- No hold point lies in an interior pocket of the table (`in_pocket` is 0). 60 full entries have more than 5 mm of interior underfill near the anchors: the chess pieces up to 21 mm, the Clusterberries 31 mm. No hold reads there.
- No pack or book has an entry. All four packs miss the underfill gate on the worn mesh (near p90: Backpack 30.5 mm, Jetpack 18.5, Rocketpack 11.2, Fannypack 9.7), and every Guidebook variant misses it on its page meshes. Their strap and `BookPoint` holds read the colliders as today, so they need no plane decision. `runtime.py` does not port those holds, so the pack and book rows in the CSV show the generic `Hand_R` hold, and `surface_check.py` stops if a pack or book ever gets a full entry. The held-pose override fits the parts the plan expects: `Backpack/Mesh_Worn` on the Backpack, Fannypack and Jetpack, and `Rocket/Mesh_Ground` on the Rocketpack. All four packs read their PPtrs from the MonoBehaviour's tail.

### Exclusions

In every case the mesh fails the same clause, so the colliders were hiding a real difference.

| Item | Why |
| --- | --- |
| C_Knight | Its box collider hides the figure. On the table the left forearm reads 0.059 m deep against the game's -0.001 (mesh 0.060), and vr.504's forearm and mirror clauses fail. Far-end-only entry. |
| HealingPuffShroom | The table moves its plane from Origin to CentreZ, which turns its far end round (vr.244). It is PlanesOut today, so it cannot be pinned. |
| Pepper Berry | On the table, its listed plane's left forearm reads 0.036 m deeper than the right and the wrist 0.035 m off it (the mesh agrees). Far-end-only entry. |
| RitualDagger | On the table the left fist reads 0.029 m and the wrist 0.031 m off the right (the mesh agrees). The live dagger is animated off the prefab pose anyway (see Still off). |
| Amulet_Clone | At x1 the right fist reads 0.020 m off against the left's 0.000 (mesh 0.018 and 0.000). Fingerprint-only entry. |
| Amulet_InfiniteStamina | At x1 the left fist reads 0.037 m off against the right's 0.063 (mesh 0.035 and 0.062). |
| CloudFungus | At x1 the left wrist reads 0.116 m off against the right's 0.084 (mesh 0.115 and 0.082). |
| FireWood | At x1 the left forearm reads -0.009 against the right's -0.047, and the wrist 0.080 against 0.115 (the mesh agrees). |

No item needed a PIN. Five planes move: Amulet_SuperJump goes from Origin to CentreX, and the three Clusterberries and the BalloonBunch from CentreX to Origin. They read the same or better on the mesh, look alike within 0.003 m (look p90), and flip no far end.

The BalloonBunch's table entry depends on removing its `GripMove` allowance. Without the allowance the table hold picks Origin and passes every clause. With it, the table picks CentreZ at 0.014 and the mesh reads the right forearm 0.005 m and the left 0.001 m past their limits, where the colliders' CentreX hold fails nothing. If that removal is ever reverted, the BalloonBunch goes to `EXCLUDE`.

### Compass (vr.501)

vr.501's item-gap clause stays on the colliders. On the table-fit hold the fist sits 0.070 m off the collider in both hands, under the 0.104 limit, so the Compass passes.

### Listed planes

No listed plane qualifies for UNLIST, so every one stays (KEEP):

| Item | Why it stays |
| --- | --- |
| RitualDagger, FireWood, Pepper Berry, C_Knight, Amulet_Clone | Excluded (far-end-only entries) or fingerprint only, so they read colliders. |
| Flag_Plantable_Checkpoint, the four Berrynanas, Mushroom Lace Poison, Shell Big | No full entry. |
| Amulet_Healing | The unlisted CentreX fails vr.504's fist clause (left 0.000 against right 0.036) and reads worse on the mesh. |
| MagicBean | The unlisted Origin looks less alike (look p90 0.035 against 0.022). |
| Mushroom Lace | The unlisted Origin flips its far end and looks less alike (0.057 against 0.015). |
| C_Knight B, W and Variant | The unlisted rule picks CentreZ, the plane the listing replaced because it turns the head round (#254). |
| Mushroom Glow | The unlisted CentreZ is PlanesOut, flips its far end and looks less alike. |

The four kept mesh planes pass vr.504's gap clauses. Mushroom Glow reads the table; Amulet_Clone, Pepper Berry and Shell Big read their colliders.

### On the final planes

- **Knights (KnownLeft).** On the table, the knights' left forearm reads 0.009 m deeper than the right at x0.75 and 0.007 m at x1. On the colliders it reads 0.038 and 0.047. Every vr.504 clause passes on the table. At x1 the collider model matches the wrist failure seen in game on #254 exactly (left 0.041 against right 0.076). Its forearm reads 0.057 against 0.010, where the game read 0.053 against 0.001. On the table the wrist reads 0.079 against 0.085. KnownLeft can go for C_Knight B, W and Variant (REMOVE).
- **BalloonBunch.** Without the allowance, the moved grip keeps its move at x0.75 and at game size (tilt 10 and 20 degrees). The right forearm reads 0.055 m and the left 0.055, against a limit of 0.057 (mesh 0.056 and 0.056). The allowance can go (REMOVE), and its removal is required (see Exclusions). It has since been removed (`runtime.MOVES` sets it to 0), so a regenerated `item-surface-holds.csv` reads "KEEP (no table hold)" for it, and its colliders hold moves from CentreX to Origin.
- **Box chess pieces.** The Bishop_m, Pawn_f and Queen figures missed the underfill gate, mostly on its 20 mm near max (23 to 25 mm). With `NEAR_GATE_ALLOW` they have full entries, and on the table every one reads its left fist 0.034 m off the figure against 0.043 in the right, within vr.504's MirrorGap (on the colliders: C_Bishop_m and its Variant 0.006, C_Pawn_f and its Variant 0.012, C_Queen 0.020). C_Knight stays excluded and on its colliders: 0.043 against 0.086.
- **Named lines.** All stay (KEEP). Glizzy, Marshmallow and both parasols have no entry. On Glizzy_CattailVariant, the seeded walk finds a line 20 degrees off the named one, spanning 0.18 m of its 0.80 m.
- **Parasol (#263).** Neither parasol has a full entry, because the canopy parts miss the underfill gate, so both read their colliders. Their far-end-only entries put the far end on the stem tip, where the #263 plane flips nothing. The unlisted rule (Origin) passes vr.504 and flips nothing there too, but vr.244 in game reads its tip leaning across the hand, so the plane is listed (LISTED).
- **Far ends.** Switching vr.244's far end to the table adds no flip on any long-axis item with a full or far-end-only entry. On the checkpoint flag it removes the box far end's flip.
- **Half turns.** On the flag's and FireWood's far-end-only entries, vr.244's half-turn guard still catches every plane it catches on the box far end.

### What changed after the re-measure

- `HoldSweep.KnownLeft` is gone, with its knight entries, its bounded forearm exception and its stale-entry check. vr.504 judges the knights in full on the table, and their listed plane reports no named problem there at x0.75 or x1. A Core test requires a full sphere entry for C_Knight B, W and Variant, so a table that loses them fails the build's tests before the old clip comes back.
- Every `ItemMirror` plane and every named `GripAlong` line stays, as above. No PIN was needed.
- The parasols get their stem plane back: with their far end on the table (#263), the unlisted rule passes offline but tilts the stem across the hand in vr.244. The other far-end-only items take their far end from the table too.
- The box chess pieces C_Bishop_m, C_Pawn_f, their Variants and C_Queen read the table (#254).
- The BalloonBunch's `GripMove` allowance is removed: its table entry is valid without it, and the guard and vr.504 now read its forearm against the plain limit.
