# Left holds against the drawn mesh

`item-left-meshes.csv` checks each of the 193 items with a `Hand_R` grip: does its left hold look like the right one mirrored, measured against the drawn mesh rather than the colliders the runtime fit reads? `item-left-holds.csv` is the older table from the `Palm` rule and is kept only for its history.

## Method

The meshes come from `resources.assets`, read with UnityPy (read-only). The rules are those of `item-grab-shapes.md`: active objects only, no preview hands, and bones posed for skinned meshes. Everything is in the item root's frame at game size. The scripts are in `tools/mesh` (see its README); the repo holds no mesh, only the derived numbers.

For each item:

1. Today's left hold: an offline copy of `ItemHoldInfo.MeasureFit`, run on the prefab's colliders:
   - the close-in shift, the probes and `LeftHold.Choose`;
   - the named planes in `ItemMirror`, `ShiftAcross` and `LeftHold.Clear`;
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

- C_Knight B, W and Variant: vr.504 sees the convex collider 0.061 m into the left forearm against 0.019. The drawn knight reaches 0.038 against 0.028, so the player sees no clip. Today's plane is the mirror, and the mesh's own leaning plane turns the head. The `HoldSweep.KnownLeft` entries stay, with this reason.
- Box-collider chess pieces (C_Knight, C_Bishop_m and its Variant, C_Pawn_f and its Variant, C_Queen): their box is up to 0.09 m narrower than the figure on the left hand's side. `ShiftAcross` pulls the left fist onto the box and into the figure: 0.006 m off the mesh against 0.043 in the right. Without the shift the mesh hold matches (0.034), but vr.504's collider gap differs by 0.03. A z plane fits both, but it shows the figure's back. A fix needs the fit and vr.504 to know the drawn surface.
- RitualDagger: the prefab's mesh is even about (-0.501, -0.011, 0.866) at -0.064 (look 0.012 against 0.050). The live dagger, though, is animated off the prefab pose. Offline, the collider asymmetry is 0.030 at x = 0 and 0.026 on today's plane. Run 5 measured 0.056 and 0.002 on the live item. The plane needs measuring on the live pose.
- FireWood, Mandrake: the planes that fix the forearm turn the branch or show the root's back.
- AncientIdol: the game's right hold is already inside the idol.
- CactusBall: the plane is right; the fist gap differs because of the spikes under it.
- Parasol, Parasol_Roots Variant: the plain mirror curls the hook the other way, and the plane through the stem and the hook, (-0.056, 0.297, 0.953) at 0.040, mirrors the mesh to 1 mm with the same fist gap in game (0.022 in both hands). But it fails vr.244: its far end is the centre of a bounding-box face, which lies about 0.2 m off the tilted stem and so off the plane, and it moves across the hand (-0.12 to 0.09). No shot showed the hook. Parked until vr.244 reads the real far end without losing its half-turn guard on the flag and FireWood.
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

At runtime, an item whose fingerprint differs falls back to its colliders and logs it once. vr.504 fails on any mismatch, the way it fails a stale `KnownLeft` entry. `mise run compat-check` reruns the extraction after a game update and diffs the result against the committed table. An item the game adds has no entry and keeps the colliders.

### What changes with it

- `Gap` reads the table where the fingerprint matches.
- vr.504's `ItemSolidGap` must read the same surface. A judge on colliders would fail holds the fit made right. Its collider number stays in the log.
- The `KnownLeft` knights and the box-collider chess pieces would then be judged on what is drawn, and `ItemMirror`'s collider-measured planes could be rechecked against the table.
- The game's own physics, welds and grabs keep their colliders. Only PeakXR's placement and its judge move to the drawn surface.
