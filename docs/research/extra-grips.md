# Extra grip points

Every item in PEAK's `ItemDatabase` has two grip transforms, `Hand_R` and `Hand_L`, except Skull, which has none. This note covers the Skull, the ritual dagger's right-hand-only flag, and for all 194 items the grips the game did not author that a VR player would reach for. Every proposed grip is judged for both hands, because item use has to be the same in either hand ("Left hand" below). It builds on `hold-points.md` (where the hands sit today) and `item-grab-shapes.md` (shapes and sizes).

How it was measured:

- Game 3.1.0, read-only: the decompile, and `resources.assets`, `globalgamemanagers` and the player scene files read with UnityPy. Nothing here ran in the game.
- New in this pass is a width profile of every item's drawn mesh: ten slices along its longest axis, each with its two cross widths. The profile's bounds match `item-grab-shapes.csv` within 1 cm on 191 of 194 items. Backpack and Fannypack differ because this pass counted their worn mesh, and Guidebook is skinned.
- Distances are metres in the item root's frame at game size. The local player's item is drawn at 0.75 about its grip (lights, books, parasols, the glider and binoculars keep game size), so "as drawn" is 0.75 of the game figure unless noted.
- "Along" a long item is measured from its low end.
- The profiles use mesh vertices only. A wide face with no vertex inside a slice makes that slice read too narrow, so a narrow reading in a single slice is a lower bound. Runs of narrow slices and end slices are safe.
- Part names (neck, bail, knot, hilt, waist) are read from the widths. No render was looked at.

## Summary

Kinds: `second` is a point or line for the free hand, `move` moves the one main grip, `alt` adds a second main grip the player chooses, `mode` is a new hold or gesture, `check` is a look in the game first. "What an extra grip costs" below explains them. Rows are numbered for reference. Kinds are as built: rows 5 and 10 were proposed as `alt` and became `move`, since the new grip replaces the old one. The last column is each candidate's status.

| # | Item or family | Current points | Proposed extra | Kind | Priority | Left hand | Status |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 1 | Cure-All, Antidote | `Hand_R` beside the base, 0.43 m and 0.35 m as drawn from the opening; `Hand_L` across the body | A neck grip as the main grip | move | high | Same: the point is on the mirror plane | Built |
| 2 | AntiZooka, RescueHook, RescueHook_Infinite (need both hands) | `Hand_L` beside `Hand_R` at the stock, 0.28 to 0.35 m away, much of it sideways | A fore-grip line along the barrel, ahead of the main hand | second | high | Same. The AntiZooka's tube is 0.03 m off the plane, so walk the line per hand | Built |
| 3 | RitualDagger | `Hand_R` is animated by the item: on the hilt at rest, at the pommel for the stab. `Hand_L` is 0.52 m off the mesh and not offered | Nothing for the main hand if the idle pose shows in VR, which needs one look in the game. Optionally the pommel for a second hand | check, second | low | The mirrored hold is a separate fix. Its fit must follow the animated grip | Follow-up, #221 |
| 4 | Glizzy, Glizzy_CattailVariant, Marshmallow | Both hands on the lower stick; the food is 0.38 to 0.65 m as drawn from the fist | A choke-up grip just below the food, for eating | alt | medium | Half turn, not a mirror. Give the point along the stick | Built |
| 5 | Lantern_Faerie | `Hand_R` beside the body; `Hand_L` on the bail | The bail as the main grip, as on the Lantern | move | medium | Same, if the grip is the bail's centre | Built |
| 6 | RopeShooter, RopeShooterAnti, ChainShooter, HealingDart Variant | `Hand_L` 0.20 to 0.22 m from `Hand_R`, beside it and at most 0.04 m ahead of the fist | The same fore-grip line as 2 | second | medium | Same | Built |
| 7 | Balloon, BalloonBunch | Both hands beside the lower body | A pinch on the knot at the bottom | move | medium | Same | Built |
| 8 | Sticks and poles: flag, parasols, torch, firewood | Main grip fixed at `Hand_R`; the second hand has a line | A hand change keeps the point where the new hand closed | alt | medium | The hand change is the swap itself. Flag and firewood are half turns | Built |
| 9 | Parasol, Parasol_Roots Variant | Second-grip line below the main hand only | The shaft above the main hand | second | low | Walk the line per hand: the shaft leaves the mirror plane | Built |
| 10 | The round pawns (C_Pawn B, C_Pawn W, C_Pawn_m Variant) | Both hands beside the waist, with the close-in shift | The neck under the head | move | low | Same | Built |
| 11 | Guidebook, BookOfBones, GuidebookPageScroll Variant | Both hands at the lower corners (the open-book hold) | A closed carry by the spine; a two-hand unroll for the scroll | mode | low | Open hold: same. A spine grip is one-sided | Built for the two books as an edge or tray hold; no spine carry, scroll unroll or single-page grip, #221 |
| 12 | RopeSpool, Anti-Rope Spool | Rim grip; `Hand_L` on the other face | The opposite rim, for a two-hand carry | second | low | Same (shift 0.017) | Built |
| 13 | Backpack, Fannypack, Jetpack, Rocketpack | Both hands on the sides | A strap or top-handle carry | alt | low | Same | Built in the backpack-in-hand feature (`feat/backpack-panel`), #257 |
| 14 | Cursed Skull | Both hands on the cheeks | One palm under the jaw | alt | low | Same | Built |
| 15 | Big carries: ScoutCannonItem, PortableStovetopItem, AncientIdol, Beehive, Item_Coconut, CactusBall, EggTurkey, BingBong, Airplane Food, FirstAidKit, Shell Big | `Hand_L` on the far side, 0.40 to 0.93 m from `Hand_R` | None: the two points are a two-hand carry | | none | Mostly mirrors. CactusBall, AncientIdol, BingBong and Shell Big have shifts | |
| 16 | Food held in the fingertips | Palm holds | None: no food is under 0.29 m as drawn | | none | Mirrors, with the exceptions under "Left hand" | |
| 17 | Balls and stones in either hand | Mirrored left hold | None: works today | | none | Mirrors. Stone has a 0.043 shift | |

Everything not named above keeps its two points.

## Skull

`Skull` (item ID 163, UI name "Skull") is the Cursed Skull (ID 25) with the curse taken out. It has the same mesh, collider, bounds, icon and carry weight 2. Its components are only the ones every item has: `Item`, `PhotonView`, `ItemParticles`, `ItemPhysicsSyncer`, `ItemOptimizer`, `PhotonCleanupHelper`, `ItemImpactSFX`. Against the Cursed Skull it lacks `LootData`, `CursedSkullVFX`, `ItemUseFeedback`, `Action_ApplyMassAffliction`, `Action_Die`, `ItemCooking`, the `Animator`, the smoke particles and both grip children. Its `Eyes` child (the two glowing cubes) is inactive and `hasMainInteract` is off, so it has no use at all. It reads as a plain or spent skull that was started and never finished.

Where it appears in the game: nowhere that was found.

