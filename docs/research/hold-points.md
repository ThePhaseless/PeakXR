# Hold points

`hold-points.csv` covers the 193 entries of the game's `ItemDatabase` that have grips: all 194 except Skull, which has neither `Hand_R` nor `Hand_L`. For each item it gives where the game puts the hands, where PeakXR puts the player's fist, and how far each point is from the item's colliders and from its drawn mesh. The data was read from `resources.assets` with UnityPy, read-only, under the rules of `item-grab-shapes.md`: preview hands and the backpack's worn mesh and worn collider are left out, and only colliders on active objects count. Values are metres in the item root's frame. A held item has scale 1, because `Item.SetState` resets `localScale` when `forceScale` is set (Item.cs:781-784). Only Binoculars_Prop's root is off 1, by 2% in y.

## Where the hand goes

The game puts the hand bone's IK target on the item's `Hand_R` (`GetItemPosRight`/`GetItemRotRight`, CharacterItems.cs:879-894). On equip it moves the `Hand_R` and `Hand_L` ragdoll parts onto the grips and welds them (`AttachItem`, CharacterItems.cs:641-651). It skips the left weld and the left IK only for `rightHandOnly` items (CharacterItems.cs:648, CharacterAnimations.cs:353). All 193 items have a `Hand_L` and only RitualDagger is `rightHandOnly`, so the game holds every other item with both hands.

In PeakXR, `ItemInController` (AvatarPoseDriver.Held.cs) puts `Hand_R` on the hand bone, and `HandRig.ControllerToBone` sets the bone 0.07 m (`Avatar.WristOffsetBack`) back along the forearm from the controller origin. The controller origin is the fist the player feels. In the item frame the fist is at

`fist = Hand_R + R(Hand_R) · 0.07 · f`

`f` is the bone's wrist-to-`Middle_2_R` direction, (-0.457, 0.889, 0.041), read from the scout's bind pose (Character prefab, `MainMesh` bindposes). The fist's tube (the grip's +Z) is the bone's pinky-to-index line, (0.030, -0.030, 0.999). The front turn (`ItemFront.Turn`) and the barrel turn (`GripMath.AlongAim`) both pivot on the fist, so the fist's place in the item frame, and every fist gap below, holds in any pose. The Compass checks this: its fist comes out at (0.231, -0.011, -0.068), 0.102 m off its collider and 0.070 m off the drawn item, the numbers #199 logged in the game.

`HeldItemScale` draws the local player's item at 0.75 about `Hand_R`. The passport, the guidebook and its pages, binoculars, parasols, the glider, lanterns, the torch, the flare and the candle keep game size (`drawn_scale` 1, HeldItemScale.cs:87-98).

## The preview hands are not palms

`ItemHoldInfo.Palm` takes the bounds centre of the preview mesh under a grip as the game's palm. That mesh is a hand and a forearm: in the `Hand_R` frame it runs from y -0.456 to +0.148, and the scout's own hand runs from 0 to +0.205. The bounds centre lands on the forearm, on average at (0.006, -0.140, 0.007) in the `Hand_R` frame over all 193 items, 154 degrees off the wrist-to-knuckle direction.

| Point | Median gap to colliders |
| --- | --- |
| Preview centre (`Palm`) | 0.164 |
| `Hand_R` (wrist bone) | 0.083 |
| PeakXR fist | 0.047 |

The fist is nearer the item than `Hand_R` on 179 items and nearer than the preview centre on 188. `LeftHold`'s plane choice and its shifts (vr.244) still read `Palm`, so they match the left hold to a point behind the wrist. vr.504 used it as its baseline until af806558 moved it to the game's own fist. Using the fist, or the preview vertices with y > 0 in the grip frame (the hand part), would fix `LeftHold` the same way.

## Columns

