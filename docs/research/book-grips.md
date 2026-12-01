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
- The left hand takes the right offset reflected across x = 0, at its own anchor.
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
| BookOfBones ×0.75 | (-0.4782, -0.0016, 0.0031) | (0.4782, 0.0016, -0.0031) | (0, 0.2737, 0.2021) |
| BookOfBones ×1 | (-0.4516, -0.0016, 0.0031) | (0.4516, 0.0016, -0.0031) | (0, 0.2563, 0.1928) |
| Guidebook ×1 | (-0.4869, 0, 0) | (0.4869, 0, 0) | (0, 0.3169, 0.0495) |

On BookOfBones the hand offset depends on the drawn scale (A + B / f above), so OpenOffset depends on it as well. With the edge anchor it is the open half-width plus B.x / f along -u for the right hand, and the mirror of that for the left.

Open half-size, book frame and also at `bookTransform`'s lossy scale (1, 1, 1): 0.3716 × 0.2574 m on BookOfBones and 0.4069 × 0.2574 m on the Guidebook. The half-height is the cover's own.

The Guidebook's clip decodes, so the fallback of twice the closed page width is not needed.

## Holding the book while it opens

These rules come from the first rig runs (2026-11-29 and -30), not from the asset.

- **The front turn's share.** The forearm guard measures how much of the front turn a book may take (`HoldGuard.LargestShare`). Re-measured the frame the covers settled, the share jumped, and the open spread's middle, about 0.5 m from the fist, swung 0.03-0.08 m in the hand at drawn size 0.75 and 0.07-0.18 m at 1. The swing tracked one minus the share at pickup (about 0.4 m per unit of share at 1), so the share was the cause. Now, while `BookAnchors.Moving` holds, the share measured before the open stands. Once the covers settle it is measured again and eased in linearly over 0.3 s (Core `ShareHold`), never faster than its change over 0.3 s per second. `Moving` now counts the first frame of an open, so the kept share is the closed book's.
- **Two hands.** `TwoHandPose.Solve` put the midpoint of the grips on the midpoint of the hands. As the spread grew about 0.34 m between still hands, the book slid half of that through the main hand. A book now passes `holdFirst`: the main grip sits on the main hand, and the free hand's point runs off with the whole growth. The free hand still draws on its live point; its distance from its own controller grows by that much. The 0.053-0.067 m that vr.598 read for the main hand was its reference, the bare `HoldPivot`, which the front turn about the fist puts 0.04-0.07 m off the grip a join holds. The split itself never showed in that number.
- **Left against right.** Round 5's run read the left main hand 0.064 m off its live point in a two-hand open and the right 0.019. It is no mirror error: through the driver's own chain (`FollowBookGrips`, then `TwoHandPose.Solve` with `holdFirst`) either main hand stays on its live point exactly (Core `TwoHandOpen_EitherMainHand_StaysOnItsLivePoint_WhileTheLeftEdgeStepsFaster`), and at rest both hands read alike (0.021 against 0.016 m off the join's grip, 0.018 against 0.019 at the edge pickup). The left edge rides cover L, which swings; it steps about four times as far per frame as the right edge on cover R (0.032 against 0.008 m per 90 Hz frame; 0.094 against 0.023 at the rig's 26-35 ms frames). The driver's hold reads the covers once per frame on first read, before the Animator has moved them this frame, so it places the book a frame of the open behind the drawn covers (the first diagnosis saw the step's own read off the driver's by exactly the largest step). vr.598 judges the main bone against this frame's or last frame's live point, as it judges the free bone and the one-hand fist. The lag stays: at 90 Hz it is at most 0.032 m on the left edge and 0.008 m on the right.
- **The weld follows the turn.** After the open the guard's share eases to the open book's (Core `ShareHold`), which turns the book about the fist and so carries the hand bone round it. The weld's item side followed only the bare pivot, so the fist ended off its seat by 0.071-0.073 m per unit of share eased, the same ratio in all four book, hand and scale runs (0.006, 0.020, 0.013, 0.033 m for eases of 0.08, 0.27, 0.18, 0.45); `HeldGripBone` reads off `HoldPivot` by the same 0.071 per unit of share. The left eases more because closed its edge is the spine, where the Book of Bones' spine mesh stands out, so the guard keeps less of the turn there (0.73 and 0.55 against 0.92 and 0.82). The weld now follows the bone where the hold puts it (Core `HoldGuard.BoneInItem`).
- **The weld in two hands.** Round 5's review found that the bone follow also ran while both hands held the book, where the two-hand hold places the book and the main arm on its own main grip (`twoGrip1`, the join's bone kept on the live pivot) with no share term. Once the covers settled the share eased, the weld walked along the bone's arc and held the hand 0.006-0.033 m (by the one-hand ratio) off the grip the solve and the arm aimed at. While joined the weld now follows `twoGrip1`, read fresh each tick because the weld runs before the two-hand pose does. A join and a release ease the gap between the two bones out on the item's own release curve over 0.25 s (Core `WeldFollow`), also while the release's hand-off ease runs, which used to hold the weld still and then write the whole carry at once. The gap is eased, not the way to a point frozen at the switch, so a join or release while the covers still move tracks the moving target instead of trailing it by up to a few cm. After a release the drawn main hand leaves its ragdoll hand for `HeldGripBone`, which used to be the one-hand bone at once: the whole carry in one frame. While the weld is off the one-hand bone (easing, or still joined a tick behind the pose) `HeldGripBone` is now the weld's bone, so the drawn hand rides the ease. A weld made while joined (a join during a hand change's ease) starts on its own bone and eases onto the grip; a weld made in one hand follows the live bone at once. vr.598's two-hand open now samples on until the share has eased, judges the main bone's offset from `MainBookGrip` changing by at most 0.01 m, and lets the free hand go while the book is open, where the carry is largest, with no frame of the drawn book or the main bone stepping more than the release ease allows plus 0.005 m. The window must see the hold leave two hands, and the close must be one-handed; the log notes whether the main bone's net in one frame would have read as a pop (it does from about 6 mm of carry, the smallest measured).
- **Steps the follow cannot ease.** The first share used to show at once, and a new drawn scale reset it: either moved the weld's bone by the chord in one write. A book that showed the whole turn while its guard could not yet measure now eases its first share in from it (`ShareHold.EaseIn`; measured on its first pose, it shows at once), and a book keeps its shown share across a new key on the same item. A drop (any change of the held item) clears both hands' guard slots and the whole-turn marks, so a book picked up next, of the same type or the same one, shows its share at once. A wrist offset changed in the settings moves the bone in the controller, and the book's own pose with it, in one step; that is not eased.
- **Open: does the anchor turn the book?** The weld is angular-locked, so moving `connectedAnchor` may not turn the book in the hand as the share eases (whether a write re-captures the joint's rest rotation is native, #23). vr.598's one-hand open logs the fist's seat and the book's turn on the hand body, against the tracked bone and as the hold asked, before and after the ease. A fallback stands behind `AvatarPoseDriver.BookReweldAfterEase` (off): once an ease ends on a book in one hand, a fresh weld at the eased pose through the attach path, only with no anchor shift on; vr.598 then requires that re-weld and the hand body moving at most 2 mm at it, and logs how far it turned the hand body: with the lock holding, the origin can land within 2 mm while the rotation snaps by the missed turn.
- **Version skew.** A peer on an older PeakXR holds the Guidebook at mid-edge. This build applies `EdgeDrop` locally through `BookPoint`, so it draws that peer's book 0.2 m higher against their hand. Item physics is per client; nothing on the wire changes.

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

- The page faces the eye. The hand bone sits `OpenEdgeGap` = 0.03 m past the outer edge and `OpenEdgeDrop` = half the half-height below the centre: the fingers wrap the rim, so the fist sits beside it. Held up to read, the forearm runs back toward the eyes, and the fist, 0.07 m ahead of the bone, lies about 0.06 m behind the page's plane as the eye sees it (Core `Edge_AtTheNaturalHold_TheFistLiesBehindThePage`), so the page hides it, not the other way round. The page stands above the hand, and the forearm runs off below and outside it.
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
