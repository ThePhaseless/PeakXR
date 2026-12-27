# Hold points

`hold-points.csv` covers the 193 entries of the game's `ItemDatabase` that have grips: all 194 except Skull, which has neither `Hand_R` nor `Hand_L`. For each item it gives where the game puts the hands, where PeakXR puts the player's fist, and how far each point is from the item's colliders and from its drawn mesh. The data was read from `resources.assets` with UnityPy, read-only, under the rules of `item-grab-shapes.md`: preview hands and the backpack's worn mesh and worn collider are left out, and only colliders on active objects count. Values are metres in the item root's frame. A held item has scale 1, because `Item.SetState` resets `localScale` when `forceScale` is set (Item.cs:781-784). Only Binoculars_Prop's root is off 1, by 2% in y.

## Where the hand goes

The game puts the hand bone's IK target on the item's `Hand_R` (`GetItemPosRight`/`GetItemRotRight`, CharacterItems.cs:879-894). On equip it moves the `Hand_R` and `Hand_L` ragdoll parts onto the grips and welds them (`AttachItem`, CharacterItems.cs:641-651). It skips the left weld and the left IK only for `rightHandOnly` items (CharacterItems.cs:648, CharacterAnimations.cs:353). All 193 items have a `Hand_L` and only RitualDagger is `rightHandOnly`, so the game holds every other item with both hands.

In PeakXR, `ItemInController` (AvatarPoseDriver.Held.cs) puts `Hand_R` on the hand bone, and `HandRig.ControllerToBone` sets the bone 0.07 m (`Avatar.WristOffsetBack`) back along the forearm from the controller origin. The controller origin is the fist the player feels. In the item frame the fist is at

`fist = Hand_R + R(Hand_R) · 0.07 · f`

`f` is the bone's wrist-to-`Middle_2_R` direction, (-0.457, 0.889, 0.041), read from the scout's bind pose (Character prefab, `MainMesh` bindposes). The fist's tube (the grip's +Z) is the bone's pinky-to-index line, (0.030, -0.030, 0.999). The front turn (`ItemFront.Turn`) and the barrel turn (`GripMath.AlongAim`) both pivot on the fist, so the fist's place in the item frame, and every fist gap below, holds in any pose. The Compass checks this: its fist comes out at (0.231, -0.011, -0.068), 0.102 m off its collider and 0.070 m off the drawn item, the numbers #199 logged in the game.

`HeldItemScale` draws the local player's item at 0.75 about `Hand_R`. The passport, the guidebook and its pages, binoculars, parasols, the glider, lanterns, the torch, the flare and the candle keep game size (`drawn_scale` 1, HeldItemScale.cs:87-98).

## The preview hands are not palms

`ItemHoldInfo.Palm` took the bounds centre of the preview mesh under a grip as the game's palm. That mesh is a hand and a forearm: in the `Hand_R` frame it runs from y -0.456 to +0.148, and the scout's own hand runs from 0 to +0.205. The bounds centre lands on the forearm, on average at (0.006, -0.140, 0.007) in the `Hand_R` frame over all 193 items, 154 degrees off the wrist-to-knuckle direction.

| Point | Median gap to colliders |
| --- | --- |
| Preview centre (`Palm`) | 0.164 |
| `Hand_R` (wrist bone) | 0.083 |
| PeakXR fist | 0.047 |

The fist is nearer the item than `Hand_R` on 179 items and nearer than the preview centre on 188. `LeftHold`'s plane choice and its shifts (vr.244) used to read `Palm`, which matched the left hold to a point behind the wrist. vr.504 used it as its baseline until af806558 moved it to the game's own fist.

Fixed: `Palm` is gone. The left fit, `HoldGap` and vr.244 now use the fist, the controller origin with the hand bone on the grip (see "Rules that landed"). The offline columns `left_plane`, `fist_left_gap`, `forearm_clear_l` and `preview_gap` were computed with the old `Palm` rule and were not recomputed, and neither was `item-left-holds.csv`.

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
| `sweep6_r`, `sweep6_l` | The class vr.504 gave each hand in sweep-6 (`ok`, `game`, `fail`), or `not held` |
| `rule` | `close-in` for the items in the grip table (`GripFit.CloseInItems`), otherwise empty |

## Findings