| Column | Meaning |
| --- | --- |
| `family` | Grouping used below |
| `front` | Kind in `item-fronts.csv` |
| `hand_r`, `fist`, `hand_l` | Points in the item frame |
| `*_gap` | Signed distance to the colliders, negative inside a collider's convex hull |
| `*_mesh` | Distance to the drawn surface, negative where a winding-number test puts the point inside |
| `fist_drawn` | The fist against the drawn colliders, as vr.504 reads it |
| `fist_ball_in` | Share of a 0.06 m ball round the fist inside the drawn mesh: fingers through the item |
| `skin_gap` | The preview hand past the wrist (y > 0.05 in the grip frame) against the drawn surface: 0 means some of the game's drawn hand, often the fingers, touches the item |
| `forearm_clear`, `forearm_clear_r`, `forearm_clear_l` | The forearm centre line's least clearance from the drawn colliders, judged from the elbow to 0.8 of the way (see Assumptions): in the game's unturned right hold, then in PeakXR's right and left holds after the front and barrel turns |
| `preview_gap` | The preview centre (`Palm`) against the colliders |
| `long_ratio` | Longest over next principal extent of the drawn hull |
| `game_axis` | Angle between the stick axis (vr.504's `StickAxis`: the box's longest side, at least twice the next) and the fist's tube in the game's right hold |
| `hand_l_fist_gap` | The left hand's fist with its bone on `Hand_L` at `Hand_L`'s rotation, at game size |
| `second_drawn`, `second_swept` | That fist at drawn size: `second_drawn` where PeakXR draws it (bone on the shrunk `Hand_L`, the gap vr.504 judges), `second_swept` the af806558 reading, which put the fist on the unshrunk `Hand_L` |
| `grip_spacing` | `Hand_R` to `Hand_L` |
| `left_plane`, `fist_left_gap` | The left hold's plane (`item-left-holds.csv`) and the left fist's gap after the plane and the palm shift |
| `limit_r`, `limit_l` | vr.501's `ItemGapLimit` at game size (`Hand_R`, or the left hold's pivot) |
| `vr501_*`, `vr504_*` | Predicted verdicts; `vr504_*` for the judge at d071dd73 |
| `sweep_skip` | Why vr.504 does not hold the item |

## Findings

- Most levitation is the game's own. PeakXR's right hold is the game's hold, rigid: `Hand_R` sits on the bone in both, so an off-hand reading comes from where the game put `Hand_R`. 133 items have the fist within 0.06 m of their colliders. The rest are mostly holds where the game's fingers point away from the item, so the fist ends farther off than the wrist. On most of those the game's preview hand still reaches the item past the wrist (`skin_gap` 0 to 0.02), so its fingers or palm rest on the item while the controller is 0.09-0.16 m from it.
- No hand sinks into an item. The deepest fist inside a drawn mesh is on the black, white and variant kings, at 0.005 m. A 0.06 m ball round the fist is at most 27% inside a drawn mesh (RescueHook) on items the sweep holds. Negative collider gaps such as Mushroom Normie's (-0.113) and AncientIdol's (-0.111) are collider overhang: both fists are about 0.025 m off the drawn mesh.
- The front turn pushes six items into the forearm. It pivots on the fist, so the fist gap holds, but the item's body swings toward the wrist. In the right hand: BookOfBones 0.097 m deep against 0.008 in the game's hold, Cursed Skull 0.060 against 0.009, Fannypack 0.057 against 0.030, Amulet_InfiniteStamina 0.054 against 0.005, Amulet_SuperJump 0.049 against 0.018, and Guidebook 0.046 against none. The left hold adds CactusBall (0.100 against 0.020), Mushroom Glow (0.096 against 0.032), the Mushroom Clusters (0.041 against 0.004), C_Bishop_f (0.041 against 0.020) and AloeVera (0.021 against none).
- No stick lies across the fist after PeakXR's turns. 43 items are sticks by vr.504's rule. Over 35 degrees in the game's hold are only the four launchers (76-88 degrees, laid along the aim and not judged) and two creatures (Scorpion 88, EarlyWorm 62). The two front sticks were run through Core `ItemFront.Turn` and stay near the tube: Energy Drink at 2 degrees, Sports Drink at 5.
- The game's second grips mostly fit. With the left bone on `Hand_L` at its own rotation, the left fist is a median 0.042 m off the colliders, over 0.06 on 60 items and over 0.10 on 14. As PeakXR draws a two-hand hold (`JoinTwoHand` shrinks `Hand_L` about the grip, the fist 0.07 m on), the median is 0.029, over 0.06 on 22 items and over 0.10 on 8, the dagger among them. Of the items that take a second hand, the worst are Glider 0.270, Clusterberry_UNUSED 0.123, ScoutsHonor 0.122, ClimbingChalk 0.114, C_Knight 0.109, ScoutmasterSoul 0.101. A second hand snaps to `Hand_L` within 0.25 m of it (`TwoHandPose.SecondGripReach`). The dagger takes no second hand: `rightHandOnly` makes its profile one-handed (ItemHold.cs:161) and `AcceptsSecondHand` refuses it.

