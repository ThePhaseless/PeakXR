# Book grips on the drawn mesh

`book-grips.csv` gives the numbers the book grips are built from (#221, #185): the two cover bones of the Book of Bones and the Guidebook, the points on them, the axes, the edge and tray hand points, forearm depths, and the open clip sampled from closed to open. Nothing here ran in the game. `tools/mesh/books.py` prints every number below. Its JSON dump has more, including each open sample and the bone rotations.

## Method

- The data is the game's `resources.assets` and `globalgamemanagers.assets`, read with UnityPy (read-only). The script also needs TypeTreeGeneratorAPI for one field, `Guidebook.bookTransform` (see `tools/mesh/README.md`).
- A MonoBehaviour's class comes from its raw `m_Script` pointer. The generated typetree misreads that field, but the fields after it read correctly. The script checks this: the Guidebook's `anim` field must point at the root Animator, or the run stops.
- Clips are decoded from their Mecanim data (streamed, dense and constant curves) and mapped to prefab paths by the CRC32 of each path. Every Transform and GameObject curve has to match a prefab path, or the run stops. Renderer `m_Enabled` curves are applied too (BookOfBonesOpen has one, on `Page3`, which stays 1 throughout). The material property curves are not decoded, since they change no geometry. Euler curves use Unity's z-x-y order.
- The drawn mesh at a pose: every enabled MeshRenderer under an active object, plus the skinned covers posed by their bones. The preview hands are left out, as `extract.py` leaves them out.
- The fist model is `runtime.py`'s. The hand bone sits 0.07 m behind the fist along the forearm, and the grip frame is `moved.py`'s (forearm +Y, thumb side +Z). The fist is seated 0.01 m off the drawn surface, at drawn size.
- The forearm is the straight `HoldGuard` model: 9 samples, radius 0.10 m. The drawn item is shrunk by the drawn scale about the hand bone, because `HeldItemScale` shrinks it about `HoldPivot`.
- A grip is kept only when its forearm depth stays within the game `Hand_R` hold's depth + 0.02 m, which is the limit used below. A grip that fails is tilted in 10-degree steps up to 40, about the palm axis and then the tube, as `GripMove.ClearForearm` does.

Frames:

- item: the item root at game size. The root's own TRS is left out.
- book: the frame U3/U4 read live points in. For BookOfBones it is the item root. For the Guidebook it is `bookTransform`'s own local frame.
- bone: a cover bone's local frame, in bone units. Each bone's lossy scale is 0.2574 (the `Book/Guidebook` node's scale).

Assumptions this measurement makes:

- The closed pose is each book's `Closed` animator state (its default state), not the prefab's saved pose. For the Guidebook the two are identical. For BookOfBones they differ: see Closed pose below.
- The open pose is the last keyframe of `BookOfBonesOpen` (1.983 s) or `Guidebook_Open` (0.5 s). Neither clip loops. The Guidebook state machine has no transitions: the code plays `Open`, `Close` and the two page flips directly (Guidebook.cs:142, 164, 224, 230). So the open book rests on `Open`'s last frame, and both flips end on that same pose (0.000 m apart). `Guidebook_Idle` is never played, and it ends 0.071 m away from that pose.
- The left hand's grip is the right one mirrored across x = 0, through the driver's mirror and the Origin left-hold plane (item-left-meshes.csv rows 33 and 104).

## Classes and scale

| Book | Root components | HeldItemScale |
| --- | --- | --- |
| BookOfBones | `Item` (the base class), `Action_BookOfBonesAnim`, `Action_BecomeSkeleton`, `Action_ClearAllStatus`, `Action_ModifyStatus` ×2, `Action_ReduceUses`, `ItemUseFeedback`, `CursedSkullVFX`, the Animator and the usual item parts | Shrunk. It is no `Guidebook`, and neither the root nor any child carries `Action_Guidebook`, `Action_Passport`, `Action_ShowBinocularOverlay`, `Action_Torch`, `Parasol`, `Lantern`, `Candle` or `Flare` (HeldItemScale.cs:91-103; the children hold only `HandVisual` and `ParticlePlatformSettings`), so it is drawn at the setting, 0.75 by default |
| Guidebook | `Guidebook` (`isSinglePage` false, `readingDistance` 0.5 on the prefab), `Action_Guidebook`, `Action_GuidebookScroll`, the Animator and the usual item parts | Exempt (f = 1) |

BookOfBones is measured at 0.75 and again at 1, since `HoldPivot` (the hand bone) depends on the drawn scale.

## Cover bones

Both books use the same cover mesh and armature. There is one `SkinnedMeshRenderer` (BookOfBones `Book/Guidebook/Cube`, Guidebook `Book/Guidebook/Covers`) with 128 vertices, and each vertex has a single bone at weight 1:

| Index | Bone | Cover | Vertices | Mesh-space bind position |
| --- | --- | --- | --- | --- |
| 0 | `Book/Guidebook/Armature/Left` | cover L: the front cover, which swings to -x (mean x -0.199 m on BookOfBones, -0.215 m on the Guidebook) | 64 | (0, 0, 0) |
| 1 | `Book/Guidebook/Armature/Right` | cover R: the back cover, the reader's right page in the spread (mean x +0.200 m) | 64 | (0, 0, 0) |

- Both bind positions are (0, 0, 0), and both bones have the same rest TRS. The bindposes differ by a mirror: bone 0's rows are (0 0 1 0; -1 0 0 0; 0 -1 0 0) and bone 1's are (0 0 -1 0; 1 0 0 0; 0 -1 0 0). Cover L's vertices sit at bone-frame x -0.058..-0.002 and cover R's at +0.002..+0.058.
- So assumption 15's 0.03 m check on bind positions cannot catch a swapped bone order. A check on the bindposes' first row (bone 0: +z, bone 1: -z) would catch one.
- Cover R also moves in the clips. Its bone turns 18.9 degrees on BookOfBones and 5.0 on the Guidebook, and it rides `Book/Guidebook`'s slide: its largest vertex move is 0.213 m (BookOfBones) and 0.201 m (Guidebook). Cover L turns 162.3 degrees (BookOfBones) and 175.0 (Guidebook) about the spine.
- The spine is at book-local x -0.2, with cover L's bone origin on it. The hinge is parallel to v within 0.01 degrees.

## bookTransform (Guidebook)

The serialized `bookTransform` pointer (path id 12809) is `Book`, a direct child of the root.

| Node | Rest position | Rest rotation | Rest scale | Animated |
| --- | --- | --- | --- | --- |
| `Book` | (0, 0, 0) | identity | (1, 1, 1) | no clip binds it |

- So `BookRestInItem` is the identity for the Guidebook too, and `bookTransform`'s rest lossy scale is (1, 1, 1). No ancestor is scaled or rotated.
- The clips animate only nodes below `Book`: `Book/Guidebook` (position and euler), both bones, the page pivots and pages, and the SFX objects' active flags.
- A book-frame point is therefore an item-frame point at rest, and the open clip never reaches the item hold through `bookTransform`.
- Guidebook.cs:167-168 send `bookTransform` back to local zero on close, which agrees with this rest pose.

For BookOfBones the book frame is the item root, so `BookRestInItem` is the identity there as well.

## Closed pose

BookOfBones' `BookOfBonesClosed` state differs from its prefab:

- It moves `Book/Guidebook` from (-0.200, 0.033, -0.043) to (-0.200, 0, 0) in `Book`'s frame.
- It hides `Page0`, `Page3`, `Page4` and `Page5`.

The root Animator is enabled on the prefab (the script checks this) and plays this state on enable, so the game draws this pose, not the prefab's. The drawn bounds move to x -0.259..0.209, y -0.294..0.187, z 0.022..0.306. The prefab pose's bounds were x -0.259..0.209, y -0.273..0.225, z -0.042..0.270.

BookOfBones' box collider, `Book/Collider`, keeps the prefab's offset (0, 0.033, -0.043). So the drawn closed book sits 0.054 m off its own collider. The rig run should confirm the drawn pose.

The Guidebook's `Guidebook_Closed` matches its prefab exactly, and the script asserts that as a check on the clip decoder.

## Axes

Taken at the closed pose:

- n is cover R's thin axis.
- v is the spine (cover L's hinge between closed and open), made normal to n and pointing up.
- u is v × n, pointing from the spine to cover R's free edge.

| Book | u (item) | v (item) | n (item) | Reader side (item) | u to (1, 0, 0) |
| --- | --- | --- | --- | --- | --- |
| BookOfBones | (1, 0, 0) | (0, 0.8824, 0.4705) | (0, -0.4705, 0.8824) | (0, 0.4705, -0.8824) | 0.00° |
| Guidebook | (1, 0, 0) | (0, 1, 0) | (0, 0, 1) | (0, 0, -1) | 0.00° |

- The book-frame axes equal the item-frame ones on both books, since `BookRestInItem` is the identity.
- In each bone's frame u is +y, v is +z and n is +x.
- BookOfBones leans back 28.1 degrees about x.
- The u-to-plane angle is 0 on both books, within the 3-degree bound, so assumption 8's fallback left rotations are not needed.

## Points on the covers

Bone frame (bone units, at mid-height and mid-thickness). The extreme vertex columns of each cover are taken along the book axes as each bone carries them:

| Cover | Spine | Free edge | Bottom | Top | Extent u / v / n |
| --- | --- | --- | --- | --- | --- |
| L (bone 0) | (-0.0302, 0.0242, 0.0398) | (-0.0302, 1.5903, 0.0398) | (-0.0302, 0.8073, -0.9602) | (-0.0302, 0.8073, 1.0398) | 0.024..1.590 / -0.960..1.040 / -0.058..-0.002 |
| R (bone 1) | (0.0302, 0.0242, 0.0398) | (0.0302, 1.5903, 0.0398) | (0.0302, 0.8073, -0.9602) | (0.0302, 0.8073, 1.0398) | 0.024..1.590 / -0.960..1.040 / 0.002..0.058 |

Both books give the same numbers. In metres a cover is 0.403 m wide (spine to free edge) and 0.515 m tall.

The static closed points, item frame, with assumption 7's `EdgePoint` at the closed pose:

| Book | Right edge | Left edge (the spine) | Centre | Tray | Tray drop |
| --- | --- | --- | --- | --- | --- |
| BookOfBones | (0.2093, -0.0626, 0.1627) | (-0.1938, -0.0553, 0.1490) | (0.0078, -0.0590, 0.1558) | (0.0078, -0.2860, 0.0347) | 0.2574 |
| Guidebook | (0.2093, 0.0102, 0.0078) | (-0.1938, 0.0102, -0.0078) | (0.0078, 0.0102, 0.0000) | (0.0078, -0.2471, 0.0000) | 0.2574 |

The tray is `centre - drop * v`, with the drop taken as cover R's half height.

These are the two outer edges, which give the centre and the tray. The left hand no longer holds the left outer edge: since round 8 it holds the right edge's mirror across x = 0 (see The left hand as the right's mirror), and the table's `ClosedLeft` is that point, (-0.2093, -0.0626, 0.1627) and (-0.2093, 0.0102, 0.0078).

## Hand points and rotations

Rotation inputs for `GripMove.Orient(Hand_R rotation, tube, forearm)`, item frame:

| Grip | Tube | Forearm | BookOfBones | Guidebook |
| --- | --- | --- | --- | --- |
| Edge | v | +u | tube (0, 0.8824, 0.4705), forearm (1, 0, 0) | tube (0, 1, 0), forearm (1, 0, 0) |
| Tray | u | toward the reader and down, `normalize(reader - v)` | tube (1, 0, 0), forearm (0, -0.2912, -0.9567) | tube (1, 0, 0), forearm (0, -0.7071, -0.7071) |

The hand bone is the anchor (the edge point, or the tray) plus an item-frame offset. The fist is seated 0.01 m (drawn) off the drawn mesh:

| Book, scale | Edge: bone - anchor | Tray: bone - anchor | Edge bone (closed) | Tray bone (closed) |
| --- | --- | --- | --- | --- |
| BookOfBones ×0.75 | (0.1067, 0, 0) | (0, -0.0466, -0.0810) | (0.3160, -0.0626, 0.1627) | (0.0078, -0.3327, -0.0462) |
| BookOfBones ×1 | (0.0800, 0, 0) | (0, -0.0292, -0.0717) | (0.2893, -0.0626, 0.1627) | (0.0078, -0.3153, -0.0369) |
| Guidebook ×1 | (0.0800, 0, 0) | (0, -0.0595, -0.0495) | (0.2893, 0.0102, 0.0078) | (0.0078, -0.3066, -0.0495) |

- With drawn scale f, BookOfBones' offset is A + B / f. The edge has A = 0 and B = (0.08, 0, 0): the 0.01 m seat plus the 0.07 m fist, both drawn. The tray has A = (0, 0.0230, -0.0438) and B = (0, -0.0522, -0.0279).
- The left hand takes the right offset reflected across x = 0, at its own anchor, the right edge's mirror (The left hand as the right's mirror), so its bone point is the right one's mirror, plus the spine standoff (The spine standoff, round 9).
- These are at mid-height. The Guidebook's edge offset now adds `EdgeDrop` = 0.2 m along -v (see The closed book at the hand); the Book of Bones keeps 0.
- The model's bone rotations (x, y, z, w), item frame. On BookOfBones, edge (-0.4435, 0.2500, 0.4573, 0.7292) and tray (0.2696, 0.6370, 0.2811, 0.6652). On the Guidebook, edge (-0.6071, 0.3535, 0.3830, 0.5998) and tray (0.1002, 0.6862, 0.1183, 0.7107).
- These come from `moved.py`'s bone-to-grip estimate. The runtime's `GripMove.Orient` turns the controller frame through the rig's own `ControllerToBone`, so only tube and forearm carry over exactly.

Edge inset, for `BookPose`: the hand bone sits outside the outer edge along u. That is -0.1067 m on BookOfBones ×0.75 and -0.0800 m at ×1 on both books, with inward taken as positive. The fist (game size) sits -0.0133 m and -0.0100 m from the edge.

## Forearm depths

Depths are in metres, drawn, against the drawn mesh. Positive is into the mesh. The limit is the game `Hand_R` hold's depth + 0.02.

| Book, scale | Game Hand_R | Limit | Edge right | Left edge at the closed spine | Same, seated off the spine | Tray | Game Hand_L |
| --- | --- | --- | --- | --- | --- | --- | --- |
| BookOfBones ×0.75 | +0.006 | +0.026 | -0.022 | +0.022 (passes) | -0.018 | -0.005 | +0.031 |
| BookOfBones ×1 | -0.013 | +0.007 | -0.022 | +0.036 (fails) | -0.011 | -0.010 | +0.021 |
| Guidebook ×1 | -0.028 | -0.008 | -0.022 | +0.012 (fails) | -0.007 (fails by 0.001) | -0.010 | -0.036 |

- The right edge and the tray pass untilted on both books.
- The closed left edge sits at the spine, where BookOfBones' `Spine` mesh (out to x -0.259) and the Guidebook's `Rings` (out to x -0.230) stand past cover L's spine point. No shared tilt up to 40 degrees clears both edges, either about the palm axis or about the tube.
- The left fist also sits inside BookOfBones' spine when closed (gap 0). It would seat 0.040 m further out along -u (drawn) at ×0.75, and 0.048 m at ×1. On the Guidebook it seats at 0.010 m on the cover, but the rings meet the line 0.0195 m further out.
- A spine standoff on the left point fixes BookOfBones (-0.018 and -0.011) and leaves the Guidebook 0.001 m over its limit. The standoff is the seat distance divided by f (game size), applied as standoff × (1 - k) with k EdgePoint's clamp fraction, so it fades out as the left point leaves the spine and stays continuous.
- Today's game `Hand_L` hold on BookOfBones already reads past the right limit (+0.031 against +0.026).
- Round 7 held the left hand on a point of cover R with this standoff built in (The left hand on the back cover). Round 8 holds the right edge's mirror, 0.0155 m out past cover L's spine point, without the standoff (The left hand as the right's mirror); round 9 adds a 0.006 m standoff to it (The spine standoff).

Over the open, with each bone riding its live point and the rotation constant in the item frame, the largest depths are:

| Book, scale | Edge right | Edge left | Tray |
| --- | --- | --- | --- |
| BookOfBones ×0.75 | -0.005 | +0.023 | +0.009 |
| BookOfBones ×1 | +0.001 | +0.036 | +0.007 |
| Guidebook ×1 | -0.020 | +0.012 | -0.009 |

## The open clip

Every Transform and GameObject curve is applied at each keyframe. BookOfBonesOpen has 33 keyframe times over 1.983 s, and Guidebook_Open has 4 over 0.5 s. The JSON dump lists them all. A few, item frame:

| Book | t (s) | Right edge | Left edge | Centre | Half-width |
| --- | --- | --- | --- | --- | --- |
| BookOfBones | 0 | (0.2093, -0.0626, 0.1627) | (-0.1938, -0.0553, 0.1490) | (0.0078, -0.0590, 0.1558) | 0.202 |
| BookOfBones | 0.383 | (0.3670, -0.0077, 0.0596) | (-0.1737, 0.0333, -0.0173) | (0.0967, 0.0128, 0.0212) | 0.274 |
| BookOfBones | 0.650 | (0.3781, -0.0033, 0.0514) | (-0.3167, 0.0170, 0.0134) | (0.0307, 0.0068, 0.0324) | 0.348 |
| BookOfBones | 1.067 onward | (0.3781, -0.0033, 0.0514) | (-0.3650, -0.0066, 0.0576) | (0.0065, -0.0050, 0.0545) | 0.372 |
| Guidebook | 0 | (0.2093, 0.0102, 0.0078) | (-0.1938, 0.0102, -0.0078) | (0.0078, 0.0102, 0) | 0.202 |
| Guidebook | 0.250 | (0.3092, 0.0102, -0.0026) | (-0.1937, 0.0102, -0.1649) | (0.0577, 0.0102, -0.0837) | 0.264 |
| Guidebook | 0.500 | (0.4075, 0.0102, -0.0203) | (-0.4062, 0.0102, -0.0352) | (0, 0.0102, -0.0278) | 0.407 |

- BookOfBones' open slides `Book/Guidebook` +0.209 m along x in `Book`'s frame, which centres the spread. `Book`'s scale is bound but stays at 1 throughout.
- The cover points move at most 0.21 m. The 0.49 m lift in WorldHolds.cs:113 (vr32) is the item's render centre, and the covers do not rise that far.
- The largest step of any point between two 90 Hz frames: on BookOfBones 0.0077 (right), 0.0318 (left), 0.0183 (centre and tray). On the Guidebook 0.0067, 0.0345 and 0.0183.
  - The left point moves fastest while cover L swings past 90 degrees.
  - At 90 Hz both books exceed the 0.03 m per-frame step the plan sets for vr.598 (U7). At 120 Hz they stay under it.

Item-frame travel over the open (end minus start, then the path length):

| Book | Right | Left | Centre and tray |
| --- | --- | --- | --- |
| BookOfBones | 0.211 / 0.211 | 0.200 / 0.554 | 0.115 / 0.346 |
| Guidebook | 0.201 / 0.201 | 0.214 / 0.418 | 0.029 / 0.189 |

The weld follow (assumption 13) therefore moves `connectedAnchor` by up to about 0.21 m net per open, along a path of up to 0.55 m.

### The open spread is not flat

| Book | Cover R off the closed u | Cover L off the closed -u | Angle between the covers | Left point short of cover L's free edge |
| --- | --- | --- | --- | --- |
| BookOfBones | 18.9° | 17.7° | 143.4° | 0.019 m |
| Guidebook | 5.0° | 5.0° | 170.0° | 0.002 m |

- Both covers tilt toward the same side, so the open book is a shallow V. Assumption 8 took the open covers as coplanar. The spine stays parallel to v (0.02 degrees).
- Two effects follow on BookOfBones:
  - `EdgePoint` with the closed u stops 0.019 m short of cover L's free edge: its clamp ends at cos 17.7° = 0.953.
  - The spread's centre floats off the pages. The tray fist reads 0.066 m (drawn) off the mesh at the open end at ×0.75, and 0.104 m at ×1.
- Against cover R's live u, `EdgePoint` would reach the free edge. The switch from spine to sliding would then come at 90 degrees between the covers, still continuous.
- At the open end the edge fists sit inside the pages that the open shows. To seat, they would go out 0.017 m (right) and 0.015 m (left) drawn at ×0.75, or 0.023 m and 0.020 m at ×1. On the Guidebook they would go out 0.002 m.
- The edge grip's rotation is constant in the item frame (assumption 8), so on BookOfBones' open spread the palm sits about 19 degrees off the cover plane, while the thumb stays along the edge.

## Open centre and OpenOffset

The open centre is the midpoint of the two live edges at the last keyframe. It is (0.0065, -0.0050, 0.0545) on BookOfBones and (0, 0.0102, -0.0278) on the Guidebook. Book frame and item frame give the same numbers on both books.

`OpenOffset = openCentre - openBone`, where the open bone is the anchor's live point plus the hand offset. The book frame equals the item frame on both books, since `BookRestInItem` is the identity:

| Book, scale | Edge right | Edge left | Tray |
| --- | --- | --- | --- |
| BookOfBones ×0.75 | (-0.4782, -0.0016, 0.0031) | (0.4782, -0.0016, 0.0031) | (0, 0.2737, 0.2021) |
| BookOfBones ×1 | (-0.4516, -0.0016, 0.0031) | (0.4516, -0.0016, 0.0031) | (0, 0.2563, 0.1928) |
| Guidebook ×1 | (-0.4869, 0, 0) | (0.4869, 0, 0) | (0, 0.3169, 0.0495) |

On BookOfBones the hand offset depends on the drawn scale (A + B / f above), so OpenOffset depends on it as well. With the edge anchor it is the open half-width plus B.x / f along -u for the right hand. The left column is the right one's mirror (`OpenLeft` is `OpenRight` reflected across x = 0), so the left hand's middle, which the front turn spins the book about, is the right one's mirror. It lies 0.013 m off the measured open centre on BookOfBones, whose centre sits 0.0065 m off x = 0. Round 7's column, the open centre less its hold on cover R ((0.1455, 0.0667, -0.1252) at ×0.75), is what laid the closed book into the face (The left hand as the right's mirror). books.py prints the outer-edge column as `OpenOffset edge_left`. None of these include the Guidebook's `EdgeDrop`.

Open half-size, book frame and also at `bookTransform`'s lossy scale (1, 1, 1): 0.3716 × 0.2574 m on BookOfBones and 0.4069 × 0.2574 m on the Guidebook. The half-height is the cover's own.

The Guidebook's clip decodes, so the fallback of twice the closed page width is not needed.

## Holding the book while it opens

These rules come from the first rig runs (2026-11-29 and -30), not from the asset.

- **The front turn's share.** The forearm guard measures how much of the front turn a book may take (`HoldGuard.LargestShare`). Re-measured the frame the covers settled, the share jumped, and the open spread's middle, about 0.5 m from the fist, swung 0.03-0.08 m in the hand at drawn size 0.75 and 0.07-0.18 m at 1. The swing tracked one minus the share at pickup (about 0.4 m per unit of share at 1), so the share was the cause. Round 5 kept the share while the covers moved and eased the next one in once they settled. Since round 6 a book's share is measured once at the hold's start and kept for the whole hold, open or closed (Core `ShareHold`); a new grip (choice) or drawn size is a new hold and measures afresh, and a drop forgets both hands' shares (`ItemHoldInfo.ForgetGuards`).
- **Two hands.** `TwoHandPose.Solve` put the midpoint of the grips on the midpoint of the hands. As the spread grew about 0.34 m between still hands, the book slid half of that through the main hand. A book now passes `holdFirst`: the main grip sits on the main hand, and the free hand's point runs off with the whole growth. The free hand still draws on its live point; its distance from its own controller grows by that much. The 0.053-0.067 m that vr.598 read for the main hand was its reference, the bare `HoldPivot`, which the front turn about the fist puts 0.04-0.07 m off the grip a join holds. The split itself never showed in that number.
- **Left against right.** Superseded by rounds 7 and 8 (The left hand on the back cover, The left hand as the right's mirror). Round 5's run read the left main hand 0.064 m off its live point in a two-hand open and the right 0.019. It is no mirror error: through the driver's own chain (`FollowBookGrips`, then `TwoHandPose.Solve` with `holdFirst`) either main hand stays on its live point exactly (Core `TwoHandOpen_EitherMainHand_StaysOnItsLivePoint_WhileTheLeftEdgeStepsFaster`), and at rest both hands read alike (0.021 against 0.016 m off the join's grip, 0.018 against 0.019 at the edge pickup). The left edge rides cover L, which swings; it steps about four times as far per frame as the right edge on cover R (0.032 against 0.008 m per 90 Hz frame; 0.094 against 0.023 at the rig's 26-35 ms frames). The driver's hold reads the covers once per frame on first read, before the Animator has moved them this frame, so it places the book a frame of the open behind the drawn covers (the first diagnosis saw the step's own read off the driver's by exactly the largest step). vr.598 judges the main bone against this frame's or last frame's live point, as it judges the free bone and the one-hand fist. The lag stays: at 90 Hz it is at most 0.032 m on the left edge and 0.008 m on the right.
- **Why the share is kept (round 6).** Round 5 eased the share after an open, which turns the book about the fist and carries the hand bone round it. Three rounds of fixes made the weld follow that carry: the bone where the hold puts it, the two-hand grip while joined with an eased switch at a join or release, the drawn hand riding the weld's ease, and a re-weld after the ease behind a flag. Each added reds, and the rig showed why: the weld is angular-locked, so moving `connectedAnchor` does not turn the book (it turned 0-3.4 degrees of the 5-17 asked, the fist up to 0.033 m off its seat), and the flagged re-weld never fired. The weld only had to follow because the share changed mid-hold. With the share kept, the weld follows the bare pivot as it did in round 4, and that machinery is gone (`WeldFollow`, `HoldGuard.BoneInItem`, `BookReweldAfterEase`, `ShareHold`'s ease).
- **Open: the forearm in the open book.** The kept share is the closed book's, so the drawn forearm may sit deeper in the open Book of Bones than the guard allows closed. vr.598 logs that depth closed and open, per hand, beside the depth the guard kept; it is not judged yet.
- **Open: the closed Guidebook's right hold off its pose.** In vr.504 the right hold reads 0.064 m and 20 degrees off its controller pose at both drawn sizes, with the hand not landing within its 2 s (landed 2.01 s) at a share of 0.76. Before the low edge grip (round 4 runs) the same hold read share 1.00, 0.007 m and 0 degrees, landed in 0.02 s. The left hold with the low grip reads share 0.56, 0.010-0.020 m and 0-1 degrees, so the low grip does not put the pose check out of reach; the right one fails because the book lands turned against the hold. The share is not re-measured for a closed Guidebook (its held covers do not move), so it is not the round-5 re-measure. Two causes fit and neither is proven: the first share applied after the weld had locked the whole turn (20 degrees is 0.24 of a turn of about 83 degrees, the turn's size not measured here; round 5's `EaseIn` ran exactly that sequence), or the long lever of the low grip sagging the welded hand body. The next run logs the hand body's turn against the bone at landing.
- **Version skew.** A peer on an older PeakXR holds the Guidebook at mid-edge. This build applies `EdgeDrop` locally through `BookPoint`, so it draws that peer's book 0.2 m higher against their hand. Item physics is per client; nothing on the wire changes.

## The left hand on the back cover (round 7, superseded)

Round 8 replaced this rule with the right edge's mirror (next section); the measurements stay as the record.

Round 6's rig run (runs 15 and 16) left five reds, all on the left hand. The left hand held the left outer edge, `EdgePoint` on cover L, the front cover that swings open. Two causes split them.

**The point rode the swinging cover.** The left point stayed at the spine up to 90 degrees of the open, then slid along cover L to its free edge. In `HoldPivot`'s item frame it stepped far faster than the right edge. books.py's 90 Hz steps, in metres:

| Book, clip | Right edge | Left outer edge | Left hold on cover R |
| --- | --- | --- | --- |
| BookOfBones open | 0.0077 | 0.0318 | 0.0077 |
| BookOfBones close (`BookOfBonesClose`) | 0.031 | 0.160 | 0.025 |
| Guidebook open | 0.0067 | 0.0345 | 0.0067 |
| Guidebook close (`Guidebook_Close`) | 0.013 | 0.064 | 0.013 |

The close is faster than the open, and vr.598's one-hand step reads both. At the rig's 26-35 ms frames it read 0.318 and 0.297 m (left) against 0.078 and 0.071 m (right), the close's 4-5 to 1. That is "the held point jumped". The two-hand main bone 0.040 m off its live point (right 0.011) is the same lag on a point moving four times as fast.

**The closed spine sat inside the book.** vr.504 holds the book closed and still, so nothing moved there. The left fist sat at -0.207 m on BookOfBones, inside its box collider, which reaches x = -0.208 (item-grab-shapes.csv). The right fist sat 0.021 m outside the collider's +x face. The forearm guard measures against colliders (`ItemHoldInfo.Gap`), so the left forearm read 0.026 m deep against the right's 0.009. The Guidebook's left fist sat 0.004 m inside its collider and beside its rings. Its guard kept a share of 0.56 against the right's 0.76, the cover faced the eyes at 0.67 against 0.79, and it filled 0.058-0.059 of the view against master's 0.067. Forearm depths above measured this and proposed a spine standoff, which was never built.

**The round 7 rule.** The left hand held a point carried by cover R, `BookGripEntry.LeftHold` in bone R's frame: the closed spine moved out along -u past the drawn spine and the collider. On BookOfBones it also moves back along +n, away from the reader, behind the open front cover's lean. Rigid to the back cover, it steps as the right edge does. The front cover swings away from the left hand as it does from the right. The centre and the tray still come from the two outer edges. Core `BookGripTests.LeftHold_StaysRigidToCoverR_ThroughAnOpenThatMovesBothCovers` turns cover R and slides the book through the open: the point keeps its place in cover R's frame and steps no faster than the right edge.

books.py's `left_hold` section measured the standoffs, in metres at game size. Fist gap and forearm depth are against the drawn mesh, depth over the open and close clips the largest:

| Book, scale | Standoff out, back | Closed fist gap | Closed depth | Open-end depth | Largest depth (close) |
| --- | --- | --- | --- | --- | --- |
| BookOfBones ×0.75 | 0, 0 (the old spine, rigid) | 0.000 | +0.022 | +0.081 | +0.090 |
| BookOfBones ×0.75 | 0.054, 0 | 0.010 | -0.019 | +0.057 | +0.078 |
| BookOfBones ×0.75 | **0.054, 0.02** | 0.011 | -0.019 | +0.045 | +0.069 |
| BookOfBones ×1 | **0.054, 0.02** | 0.013 | -0.018 | +0.039 | +0.066 |
| BookOfBones ×0.75 | 0.054, 0.04 | 0.022 | -0.021 | +0.033 | +0.061 |
| Guidebook ×1 | **0.025, 0** | 0.012 | -0.012 | +0.100 | +0.100 |
| Guidebook ×1 | 0.025, 0.02 | 0.013 | -0.013 | +0.089 | +0.089 |

The chosen standoffs are in bold.

- **BookOfBones: 0.054 out, 0.02 back.** 0.054 m is the mesh seat books.py measured at ×0.75 (0.048 at ×1). It also clears the collider: at ×0.75 the fist (0.0133 m beyond the point, game size) ends 0.053 m outside the -x face, against the right fist's 0.021. The 0.02 m back keeps the closed fist seated (0.011 m off the spine against the 0.010 seat) and brings the open end's depth from +0.057 to +0.045. 0.04 m back reaches +0.033, but the closed fist then floats 0.022 m off the spine.
- **Guidebook: 0.025 out, none back.** 0.025 m clears both the rings (0.0195) and the collider: the fist ends 0.021 m outside its -x face, against the right fist's 0.017. The open Guidebook is posed away from the hand (HandBook), so its open-end depth at the item hold is never drawn. A back offset would only float the closed fist off the rings.
- **What it costs.** In the guard's 0.10 m tube model, the left forearm now sits nearer the open Book of Bones' front cover than the old outer edge did: +0.045 m at the open end against +0.023, the guard limit +0.026. The front cover opens toward the reader, about 37 degrees off cover R's plane in cover R's frame, so it lies in front of the forearm, and the fist stays outside the mesh through the clips (least gap 0.0085 m). vr.598 notes this depth and does not judge it; the next rig run decides whether it shows.
- **Not explained.** The scale-1 left release pop: the drawn book stepped 0.008 m in a frame, of 0.026 m net, at the free hand's release, against 0.004 of 0.007 on the right. The lever from the hand to the spread changes with the hold, so the new point may move it, but nothing here traces it.

The constants were: `LeftHold` (0.0475, -0.1856, 0.0398) on BookOfBones and (-0.0302, -0.0729, 0.0398) on the Guidebook, bone units. `ClosedLeft` (-0.2478, -0.0647, 0.1666) and (-0.2188, 0.0102, -0.0078), item frame. `OpenLeft` as above.

## The left hand as the right's mirror (round 8)

Run 7 (branch 42276ed4, 2026-12-01, sheet5-left) showed what round 7's hold cost. The "closed" Book of Bones in the left hand sat in the face: vr.599's eye to nearest read 0.007 m, against 0.367 in the right hand and master's 0.354 in the left. In vr.599, which blocks no use, the left read started at rest and the player turned skeleton. vr.504 read the left fist 0.041 m off the book against the right's 0.016 ("left unlike the right"), and vr.598's two-hand release popped in both hands.

**Why the book came into the face.** The read started first, and the read opens the book. Run 7's log shows `usePrimaryIsPressed on` between the left pickup and vr.599's "closed" measure, so that measure read a book the read was opening, which the picture shows centred on the hands. The read point is `ItemHoldInfo.Middle`, the hand point plus `OpenOffset`, and a read starts with it within `ReadZone.Radius` (0.16 m) of the read spot, 0.35 m ahead of the eyes and 0.12 m below. The hand point moved only 0.0385 m from the mirror; the middle moved most. Round 7's `OpenLeft` put the left middle 0.20 m from the hand point toward the reader ((0.1455, 0.0667, -0.1252) at ×0.75) instead of half a spread inside the hand. At the natural hold that is 0.017 m from the read spot at ×0.75 and 0.040 m at ×1, where the right hand's middle never reaches it (Core `BookMirrorHoldTests.ClosedBookAtTheNaturalHold_KeepsItsReadPointOutOfTheReadSpot_InEitherHand`, red on round 7's points). The same middle is what `ItemFront.Turn` spins the book about, so the held pose was off too: through the driver's chain at the natural hold the left book sat 0.15-0.45 m off the right one's mirror closed and 0.37-0.59 m open on round 7's points, within 0.01 m on the mirror (`LeftHeldBook_IsTheRightOnesMirror_AtTheNaturalHold`). That model takes the whole front turn, with no guard share.

**Why the release popped.** The two-hand pose lays the book's grip axis, the free hand's point less the main hand's, along the line between the two hands (`TwoHandPose.Solve`). With both points on cover R that axis turned with the cover, 19 degrees in the Book of Bones' open. The book turned against the still main hand, and letting go eased 0.075-0.098 m back. Run 15's left outer edge had no such turn (net 0.007 m on the right). The mirror's axis is the width itself, through the whole open (Core `BookGripTests.TwoHandGripAxis_KeepsItsDirectionThroughTheOpen`).

**The rule since round 8.** The left hand holds the right edge reflected across x = 0 (`BookGrip.LeftOf`), the books' left-hold plane, and its middle is the right one's mirror (`OpenLeft` = `OpenRight` mirrored). Cover R carries the point, so it steps exactly as the right edge does, never with the swinging front cover (Core `BookGripTests.LeftPose_IsTheMirrorOfTheRight_ClosedAndOpened`, through BookOfBones' open, where cover R turns 19 degrees and the book slides 0.21 m). Closed, it lies beside the spine, 0.0155 m out past cover L's spine point. Open, it lies at the front cover's free edge, within 0.013 m of where the outer edge stands. In between it does not touch the front cover, as the right hand's mirror would not. The rotation was already the right one's mirror (`ItemHoldInfo.BookRotFor`).

**What it costs, and what the next run must check.**

- **vr.504.** The left fist moves from -0.261 m (run 17) to the mirror of the right's 0.223, -0.223 at ×0.75. The box collider's -x face is at -0.208 and its +x face at 0.202, so the left gap should read about 0.015 m against the right's 0.016 (the 0.02 m mirror rule passes). The forearm depth should land between run 15's 0.026 (fist 0.001 m inside) and the right's 0.009 (0.021 m outside): about 0.014, under the 0.02 m mark past the game's -0.001. These are predictions from runs 15 and 17, not measured.
- **The spine and the rings.** The point is the bare mirror, without round 7's standoff (round 9 adds a smaller one: The spine standoff). Interpolated from Forearm depths above (drawn mesh), the closed left forearm reads about +0.010 m on BookOfBones ×0.75 (limit +0.026) but about +0.021 at ×1 (limit +0.007). On the Guidebook a point 0.010 m out read -0.007 against a limit of -0.008, and the mirror, 0.0155 m out, still sits 0.004 m inside the rings' reach. Where it is over, the guard keeps less of the left front turn than of the right, and the left book is then not quite the right one's mirror. The guard measures colliders, not this mesh, so only the rig can tell. vr.598 notes each hand's share.
- **The open Guidebook.** At the natural hold it sits at option B's 0.25 m floor (`BookPose.OpenNearest`; run 17: centre 0.250 m from the eyes), and its bounds box contains the eye (eye to nearest 0.000 against master's 0.313 and 0.325) while the page stands off it. vr.598 notes that bounds distance and judges the page by its own samples instead: the centre at the floor and no sample within 0.15 m of either eye. Closed books are judged against master less 0.05 m, the open Book of Bones less 0.03 m.

## The spine standoff (round 9)

Run 8 (branch 9cbe505c, runs 19 and 20) read vr.504's Book of Bones left forearm 0.022 m deep against a limit of 0.020 at ×0.75, and 0.017 at ×1; the right reads 0.009 and 0.001. The left hand holds the right edge's mirror, beside the spine, and the spine side is not the free edge: the book's box collider reaches x = -0.208 there against +0.202 at the free edge, so the left fist sat 0.015 m off the collider (game size) where the right one sat 0.021 off.

The left hand's bone now stands `BookGrip.LeftSpineStandoff` = 0.006 m (drawn) further out along -u than the right one's mirror, on the edge only, on both books (`BookGripEntry.HandOffset`; game size 0.006 / f). `OpenOffset` subtracts the hand offset, so the middle (the read point and the front turn's spin target) stays the right one's mirror: only the fist moves off the spine. The tray is untouched. Core `BookGripTests.LeftEdge_StandsOffTheSpine_AndOnlyTheFistMoves` went red first; `LeftPose_IsTheMirrorOfTheRight_ClosedAndOpened` allows exactly the standoff on the hand and none on the middle.

books.py's `left mirror with a spine standoff` line, the straight forearm against the drawn mesh at the mirror point, forearm depth (fist gap) in drawn metres:

| Book, scale | Limit | 0 | 0.003 | 0.005 | **0.006** | 0.0075 | 0.010 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| BookOfBones ×0.75 | +0.026 | +0.010 (0.000) | +0.007 | +0.005 (0.001) | **+0.004 (0.002)** | +0.002 | 0.000 (0.004) |
| BookOfBones ×1 | +0.007 | +0.020 (0.000) | +0.017 | +0.015 | **+0.014 (0.000)** | +0.013 | +0.010 (0.001) |
| Guidebook ×1 | -0.008 | -0.003 (0.010) | -0.006 | -0.008 | **-0.009 (0.011)** | -0.010 | -0.013 (0.013) |

On the mesh the depth falls 1:1 with the standoff on both scales (the forearm leaves along -u, the face's normal). vr.504 reads the drawn arm against the collider, not this mesh, and the rig's own slope is lower: from run 15 to run 19 the left fist moved 0.012 m (drawn) out at share 1.00 and the wrist gap rose 1:1 (0.035 to 0.046), but the forearm depth fell only from 0.026 to 0.022; from run 19 to run 17 about 0.029 m out bought 0.026. Both are bounds, since the anchor and the middle also changed between those runs, and round 8's own prediction for this reading (about 0.014) read 0.022. So 0.006 m predicts **0.016-0.020 at ×0.75** (limit 0.020): the margin is not proven offline, and no size near 5 mm would prove it under the low slope. At **×1, 0.011-0.017**: the guard binds there (share 0.91 left, 0.82 right in run 20), so more clearance lets it keep more of the front turn and the depth falls less than the standoff. The Guidebook's left read 0.001-0.002 (limit 0.020) and falls alike. The left fist gap in vr.504 should read about 0.019 against the right's 0.016-0.019, inside the 0.02 m mirror rule. Not yet measured in game; the next rig run decides.

## The closed book at the hand

The first rig runs (2026-11-29 to 12-01, sheet3-guide) showed the closed Guidebook at the natural hold smaller, lower and half behind the fists against master's tall cover standing above the fist. Master holds it by the game's `Hand_R`, (0.255, -0.325, -0.005): below the bottom right corner, the fist 0.06 m under the cover. The edge grip held it at mid-height, so the fist sat level with the cover's middle and half the cover hung below the hand.

The fix holds the Guidebook low on its edge: the hand bone 0.2 m below the cover's middle along -v (`BookGripEntry.EdgeDrop`), the fist's 0.035 m half length clear of the bottom corner by 0.022 m. Checked against each rule before the change:

- **Per-hand edges.** The point stays on the hand's own edge, lower down it; each edge is still its own hand's only, and both hands drop alike (v has no x part, so the left reflection keeps it).
- **The tray.** Untouched: the drop is on the edge offset only. The pickup's choice still takes the edge: the edge pickup's aim, half way from the edge to its hand point, sits 0.33 m from the tray's hand point, past `PickupOff` (0.2 m).
- **The read point at the open centre.** `OpenOffset` is the open centre less `HandOffset`, so `HoldPivot + OpenOffset` (`ItemHoldInfo.Middle`, the read point and the front turn's spin target) stays the anchor plus the open centre's offset whatever the drop (Core `Guidebook_Drop_KeepsTheOpenCentreAndTheFrontTurnsMiddle`). The Book of Bones, the book that is read, keeps 0.
- **The open-book pose (option B).** HandBook poses the open Guidebook from the hand bone it computes from the controller (`BookPose.ComputeHeld`), and its centre from the live open centre in `bookTransform`'s frame; neither reads `BookPoint` or `HandOffset`, so the open pose, its 0.25 m floor and its page numbers do not move.
- **Depth.** The forearm runs out along +u, away from the cover, and the cover is uniform along v, so the right edge's depth is unchanged. On the left edge the Guidebook's rings stand along the spine; the depth there at the lower point is not measured offline (books.py measured mid-height), so the guard's share decides it in game.

Core `BookClosedHoldTests` models the closed hold through the driver's chain at the natural hold (`HoldNaturally`): the edge grip's rotation (`GripMove.Orient`, which leaves no rig term in the item's turn in the hand), the bone 0.07 m back along the forearm, the left hand's x mirror, `ItemFront.Turn` about the fist and `HoldGuard.TurnPart` for the guard's share. The front cover, seen from the eyes:

| Hold | Share 1.0 | Share 0.8 | Fist over the cover's bottom edge |
| --- | --- | --- | --- |
| Mid-edge, right | 0.59 sr | 0.48 sr | 0.257 m |
| 0.2 m low, right | 0.69 sr | 0.58 sr | 0.057 m |
| Mid-edge, left | 0.57 sr | 0.46 sr | 0.257 m |
| 0.2 m low, left | 0.66 sr | 0.56 sr | 0.057 m |

The test asserts the fist in the cover's lowest half of its half height, at least 10% more solid angle than mid-edge, and the cover facing the eyes. The model's branch hold matches the rig's vr.599 numbers (controller to centre 0.213 m against 0.221 measured), not its master hold: master's `Hand_R` turn goes through the rig's own bone-to-controller rotation, which the model can only estimate (`moved.py`), and it needs a guard share near 0.3 to match master's measured 0.571 m eye to centre. So master's cover is measured in game with the same code (`SelfTestRunner.GuidebookClosedView`, vr.598's `page-view Guidebook-closed` line) before vr.598 judges against it.

A larger lever, the forearm hint itself (now +u), was not needed: a forearm toward the reader would put the arm between the eyes and the cover, and any other hint rewrites `HandOffset`, `OpenOffset`, `EdgeInset` and the depth tables for both books.

## The open book at the hand

`BookPose.ComputeHeld` by the edge (the Guidebook and the passport canvas):

- The page faces the eye. The hand bone sits `OpenEdgeGap` = 0.03 m past the outer edge and `OpenEdgeDrop` = half the half-height below the centre: that is the point the size and distance below are solved for. The page stands above the hand, and the forearm runs off below and outside it.
- The page then turns further aside, about the eye, off the drawn wrist (#377). The scout's wrist and glove are a tube 0.2 across (`BookPose.DrawnWrist` = 0.1 half), far thicker than the gap, and they hid 5 % of the spread at the natural hold and 18 % with the hand under the chin: the end of the right page's lines. The turn from the hand to the page's centre is at least atan(W s / depth) + asin(0.1 / the hand's level distance), so the edge lies on the glove's outline. Size and distance stay as solved; the centre moves 13-20° further from the hand, and the bone ends 0.09-0.10 m from the edge, the glove against the rim. The boarding card's way, a gap of 0.1 m (#360), would have drawn the book at 0.40 of its size in place of 0.56. A hand far below the eyes (0.35 m down, 0.3 m ahead) still covers about 2 % in this model, from 6 %. Core `Edge_TheDrawnWristHidesNoneOfThePage_WhichKeepsItsSize`.
- With the hand D from the eye, side w = W s + 0.03 and drop v = 0.5 H s, the centre sits d = sqrt(D² - w² - v²) from the eye, pitched and yawed so the hand lands exactly on that point. W, H are the open half size, 0.4069 × 0.2574 m.
- At full size w = 0.437 m, more than D at any comfortable reach, so a full-size page cannot face the eye with the hand at its edge. The book is drawn at scale s = `OpenScale`: the largest (at most 1) that keeps d at `OpenNearest` = 0.25 m (the user's choice, 2026-11-30: option B, the hand at the outer edge, the page scaled down only as far as keeps its centre 0.25 m out). The scale stops at `MinOpenScale` = 0.2. A hand nearer than about 0.3 m would bring even that page nearer than 0.25 m, so there the page keeps 0.25 m and the hand leaves the edge.
- A hand far below or above the eyes needs two more limits, or it leaves its edge (more than about 0.27 m below the eyes) or tips the page over the head (more than 0.25 m above them; the first solve missed the edge for 783 of 1786 hands 0.35-0.75 m out). Above the eyes the centre stays at least the hand's height / sin 75° out (`MaxOpenPitch`), so the hand's height tilts the page up at most 75°; the edge drop's own angle, atan(v / d), adds to that, so the page tilts at most about 86° over the sweep, still below 90°. Below them the page is drawn no wider than the hand's level distance allows (W s + gap ≤ that distance, which with D² = w² + v² + d² is the exact limit), and d stays at least sqrt(y² - v²). Core `Edge_AnyHandFromTheWaistToAboveTheEyes_StaysOnItsEdge_AndNeverTipsOver` sweeps hands from 0.6 m below the eyes to 0.3 m above, 0.35-0.75 m out, both hands: 0 tipped over, and none off its edge except where the page is at its smallest. The level limit also clamps the page to `MinOpenScale` for a hand almost straight below the eyes, even 0.35 m or more away (66 hands of that sweep): there the hand leaves the edge as it does nearer than 0.3 m, and the sweep excuses it only at that smallest scale.
- The Guidebook is drawn smaller by scaling `bookTransform`. Vanilla never scales it and only moves it home on close, tweening `bookTransform` to its rest over 0.25 s (Guidebook.cs:167-168). HandBook eases its own scale back over the same 0.25 s with the tween's curve (`BookPose.CloseScale`, out-quad, DOTween's default), so the closing book never jumps in size before the eyes (at the natural hold it would otherwise grow about 1.6× in one frame). It puts the scale back at once when VR stops or the hand pose fails (the game's own reading pose takes the book then). The passport canvas is placed at the scaled width.
- Against master's page above the hand (BookPose.Compute from the controller: 0.27 m over it, 0.08 m toward the free hand, full size, the spread drawn 0.028 m nearer the eye than `bookTransform`), from the eye at the natural hold (`HoldNaturally`: the controller 0.45 m out, the hand bone this rule poses from 0.384 m out): master 1.49 sr (1.37 at `bookTransform`'s origin). This rule: at the old 0.13 m gap 0.80 sr (s = 0.39); at 0.08 m 1.18; 0.06 m 1.34; 0.04 m 1.49; 0.03 m 1.56 sr (s = 0.62). So the gap is 0.03 m (Core `Edge_AtTheNaturalHold_IsAtLeastAsLargeAsMastersPageAboveTheHand`). The passport at the natural hold is drawn at full size, at least master's size (Core `Edge_ThePassportAtTheNaturalHold_IsAtLeastAsLargeAsMasters`). Under vr.587's chin pose master's page is wider than the view, so vr.598 judges the page against master at the natural hold, and vr.587 asserts only the 0.25 m floor and logs the page.
- The page-view's cover model (Core `PageCover`, which self-test `PageView` calls and Core `PageCoverTests` tests): capsules for the drawn upper arm and forearm, and for the palm (wrist to fist) and the fist (along the handle, a little toward the back of the hand: radius 0.065 m, 0.035 m half length, from the scout's 0.178 × 0.106 palm) hung off the drawn wrist in the controller's grip frame. Every capsule surface between the eye and the page counts, also a fist whose axis lies in the page's plane; a sample counts as covered once a capsule reaches 0.02 m into its line. The page is sampled edge to edge, its edge rows and columns included, no more than 0.01 m apart. The rule (#221 (f)): the fingers wrapping the rim cover the rim by definition, so the holding arm may cover samples at most 0.025 m in from the holding edge (`PageCover.RimStrip`); cover deeper than that, on any other edge, or by the free arm or the held item fails. A 9 × 6 grid of cell centres, its outer samples about 0.025 m inside the edges, could not see that strip at all. At the natural hold with a 0.03 m gap the holding hand covers 2 samples, both on the holding edge itself (deepest 0.0215 m into their lines), and nothing past it, for both books and both hands. Modelled with a chunkier fist (radius 0.09 m, 0.03 m toward the back) the fist still clears; a forearm 0.06-0.08 m thick at the wrist would cover 1-3 samples of the old 9 × 6 grid by the hand at gaps of 0.03-0.04 m and none past 0.08 m.
- 1a98e41f's vr.70 shot (d2346377 poses the passport alike) showed the free hand and the closed passport item over the page. vr.70 ran first in that run, so the controllers held the rig's own pose: 0.20 m to each side, 0.40 m below the eyes, 0.41 m ahead, identity rotation. There the page sat 0.66 m out with the hand bone in its plane 0.08 m past the right edge; the free arm reached into the page's lines, while the holding hand's capsules stayed clear (the fist's outline stops 0.015 m short of the edge, as in the shot). What lay over the page's corner was the closed passport item in the fist, whose turn in the hand no offline model here reproduces. Moving the page plane in front of it would cost size (0.05 m nearer: about 1.2 sr at the natural hold, below master's 1.49), so instead the closed copy is not drawn while its page is open at the hand (`HeldPassport.HideWhileOpen`: only renderers' `forceRenderingOff`, for the local VR player, drawn again on close, drop, item change, pass-out or death, VR stop and scene load; never `enabled`, which the game owns and whose renderer `bounds` the weld reads). The Guidebook has no separate item: its whole drawn book is the `bookTransform` subtree, the page itself. The page-view reads the held item's drawn renderers (enabled and not forced off) as boxes (skipping the page's own subtree), and vr.70 reads cover both at the step's start pose and at the natural hold.
- `Readable` (0.3 m and 35°) no longer applies to the edge hold: it moved the edge off the hand. The tray hold keeps it.

## Single pages and the scroll

`GuidebookPage*` (`isSinglePage` true) and `GuidebookPageScroll Variant` keep their own corner grips and today's `BookPose.Compute` path, so they get no book grips and no table entry.

- Each is one sheet. It has no Open clip (Guidebook.cs:140 skips it for single pages) and no spread to open.
- An edge grip on a single sheet would put the hand across the text.
- A sheet has no thickness for a tray to rest on.

To revisit this, see #221.

## Limits

- The forearm is the straight `HoldGuard` model, not the drawn arm that vr.504 reads (up to 0.022 m apart, per tools/mesh/README.md).
- The bone rotations use `moved.py`'s fixed bone-to-grip estimate, not each rig's `ControllerToBone`.
- The front turn is not modelled here (Core `BookClosedHoldTests` models it for the closed Guidebook).
- The covers are read from the asset. A different armature in a future game version fails assumption 15's check and drops to the static points.