- Most levitation is the game's own. PeakXR's right hold is the game's hold, rigid: `Hand_R` sits on the bone in both, so an off-hand reading comes from where the game put `Hand_R`. 133 items have the fist within 0.06 m of their colliders. The rest are mostly holds where the game's fingers point away from the item, so the fist ends farther off than the wrist. On most of those the game's preview hand still reaches the item past the wrist (`skin_gap` 0 to 0.02), so its fingers or palm rest on the item while the controller is 0.09-0.16 m from it.
- No hand sinks into an item. The deepest fist inside a drawn mesh is on the black, white and variant kings, at 0.005 m. A 0.06 m ball round the fist is at most 27% inside a drawn mesh (RescueHook) on items the sweep holds. Negative collider gaps such as Mushroom Normie's (-0.113) and AncientIdol's (-0.111) are collider overhang: both fists are about 0.025 m off the drawn mesh.
- The front turn pushes six items into the forearm. It pivots on the fist, so the fist gap holds, but the item's body swings toward the wrist. In the right hand: BookOfBones 0.097 m deep against 0.008 in the game's hold, Cursed Skull 0.060 against 0.009, Fannypack 0.057 against 0.030, Amulet_InfiniteStamina 0.054 against 0.005, Amulet_SuperJump 0.049 against 0.018, and Guidebook 0.046 against none. The left hold adds CactusBall (0.100 against 0.020), Mushroom Glow (0.096 against 0.032), the Mushroom Clusters (0.041 against 0.004), C_Bishop_f (0.041 against 0.020) and AloeVera (0.021 against none).
- No stick lies across the fist after PeakXR's turns. 43 items are sticks by vr.504's rule. Over 35 degrees in the game's hold are only the four launchers (76-88 degrees, laid along the aim and not judged) and two creatures (Scorpion 88, EarlyWorm 62). The two front sticks were run through Core `ItemFront.Turn` and stay near the tube: Energy Drink at 2 degrees, Sports Drink at 5.
- The game's second grips mostly fit. With the left bone on `Hand_L` at its own rotation, the left fist is a median 0.042 m off the colliders, over 0.06 on 60 items and over 0.10 on 14. As PeakXR draws a two-hand hold (`JoinTwoHand` shrinks `Hand_L` about the grip, the fist 0.07 m on), the median is 0.029, over 0.06 on 22 items and over 0.10 on 8, the dagger among them. Of the items that take a second hand, the worst are Glider 0.270, Clusterberry_UNUSED 0.123, ScoutsHonor 0.122, ClimbingChalk 0.114, C_Knight 0.109, ScoutmasterSoul 0.101. A second hand snaps to `Hand_L` within 0.25 m of it (`TwoHandPose.SecondGripReach`). The dagger is `OptionalTwoHand` in PeakXR: it is Elongated, and `ItemHoldTable.Infer` returns the pole profile (ItemHold.cs:149-150) before it tests `RightHandOnly` (:161). Its `Hand_L` is no longer offered as a grip, because it is a `rightHandOnly` item's (`ItemHoldInfo.HasSecondGrip`). A hand can still close on its surface.

## Top suspected problems

Ranked by evidence: the collider and the mesh agree, and the game's own drawn hand (`skin_gap`) does not touch the item.

| # | Item | Numbers | What |
| --- | --- | --- | --- |
| 1 | All items (`Palm`) | preview centre 0.140 behind the wrist, median gap 0.164 | `LeftHold`'s plane and shifts measured a forearm point. Fixed: the left fit uses the fist |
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
| RitualDagger (1.44 m) | 0.40 | 0.195 | 3 deg | 0.516 off. The dagger is `OptionalTwoHand` in PeakXR (Elongated, ItemHold.cs:149-150), but its `Hand_L` is no longer offered as a grip (`rightHandOnly`); a hand can still close on the surface | Fix. The drawn width by eighths runs 0.24, 0.35, 0.40, 0.39, 0.36, 0.27, 0.24, 0.16 from the -y end, so the hilt is probably the 0.24-wide -y end, but this was not checked against the textures. Put the fist on the blade's axis there |
| Launchers: AntiZooka, Rope and Chain Shooter, Rescue Hook, blowgun | 0.35-0.84 | 0.08-0.25 | 33-88 deg before the aim turn | spacing 0.20-0.35 | Keep: the barrel lies along the aim and the fist is 0.023-0.080 off. The AntiZooka's `Hand_L` is 0.117 off its tube, so a second point on the tube would serve a two-hand aim better |

## What vr.504 should find

This is the forecast made before sweep-6; the run's results are in the next section. These predictions are for `HoldSweep.Judge` at d071dd73, at one controller pose per hand. The sweep skips 11 items (Beehive, the four Berrynana peels, the four `_Prop` variants, Frog and Scorpion), which leaves 182. PeakXR's turned holds were replayed through Core: `GripMath.ItemInHand`, `GripMath.MirrorX` with `LeftHold.Correction`, `ItemFront.Turn` and `GripMath.AlongAim` with a peer's default aim (`GripFrame.AimFromGrip`; a tracked controller aims 40-60 degrees off the grip, so the barrel items are approximate).