## Top suspected problems

Ranked by evidence: the collider and the mesh agree, and the game's own drawn hand (`skin_gap`) does not touch the item.

| # | Item | Numbers | What |
| --- | --- | --- | --- |
| 1 | All items (`Palm`) | preview centre 0.140 behind the wrist, median gap 0.164 | `LeftHold`'s plane and shifts measure a forearm point |
| 2 | EarlyWorm | fist 0.116, mesh 0.448, skin 0.317 | The ground mesh is 0.3-0.45 m from both of the game's hands (skinned, prefab pose) |
| 3 | RitualDagger | fist 0.102 (`Hand_R` 0.052), mesh 0.148, skin 0.061, drawn 0.090; blade 3 degrees off the tube, 0.195 m off the fist; left fist -0.020 | The hand floats beside the blade, the blade runs along the forearm, and left and right differ by 0.12 m |
| 4 | ScoutsHonor | fist 0.179 (`Hand_R` 0.193), skin 0.039, drawn 0.133; second 0.122 | The game holds it a hand's width off. The largest drawn gap the sweep will see apart from the glider |
| 5 | ClimbingChalk | fist 0.142 (`Hand_R` 0.110), skin 0.024, drawn 0.114; second 0.114 | Fingers point away from the bag |
| 6 | Stone | fist 0.092 (`Hand_R` 0.042), skin 0.012, drawn 0.084 | Fingers away from the stone: the hand rests on it, the fist 5 cm farther off than the wrist |
| 7 | ScoutmasterSoul | fist 0.119 (`Hand_R` 0.080), skin 0.018, drawn 0.101 | Same |
| 8 | ScoutCookies_Vanilla | fist 0.126, skin 0.000, drawn 0.102; ScoutCookies 0.045 | Same mesh, but its `Hand_R` is 0.045 m farther out in x than on ScoutCookies |
| 9 | C_Pawn B, W, m Variant; C_Knight | fist 0.124, mesh 0.160, skin 0.003, drawn 0.088; knight mesh 0.122, second 0.109 | The game holds them off (`Hand_R` 0.153), the hand resting on the side |
| 10 | C_Knight B, W, Variant, left hand | left fist 0.083 against right 0.052 | The plain mirror leaves the left fist 3 cm farther off |