- It has no `LootData`, and `LootData.PopulateLootData` (LootData.cs:258-275) only adds items that have one. No spawn pool, luggage or bush can roll it.
- The decompile has no string "Skull" outside the `CursedSkullVFX` class name, so no code spawns it by name.
- No object in `resources.assets`, the five player scenes or the `sharedassets` files points at the prefab, other than the `ItemDatabase` list.
- Not scanned: the 14 GB of level bundles in `StreamingAssets/maps`. A hand-placed spawner there would carry its own copy of the prefab.

Can a player hold one: only by spawning it. `0_items/skull` is a loadable resource (it is in the `ResourceManager` container), so the console's `Item.Add` (ConsoleCommands.cs:71, ItemDatabase.cs:55-75), an item-spawner mod or PeakXR's own item give can create it, and `canPocket` and `canDrop` are on.

What happens then, deduced from the decompile and not tried:

- `CharacterItems.Equip` moves the item to the hold position, which needs no grips. A few physics steps later `AttachItem` (CharacterItems.cs:641-651) reads `item.transform.Find("Hand_R").position`. `Find` returns null, the coroutine throws, and no hand is welded to the skull.
- `CharacterAnimations.ConfigureIK` (CharacterAnimations.cs:390-401) reads both grips whenever the character has a current item. `CharacterRagdoll.FixedUpdate` calls it every physics step (CharacterRagdoll.cs:170), before `SaveAnimationData`, `ResetRotation` and `ResetTransform`. So while the Skull is in the hand, each step throws at that call and the rest of the step never runs: the holder's ragdoll stops taking its animation targets, and the log gets one exception per step. Other clients run the same code for that character.
- PeakXR finds no grips at bind. `GripLocal` falls back to the item's origin and `GripRotLocal` to identity (ItemHoldInfo.cs:195-211), so the VR hold would put the skull's centre on the hand bone. `HasSecondGrip` is false and the fit is skipped. No PeakXR patch on `ConfigureIK` or `AttachItem` was found, so the game's exceptions would still come. vr.504 skips the item with "no Hand_R or Hand_L: the game authors no hold".

So "the skull has none" means the game never expects it in a hand. If it should ever be safe to spawn, the cheap fix is to give it the Cursed Skull's two grip positions at bind and guard the two game calls. Nothing in normal play needs that.

## RitualDagger

### What the flag does

`Item.rightHandOnly` (Item.cs:115) is set on RitualDagger and on no other of the 194 items. The game reads it in two places:

- `AttachItem` welds the right hand body to the item and skips the left weld (CharacterItems.cs:648-651).
- `HandleIK` sets the left arm's IK weight to 0 (CharacterAnimations.cs:353).

The left arm then follows the body's own animation. So the flag keeps the left hand off the item. It says nothing about which hand holds it: the flat game holds every item in the right hand.

### What the item does

- Prompts: no main interact. The secondary is `ACTION_SACRIFICE`, and its prompt is hidden (`hideSecondInteract`). `canUseOnFriend` is on with `overrideFeedAngle` 100 to 180 degrees, so it only works from behind the friend.
- Components: `Action_SacrificeFriend` (on cast finished), `RitualDaggerFeedBehavior` (on the prefab `bonusStamina` 1.0 and `infiniteStaminaTime` 0; the class defaults are 0.5 and 10), `Action_PlayItemAnimation` (on secondary pressed and cancelled, toggling the bool `Active` by RPC), and `LootData` at rarity 4 with `banInSolo`.
- The use: holding secondary on a friend runs the cast. `FinishCastSecondary` (Item.cs:1034-1058) then feeds the dagger to the friend. `Action_SacrificeFriend` calls `DieToRitualDagger` (CharacterAfflictions.cs:1365-1379), which petrifies the friend at once or sends them to a checkpoint and leaves a statue. `RPC_RitualDaggerBuff` clears every status and adds the extra stamina for every other living player, and the dagger is consumed.

### Its animation

The dagger has its own `Animator`, enabled on the prefab, with one bool, `Active`. Its four states:

| State | Clip | Entered |
| --- | --- | --- |
| `New State` (the default) | `RitualDaggerIdle`, one constant pose | At start |
| `RitualDaggerReady` | `RitualDagger` (0.5 s) at three times speed | When `Active` goes true |
| `RitualDaggerAttack` | `RitualDaggerAttack` (0.75 s) | By itself when Ready ends |
| `RitualDaggerIdle` | `RitualDagger` backwards at three times speed, ending in the idle pose | When `Active` goes false |

The clips animate three things:

- the `Hand_R` grip's local position and rotation;
- the `StoneDagger` mesh's position and rotation;
- the item's own `defaultPos` (x, y, z) and `defaultForward` (x, y), which is where the flat game holds the item before the camera.

At rest the idle pose holds the dagger at `defaultPos` (0.3, -0.5, 0.7): low and to the right, where 105 of the 194 items sit at (0, 0, 1). Ready raises it to (0.5, 0.5, 0.7) while the mesh turns end over end. Attack then takes `defaultPos.z` from 0.7 back to -1.4 and out to 4.0, and `y` up to 2.24 and back: a wind-up and a thrust.

So the game already has two grips on the dagger, and the pose stored in the prefab is a third that an enabled Animator overrides from its first update. The mesh is 1.44 m long: pommel 0 to 0.14 m, grip 0.14 to 0.43, guard 0.43 to 0.58, blade from there to the tip.