- Levitation. The baseline is the game's own fist, the controller origin in the unturned right hold, against the colliders at drawn size: `s · gap(Hand_R + (fist - Hand_R) / s)`, limited to `max(0.06, that + 0.02)` (`HoldSweep.GapSlack`). A right hold reads its own baseline and fails only on an IK miss of more than 2 cm. It reads Game on 25 items: Glider 0.275, ScoutsHonor 0.133, ClimbingChalk 0.114, Clusterberry_UNUSED 0.109, ScoutCookies_Vanilla 0.102, ScoutmasterSoul 0.101, EarlyWorm 0.095, RitualDagger 0.090, the three pawns 0.088, Stone 0.084, C_Bishop_f 0.075, HealingPuffShroom 0.070, the Compass and Pirate Compass 0.070, Mushroom Glow 0.067, the C_Rook_f pair, C_King and C_Rook_m at 0.065-0.066, Item_Coconut 0.065, Guidebook 0.063, BounceShroom 0.061 and C_Queen 0.060. The left fist, after the left plane and shift, is judged against the same baseline. Only the three C_Knight variants still fail, 0.064 against 0.060: their right-hold gap is 0.030, so even with the slack the limit stays at the 0.06 floor, and the plain mirror puts the left fist 3 cm farther off. The slack absorbs the rest, at most 1 cm over the right hold (Clusterberry_UNUSED 0.010, C_King 0.007, Glider 0.006).
- Forearm, radius 0.100. A hold fails when the item is more than 0.02 m deeper in the forearm than the game's unturned right hold puts it, and reads Game when it is over 0.02 deep but within that margin. In the right hand 78 items are over 0.02 deep. 72 of them read Game, because the game's hold puts the item there too. The deepest: AncientIdol, Mushroom Normie and Poison and PortableStovetopItem (collider overhang), RitualDagger and Stone at 0.100, then EarlyWorm 0.095, RescueHook and RescueHook_Infinite 0.091, EggTurkey 0.082, ClimbingChalk 0.074, Amulet_Healing and Shell Big 0.072, Item_Honeycomb 0.069, and 58 more between 0.010 and 0.064 (`forearm_clear`). Six FAIL, all front items the turn swings into the forearm: BookOfBones 0.097 (game 0.008), Cursed Skull 0.060 (0.009), Fannypack 0.057 (0.030), Amulet_InfiniteStamina 0.054 (0.005), Amulet_SuperJump 0.049 (0.018) and Guidebook 0.046 (-0.024). The left hand, judged against the right hold's game depth, has 88 items over 0.02 deep and 12 FAIL: the same six front items (BookOfBones 0.079, Guidebook 0.070, Fannypack 0.066, Cursed Skull 0.060, Amulet_SuperJump 0.050, Amulet_InfiniteStamina 0.049), plus CactusBall 0.100 (game 0.020), Mushroom Glow 0.096 (0.032), Mushroom Cluster and Poison 0.041 (0.004), C_Bishop_f 0.041 (0.020) and AloeVera 0.021 (-0.004). The left hold puts 36 items more than 1 cm deeper than the right and 13 shallower.
- Second grip (`second_drawn`). The right hand reads Game on 20 items: RitualDagger 0.434 (`OptionalTwoHand` in PeakXR because it is Elongated, ItemHold.cs:149-150, but its `Hand_L` is no longer offered as a grip, `rightHandOnly`; a hand can still close on the surface), Glider 0.270, Clusterberry_UNUSED 0.123, ScoutsHonor 0.122, ClimbingChalk 0.114, C_Knight 0.109, ScoutmasterSoul 0.101, then 0.062-0.084: EarlyWorm, the three pawns, Stone, ScoutCookies_Vanilla, the C_Bishop_m pair, Item_Coconut, the C_Pawn_f pair, Guidebook and C_Queen. The left hand fails only on the Torch, 0.065 against the 0.06 floor (right 0.037). CactusBall (0.072 against 0.060 + 0.02) and Stone (0.084 against 0.077) come in under the slack.
- Axis: no FAIL. EarlyWorm reads Game (62 degrees).