Known or by design: the Compass and Pirate Compass (0.102, drawn 0.070, skin 0.009; #199). The Glider reads 0.275 on its collider but 0.076 on its mesh, which is collider overhang, and it has its own glide pose. Clusterberry_UNUSED reads 0.135 but is not in play.

## Families

Medians per family. `drawn` is as vr.504 reads it, `second` is the drawn second fist and `spacing` is `Hand_R` to `Hand_L`.

| Family | n | `Hand_R` | fist | drawn | second | spacing | Recommendation |
| --- | --- | --- | --- | --- | --- | --- | --- |
| food (fruit, berries, mushrooms, eggs) | 51 | 0.084 | 0.052 | 0.033 | 0.035 | 0.40 | Keep. Round, held in the palm; the second grip cups the other side |
| chess piece | 30 | 0.080 | 0.064 | 0.047 | 0.047 | 0.58 | Move the pawns' and the knight's grip onto the piece (the game holds them off); where the neck is was not measured |
| book and page | 19 | 0.091 | 0.021 | 0.021 | 0.025 | 0.43 | Keep the reading hold (fist 0.021) |
| blade and stick | 11 | 0.064 | 0.034 | 0.018 | 0.030 | 0.26 | Keep, except the dagger (below) |
| compass and amulet | 9 | 0.051 | 0.044 | 0.033 | 0.033 | 0.40 | Keep (#199) |
| relic | 9 | 0.071 | 0.032 | 0.019 | 0.019 | 0.55 | ScoutsHonor and ScoutmasterSoul need their own grip on the item's surface |
| bottle and tube | 8 | 0.111 | 0.070 | 0.043 | 0.046 | 0.31 | See below |
| packet and kit | 8 | 0.068 | 0.035 | 0.020 | 0.018 | 0.52 | Keep; ScoutCookies_Vanilla should take ScoutCookies' `Hand_R` |
| creature and plush | 8 | 0.073 | 0.042 | 0.024 | 0.018 | 0.48 | EarlyWorm needs a grip on its drawn body; the rest are skipped by the sweep or fine |
| launcher | 7 | 0.050 | 0.037 | 0.026 | 0.005 | 0.22 | See below |
| horn and optics | 7 | 0.024 | -0.011 | 0.000 | 0.008 | 0.20 | Keep: mouthpiece and eyepieces need the game's hold |
| ball and stone | 7 | 0.086 | 0.075 | 0.052 | 0.054 | 0.57 | Stone needs a palm-on grip; the balls keep theirs |
| pack and balloon | 7 | 0.062 | 0.035 | 0.022 | 0.023 | 0.50 | Keep (fist 0.035) |
| light | 5 | 0.083 | 0.044 | 0.044 | 0.023 | 0.40 | See below |
| parasol and glider | 3 | 0.060 | 0.022 | 0.022 | 0.000 | 0.27 | See below |
| rope spool | 2 | 0.025 | -0.012 | 0.000 | 0.019 | 0.34 | See below |
| checkpoint flag, scout cannon | 1 each | 0.065, 0.096 | 0.030, 0.060 | 0.024, 0.036 | 0.009, 0.045 | 0.48, 0.63 | See below |

The game has no shovel or other long-handled tool with a head. The nearest items are the piton (ClimbingSpike), the dagger and the dynamite, measured below.

Measured against the named part alone (the pole, the handle, the barrel):

| Item | Fist along the part | Fist off its axis | Tube to axis | `Hand_L` | Recommendation |
| --- | --- | --- | --- | --- | --- |
| Checkpoint flag (pole, 1.24 m) | 0.50 | 0.058 | 6 deg | 0.89 along, 0.062 off | Keep. A pole wants a grip line: let a second hand take the pole wherever it closes, not just at `Hand_L` (`SecondGrip` already falls back to the closing point) |
| Parasol (closed shaft, 1.35 m) | the handle end | 0.092 | 12 deg | 0.024 off | Keep. The same grip line along the shaft for a second hand |
| Torch (0.65 m) | 0.38 | 0.086 | 10 deg | 0.20 along, 0.088 off | Keep: a handle grip with the flame end free. Flare: 0.63 along, 2 deg, gap 0.044; keep |
| Lantern | the bail | 0.130 | 46 deg | 0.055 off | Keep: it hangs from the bail (gap 0.021) |
| Rope spool (torus, 0.59 m) | rim, 0.155 from the centre (ring 0.132-0.350) | at the hole's edge | tube in the ring plane | 0.170 along the ring axis (the other face), 0.084 off | Keep the rim grip. The convex collider fills the hole, so the fist reads -0.012 at game size and 0.012 on the mesh. A second point on the opposite rim would make a two-hand carry |
| Scout cannon (0.8 m) | n/a | n/a | n/a | 0.108 off, spacing 0.63 | Keep: a two-hand carry with the fist 0.060 off and the drawn second fist 0.045 |
| Books: Guidebook, BookOfBones | `Hand_R` past the bottom edge | 0.41-0.43 off the spine | n/a | near the spine's end (0.053-0.079 off its axis, 0.070-0.095 off the collider) | Keep the reading hold. Not measured: whether a closed-book grip on the spine would read better. The Passport has no spine part to measure |
| Bottles: Antidote, Energy Drink, Sports Drink, FortifiedMilk, Sunscreen, Cure-All | 0.09-0.74 | 0.11-0.29 | 2-10 deg | 0.077-0.134 off, across the bottle | Wrap grips along the bottle with the fist 0.04-0.08 off: the bodies are 0.2-0.45 m wide. The Antidote (0.14-0.16 wide at its top quarter) and Cure-All (0.12 at its top eighth) have a neck a fist could close on; the milk carton and the tubes have none |
| Piton (ClimbingSpike) | the ring | 0.43 off the spike | 85 deg to the spike | on `Hand_R`'s side | Keep: the ring grip, with the spike laid along the aim (`AlongAim`). Fist 0.026 |
| RitualDagger (1.44 m) | 0.40 | 0.195 | 3 deg | 0.516 off, refused (one-handed) | Fix. The drawn width by eighths runs 0.24, 0.35, 0.40, 0.39, 0.36, 0.27, 0.24, 0.16 from the -y end, so the hilt is probably the 0.24-wide -y end, but this was not checked against the textures. Put the fist on the blade's axis there |
| Launchers: AntiZooka, Rope and Chain Shooter, Rescue Hook, blowgun | 0.35-0.84 | 0.08-0.25 | 33-88 deg before the aim turn | spacing 0.20-0.35 | Keep: the barrel lies along the aim and the fist is 0.023-0.080 off. The AntiZooka's `Hand_L` is 0.117 off its tube, so a second point on the tube would serve a two-hand aim better |

## What vr.504 should find

These predictions are for `HoldSweep.Judge` at d071dd73, at one controller pose per hand. The sweep skips 11 items (Beehive, the four Berrynana peels, the four `_Prop` variants, Frog and Scorpion), which leaves 182. PeakXR's turned holds were replayed through Core: `GripMath.ItemInHand`, `GripMath.MirrorX` with `LeftHold.Correction`, `ItemFront.Turn` and `GripMath.AlongAim` with a peer's default aim (`GripFrame.AimFromGrip`; a tracked controller aims 40-60 degrees off the grip, so the barrel items are approximate).

- Levitation. The baseline is the game's own fist, the controller origin in the unturned right hold, against the colliders at drawn size: `s · gap(Hand_R + (fist - Hand_R) / s)`, limited to `max(0.06, that + 0.02)` (`HoldSweep.GapSlack`). A right hold reads its own baseline and fails only on an IK miss of more than 2 cm. It reads Game on 25 items: Glider 0.275, ScoutsHonor 0.133, ClimbingChalk 0.114, Clusterberry_UNUSED 0.109, ScoutCookies_Vanilla 0.102, ScoutmasterSoul 0.101, EarlyWorm 0.095, RitualDagger 0.090, the three pawns 0.088, Stone 0.084, C_Bishop_f 0.075, HealingPuffShroom 0.070, the Compass and Pirate Compass 0.070, Mushroom Glow 0.067, the C_Rook_f pair, C_King and C_Rook_m at 0.065-0.066, Item_Coconut 0.065, Guidebook 0.063, BounceShroom 0.061 and C_Queen 0.060. The left fist, after the left plane and shift, is judged against the same baseline. Only the three C_Knight variants still fail, 0.064 against 0.060: their right-hold gap is 0.030, so even with the slack the limit stays at the 0.06 floor, and the plain mirror puts the left fist 3 cm farther off. The slack absorbs the rest, at most 1 cm over the right hold (Clusterberry_UNUSED 0.010, C_King 0.007, Glider 0.006).
- Forearm, radius 0.100. A hold fails when the item is more than 0.02 m deeper in the forearm than the game's unturned right hold puts it, and reads Game when it is over 0.02 deep but within that margin. In the right hand 78 items are over 0.02 deep. 72 of them read Game, because the game's hold puts the item there too. The deepest: AncientIdol, Mushroom Normie and Poison and PortableStovetopItem (collider overhang), RitualDagger and Stone at 0.100, then EarlyWorm 0.095, RescueHook and RescueHook_Infinite 0.091, EggTurkey 0.082, ClimbingChalk 0.074, Amulet_Healing and Shell Big 0.072, Item_Honeycomb 0.069, and 58 more between 0.010 and 0.064 (`forearm_clear`). Six FAIL, all front items the turn swings into the forearm: BookOfBones 0.097 (game 0.008), Cursed Skull 0.060 (0.009), Fannypack 0.057 (0.030), Amulet_InfiniteStamina 0.054 (0.005), Amulet_SuperJump 0.049 (0.018) and Guidebook 0.046 (-0.024). The left hand, judged against the right hold's game depth, has 88 items over 0.02 deep and 12 FAIL: the same six front items (BookOfBones 0.079, Guidebook 0.070, Fannypack 0.066, Cursed Skull 0.060, Amulet_SuperJump 0.050, Amulet_InfiniteStamina 0.049), plus CactusBall 0.100 (game 0.020), Mushroom Glow 0.096 (0.032), Mushroom Cluster and Poison 0.041 (0.004), C_Bishop_f 0.041 (0.020) and AloeVera 0.021 (-0.004). The left hold puts 36 items more than 1 cm deeper than the right and 13 shallower.
- Second grip (`second_drawn`). The right hand reads Game on 20 items: RitualDagger 0.434 (refused in play), Glider 0.270, Clusterberry_UNUSED 0.123, ScoutsHonor 0.122, ClimbingChalk 0.114, C_Knight 0.109, ScoutmasterSoul 0.101, then 0.062-0.084: EarlyWorm, the three pawns, Stone, ScoutCookies_Vanilla, the C_Bishop_m pair, Item_Coconut, the C_Pawn_f pair, Guidebook and C_Queen. The left hand fails only on the Torch, 0.065 against the 0.06 floor (right 0.037). CactusBall (0.072 against 0.060 + 0.02) and Stone (0.084 against 0.077) come in under the slack.
- Axis: no FAIL. EarlyWorm reads Game (62 degrees).

All clauses together: on the right, 6 FAIL (the front-turn forearm items), 85 Game and 91 ok. On the left, 16 FAIL (the 12 forearm items, the three knights and the Torch), 85 Game and 81 ok. A NaN pose error (no hold target) now fails as well; only the run can show which items hit that.

At game size, vr.501's clause (`vr501_*`) fails BalloonBunch (0.074 against 0.067) and Warpsketball (0.075 against 0.069) in both hands, each under 1 cm over, plus Scorpion (0.102 against 0.074), which vr.504 skips.

## Assumptions and what was not measured

- Avatar defaults: `WristOffsetBack` 0.07, no side or up offset, no hand pitch, yaw or roll tweak, `HandScale` 1. The hand bone's frame is from the scout's bind pose, as `HandRig` takes it.
- Convex mesh colliders are scipy hulls of the collider mesh. PhysX cooks at most 255 faces, so a hull can differ by millimetres.
- Skinned items (Frog, Scorpion, Mandrake, EarlyWorm, the candle and the books' covers) are measured in their prefab pose.
- The left hold's shifts were recomputed offline from the same `Palm` and gap rules. `item-left-holds.md` found the runtime probes within 2 cm of the meshes.
- The forearm is a straight line back from `Hand_R` along the bone's -f, 0.211 m long (`Elbow_R` to `Hand_R` in the prefab). The real elbow comes from the arm IK, which can bend the wrist off that line, so this clause is the roughest and its count an upper bound. The drawn forearm's radius is 0.101 m (right) and 0.100 (left), p90 0.106: the median distance of `MainMesh` bind-pose vertices weighted over 0.5 to `Elbow_R`/`Elbow_L` from the elbow-to-wrist line, between 20% and 80% along it. It tapers from 0.103 to 0.096 toward the wrist. The ragdoll's `Elbow_R` capsule is 0.100.
- `skin_gap` uses the game's preview hand, which is smaller than the scout's (0.148 against 0.205 m long from the wrist).
- Not covered: PeakXR's hold profiles (`ItemHoldTable`, `HoldProfile`: handedness and grip presets, which drive finger curl and whether a second hand is accepted); finger curl against the surface; the second hand's rotation in a two-hand hold, which comes from the hand rather than `Hand_L`; the passport and guidebook presentation; the glider's flight pose; the physics weld's lag (vr.352).