| Pose | When | `Hand_R` from the pommel | Off the axis | Blade |
| --- | --- | --- | --- | --- |
| Idle clip | At rest, from the default state | 0.39 m, on the grip | 0.16 (fist 0.13, at the grip's surface) | 12 degrees off the tube, tip on the index side |
| Ready and Attack clips | During the use | 0.14 m, at the pommel | 0.12 (fist 0.10) | Reversed: tip on the little-finger side, 61 degrees off the tube |
| Stored in the prefab | Only while the Animator has not run | 0.57 m, at the guard | 0.14 (fist 0.20) | Along the fist's tube, tip on the index side |

`hold-points.md` measured the stored pose, which is why it reads the dagger as floating 0.195 m beside its blade and asks for a hilt grip. The game's idle pose is that hilt grip. vr.504's shot of the dagger shows "the fist at a crossguard with the blade up" (#221), which fits the idle pose, with the hand on the grip just under the guard.

### Why the developers likely set the flag

This is inference from the data above:

- The stab is authored on the item by moving one grip and the hold position. `Hand_L` has no curve in any clip and sits where the prefab stored it, 0.52 m off the mesh. A welded left hand would be dragged through the raise and the thrust, and a left arm on IK would reach for a point in empty air.
- The dagger is carried low at the right hip with its prompt hidden. It is meant as a concealed one-hand weapon.

### What PeakXR does today

- Profile: `ItemHoldTable.Infer` returns `OptionalTwoHand` with the pole grip, because the dagger is Elongated (longest side 0.9 m or more, ItemHold.cs:149-150) and that test comes before `RightHandOnly` (:161).
- `HasSecondGrip` is false for a `rightHandOnly` item (ItemHoldInfo.cs:68). The dagger shows no second-grip ring, has no snap point and gets no second-grip line. Its first bind logs `[avatar] grip RitualDagger: rightHandOnly, Hand_L is not a grip`.
- A free hand that closes within 0.2 m of the dagger's surface still joins it when nothing else is at the hand, because the profile is not `OneHand`. The dagger then sits between the two hands like any two-hand item. This is the "hilt versus blade" case today: the second hand can take the blade, with no cue.
- The left hand can be the main hand after a hand change, with the mirrored hold. Vanilla peers always see the dagger in the right hand. The mod is to override the flag with a mirrored left hold, so the dagger works like every other item in either hand; that fix is separate from this note (see "Left hand").
- Use: the trigger is refused (the item has no primary), and on a friend it only starts on a squeeze (#222).
- `GripLocal` reads `Hand_R.localPosition` live, so the VR hold should follow the animator: the hilt at rest and the reversed pommel grip during a use. Not checked in the game.

## What an extra grip costs

Today the main hand holds an item at one point: the game's `Hand_R`, plus a measured close-in shift on nine items, mirrored for the left hand (`LeftHold`). The free hand joins at `Hand_L`, or along a line on sticks and poles, or anywhere on the item's collider surface within 0.2 m when nothing else is at the hand. A joined item sits between the two hands (`TwoHandPose`). A launcher turns about the main hand instead (Core `AimMath.LauncherAim`): it lies along the line from the main hand to the support hand only while the support hand is ahead of the main fist, and otherwise points where the main hand points.

| Kind | What changes | Cost | Peers |
| --- | --- | --- | --- |
| `second`: a point or line for the free hand | `ItemHoldInfo.SecondLine` and the conditions on it; the ring of #252 follows the line | Data and a small change to those conditions. No new pose code | Vanilla peers see the game's hold. A modded peer derives the same point from the hand poses. No packet change |
| `move`: the one main grip moves | A per-item grip, like `GripFit.CloseInItems` but with its own position and sometimes rotation. The left mirror, the 0.75 shrink pivot, the front turn and the forearm guard all follow the grip, so each needs a vr.504 pass | Data plus a short rule. No new pose code | As above. No packet change |
| `alt`: a second main grip the player chooses | The choice is made by where the hand closes: at pickup, or at a hand change. The hold keeps that choice until the item leaves the hand | New hold state and pose code | A modded peer cannot derive the choice. `PoseFlags` has two hold bits (`ItemInLeftHand`, `TwoHandHold`, PoseCodec.cs:24-27), so this needs one more flag or a byte: a contract change |
| `mode`: a new hold or gesture | Per case | New code | Per case |

No candidate changes what vanilla peers see: held items are not network-synced and the `Hand_R` and `Hand_L` transforms are never moved.

## Candidates

### 1. Neck grip on the Cure-All and the Antidote (high)

| | |
| --- | --- |
| Covers | Cure-All, Antidote |
| Where | Antidote: the neck is the top 0.19 m (y 0.28 to 0.46), 0.13 to 0.15 wide, on the axis x 0, z 0.24. Fist at y 0.37. Cure-All: only the top 0.06 m is a 0.12 wide stopper (y 0.22 to 0.28); below it one slice reads 0.29 by 0.11 (y 0.16 to 0.22), on the axis x 0, z 0.18. Fist at y 0.19 |
| Today | Cure-All's `Hand_R` is at y -0.29, beside the base and 0.57 m below the opening (0.43 as drawn). Antidote's is 0.46 m below (0.35 as drawn). The other drinks are closer: FortifiedMilk 0.30 as drawn, Sports Drink 0.21, Energy Drink 0.17 |
| Gives | Reaching the mouth. A drink is used by bringing its opening to the mouth, and with the hand 0.35 to 0.43 m down the bottle that takes a nearly straight arm and a large wrist turn. From the neck the opening is 0.07 m from the fist |
| Conflicts | The mouth point is the middle of the top of the drawn bounds, fixed in the item frame, so the use zone does not move and drinks have no hand rule. The Antidote has a front (its label): the front turn pivots on the fist, and a fist on the axis makes that a spin about the bottle. The body then hangs on the little-finger side, clear of the forearm, but the guard has to confirm it. The left mirror is clean because the point is on x 0 |
| Cost | Data plus a short rule (`move`). The grip needs a rotation too if the bottle should hang from the fist. What the Cure-All's 0.29 by 0.11 slice is (a flat neck, two lugs or a missing vertex ring) has to be seen in a render first |
| Both hands | The same. Both bottles mirror across x = 0 with no shift (unevenness 0.003 and 0.033 m), and a fist on the axis reflects onto itself. The grip's rotation is mirrored like any other |
| Priority | High. The user asked for the Cure-All, and these two have the hand farthest from the opening of all five drinks |
| Status | Removed (#221). Measured in game and on the drawn meshes (UnityPy, the guard's straight forearm: 9 samples over 0.211 m, radius 0.10 m, bone 0.07 m back from the fist, at the drawn scale), the right forearm's depth at the moved grip, drawn mesh / collider hull, untilted: Antidote 0.062 / 0.075 m and Cure-All 0.047 / 0.074 m, against a guard limit of 0.010 m (the game's own holds read -0.013 and -0.025). The best tilt that keeps the opening up reaches 0.056 on the Antidote and does not lower the Cure-All's mesh depth: a 0.10 m forearm at the neck lies on the bottle's shoulder. Both keep the game's grip |

### 2. Fore-grip line on the launchers that need both hands (high)

| | |
| --- | --- |
| Covers | AntiZooka, RescueHook, RescueHook_Infinite. PeakXR marks them `TwoHanded`: with `Interaction.RequireTwoHands` on they fire only with the second hand on them |
| Where | A line along the barrel (the item's +z), from about 0.25 m ahead of the main fist. RescueHook: z 0.14 to 0.40, on the shaft that narrows from 0.39 to about 0.20 wide (one slice), which is 0.24 to 0.50 m ahead of the fist. AntiZooka: the tube runs z -1.31 to 1.15 and is 0.27 to 0.57 wide; the line starts 0.25 m ahead of wherever the barrel slide leaves the fist and runs as far as an arm reaches |
| Today | The game's grips sit side by side at the stock. RescueHook's `Hand_L` is 0.03 m ahead of the fist and 0.28 m from `Hand_R`, mostly sideways. On the AntiZooka the barrel slide moves the main fist to the tube's rear end (z -1.12, `hold-points.md`), while `Hand_L` stays at z 0.25: by these numbers about 1.0 m ahead as drawn, past a comfortable reach. This needs an in-game check |
| Gives | Two-hand control. The barrel lies along the line between the hands, so a support hand 0.1 m from the main one makes the aim twitchy and one a forearm's length ahead makes it steady. A free hand can already close anywhere on the barrel through the surface join. What is missing is the ring and the snap point there: both sit at `Hand_L`, which teaches the short grip |
| Conflicts | `AlongAim` and the barrel slide stay as they are: `AimMath.LauncherAim` reads where the support hand is, not which grip point it holds, and follows it only while it is ahead of the main fist. `WalkLine` skips `Aimed` items today (ItemHoldInfo.cs:452-456), and that condition is the one to change. The line must stay behind the muzzle (`HandAim` puts the AntiZooka's ray origin at z 0.46 and the RescueHook's fire point at z 0.43) so the hand is not drawn in front of the shot |
| Cost | Data and that one condition (`second`). The ring of #252 would then sit on the barrel where the hand will close |
| Both hands | Works with either hand as the main one: launchers never take the half turn, every muzzle is on x = 0, and `AimMath.LauncherAim` is symmetric. The AntiZooka's tube is centred 0.03 m off the plane (unevenness 0.060, particles 0.06 off), so a mirrored line would sit 0.06 m off the tube: walk the line from the colliders for each hand. The RescueHook is uneven by 0.11 m with no shift, and its shaft is on the plane |
| Priority | High. These items do not fire without the second hand, and the only hint for it points beside the stock, or on the AntiZooka possibly out of reach |
| Status | Built: a `ForeGrip` line per holding hand, measured from the colliders at that hand's fist and clipped behind the muzzle after the live barrel slide. It moves the ring, the second-grip reach and the needs-two-hands mark, and left the aim as it was. Since then the support hand steers only while it is ahead of the main fist (`AimMath.LauncherAim`) |

### 3. RitualDagger: check the hilt grip, maybe a pommel point (low)

| | |
| --- | --- |
| Covers | RitualDagger |
| Where | The grip is 0.14 to 0.43 m from the pommel. The idle clip puts `Hand_R` at (0.15, 0.227, -0.037), 0.39 m from the pommel, and moves the mesh to match |
| Today | If the item's Animator runs on the held dagger in VR, the hand is already on the hilt and nothing is needed for the main hand. The stored pose (hand at the guard, fist 0.20 off the axis) would show only if something stops the Animator before its first update |
| Check | One filtered vr.504 run on RitualDagger: its `game Hand_R` field should read (0.15, 0.227, -0.037) and not the stored (0.102, 0.227, -0.057). If it reads the stored value, take the idle clip's grip and mesh pose at bind (`move`, data only) |
| Second hand | A two-hand overhead plunge is the gesture a player would try. The pommel end of the hilt is free in the idle pose and could be offered as a second point (`second`). It argues with the game's flag. The blade should stay without a cue |
| Both hands | The mod will override the flag with a mirrored left hold (the hand-agnostic fix owns that). Three things for it. The grip fit is cached per item id and drawn scale (ItemHoldInfo.cs:273), while this grip moves 0.25 m along the hilt between rest and stab, so shifts fitted in one pose are wrong in the other. In the idle pose the blade leans out of the x = 0 plane (axis -0.15, 0.95, -0.28), so a plain mirror puts the left hand on a different side of the hilt; the offline fit already wanted a 0.025 shift on the stored pose. `Hand_L` (0.52 m off the mesh) must stay unused in the left hold too. A pommel point should be given on the mesh, which the animator moves, and then it serves either hand |
| Conflicts | No use zone: the dagger has no self-use. Its front kind is `fixed`, so no front turn, and it is not `Aimed`. During a use the animator moves `Hand_R` to the pommel and reverses the blade, and the VR hold should follow that |
| Priority | Low, after the check. Problem 3 in `hold-points.md` is probably an artefact of the stored pose |
| Status | Follow-up, #221: the check and the pommel point, once the hand-agnostic work is on master |

### 4. Choke-up grip on the skewers (medium)

| | |
| --- | --- |
| Covers | Glizzy, Glizzy_CattailVariant, Marshmallow |
| Where | On the stick just below the food. Glizzy: the sausage is the top 0.32 m of 1.07; grip at about 0.60 m along. Cattail: food from about 0.90 m of 1.52; grip at about 0.75. Marshmallow: food from 0.60 m of 1.01; grip at about 0.50 |
| Today | Both grips are on the lower stick (0.29 to 0.36 m along). The food's middle is 0.47 m as drawn from the fist on the Glizzy, 0.65 on the Cattail and 0.38 on the Marshmallow |
| Gives | Natural eating. Eating needs the hand within 0.48 m of the eyes (`HeadUseReach.FoodEnter`, #229), so the Cattail cannot be eaten with its food end at the lips and the Glizzy is at the limit. The long hold stays right for roasting over a campfire |
| Conflicts | The mouth zone uses the item's drawn box, which does not move. Both grips are on the stick's axis, so the left mirror and the forearm are as today |
| Cost | New hold state (`alt`), with the packet question. It is the same mechanism as candidate 8, on a shorter line |
| Both hands | The left hold of all three is a half turn about the item's up axis (`CentreZ`), because the stick lies diagonally in the item's xy plane (unevenness 0.47 to 0.84 m); the Cattail also has a 0.051 shift. So the left hand is not a mirror of the right today, by design. A choke-up point given as a distance along the stick and passed through the same left-hold map works in both hands, with the food past the fist in each |
| Priority | Medium |
| Status | Built, on a named line (#221): the convex hulls cover stick, twig and food, so the fist's gap followed the hull and the walk's seeds missed the stick. The line is the stick measured on the drawn mesh, from its low end (-0.076, -0.200, 0.009) along (0.379, 0.925, 0.027) to the food's lowest vertex: 0.746 m (Glizzy), 0.672 (Marshmallow), 0.877 (Cattail), less a 0.04 m fist half-width at each end. Only the forearm guard trims it. Offline at the drawn 0.75: Glizzy R -0.26 to +0.06, L -0.26 to 0 (the forearm stops the slide up); Marshmallow R -0.24 to +0.30, L -0.24 to +0.16; Cattail R -0.30 to +0.48, L -0.32 to +0.46. The twig at 0.35 to 0.48 m along lies inside every segment. Re-measured on the drawn-surface table (#261): the lines stay named, since Glizzy and Marshmallow have no entry and a seeded walk on Glizzy_CattailVariant's entry finds a line 20 degrees off the stick, spanning 0.18 m of its 0.80 m (item-left-holds.md) |

### 5. Bail carry on the Lantern_Faerie (medium)

| | |
| --- | --- |
| Covers | Lantern_Faerie |
| Where | The bail is the top 0.21 m (y 0.30 to 0.51), 0.22 wide and 0.04 to 0.14 deep. `Hand_L` is already on it at (-0.106, 0.488, -0.079), fist 0.023 off |
| Today | `Hand_R` is at (0.200, 0, -0.170), beside the 0.47 wide body. The Lantern is the other way round: `Hand_R` at the top of its bail, `Hand_L` at the body |
| Gives | Comfort. A lantern hangs from one hand at the side. Held by the body it sits in front of the chest with the hand next to the glass |
| Conflicts | Lights keep game size and have a `fixed` front, so no shrink pivot or front turn moves. The strike-to-light gesture and the light's position follow the item. The body would hang below the fist, clear of the forearm |
| Cost | `alt` if both carries stay, `move` if the bail replaces the body grip. The `move` is data only: use `Hand_L` as the main grip and `Hand_R` as the second |
| Both hands | The lantern is even across x = 0 (0.001) with no shift. `Hand_L` is authored for a left hand at x -0.106, off the bail's middle. A main grip at the bail's centre (0, 0.50, 0) is the same in both hands. Reusing `Hand_L` as written needs its position and rotation mirrored for the right hand |
| Priority | Medium |
| Status | Built as a `move`: the bail replaces the body grip, with the fist at the bail's centre (0, 0.50, 0) and the body hanging below. The second grip is `Hand_R` mirrored across x = 0, on the body |

### 6. Fore-grip line on the other launchers (medium)

| | |
| --- | --- |
| Covers | RopeShooter, RopeShooterAnti, ChainShooter, HealingDart Variant |
| Where | RopeShooter: under the narrow barrel, z 0.10 to 0.37 (0.20 by 0.16), 0.12 to 0.40 m ahead of the fist and behind the 0.38 wide drum. ChainShooter: z 0.40 to 0.70, 0.18 to 0.48 ahead. Blowgun: anywhere on its 0.12 wide tube from z 0.05 to 0.60 |
| Today | `Hand_L` is 0.04 m ahead of the fist on the RopeShooter and level with `Hand_R` on the other two (spacing 0.20 to 0.22, sideways) |
| Gives | A steadier two-hand aim. These fire with one hand, so the second is optional |
| Conflicts | As candidate 2. The blowgun would sit more naturally at the mouth, and that would be a mouth gesture, which this note does not cover |
| Cost | The same change as candidate 2 |
| Both hands | The same. All four are even across x = 0 (0.000 to 0.018) with no shift |
| Priority | Medium |
| Status | Built: the same `ForeGrip` line as candidate 2. The RopeShooterAnti has no recorded muzzle, so its line runs to the drawn box front |

### 7. Knot pinch on the balloons (medium)

| | |
| --- | --- |
| Covers | Balloon, BalloonBunch |
| Where | The knot is the bottom 0.05 to 0.07 m, 0.09 wide, on the axis: Balloon at (0, -0.40, 0), BalloonBunch at (0, -0.30, 0.04) |
| Today | Both hands are beside the lower body: Balloon's `Hand_R` at (0.236, -0.196, -0.195) |
| Gives | Natural use. A balloon is held by its neck and floats above the hand, and its use is at the mouth: with the knot in the fingers the hand is at the mouth when the balloon is |
| Conflicts | The balloon's use measures the item's box and needs the hand within 0.48 m of the eyes. A knot grip puts the hand at the mouth and the 0.5 m body above it, so both rules pass more easily, but vr.504's use-at-rest check (#228) must be rerun because the box then reaches the face from a higher rest. The knot is on the axis, so the left mirror is clean |
| Cost | Data plus a short rule (`move`), with a rotation so the balloon stands above the fist |
| Both hands | The same. Both are even across x = 0 (0.011 and 0.002) and the knot is on the axis |
| Priority | Medium |
| Status | The Balloon's knot is removed (#221): mesh / collider 0.034 / 0.064 m against a limit of 0.026 m, and its best tilt reaches 0.034 / 0.063. The BalloonBunch's knot is kept: untilted 0.073 / 0.090 m, at a 20-degree tilt 0.042 / 0.063 m against a limit of 0.058 m. |

### 8. A hand change keeps the point where the new hand closed (medium)

| | |
| --- | --- |
| Covers | Flag_Plantable_Checkpoint, Parasol, Parasol_Roots Variant, Torch, FireWood; candidate 4's skewers |
| Where | Along the existing second-grip line. The flag's pole is the lower 0.67 m of 1.35 with the cloth above it; `Hand_R` is 0.55 m along and `Hand_L` 0.10. The torch's handle is its lower 0.39 m of 0.65 |
| Today | The free hand can close anywhere on the line. When the first hand lets go, the item snaps to the mirrored `Hand_R` point in the new hand |
| Gives | "A pole grip anywhere along it" for the main hand too: sliding down a flag pole to plant it, or up a torch to hold the flame away |
| Conflicts | The main grip is the pivot for the shrink, the left mirror and the forearm guard, so each point on the line needs the guard's check. The flare is out: its free hand pulls the cap (`CapPull`). The piton is out: its free hand hammers |
| Cost | New hold state (`alt`) with an offset along the line, and the packet question |
| Both hands | This candidate is the swap between hands, so it has to be right in both. The flag and the firewood take the half turn in the left hand (the flag with a 0.142 shift), the parasols are uneven by 0.19 m, and the torch's second grip has a 0.036 shift. The kept point must be stored along the stick and mapped through each hand's own hold. Hand changes onto half-turned holds are where the hand has ended 0.8 m off its controller (#230), so this needs that fixed first |
| Priority | Medium. It is one mechanism for candidates 4 and 8 |
| Status | Built |

### 9. Parasol shaft above the main hand (low)

Both parasols have a second-grip line only below the main hand (`Hand_L` is 0.22 m along, `Hand_R` 0.44 m, on a 1.86 m parasol). A hand on the shaft toward the canopy would steady an open parasol. `hold-points.md` deferred it because a second grip above the main one flips the two-hand axis, and the parasol runner already uses the free hand on a held parasol. Cost: `second` plus a sign rule in `TwoHandPose`. Both hands: the shaft runs along (0.108, 0.951, -0.29) and leaves the x = 0 plane, so a line mirrored for the left hand would drift off it; walk it from the colliders per hand. Low.

Status: built. The main fist slides on a named line, the handle only (#221): the walk from the colliders rode the folded canopy's side in the left hand, and refused the right hand's slide down on a canopy-rim artifact. The line runs along the shaft's axis (0.061, 0.955, -0.292), collar centre to tip cap, from the handle's lower vertex ring 0.184 m below the collar (where the hook bends off) to the folded canopy's lowest vertex 0.09 m above it. Offline, both hands slide 0.20 m down and none up, since the default grip sits right under the canopy. The Origin mirror does not map the shaft onto itself: it turns it 7 degrees and moves the segment's ends 0.004 and 0.034 m off it, so the left fist slides along the shaft itself. The second hand's stick above the main fist is still walked from the colliders along that axis, and the offline model (with an estimated left fist) leaves room above the default main fist in both hands: an in-game check. The line stays named on the drawn-surface table (#261): neither parasol has an entry, since the canopy parts miss the fit's underfill gate.

### 10. Neck grip on the chess pieces (low)

The three round pawns (C_Pawn B, C_Pawn W, C_Pawn_m Variant) narrow to 0.25 m (0.19 as drawn) at y -0.20 to -0.11, under the head, and the game's `Hand_R` is 0.33 m off the axis beside the waist. A fist round the neck is how a piece is picked up. The other pieces are figures 1.0 to 1.3 m tall. One slice just above the base reads narrow (0.27 by 0.18 to 0.32 by 0.28), and nothing reads as a neck a fist would take. The pieces are props for the board, and the round pawns already have the close-in shift. Both hands: the same, the pawn is round (unevenness 0.003). Cost: `alt`. Low.

Status: removed (#221). The neck grip read 0.081 m on the drawn mesh and 0.100 m on the collider (the forearm's whole radius) against a guard limit of 0.010 m, and the best tilt reaches 0.074 / 0.100: the forearm at the neck runs through the head or the base. The pawns keep the game's grip.

### 11. Books: closed carry and the scroll (low)

The Guidebook's and the BookOfBones' grips are 0.51 m apart at the two lower corners, so the two-hand open-book hold is what the game authored. PeakXR presents both above the holding hand (`ui.passport`), and page turns use the free hand, so a joined second hand has to let go to turn a page. A closed carry by the spine would be a new hold with its own presentation rule; books go to a slot when they are not read. The scroll (0.48 m long, 0.13 wide, both grips at one end) could unroll between two hands. Both are `mode`. Both hands: the open hold mirrors (Guidebook unevenness 0.020, BookOfBones 0.038), and in the left hand the page swipe goes to the right hand. A spine is on one side of the book, so a spine grip cannot mirror: the other hand would need the book turned half round, which shows its back cover. Low.

Status: built for the BookOfBones and the double-page Guidebook in another form (#221, `book-grips.md`). Each hand holds its own outer edge, read live from the cover bones, or the tray under the open centre at the bottom edge, which takes one hand at a time (Core `BookGrip`). The left hand takes the mirror of the right hand's edge, carried by the back cover beside the spine so it does not swing as the book opens (see the hand option under "Left hand"). The closed carry by the spine and the scroll's two-hand unroll were not built. Single pages and the scroll keep their corner grips: one sheet has no spread to open, an edge grip would put the hand across the text, and a sheet has no thickness for a tray to rest on. The Passport's open page is held by its edge, and since #286 the closed passport is carried by its outer edge too: a `GripMove` entry on the right edge's middle, mirrored onto the left edge, in a pinch, drawn smaller about the fist.

### 12. Opposite-rim carry on the rope spools (low)

`Hand_R` is on the rim and `Hand_L` on the other face, 0.34 m away, with the second fist 0.022 off. A point on the opposite rim would make a level two-hand carry. The free hand also pays out rope by pulling, so the two would compete. `hold-points.md` deferred it. Both hands: the same; the spool has a 0.017 shift on its main grip. Low.

Status: built. The second grip is `Hand_R` mirrored across the plane through the disc's centre, replacing the `Hand_L` face point; a hand that closes on the other face still joins through the surface. The main grip stays.

### 13. Packs by a strap (low)

Backpack, Fannypack, Jetpack and Rocketpack have grips on their sides (0.50 to 0.56 m apart). A pack is worn when picked up (Player.cs:118-124), and vr.504 could not put one in the hand. Where a strap or top handle is was not measured: the prefab carries the worn mesh as well. Both hands: the packs are even across x = 0 (0 to 0.027). Low until a pack is seen carried in the hand in VR.

Status: built in the backpack-in-hand feature (`feat/backpack-panel`), #257, which owns how a pack reaches the hand.

### 14. Cursed Skull under the jaw (low)

Its grips are on the two cheeks, 0.66 m apart, which suits the eye-to-eye use with both hands. A one-hand palm under the jaw is the pose people know. The front turn already swings the skull into the forearm (`hold-points.md`), and a grip under it would clear that. Both hands: the same, a point under the jaw is on the mirror plane (unevenness 0.018). Cost: `alt`. Low.

Status: removed (#221). The palm under the jaw read 0.094 m on both the drawn mesh and the collider against a limit of about 0.016 m. Within the palm's 20-degree limit the best tilt reaches 0.046 / 0.049 m, and only a 40-degree tilt (0.008 / 0.018), which turns the palm off the skull, would come near. The cheek hold stays the only one.

## Left hand

Item use has to be the same in either hand: every grip, authored or proposed, works in the left hand, mirrored unless its hand option says otherwise. That includes the RitualDagger, whose `rightHandOnly` flag the mod will override with a mirrored left hold.

A left hold is a true mirror when it is the right hold reflected across the item's own x = 0 plane, with no shift, on an item that is even across that plane. The left hand then meets the same shape the right one does. `LeftHold` leaves the plain mirror on purpose where it would put the hand in the air or inside the item.

Each grip point carries a hand option (Core `GripSide`, `GripHands.Resolve`, #254): the hand it is authored for, whether the other hand takes its reflection, and whether it takes one hand at a time. Every point in this note keeps a mirrored default, so the left hand gets the reflection it got before. The book edges are the exception. They do not mirror: the right hand takes the right edge and the left hand the left edge, each as authored, so the book works the same in either hand without being reflected. The tray under an open book takes either hand, one at a time. The strap carry's tag (`GripHands.Strap`: either hand, never reflected) is wired in when the backpack-in-hand branch merges (#257).

The classes below come from `item-left-holds.csv` (193 items). That file was fitted with the old `Palm` rule, and the runtime now fits to the fist, so it is the offline picture. A vr.504 run prints each item's real `plane` and `shift R/L`.

| Left hold | Items | What the left hand gets |
| --- | --- | --- |
| True mirror | 109: every item not named in the rows below | The same hold |
| Mirror, no shift, item uneven across x = 0 by more than 0.03 m | 29: EarlyWorm 0.69, RescueHook 0.11, Napberry 0.10, RescueHook_Infinite 0.10, Mandrake 0.09, Glider 0.09, MedicinalRoot 0.09, Mandrake_Hidden 0.09, MagicBean 0.07, Prickleberry_Red 0.07, Prickleberry_Gold 0.07, Frog 0.07, Egg 0.06, Mushroom Lace 0.06, Mushroom Lace Poison 0.05, C_Queen W 0.05, C_Queen Variant 0.05, C_Queen B 0.05, Dynamite 0.05, Amulet_SuperJump 0.04, EggTurkey 0.04, RopeSpool 0.04, Anti-Rope Spool 0.04, BookOfBones 0.04, Lollipop 0.04, Cure-All 0.03, Granola Bar 0.03, Clusterberry_UNUSED 0.03, Airplane Food 0.03 | The mirrored hand pose on a slightly different part of the item, at the same distance |
| Mirror plus a main-grip shift of 0.02 m or more | 17: Amulet_Clone 0.048, EggRaven 0.048, Bugle_Scoutmaster Variant 0.046, Bugle_Magic 0.045, Stone 0.043, CloudFungus 0.041, C_Bishop_m 0.041, C_Bishop_m Variant 0.041, Bugle 0.037, Bugle_Prop Variant 0.037, Amulet_Healing 0.036, C_Pawn_f 0.033, C_Pawn_f Variant 0.033, Item_Coconut 0.025, RitualDagger 0.025, C_Queen 0.020, Pepper Berry 0.020 | The grip moved back onto the item, so the item sits that much differently in the left hand |
| Mirror, main grip unshifted, second grip shifted 0.02 m or more | 18: CactusBall 0.187, Mushroom Glow 0.095, AncientIdol 0.051, Mushroom Cluster 0.050, Mushroom Cluster Poison 0.050, AntiZooka 0.041, Torch 0.036, Parasol 0.033, Parasol_Roots Variant 0.033, AloeVera 0.030, BingBong 0.028, BingBong_Prop Variant 0.028, C_Bishop_f 0.028, C_Knight B 0.026, C_Knight Variant 0.026, C_Knight W 0.026, WarpFungus 0.026, Item_Coconut_half 0.022 | The one-hand hold is a mirror. The two-hand hold differs |
| Mirror across the drawn centre (`CentreX`) | 7: Shell Big (shift 0.076), ShelfShroom (0.032), Amulet_InfiniteStamina, C_Knight, Clusterberry Black, Clusterberry Red, Clusterberry Yellow | A mirror image about the item's drawn middle, for items drawn off their pivot sideways |
| Half turn about the up axis (`CentreZ`) | 13: Flag_Plantable_Checkpoint (shift 0.142), Glizzy_CattailVariant (0.051), Glizzy, Marshmallow, FireWood, Berrynana Blue, Berrynana Brown, Berrynana Pink, Berrynana Yellow, and the four Berrynana peels (0.036) | Not a mirror: the item is turned half round, so its far end still points past the fist |

What the runtime changed since, from the sweeps on #221:

- The four Berrynanas moved to the plain mirror (`Origin`).
- Mushroom Glow, both Mushroom Clusters and C_Knight B, W and Variant moved to the half turn. A knight's head then points the other way in the left hand than in the right.
- No allowed plane keeps the left forearm within the limit on Amulet_InfiniteStamina, the four Berrynanas, BingBong, the three knights, HealingPuffShroom, both Mushroom Clusters and Mushroom Glow (`planes out True`). The least deep plane is kept.
- The last full sweep failed two left holds: ClimbingChalk (forearm 0.064 against the game's 0.030) and Mushroom Cluster (on the margin). The four peels were not held.

Other left-hand cases:

- RitualDagger: see candidate 3. The game welds no left hand to it, its grip is animated, and the fit is cached. Its mirrored left hold and the left use rows (`use.*-left`) are a follow-up, #221.
- Glider: the left hold was lost in 5 of 6 sweep runs, with the body thrown (#230).
- Hand changes onto a half-turned hold have left the hand 0.8 m off its controller (#230).
- Working parts off the mirror plane: the Bugle's and Bugle_Prop Variant's bell particles (0.10 m), the Pepper Berry's particles (0.08), the AntiZooka's (0.06) and the Rocketpack's worn exhausts (0.42). Each shows twice that distance from where a mirror image would put it. No launcher's muzzle is off the plane.
- Second-grip lines are measured for the right-primary hold and carried into the left one through the plane and a single shift (AvatarPoseDriver.Held.cs:1312-1315). Where the stick leaves the mirror plane, as the parasol's shaft does (x from -0.14 at the handle to 0.10 at the tip), a mirrored line cannot lie on the stick along its whole length. This is a deduction: check the parasol, the torch and the flag with the left hand as the main one.
- Passport: it is held by its right edge's middle and the left hand takes the left edge through the Origin plane; it shrinks about the holding fist, so the edge stays in the fist (#286).
- A rigid item cannot be mirrored, so labels and faces read the same in both hands. The front turn shows the front to the eyes for each hand, and an item with a front never takes the half turn.
- Skull has no hold in either hand.

## The ten examples from the request

| Example | Verdict |
| --- | --- |
| A bottle by its neck to drink | Yes for Cure-All and Antidote (candidate 1). The other drinks keep the body wrap |
| A book closed by its spine, or open with two hands | Built as an edge or tray hold in either or both hands (candidate 11). No spine carry |
| A two-hand carry of a big item | Exists on every big item through `Hand_L` (row 15 of the summary). The spool is candidate 12 |
| A pole or shaft grip anywhere along it | Exists for the second hand on sticks and poles. For the main hand it is candidate 8; above the main hand, candidate 9 |
| A launcher's front grip | Candidates 2 and 6 |
| Food in the fingertips versus the palm | No. No food is small enough. The skewers get candidate 4 |
| A ball held in either hand | Exists |
| The dagger's hilt versus its blade | The game's idle pose is already the hilt (candidate 3 is the check). The blade can be taken by the second hand today and should get no cue |
| A backpack by its strap | Candidate 13, low, not measured |
| A lantern by its body versus its bail | The Lantern hangs from its bail. Lantern_Faerie is held by the body: candidate 5 |

## Items whose two points are already right

All 194 items by the families of `hold-points.csv`. An item that is not named in a verdict keeps its two points.

| Family | Items | Verdict |
| --- | --- | --- |
| packet and kit (8) | Airplane Food, Bandages, FirstAidKit, Granola Bar, Heat Pack, ScoutCookies, ScoutCookies_Vanilla, TrailMix | Keep. Airplane Food and FirstAidKit are held at both ends, a tray carry. ScoutCookies_Vanilla has the close-in shift |
| food (51) | AloeVera, Apple Berry Green, Apple Berry Red, Apple Berry Yellow, Berrynana Blue, Berrynana Brown, Berrynana Peel Blue Variant, Berrynana Peel Brown Variant, Berrynana Peel Pink Variant, Berrynana Peel Yellow, Berrynana Pink, Berrynana Yellow, BounceShroom, CloudFungus, Clusterberry Black, Clusterberry Red, Clusterberry Yellow, Clusterberry_UNUSED, Egg, EggRaven, EggTurkey, HealingPuffShroom, Item_Coconut, Item_Coconut_half, Item_Honeycomb, Kingberry Green, Kingberry Purple, Kingberry Yellow, Mushroom Chubby, Mushroom Cluster, Mushroom Cluster Poison, Mushroom Glow, Mushroom Lace, Mushroom Lace Poison, Mushroom Normie, Mushroom Normie Poison, Napberry, NestEgg, NestEgg_Raven, Pepper Berry, Prickleberry_Gold, Prickleberry_Red, ShelfShroom, Shroomberry_Blue, Shroomberry_Green, Shroomberry_Purple, Shroomberry_Red, Shroomberry_Yellow, WarpFungus, Winterberry Orange, Winterberry Yellow | Keep. Palm holds with the second grip cupping the other side. Nothing here is fingertip sized: the smallest (Winterberry) is 0.29 m as drawn |
| compass and amulet (9) | Amulet_Clone, Amulet_Healing, Amulet_InfiniteStamina, Amulet_SuperJump, Cheat Compass, Cheat Compass 1, Compass, Pirate Compass, Warp Compass | Keep (#199). Flat items shown to the eyes; a second grip adds nothing |
| relic (9) | AncientIdol, Beehive, Cursed Skull, PandorasBox, PortableStovetopItem, ScoutEffigy, ScoutmasterSoul, ScoutsHonor, Shell Big | Keep. AncientIdol, Beehive, PortableStovetopItem, Shell Big and Cursed Skull are two-hand carries through `Hand_L`. ScoutsHonor and ScoutmasterSoul have the close-in shift. PandorasBox and ScoutEffigy keep theirs |
| rope spool (2) | Anti-Rope Spool, RopeSpool | Keep the rim grip. Candidate 12 is the opposite-rim carry |
| launcher (7) | AntiZooka, ChainShooter, HealingDart Variant, RescueHook, RescueHook_Infinite, RopeShooter, RopeShooterAnti | All seven get a fore-grip line: candidate 2 (AntiZooka, RescueHook, RescueHook_Infinite) and candidate 6 (the rest) |
| bottle and tube (8) | Antidote, Bugfix, ClimbingChalk, Cure-All, Energy Drink, FortifiedMilk, Sports Drink, Sunscreen | Antidote and Cure-All get candidate 1. Energy Drink, Sports Drink, FortifiedMilk, Sunscreen and Bugfix keep the body wrap (on the three other drinks the opening is 0.17 to 0.30 m from the hand as drawn). ClimbingChalk has the close-in shift |
| pack and balloon (7) | Backpack, Balloon, BalloonBunch, Fannypack, Jetpack, Parachute, Rocketpack | Balloon and BalloonBunch get candidate 7. Backpack, Fannypack, Jetpack and Rocketpack are worn on pickup (candidate 13). Parachute keeps its hold |
| ball and stone (7) | Basketball, CactusBall, Frisbee, Snowball, Stone, Strange Gem, Warpsketball | Keep. Either hand works today. Basketball, Warpsketball and CactusBall have `Hand_L` on the far side for a two-hand hold. Stone has the close-in shift. The Frisbee's rim grip was not checked against a throw |
| creature and plush (8) | BingBong, BingBong_Prop Variant, EarlyWorm, Frog, FrogLegs, Mandrake, Mandrake_Hidden, Scorpion | Keep. BingBong is a two-hand hug (grips 0.60 apart). EarlyWorm's grip is off its drawn body, a fault `hold-points.md` already lists. Frog, Scorpion and Mandrake are skinned, so their profiles are partial |
| horn and optics (7) | Binoculars, Binoculars_Prop, Bugle, Bugle_Magic, Bugle_Prop Variant, Bugle_Scoutmaster Variant, Megaphone | Keep. The bugles' hands sit 0.12 to 0.20 m from the mouthpiece, the megaphone's on its rear handle, and the binoculars' two grips are its two barrels |
| book and page (19) | BookOfBones, Guidebook, GuidebookPage, GuidebookPageScroll Variant, GuidebookPage_0_Intro, GuidebookPage_10_Sleepy, GuidebookPage_11_Awake, GuidebookPage_12_Crashout, GuidebookPage_13_FirstTeams, GuidebookPage_1_Mushrooms, GuidebookPage_2_Campfire, GuidebookPage_3_Revival, GuidebookPage_4_Poison, GuidebookPage_5_Zombies, GuidebookPage_6_BodyHeat, GuidebookPage_7_BurningSun, GuidebookPage_8_Magma, GuidebookPage_9_Gloom, Passport | Keep. The two lower corners are the open-book hold; candidate 11 covers the closed carry and the scroll |
| chess piece (30) | C_Bishop B, C_Bishop W, C_Bishop_f, C_Bishop_f Variant, C_Bishop_m, C_Bishop_m Variant, C_King, C_King B, C_King Variant, C_King W, C_Knight, C_Knight B, C_Knight Variant, C_Knight W, C_Pawn B, C_Pawn W, C_Pawn_f, C_Pawn_f Variant, C_Pawn_m, C_Pawn_m Variant, C_Queen, C_Queen B, C_Queen Variant, C_Queen W, C_Rook B, C_Rook W, C_Rook_f, C_Rook_f Variant, C_Rook_m, C_Rook_m Variant | Keep. Candidate 10 adds a neck grip on the three round pawns. C_Pawn B, C_Pawn W, C_Pawn_m Variant and C_Knight already have the close-in shift |
| light (5) | Candle, Flare, Lantern, Lantern_Faerie, Torch | Lantern_Faerie gets candidate 5. Lantern hangs from its bail already. Torch has its second-grip line. Flare keeps one grip: the free hand pulls its cap. Candle is skinned and was not measured |
| blade and stick (11) | ClimbingSpike, Dynamite, FireWood, Glizzy, Glizzy_CattailVariant, Lollipop, Lollipop_Prop, MagicBean, Marshmallow, MedicinalRoot, RitualDagger | Keep. RitualDagger's own animation puts the hand on its hilt (candidate 3 is the check). The skewers Glizzy, Glizzy_CattailVariant and Marshmallow get candidate 4. ClimbingSpike keeps its ring grip: the free hand hammers it. Dynamite, FireWood, Lollipop, Lollipop_Prop, MagicBean and MedicinalRoot keep theirs |
| checkpoint flag (1) | Flag_Plantable_Checkpoint | Keep. Second-grip line from grip to grip; candidate 8 for the regrip |
| parasol and glider (3) | Glider, Parasol, Parasol_Roots Variant | Keep. Both parasols have the second-grip line below the hand (candidate 8 for the regrip, candidate 9 for the shaft above the hand). The Glider has its own two-hand glide pose |
| scout cannon (1) | ScoutCannonItem | Keep. Grips 0.63 m apart at opposite ends: a two-hand carry already |
| no family (1) | Skull | No grips at all: see "Skull" |

## Not measured

- The level bundles in `StreamingAssets/maps` were not scanned for a Skull.
- Nothing ran in the game. The Skull's exceptions, the dagger's Animator running on the held item in VR, and the AntiZooka's second grip after the barrel slide are deductions from code and data.
- What sets the dagger's `Active` false again after the kill was not traced.
- Skinned parts were left out of the profiles. BookOfBones, Candle, EarlyWorm, Frog, Guidebook, Mandrake and Scorpion have one, and the Candle has no other mesh, so it has no profile.
- Each profile's axis runs through the mesh's centroid, so "off the axis" is rough on lopsided items.
- Strap and handle positions on the packs, the FirstAidKit's shape (its middle slices read 0.05 m thin, probably flat faces with no vertices there) and the Frisbee's rim grip against a throw were not worked out.
- Finger curl on any new grip, and the second hand's rotation, are outside this note, as they are outside `hold-points.md`.

## For issue #221

None of this is posted yet. The findings that belong there:

- Skull is an unfinished copy of the Cursed Skull with no grips, no use and no loot data. Holding one throws in `AttachItem` and in every `CharacterRagdoll.FixedUpdate`.
- The dagger's `Hand_R` is animated. `hold-points.md` measured the pose stored in the prefab, which the Animator's default state replaces with the idle clip's hilt grip. Its "needs a hilt grip" finding is probably an artefact; one vr.504 run on the dagger settles it.
- The AntiZooka's `Hand_L` may be about 1 m from the main fist after the barrel slide. Check it in the game.
- The fourteen candidates above, numbered as in the summary table.
- For the hand-agnostic work: 84 of 193 left holds are not a true mirror offline (29 on an uneven item, 17 with a main-grip shift, 18 with a second-grip shift, 7 about the drawn centre, 13 half turns), the dagger's fit is cached while its grip is animated, and second-grip lines on sticks that leave the mirror plane are probably off in a left-primary hold.