All clauses together: on the right, 6 FAIL (the front-turn forearm items), 85 Game and 91 ok. On the left, 16 FAIL (the 12 forearm items, the three knights and the Torch), 85 Game and 81 ok. A hold with no pose target (a NaN pose error) is judged by the other clauses (#221).

At game size, vr.501's clause (`vr501_*`) fails BalloonBunch (0.074 against 0.067) and Warpsketball (0.075 against 0.069) in both hands, each under 1 cm over, plus Scorpion (0.102 against 0.074), which vr.504 skips.

## Sweep-6 results

The sweep-6 run of vr.504 (reported on #221) held 176 items: 81 OK, 74 GAME and 21 FAIL. 18 were not held and none were lost. The right hand read 95 OK, 74 GAME and 7 FAIL, the left 82 OK, 73 GAME and 21 FAIL. `sweep6_r` and `sweep6_l` in the CSV carry each hand's class. Numbers below are PeakXR's reading against the game's own, in metres.

Each of the 21 FAIL items has one of four causes, checked against the `front`, `barrel` and `plane` fields of its line.

| Cause | Item | Right | Left |
| --- | --- | --- | --- |
| Front turn into the forearm | BookOfBones | forearm 0.075 / 0.003 | 0.079 / 0.003 |
| | Cursed Skull | 0.055 / 0.005 | 0.047 / 0.005 |
| | Guidebook | 0.053 / -0.035 | 0.057 / -0.035 |
| | Amulet_SuperJump | 0.050 / 0.018 | 0.043 / 0.018 |
| | Amulet_InfiniteStamina | 0.047 / 0.001 | 0.050 / 0.001 |
| | BingBong | Game, 0.048 / 0.030 | 0.050 / 0.030 |
| Barrel turn into the forearm | HealingDart Variant | 0.065 / 0.029 | 0.058 / 0.029 |
| | AntiZooka | 0.035 / -0.013 | 0.045 / -0.013 |
| Left hold fitted to `Palm` | Mushroom Cluster, Mushroom Cluster Poison | Ok | forearm 0.037 / 0.004 |
| | Berrynana Blue, Brown, Pink, Yellow (plane CentreZ) | Ok | forearm 0.028-0.034 / -0.008 to -0.010 |
| | C_Bishop_f | Game | forearm 0.032 / 0.010 |
| | Mushroom Glow (plane CentreX) | Game | forearm 0.068 / 0.023 |
| | C_Knight B, W, Variant | Game | fist gap 0.064 / 0.034, over the 0.06 floor |
| | Torch | Ok | second fist 0.065 / 0.037, over the 0.06 floor |
| Passport shrink pivot | Passport | Game (second 0.250 / 0.250) | fist gap 0.261 / 0.033 |

- Front turn (`ItemFront.Turn`): the line reads `front True, barrel False`. The turn pivots on the fist, so the fist gap holds, but the item's body swings toward the wrist.
- Barrel turn (`GripMath.AlongAim`): `front False, barrel True`.
- Left hold: most read `front False, barrel False`, so only the plane choice and its shifts could move them. The sign is a left fist nearer the item than the right one with a deeper forearm. The left fit matched the left hold to `Palm`, 0.14 m behind the wrist. The Torch fails only its second clause: its `SecondShift` was fitted to `Palm`, while its left forearm (-0.018) is well clear.
- Passport: `HeldPassport.Shrink` scaled every part about the game `Hand_R` (x +0.203), whichever hand held it. The left fist sits at the mirror, about (-0.200, -0.181, -0.023), which is where the 0.261 gap comes from. The box gap read small only because the bounds were cached unshrunk.

Against the forecast above (6 right, 16 left FAIL): BookOfBones, Cursed Skull, Guidebook and the two amulets failed as predicted, and so did Mushroom Glow, the Mushroom Clusters, C_Bishop_f, the knights and the Torch on the left. Not forecast: HealingDart Variant and AntiZooka in both hands, the Passport's left hold, the four Berrynanas and BingBong on the left. Forecast but not seen: Fannypack (a pack, not held), CactusBall and AloeVera (both passed).

The worst GAME items, where the game's own hold is already off:

- The game's fist floats a hand's width off: ScoutsHonor, ScoutmasterSoul, ClimbingChalk, Stone, C_Pawn B, W and m Variant, C_Knight, ScoutCookies_Vanilla (problems 4-9 above).
- The item lies on the forearm: Stone, AncientIdol, Mushroom Normie and its Poison variant, PortableStovetopItem, RescueHook, EggTurkey and others. AncientIdol and Normie are collider overhang, with the mesh 0.025 m off the fist. The stovetop and Normie are big props that wrap the hand.
- RitualDagger: the second fist reads 0.507 at the game `Hand_L`. The game never uses that grip, since the dagger is `rightHandOnly`. The right-eye shot shows the fist at a crossguard with the blade up, so the main hold is not at the blade's end.
- Glider: collider overhang (drawn mesh 0.076), and it has its own glide pose.

Holds within about 0.02 m of the forearm margin change class between runs, and the game's own forearm baseline moves with the drawn arm too (Stone read 0.051, 0.094 and 0.092 in three runs).

## Rules that landed

The expected effects below were written before the rules ran in the game; "Follow-up sweep" has what they did there.

All the forearm rules share one measure, Core `HoldGuard`. It samples the forearm the way vr.504's judge does: 9 points from the elbow to 0.8 of the way toward the wrist, on a straight line 0.211 m long and 0.100 m in radius. The forearm runs back from the hand bone along its wrist-to-knuckle axis. Unity measures each point's gap to the item's solid colliders at the drawn size, and the depth is the radius less the least gap. The limit is `HoldGuard.Limit(game) = max(0.02, game + 0.02) - 0.01`, where `game` is the forearm depth of the game's own unturned right hold. A NaN game depth counts as 0. The judge fails past `max(0.02, game + 0.02)`, so the limit sits 0.01 inside it. The straight line has been up to 0.022 off the run (BookOfBones: 0.097 forecast, 0.075 measured), so vr.504 now prints the guard's `model depth` beside the judged depth.

### Front turn, forearm-limited

After `ItemFront.Turn`, the hold keeps the largest share of the turn whose drawn forearm depth is within the limit. The pivot is still the fist. The search is a coarse scan from the full turn down in eighths, then 6 bisections. Expected: BookOfBones, Cursed Skull, Guidebook, both amulets and BingBong's left hold turn only part of the way, so they face the eyes less. The limit also cuts the turn on some items that pass the judge today: BingBong reads 0.048 right and 0.050 left against a limit of 0.040, and Amulet_Healing left 0.077 against 0.068. vr.245 and vr.14b's front-facing clause may drop on those. If they do, the trade goes on #221 per item, and the judge margin stays.

### Barrel slide

After `AlongAim`, the item slides forward along its own aim by the smallest distance that brings the forearm within the limit, in 0.01 m steps. The fist must stay on the item and the fist gap may grow by at most 0.01. The barrel stays on the aim, with no roll about it. When no slide works, the hold keeps the least-deep one and logs `[avatar] barrel slide <item> <hand>: no slide ...` once at Info. Expected: HealingDart Variant and AntiZooka.

### Left fit on the fist, at the drawn size

The left plane and its shifts are fitted to the right rig's fist on the right grip and the left rig's fist on `Hand_L`. A plane is out when its left forearm, measured at the drawn size about that plane's mirrored pivot, is deeper than the same guard limit. If every plane the gap rules allow is out, the least deep of them is kept and `[avatar] left hold <item> x<scale>: every allowed plane deeper than the limit ...` is logged at Info with all three depths. Before the 2026-11-24 follow-up the gap rules' own choice stood, which kept the Berrynanas on `CentreZ` at 0.035 deep while `Origin` read 0.011 against a limit of 0.010. The fit is cached per item and drawn scale (0.75 for the local player's own item, 1 for a peer's view of it). Expected: the Mushroom Clusters, the Berrynanas, C_Bishop_f, Mushroom Glow, the knights' left gap and the Torch's second grip. The Torch should keep a plane, since its left forearm is -0.018 against a limit of 0.01.

### Grip table (close-in)

Core `GripFit.CloseInItems` names the nine items whose game fist floats off: ScoutsHonor, ScoutmasterSoul, Stone, ClimbingChalk, C_Pawn B, C_Pawn W, C_Pawn_m Variant, C_Knight, ScoutCookies_Vanilla (the `rule` column). On the three round pawns Core `GripMove`'s neck grip wins over the main fist's close-in shift (`docs/research/extra-grips.md`, candidate 10); the shift still serves their second grip and the game grip a dropped move falls back to. The table holds names only, and the move is measured at runtime. For each grip whose game fist gap is over 0.05, the grip slides toward the nearest collider by the most that keeps the wrist clear (at least the smaller of its game gap and 0.005) and, for `Hand_R`, the drawn forearm no deeper than `GripFit.ForearmCap`: the game's own depth plus 0.005, and at least the item's surface (0). A forearm the game holds clear of the item may come up to it. Capped at its own depth plus 0.005, ScoutsHonor's forearm, 0.062 clear, stopped the shift at 0.005. `Hand_L` has no forearm cap: with one its close-in gave back most of the move (ClimbingChalk's second fist 0.036 to 0.109), and the left-primary hold mirrors `Hand_R`, never `Hand_L`. The final gap is never under 0.03, and the rotation stays the game's. Stone may move only part of the way, or not at all, because its fingers point away.

### Second-grip line

The free hand can close anywhere along a segment of grips, which is `Hand_L` slid along one direction. There are two candidate directions. The first is the stick's long axis (vr.504's `StickAxis`), used for the torch and the parasol. The second is the `Hand_R`-to-`Hand_L` direction, tried only on `TwoHandPole` items whose grips are at least `MinSpacing` apart (the checkpoint flag, whose bounds give no stick axis). The walk steps 0.02 m out from `Hand_L` both ways, up to 0.6 m, and stops at the first step where the left fist is farther off than at `Hand_L` plus 0.01, slides into the item (unless the game's grip is already inside), or comes nearer the main fist along the line than `Hand_L` already is (nearer than 0.10 m when `Hand_L` is farther out than that). The longer segment is kept if it reaches 0.06 m. Items that refuse a second hand get no line, and neither does a game grip whose own fist is more than 0.10 off the item (`TwoHandPose.LineMaxGap`): the Glider's, 0.270 off its collider, walked the whole 1.2 m. Aimed items get no walked line. The seven launchers in Core `ForeGrip` get a fore-grip line instead (`docs/research/extra-grips.md`, candidates 2 and 6), measured once per holding hand: the support fist is seeded at that hand's own main fist x and y at both ends of the barrel span, seated onto the colliders to the main fist's gap (at most 0.03 m), and carried to the support bone by the game `Hand_L`'s bone-from-fist offset. At query time `ForeGrip.Range` clips it to the item's span from 0.12-0.25 m to 0.40-0.71 m ahead of where that hand's fist sits after the barrel slide, capped 0.05 m behind the muzzle (`HandAim`'s muzzle z). RopeShooterAnti has no recorded muzzle, so its line runs to the drawn box front. The fore line moves only the second-grip ring, reach and deny mark: the support hand may close anywhere, and Core `AimMath.LauncherAim` lays the launcher along the hands only while that hand is ahead of the main fist. Both kinds feed the ring through `ItemHoldInfo.SecondLineHold`, already in the holding hand's frame; vr.504's second clause stays at the single second grip (`SecondGripLocal`: `Hand_L`, or the mirrored `Hand_R` on the Lantern_Faerie and the spools' opposite rim). Expected: walked lines on the Torch, the parasol and the flag, and fore lines on the seven launchers. vr.504 prints `line walked|fore|point|none` with its length and ends for every item, and any other item with a line gets a reason on #221 or a tighter gate.

### `rightHandOnly` items have no second grip

`HasSecondGrip` is false, so they show no cue and no snap point, and a joining hand closes where it is. A hand can still join on the surface. Only RitualDagger is `rightHandOnly`. Its first bind logs `[avatar] grip <item>: rightHandOnly, Hand_L is not a grip` at Info.

### Passport shrinks about the holding hand

`HeldPassport` shrinks about the hand that holds it, and shrinks again when the hand changes. It waits until the fit is measured. From #221 the pivot was `ItemHoldInfo.HoldPivot`. Expected: the left fist gap comes near the right's 0.033.

That pivot put the cover across the palm (#286). With no grip of its own, the Passport takes the game's `Hand_R` at item-local (0.203, -0.184, -0.093). That point is the wrist bone: 0.07 m behind the fist, 0.062 m outside the right edge and 0.075 m in front of the cover (CharacterItems.cs:879-894). At game size the fist is clear of the item. Shrunk 0.415 about the wrist, the cover moves to z -0.062 to -0.047 and x 0.06 to 0.177. The wrist (z -0.093) then lies in front of the cover and the fist (z -0.023) behind it, so the cover crosses the palm 0.024 m (drawn) beside its edge. vr.504 read this hold as Game: its gap has no sign (fist gap 0.035 against the game's 0.035), and nothing read which side of a thin item the hand was on. The `FlatPalm` preset kept the fingers straight.

The fix:
- Core `GripMove` holds the Passport by its right edge's middle, (0.141, 0, 0), tube along item +y, no forearm hint, side `Main`. The left hand takes the left edge, (-0.141, 0, 0), through the Origin left plane. In the offline model (tools/mesh/runtime.py) the move is kept, with a moved depth of 0.003-0.005 m against a limit of 0.010, no tilt and no left shift. The smallest turn points the forearm at (0.04, 0, -1), the thumb side along +y and the palm at -x, so the cover enters the fist from the palm side with the fingers behind it and the thumb on the front.
- `HeldPassport` shrinks about `ItemHoldInfo.FistPivot`, the holding fist in the item frame, so the edge stays in the fist. The fist-to-middle direction does not change, so the front turn, which pivots about the fist, aims the same way. With the move dropped, or without the fit (one hand rig built), the pivot falls back to the game fist or the grip, and vr.504 fails that hold.
- `ItemHoldTable` gives the Passport the `Pinch` preset.

The bottom edge's middle, (0, -0.193, 0), would have kept every target on x = 0, but the closed passport would then stand 0.16 m above the fist, hide more of the view and sit on a different edge from the open page. `GripFit.CloseIn` alone shifts the grip 0.033 m and seats the fist 0.03 m off the bottom-right corner; shrunk about that fist, the passport hangs from its corner 0.012 m beside it.

vr.504 now fails a thin item that passes through the palm (`HoldSweep.ThroughPalm`, docs/testing.md). The forecast covers the 20 thin items in item-grab-shapes.csv with runtime.py's fits, both hands and a reach of 0.053 m. Each cell gives the drawn metres beside the box at drawn fist offsets of 0, +0.02 and -0.02 m along the thin axis, and "-" passes:

| Item | Drawn scale | Game hold | Right hand | Left hand |
| --- | --- | --- | --- | --- |
| Frisbee | 0.75 | - | - / - / - | - / - / - |
| GuidebookPage and its 14 numbered pages | 1.00 | - | - / - / - | - / - / - |
| Lollipop | 0.75 | - | - / - / - | - / - / - |
| Lollipop_Prop | 0.75 | - | - / - / - | - / - / - |
| Passport before #286, shrunk about `Hand_R` | 0.415 | - | FAIL 0.024 / FAIL 0.024 / - | its mirror |
| Passport by its edge | 0.415 | - | - / FAIL 0.001 / - | - / FAIL 0.001 / - |

The Guidebook is a book, which the rule skips, and its `BookPoint` holds are not in runtime.py. The edge grip fails only once the drawn fist drifts about 0.02 m behind the cover plane, against a weld pose error of 0.001-0.004 m on the Passport. The forecast leaves out the front turn; the rig run decides. The held passport was later drawn 0.22 m long instead of 0.16 m (drawn scale 0.570, the owner's choice on #286, so the fist hides less of the cover). Shrunk about the fist that sits on the edge, every distance this check measures scales with the passport except the drawn ones it compares, so the edge row reads the same at 0.570.

### Judge baselines

vr.504's game baselines are measured about the game `Hand_R`, so a grip change cannot move its own baseline. The line gains `grip eff`, `game Hand_R`, `shift R/L`, `turn share`, `slide`, `model depth`, `line`, `rho` (`rightHandOnly`), `planes out` and `plane depth` (the fit's straight-forearm depth on the kept left plane). A left hold takes all its game baselines (fist gap, forearm, second fist) from the right hold's read: the passport shrinks about the hand that holds it, so in the left hand the game's right-hold points lay off its shrunk colliders and read 0.261 and 0.020 against the right hold's 0.033 and 0.250.

### Multiplayer

Held items are not network-synced (`ItemPhysicsSyncer.ShouldSendData` sends only on the ground, ItemPhysicsSyncer.cs:89-104), and the `Hand_R`/`Hand_L` transforms are never moved. Vanilla peers keep seeing the game's hold. A modded peer computes the same rules from the same item data at its own drawn scale, so turn shares, slides and left planes can differ slightly between viewers. The pose packet is unchanged.

## Follow-up sweep (2026-11-24)

The rules above ran in the game, and five follow-ups landed after the first run. The full vr.504 run on that build held 176 items. The right hand read 101 OK, 75 GAME and 0 FAIL. The left read 101 OK, 72 GAME and 2 FAIL, and the Glider's left hold was lost.

| Change | Before | After |
| --- | --- | --- |
| Left plane when every allowed plane is past the limit | the gap rules' plane: 11 left holds FAIL (four Berrynanas, both Mushroom Clusters, Mushroom Glow, three knights, Amulet_InfiniteStamina) | the least deep allowed plane: the Berrynanas OK on `Origin` (forearm 0.035 to 0.003), Amulet_InfiniteStamina OK on `CentreX` (0.027 to 0.012), Mushroom Glow GAME on `CentreZ` (0.085 to 0.042), the knights GAME on `CentreZ` (0.055 to 0.030-0.037), the Clusters on `CentreZ` (0.036 to 0.013-0.020) |
| Main fist close-in (fist gap; shift of `Hand_R`) | ScoutsHonor 0.129, C_Pawn 0.085, C_Knight 0.055, ScoutCookies_Vanilla 0.096, ScoutmasterSoul 0.096, ClimbingChalk 0.111, Stone 0.052; shifts of 0.005-0.006 except Stone | 0.078, 0.046, 0.054, 0.092, 0.094, 0.109, 0.052; shifts 0.074, 0.057, 0.007, 0.013, 0.009, 0.007, 0.044 |
| Second-grip line | Glider 1.200 | none |
| Passport left hold | FAIL, second 0.250 against a baseline of 0.020 | GAME, 0.250 against 0.250 |

The close-in stops where the straight forearm reaches the item's surface, or 0.005 past the game's own depth where the game already puts the forearm into the item. That is why ClimbingChalk, ScoutmasterSoul, C_Knight and ScoutCookies_Vanilla barely move: their fingers point away, so the fist can only close by pushing the forearm in.

The two FAILs:

- ClimbingChalk, left: forearm 0.064 against the game's 0.030. The close-in is not the cause. The hold failed the same way the day before the close-in existed (0.056 against 0.026), and the left hold is the exact mirror of the right, which never uses `Hand_L`. What moves is the baseline: the right arm's drawn elbow put the game's own hold at 0.021, 0.026, 0.030, 0.038, 0.039, 0.040, 0.043 and 0.054 in eight runs, while the left read 0.052 to 0.064 in seven of them (0.020 in the other). The hold passes only when the baseline happens to read about 0.043 or more. The spread does not follow the rig scale (0.021-0.054 at x0.91, 0.039-0.049 at x1.03).
- Mushroom Cluster, left: 0.020 against the game's 0.000, on the margin itself. Its Poison twin read 0.013 against 0.003 in the same run.

Other runs of the same rules failed other marginal left holds: C_Knight B twice (0.044 against 0.017, 0.035 against 0.015) and NestEgg_Raven once on its pose (0.049 off, limit 0.04). The knights' `CentreZ` plane is itself past the limit (0.044 against 0.037), so they pass or fail with the baseline.

`CentreZ` is a half turn about the item's up axis, so a knight's head points the other way in the left hand than in the right. The plane rules allow it because the colliders read the knight as even front to back (asymmetry under 0.06). That is the price of 0.02 less forearm depth; the shots do not settle how it looks.

The Glider's lost hold is not the line's doing: with no line it was still lost in 5 of 6 runs. The give, or the pass to the left hand, lifts the body: the hip rises 0.4-0.5 m within 0.3 s. At the give that is before the held item starts passing the body (0.5 s after the attach). Once the holder is off the ground the game's own glide force takes over (`Glider.FixedUpdate`, Glider.cs:57-71), and the body ends 0.6-2.9 m away. The runs split by rig scale, which the trace lines print as `rig x0.91` or `rig x1.03` and which differed from run to run. At x0.91 the right hold was read and the left was lost at the pass (3 of 4 runs without the trial below). At x1.03 the hold was lost at the give, before any reading, in 3 of 4 runs. The one run before the grip rules merged (sweep-6, x0.91) held it in both hands with the same jolt at the give (109.8), so whether the merge made this worse or the hold was always this fragile is open.

Hand changes are fragile for a second reason. The weld to the new hand is made when the 0.25 s ease ends, wherever the item has got to, and it puts the hand body on the item. With the item still on its way the hand is thrown off its arm: a half-turned (`CentreZ`) hold left the hand 0.8 m off its controller three times in three runs, of about 60 such holds. A trial that held the weld back until the hand was within 0.15 m and 25 degrees of its grip landed all 22 holds of a filtered run, the Glider's left one included, but in the full run 25 holds took longer than 0.5 s to land with it (none do without it), so it was dropped. Both problems are on #230.

The AntiZooka's `slide 0.890 m` is real: its fist sits at z -1.119 in the item frame against 0.068 before the slide, at the tube's rear end. That is the first point where the fist is on the tube and the forearm is clear.

## Deferred

- RitualDagger's hilt grip: which end is the hilt was not measured, and the shot shows the fist at a guard. Only the `rightHandOnly` second-grip change landed.
- AntiZooka tube grip: an `Aimed` item takes the two-hand join, but it only turns about the main hand and its support hand is drawn where it closed, not snapped to a grip (`AvatarPoseDriver.JoinTwoHand`), so a point on the tube would move only the cue. Built since as the fore-grip line, which moves only the cue and the reach (see "Second-grip line").
- Rope spool opposite-rim carry: its second fist already reads 0.022, and the rim pose was not measured. Built since: the second grip is `Hand_R` mirrored across the disc's centre (`docs/research/extra-grips.md`, candidate 12).
- Antidote and Cure-All neck grips: the bottles read OK, and moving a bottle shifts its mouth and use geometry, which the #229 work owns. Built since as a `GripMove` (`docs/research/extra-grips.md`, candidate 1); the mouth point stays the top of the drawn bounds.
- Glider: collider overhang, and it has its own glide pose.
- Props that wrap the forearm (Mushroom Normie and AncientIdol, which are collider overhang; PortableStovetopItem, RescueHook and EggTurkey, which are big props): a generic clearance turn would fight their use geometry and vr.245's facing check.
- Compass and Pirate Compass: by design (#199).
- A second-grip line above the main hand (a parasol's shaft toward the canopy): it would flip the two-hand axis. Built since: on the parasols the second hand closes on the shaft at least `TwoHandPose.LineMainClear` (0.10 m) from the main fist on the hand's own side, above it too (Core `GripAlong.SecondOnStick`, `docs/research/extra-grips.md`).

## Assumptions and what was not measured

- Avatar defaults: `WristOffsetBack` 0.07, no side or up offset, no hand pitch, yaw or roll tweak, `HandScale` 1. The hand bone's frame is from the scout's bind pose, as `HandRig` takes it.
- Convex mesh colliders are scipy hulls of the collider mesh. PhysX cooks at most 255 faces, so a hull can differ by millimetres.
- Skinned items (Frog, Scorpion, Mandrake, EarlyWorm, the candle and the books' covers) are measured in their prefab pose.
- The left hold's shifts were recomputed offline from the same `Palm` and gap rules, before the runtime moved to the fist. `item-left-holds.md` found the runtime probes within 2 cm of the meshes.
- The forearm is a straight line back from `Hand_R` along the bone's -f, 0.211 m long (`Elbow_R` to `Hand_R` in the prefab). The real elbow comes from the arm IK, which can bend the wrist off that line, so this clause is the roughest and its count an upper bound. The drawn forearm's radius is 0.101 m (right) and 0.100 (left), p90 0.106: the median distance of `MainMesh` bind-pose vertices weighted over 0.5 to `Elbow_R`/`Elbow_L` from the elbow-to-wrist line, between 20% and 80% along it. It tapers from 0.103 to 0.096 toward the wrist. The ragdoll's `Elbow_R` capsule is 0.100.
- `skin_gap` uses the game's preview hand, which is smaller than the scout's (0.148 against 0.205 m long from the wrist).
- Not covered: PeakXR's hold profiles (`ItemHoldTable`, `HoldProfile`: handedness and grip presets, which drive finger curl and whether a second hand is accepted); finger curl against the surface; the second hand's rotation in a two-hand hold, which comes from the hand rather than `Hand_L`; the passport and guidebook presentation; the glider's flight pose; the physics weld's lag (vr.352).
