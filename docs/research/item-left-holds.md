# Left holds against the drawn mesh

`item-left-meshes.csv` checks each of the 193 items with a `Hand_R` grip: does its left hold look like the right one mirrored, measured against the drawn mesh rather than the colliders the runtime fit reads? `item-left-holds.csv` is the older table from the `Palm` rule and is kept only for its history.

## Method

The meshes come from `resources.assets`, read with UnityPy (read-only). The rules are those of `item-grab-shapes.md`: active objects only, no preview hands, and bones posed for skinned meshes. Everything is in the item root's frame at game size. The scripts are not in the repo, and neither is any mesh. Only the numbers below are.

For each item:

1. **Today's left hold.** An offline copy of `ItemHoldInfo.MeasureFit`, run on the prefab's colliders:
   - the close-in shift, the probes and `LeftHold.Choose`;
   - the named planes in `ItemMirror`, `ShiftAcross` and `LeftHold.Clear`;
   - the straight forearm (`HoldGuard`, 9 samples, radius 0.10 m);
   - drawn scale 0.75 about the grip, or 1 for items that keep their size.

   Its collider readings match the game's: the Compass fist at (0.231, -0.011, -0.068) and 0.070 m off; the knights' left forearm 0.066 m deep (the fit's own estimate); Amulet_Clone 0.053 right against 0.015 left.
2. **Hold readings on the mesh.** For both hands, under that model: the fist's gap, the wrist's gap and the forearm's depth.
   - A point inside the mesh (winding number) reads 0, as `Collider.ClosestPoint` reads a point inside a solid.
   - The left hold is the right hold reflected across its plane and moved by its shift.
3. **Look.** The left-held item mirrored back into the right hand's frame, `S(q - shift)`, compared with the right-held item. The table gives the mean and the 90th percentile of the distance from 2,500 surface samples to the surface.
4. **Mesh planes.** Each candidate plane comes from a scan of 300 normals, refined by ICP on mirror pairs. Candidates are fitted twice: to the whole mesh, and to the region within 0.10 m of the hand. Each candidate is read as in step 2, with the runtime's shift and clear, the way a named plane would be.

An item changed only when all three of these held:

- its left hold failed on the mesh: the forearm deeper than the right's by over 0.02 m, the fist gap off by over 0.02 m or the wrist gap by over 0.03 m, or an axis render showing the item turned;
- a candidate passed the same tests and every vr.504 clause on the colliders (gap, forearm, wrist, the forearm limit, the far end, and the front within the plane);
- axis renders of the right hold and the flipped-back left hold looked alike.

The look number alone did not decide anything. It is an area average, so a knight's head or a parasol's hook barely moves it. On the knights, the mesh's best plane scored better than today's plane while it visibly turned the head.

## Changed

| Item | Before (left hand) | After |
| --- | --- | --- |
| Amulet_Clone | wrist 0.062 m off the medallion against 0.006 in the right: the hand on another part, the figure turned | wrist 0.013, forearm 0.048 against 0.053; the face's normal lies in the plane |
| Pepper Berry | fist inside the pepper (0 against 0.062), the curve turned round | fist 0.048, look 0.049 -> 0.015 |
| Parasol, Parasol_Roots Variant | the hook curled the other way (look p90 0.138) | the plane through the stem and the hook: holds equal to 1 mm, look p90 0.013 |
| Mushroom Glow | seen from behind, forearm 0.027 nearer the caps | forearm and fist within 0.005 of the right |
| Shell Big | the shell's point aimed back | the point aims as in the right hand; no plane mirrors a spiral shell exactly |

## Still off

- **C_Knight B, W, Variant.** vr.504 sees the convex collider 0.061 m into the left forearm against 0.019. The drawn knight reaches 0.038 against 0.028, so the player sees no clip. Today's plane is the mirror, and the mesh's own leaning plane turns the head. The `HoldSweep.KnownLeft` entries stay, with this reason.
- **Box-collider chess pieces** (C_Knight, C_Bishop_m and its Variant, C_Pawn_f and its Variant, C_Queen). Their box is up to 0.09 m narrower than the figure on the left hand's side. `ShiftAcross` pulls the left fist onto the box and into the figure: 0.006 m off the mesh against 0.043 in the right. Without the shift the mesh hold matches (0.034), but vr.504's collider gap differs by 0.03. A z plane fits both, but it shows the figure's back. A fix needs the fit and vr.504 to know the drawn surface.
- **RitualDagger.** The prefab's mesh is even about (-0.501, -0.011, 0.866) at -0.064 (look 0.012 against 0.050). The live dagger, though, is animated off the prefab pose. Offline, the collider asymmetry is 0.030 at x = 0 and 0.026 on today's plane. Run 5 measured 0.056 and 0.002 on the live item. The plane needs measuring on the live pose.
- **FireWood, Mandrake.** The planes that fix the forearm turn the branch or show the root's back.
- **AncientIdol.** The game's right hold is already inside the idol.
- **CactusBall.** The plane is right; the fist gap differs because of the spikes under it.
- **Candidates.** A mesh plane looks closer, but the hold passes today: Glizzy and its Cattail variant, Marshmallow, the Berrynana peels, Dynamite, Bandages, AloeVera, WarpFungus, BingBong. They stay unchanged until an in-game shot shows today's hold is wrong. #254 records the Glizzy as right under today's half turn.

## Limits

- The forearm is the straight model the runtime fit uses, not the drawn arm vr.504 reads. In #254 the two differed by up to 0.022 m.
- The front turn (`ItemFront.Turn`, capped by the forearm guard) is not modelled. On a front item, facing is read only from whether the front lies in the plane.
- Grips come from the prefab pose. An item whose `Hand_R` or model is animated in the hand, like the dagger, can sit elsewhere in play.
- A convex mesh collider is taken as the hull of its vertices. PhysX may simplify the hull, by millimetres.
