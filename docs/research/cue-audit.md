# Cue audit: fewer and clearer player cues

The player knows PEAK. A cue earns its place only when VR hides or changes something a flat player would see, or when a VR action looks possible and isn't. This audit lists every player-facing indicator PeakXR shows and gives each one a verdict:

- **KEEP**: VR hides or changes it (reach or angle measured from the hand, a gesture or hand state the game can't show, a VR binding, something out of view).
- **CUT**: it repeats a PEAK rule the flat game already shows, or that a flat player meets just as silently. The game's own feedback is named for each one.
- **CLARIFY**: worth keeping, but its symbol, sound or label is ambiguous or means several things.

Line numbers are at master `967b90bd`. Master has since reached `e60cdb9e`, which adds `InTheWay` (R57) and shifts lines in Interact/PhysicalInteraction.cs and Interact/InteractPatches.cs; look those up by function. `A/` is `decomp/Assembly-CSharp/`. PeakXR paths are relative to `src/PeakXR/`, Core paths to `src/PeakXR.Core/`. Call sites were inventoried by grep over every `Affordance.*` and `Haptics.Play` call outside the self-test, about 330 sites.

## What a refusal shows today

One `Affordance.Deny` (UI/Affordance/AffordanceRuntime.cs:248-343) can put up to eight things out at once: a red ring with the reason's glyph, the falling Refused note, the DENY haptic triple, a red tint on the held item or UI graphic, the first-time text label, a teal "would work" double ring joined by a line with a moving chevron, the rising WouldWork note 0.15 s later at that spot (AffordanceRuntime.cs:116), and for stamina a raised wrist with the bar turned red (Affordance.cs:149-156). A hover (Affordance.Hover, AffordanceRuntime.cs:419-445) adds a softer Refused note each time it starts. This stack is the main reason cues feel noisy: the reason itself is usually something the player already knew.

Defaults that matter: `UI.ActionHintText` is off (UI/Affordance/AffordanceFeature.cs:58-62), so after the first time per reason the glyph alone has to carry the meaning. `UI.ActionHints` (teal parts) and `UI.FirstTimeRefusalLabels` are on.

## Two findings that change what CUT means

1. **The VR prompt hides the game's own campfire text.** `Campfire.GetInteractionText` (A/Campfire.cs:273-281) returns `CANTLIGHT` plus each missing player's name and distance (A/Campfire.cs:404-420). In VR, `TargetPrompt` hides the prompt's verb text and draws a glyph instead (UI/Spatial/TargetPrompt.cs:239, `PromptVerb.Use` for a campfire), so the game's best feedback is gone and `FriendsFar` re-teaches it with a People glyph. Cutting `FriendsFar` only works if the game's prompt text shows again. The same holds for any interactable whose prompt text is more than a stock verb.
2. **Button labels already carry the game's "can't use" feedback.** The game hides `itemPromptMain` while `CanUsePrimary` is false (A/GUIManager.cs:1205). `ButtonLabels` follows that state (UI/Spatial/ButtonLabels.cs:160), so the TRIGGER label vanishes in VR exactly as the flat prompt does. The wrist hotbar (`UI.HUD.HudMode` defaults to `Wrist`, UI/World/UIWorldSettings.cs:244-247) shows full pockets and uses. That is the game's feedback for `UsedUp`, `Spoiled`, `NotInTrouble`, `NeedsGround` and `PocketsFull`, and it survives in VR.

## Proposed rule for a CUT reason

Drop the ring, glyph, label, hint line, teal spot, sounds and tint. Whether the bare DENY haptic stays is a feel call for the user: the hand physically closed or pressed and nothing happened, which a flat player never feels. Recommendation: keep the haptic only for a press or grip the hand just made (one triple per attempt, already gated by `DenyGate.NewAttempt`), never for hovers or notices.

## Summary

| # | Cue | Fires when (main sites) | Verdict | Reason | Proposed change |
|---|---|---|---|---|---|
| R1 | OutOfReach | Grip, point or interact past the game's reach measured from the hand (Interact/ParityFeedback.cs:48, PhysicalInteraction.cs:1063, :1070, :1399, :2565; UI/Affordance/AffordanceRuntime.cs:642; Social/SocialHands.cs:993); the free hand's press on a held book with no point offered to it within the second-grip reach (`ItemHoldInfo.JoinRefusedAt`, raised by `BookJoinRefused` at the `SecondHand` press in Interact/PhysicalInteraction.cs) | KEEP | Reach is measured from the head in PEAK and from the hand in VR | Keep the teal reach-end spot; see G1. The book join is haptic only (`Affordance.BuzzAtHand`): the missing second-grip ring already says there is no grip there |
| R2 | NoWall | Piton, rope spool or ping with no terrain in range of the hand (Tools/SpikeCue.cs:181, :189; Tools/HandPiton.cs:210; PhysicalInteraction.cs:3467; Ping/PingPatches.cs:78) | KEEP | Range from the hand, not the crosshair | none |
| R3 | Overhang | Hover and grip on rock too steep (PhysicalInteraction.cs:1036, :2561) | KEEP | Wall angle under a real hand | Silent hover (S8) |
| R4 | TooFlat | Hover and grip on rock too flat (PhysicalInteraction.cs:1036, :2563) | KEEP | Same | Silent hover (S8) |
| R5 | NoStamina | Wall, rope, vine grab, lunge, pull, sprint, jump, shove with no stamina (PhysicalInteraction.cs:1411, :2647, :3080; Climb/TraversalGrips.cs:76; Locomotion/BodyFeedback.cs:386; Social/SocialHands.cs:1298) | CUT | Game flashes its stamina bar at 0 (A/StaminaBar.cs:113-119, :188); in VR the bar is on the wrist | Keep the wrist raise and bar pulse (`Affordance.DenyStamina` → `StatusAlerts`, Affordance.cs:149-156, UI/Spatial/StatusAlerts.cs:22), the game's own signal moved into view; drop the ring, bolt, hint line and teal spot |
| R6 | NeedsTwoHands | Use a two-hand item one-handed; one grip on a passed-out friend (PhysicalInteraction.cs:3498; Social/SocialHands.cs:1176, :1199) | CLARIFY | PeakXR's own rule, needs a cue | Glyph `> <` reads like the Struggle prompt `< >`; show the teal ring on the second grip only, glyph two dots (#252 asks for the same small second-grip ring) (#447: the ring now carries the label 'Grip to hold with both hands') |
| R7 | CantThrow | Release-throw of an item that can't be thrown (Core/GripIntent.cs:409; PhysicalInteraction.cs:1637) | KEEP | A swing-and-open looks like a throw in VR | none |
| R8a | CantUse (game) | Trigger on an item the game won't use; statue the amulet can't use; fire that won't cook; hand-over refused (Interact/UseDenial.cs:26, :414; Physical/WorldHolds.Summit.cs:261; Physical/FireGestures.cs:232, :234; Social/SocialHands.cs:1505, :1508) | CUT | Trigger: the TRIGGER label disappears as in flat (A/GUIManager.cs:1205). Fire: a spent fire or an uncookable item is not interactible, so no COOK prompt or highlight (A/Campfire.cs:353-368). Statue and hand-over: the game's prompt, once U11 shows its text again | Haptic only on the press |
| R8b | CantUse (VR) | Poke on a cover or slider, recenter with no rig, bug report failed (UI/World/MenuPoke.cs:182, :190, :196; Rig/CameraFeature.cs:56; Diagnostics/BugReport.cs:89, :132) | KEEP | VR input or mod feature | none |
| R9 | UsedUp | Item at 0 uses, spent statue or book, empty rope shooter, no pitons (UseDenial.cs:71, :79, :426; Physical/RespawnStatue.cs:85; Physical/WorldHolds.cs:219; Physical/FireGestures.cs:306; Tools/HandPiton.cs:132) | CUT | Hotbar uses and fuel, TRIGGER label gone (A/GUIManager.cs:1205); a spent statue stands open and is not interactible (A/RespawnChest.cs:12, :89); a spent fire is not interactible (A/Campfire.cs:359-362) | Haptic only on the press |
| R10 | CantHolster | Shoulder or body-slot holster refused (Inventory/BodyInventory.cs:690; Core/PackDrop.cs:54) | KEEP | The body slot is a VR gesture | Haptic and ring, no hint line |
| R11 | WrongAngle | Feed angle, kick cone, reach-out, pack drop angle (ParityFeedback.cs:50; SocialHands.cs:586, :948, :1303, :1493; Inventory/PackStash.cs:689) | KEEP | Angle from the head while the hand points elsewhere | Keep the teal stand spot |
| R12 | KeepHolding | Timed hold released early (ParityFeedback.cs:52); corrected below: every hammer strike in while the cast still fills | CLARIFY | Needed, but it's not a refusal | Show the unfilled hold ring (prompt Hold glyph), no red ring or Wait arc; done as a silent white hold ring (see Implemented) |
| R13 | MovedAway | Piton preview left range during the hold (Tools/SpikeCue.cs:87) | KEEP | Hand range | none |
| R14 | NotWhileClimbing | Pick up a non-pocketable item while climbing (PhysicalInteraction.cs:1234) | CUT | Game rule, flat equally silent (A/Item.cs:583-587) | Haptic only |
| R15 | HandsFull | Item hand grips a handle, friend or reach-out (PhysicalInteraction.cs:1013; SocialHands.cs:120, :816, :993) | CLARIFY | A VR hand state | Merge with R49 into one "this hand is holding something" cue: slash and a teal ring on the free hand |
| R16a | TooSoon (game) | Jump, lunge, ping, emote cooldown; release mid-use; waiting grip; credits' first 20 s (Locomotion/BodyFeedback.cs:191; PhysicalInteraction.cs:1617, :2258, :2650; Ping/PingInput.cs:141; Emotes/GestureEmotes.cs:224; UI/RunFlow/RunFlowRuntime.cs:481) | CUT | Game timings, flat silent too | Haptic only on a press |
| R16b | TooSoon (mod) | Bug report still writing (Diagnostics/BugReport.cs:61) | KEEP | Mod feature | none |
| R17a | PackFull (pack) | Stash into a full backpack (BodyInventory.cs:690; Core/PackDrop.cs:55) | CUT | Backpack wheel shows the slots | Haptic only |
| R17b | PackFull (keyboard) | Key rejected, field full (UI/Keyboard/VRKeyboard.cs:541) | KEEP | Mod keyboard | Drop the extra TICK at :614 on a refused key |
| R18a | CantSwitch (spectate) | Point-to-spectate at nobody or yourself (Locomotion/LocomotionInput.cs:1094, :1115, :1219) | KEEP | VR gesture | none |
| R18b | CantSwitch (game) | Stick switch, put-away or pack wheel the game ignores (LocomotionInput.cs:1182; BodyInventory.cs:690; PackStash.cs:555) | CUT | `CharacterItems.DoSwitching` rules, flat silent | Haptic only |
| R19 | NeedsGround | Rope or vine shooter in the air; emote on a greyed slice (UseDenial.cs:69; UI/Wheels/RadialWheels.cs:361) | CUT | Label hidden (A/GUIManager.cs:1205); slice greyed (A/EmoteWheelSlice.cs:31-39) | Haptic only |
| R20 | AimLower / AimHigher (vine) | Vine shooter aimed outside its pitch window (UseDenial.cs:118; Aim/AimReticle.cs:102) | CLARIFY | Aim from the hand, keep | Labels are inverted ("Too steep down" for Aim higher); say "Aim higher"/"Aim lower"; arrows clash with the Lunge and Drop prompt glyphs (G7). Corrected below: the vine mapping was right, the label fit only the vine |
| R21 | AimHigher (lid, altar) | Low grip on a case lid; which altar socket (Physical/LidGesture.cs:176, :177; Physical/WorldHolds.Summit.cs:187) | CLARIFY | VR gesture, keep | One Mark only (the lid fires Inform and Mark in the same frame); teal ring where the hand should go, no arrow |
| R22 | FriendsFar | Light or cook at a fire with friends out of range (Physical/FireGestures.cs:441) | CUT | Game prompt lists who is missing and how far (A/Campfire.cs:404-420) | Show the game's prompt text in VR (finding 1) |
| R23 | PocketsFull | Grip or pickup with full pockets, up to three times per pickup (PhysicalInteraction.cs:945, :1161, :1232, :1328; InteractPatches.cs:422) | CUT | Wrist hotbar shows full slots; flat is silent (A/Item.cs:580) | Haptic once per attempt; also fixes #162 |
| R24 | StuckToHand | Throw of a sticky item without enough swing (InteractPatches.cs:273) | KEEP | Throw is a swing in VR | none |
| R25 | ItemWouldDrop | Per frame while a free hand nears rock with a non-pocketable item held (ClimbStow.cs:134) | CUT | Flat player learns climbing drops it (A/CharacterItems.cs:498); fires constantly near walls | Remove |
| R26a | NotHere (scope) | Training island online, invite kiosk online, rope pump on someone else's rope (UI/Guide/GuideRows.cs, `Refuse`; UI/Lobby/InviteNote.cs:64; Climb/ClimbHands.cs:765) | KEEP | Mod scope | Padlock → see G10 |
| R26b | NotHere (mouth) | Trigger with food away from the mouth (Physical/HeldGestures.cs:352) | CLARIFY | VR gesture, keep | A padlock for "bring it to your mouth" is wrong (#249); use the teal mouth Mark ("Raise your hand", :158) alone |
| R27 | Stowed | Held item pocketed when a climb or grab starts (ClimbStow.cs:98; PhysicalInteraction.cs:2923) | CUT | Item leaves the hand and appears in the wrist hotbar, as flat | Remove (keep the THUNK at :2925 for a normal pickup) |
| R28 | Dropped | Item fell on a climb; pack fell when lifting a friend (ClimbStow.cs:172; Social/SocialPatches.cs:304) | CUT | Visible as in flat | Remove |
| R29 | NotLit | Unlit light at a fire or fuse; flare cap pull too short (Physical/FireGestures.cs:325; Lights/HandLights.cs:239) | CLARIFY | VR gesture, keep | Empty-cup glyph reads as "used up"; use a flame outline |
| R30a | Blocked (laser) | Laser through an invisible blocker (UI/World/LaserPointer.cs:207, :372; MenuPoke.cs:184) | KEEP | VR pointer only | Padlock → G10 |
| R30b | Blocked (game) | Build spot overlaps; another player's trigger; kiosk offline (UseDenial.cs:176; WorldHolds.cs:357; InviteNote.cs:62) | CUT | Game's red construct preview (A/ConstructablePreview.cs:38-48) | Haptic only |
| R31 | Occupied | Handle, altar or fire in use; also wrongly after a master pickup refusal (WorldHolds.cs:287; WorldHolds.Summit.cs:175; FireGestures.cs:308; Core/TraversalRefusal.cs:34); the free hand's press on a held book at the tray the main hand holds, at the other hand's edge, or on the open Guidebook posed away from the item hold (`ItemHoldInfo.JoinRefusedAt`, raised by `BookJoinRefused` at the `SecondHand` press in Interact/PhysicalInteraction.cs) | CUT | Visible (someone hangs there, the altar holds an amulet); flat equally silent | Haptic only; fix #162's mislabel |
| R32 | Unanchored | Grip on a rope not tied off or too slack (TraversalGrips.cs:79; Core/TraversalRefusal.cs:21) | CUT | Game rule (A/RopeSegment.cs:49-58) | Haptic only; its Wait glyph was wrong anyway |
| R33 | Carried | Climb grab while a condor carries you (PhysicalInteraction.cs:1389) | CUT | Game rule | Haptic only |
| R34 | NotInTrouble | Effigy with nobody down; help on a fine friend (UseDenial.cs:137; Core/SocialIntent.cs:91) | CUT | Effigy: TRIGGER label hidden (A/ScoutEffigy.cs:8-19, A/GUIManager.cs:1205). Friend: the game offers no help prompt on a friend who is fine | Haptic only |
| R35 | PackWouldDrop | Per frame while carry-gripping a friend with a pack on (SocialHands.cs:1213) | CUT | Game rule (A/CharacterCarrying.cs:59-67) | Remove |
| R36a | Locked (greyed UI) | Laser or poke on a disabled control, locked passport button (LaserPointer.cs:218, :375; MenuPoke.cs:157, :171; UI/Passport/PassportLockPatch.cs:37) | CUT | Game greys the control and shows its lock | Haptic on the press; no hover ring; drop the double Deny on a locked passport button |
| R36b | Locked (rebind) | Controller press on the keyboard-only rebind prompt (XRInput/GameInputIsolation.cs:201) | KEEP | VR controllers can't answer it | none |
| R37a | NotNow (VR body) | Stance walk waits, head drifted from the body, give-up chord with fists closed (LocomotionInput.cs:991, :1057; SocialHands.cs:1168) | KEEP | VR body and gestures | none |
| R37b | NotNow (game state) | Pause during loading, menu press while connecting, spool scroll while anchoring, ping while unconscious (UI/Wheels/WheelPatches.cs:94; UI/Menu/MenuWait.cs:32, :133; Tools/ToolInput.cs:119; PingInput.cs:143) | CUT | Game shows loading and its own state | Haptic only |
| R38 | TooSteep | Build spot too steep; feet slide on a steep slope (UseDenial.cs:175; BodyFeedback.cs:220) | CUT | Red construct preview; the slide is visible | Remove the ring; the slide is a body feel at most (#172) |
| R39 | TooHeavy | Nothing raises it (only the self-test, #211) | CUT | Dead | Remove reason and Weight glyph |
| R40 | Spoiled | Trigger on wrecked food (UseDenial.cs:134) | CUT | Food looks burnt, label hidden (A/ItemCooking.cs:195-210) | Haptic only; remove Wavy glyph |
| R41 | CantCook | Nothing raises it | CUT | Dead | Remove |
| R42a | NeedsFriend (deny) | Friend-only use with nobody; warp compass refunded (UseDenial.cs:412; Physical/ItemGestures.cs:287) | CUT | Game rule | Haptic only |
| R42b | NeedsFriend (mark) | Teal "would work" at a friend's mouth or hand (SocialHands.cs:640, :921, :1502, :1512) | CLARIFY | VR placement, keep | A reason used as a positive mark; give marks their own kind with no refusal glyph |
| R43 | NoPath | Vine shot finds no path (Aim/AimPatches.cs:178) | CUT | Aim line already red (Aim/AimReticle.cs:102) | Remove |
| R44 | CantClone | Clone amulet aimed at nothing clonable (Aim/AimReticle.cs:81; UseDenial.cs:144) | CUT (ring) | Red aim line already says it | Keep the red aim line only |
| R45 | Petrified | Amulet use while turned to stone (UseDenial.cs:65) | CUT | Game status shows it | Haptic only |
| R46 | FuseLit | Nothing raises it | CUT | Dead | Remove |
| R47a | DangerSoon (block) | Trigger refused for a harmful item at the face (HeldGestures.cs:267, :280) | KEEP | PeakXR blocks a use the game allows, so it must say so | none |
| R47b | Danger (cooking) | Per frame while held food nears burning (ItemGestures.cs:320) | CUT | Flat cooks with the same risk and sees the colour change | Remove |
| R48 | MicAlwaysOn | Push-to-talk in Voice Activation mode, once per session (Voice/VoiceRuntime.cs:255) | KEEP | VR button that looks like it should work | none |
| R49 | UseOtherHand | Trigger on a wall grip with an item and no pitons (PhysicalInteraction.cs:3347) | CLARIFY | VR hand mapping | Merge with R15; the Bar glyph says "full", not "other hand" |
| R50 | Stuck | Thorn won't come out while caught (SocialHands.cs:256) | CUT | Game rule | Haptic only |
| R51 | Revived | Statue brought friends back (RespawnStatue.cs:163) | CUT | Friends visibly return; prompt said REVIVESCOUTS | Remove |
| R52 | NoRevive | First touch of a statue on a no-revive ascent (RespawnStatue.cs:90) | CUT | Prompt reads TOUCH, not REVIVESCOUTS (A/RespawnChest.cs:18-25), visible once U11 shows prompt text | Remove |
| R53a | HappenedHere (world) | Cannon fired, flag, checkpoint, countdown ticks, emote played (Physical/WorldHolds.Notices.cs:84, :85, :173, :174, :201; GestureEmotes.cs:334) | CUT | Visible and audible in the game | Remove |
| R53b | HappenedHere (coaching) | "Hold still", "Raise your hand", "Let go to stow", "Trigger to open", "Grip to climb", crouch warning (WorldHolds.cs:204; HeldGestures.cs:158, :481, :508; PackStash.cs:252; PhysicalInteraction.cs:3338; Locomotion/BodyGestures.cs:217) | CLARIFY | VR gestures, keep | One reason means 15 things; make these teal marks with no pin and no bell |
| R53c | HappenedHere (system) | Bug report saved, marker, GPU too slow, labels reset, item room, run saves nothing (BugReport.cs:136; Diagnostics/DebugGesture.cs:114; Render/RenderDriver.cs:742; AffordanceFeature.cs:109; Sandbox/ItemRoom.cs:660; Sandbox/SandboxActions.cs:156) | KEEP | Mod state, text forced | none |
| R53d | HappenedHere (render scale) | Every adaptive render-scale step (Render/RenderDriver.cs:804) | CUT | Fires often, nothing to do | Log only |
| R54 | NothingHeld | Drop button on an empty hand, where pings would be (PhysicalInteraction.cs:1695) | KEEP | VR binding | none |
| R55 | CantDrop | Opening the hand or drop button on a kept item (PhysicalInteraction.cs:1552, :1668) | KEEP | Opening a fist looks like a drop | none |
| R56 | WouldPetrify | Use or feed that would reach 100 petrify (ItemGestures.cs:181, :197, :242; HeldGestures.cs:226; SocialHands.cs:1499) | KEEP | PeakXR blocks it, so it must say so (#223) | none |
| R57 | InTheWay | Pointed grip at an item taker with a loose item on the line in front (Interact/PhysicalInteraction.cs, added on master `e60cdb9e`, #251) | KEEP | The hand ray picks what a flat crosshair would see past | Slash glyph, red tint on the item in the way |
| G1 | Slash glyph | Default for 23 reasons (Core/AffordanceCues.cs:79) | CLARIFY | The VR reasons (reach, angle) got the generic slash, the PEAK rules got pictures | After the cuts, the slash is the one "can't here" mark; reach refusals keep the slash and lean on the teal reach-end ring |
| G2 | Bar glyph | PocketsFull, PackFull, HandsFull, CantHolster, UseOtherHand | CLARIFY | "Full" and "hand busy" share one line | Drop it; R15/R49 use slash plus the free-hand ring |
| G3 | Wait glyph (sweeping arc) | TooSoon, KeepHolding, CantSwitch, Unanchored, NotNow, Stuck | CLARIFY | Reads as a loading spinner or a hold ring; four of six aren't waits | Keep for NotNow only; KeepHolding → hold ring (R12) |
| G4 | Pin glyph | Stowed, Dropped, Revived, HappenedHere | CUT | Every user is cut or becomes a plain teal mark | Remove |
| G5 | Stamina bolt | NoStamina | CUT | R5 | Remove |
| G6 | TwoHands `> <` | NeedsTwoHands | CLARIFY | Mirror of the Struggle prompt `< >` (Core/PromptGlyph.cs) | Two dots, or the teal second-grip ring alone (#447: the ring now carries the label 'Grip to hold with both hands') |
| G7 | Arrow up / down | AimHigher, AimLower | CLARIFY | Same strokes as the Lunge prompt (ArrowUp) and close to Carry and Drop | Keep arrows here only if prompts go back to game text (U11); otherwise a curved arrow beside the ring |
| G8 | Ground glyph | NeedsGround | CUT | R19; also looks like the Drop prompt arrow | Remove |
| G9 | People glyph | FriendsFar, NeedsFriend, NoRevive | CLARIFY | Three meanings; R22, R42a, R52 go | No glyph on the remaining NeedsFriend marks |
| G10 | Padlock glyph | NotHere, Blocked, Locked, Petrified | CLARIFY | "Not here", "something in front", "locked" and "stone" in one icon; shown for food away from the mouth | Padlock only for R26a/R36b; Blocked (laser) gets slash; R26b uses the mouth mark |
| G11 | Empty cup glyph | UsedUp, NotLit | CLARIFY | UsedUp goes; a cup for "not lit" is a guess | Flame outline for NotLit |
| G12 | Weight glyph | TooHeavy | CUT | Dead | Remove |
| G13 | Wavy glyph | Spoiled | CUT | R40 | Remove |
| G14 | Danger `!` | WouldPetrify, DangerSoon | KEEP | Well known, two kept users | none |
| G15 | Teal valid spot (double ring, line, chevron) | Any refusal with a `DenyHint` spot | CLARIFY | Shown also for game rules (stamina bar on the wrist, friends) | Only for reach, angle and "put the hand here" |
| S1 | Refused note (falling) | Every Deny and Hover | KEEP | Core refusal sound | Not on hovers (S8) |
| S2 | WouldWork note (rising) | After a refusal with a spot; also stash, air jump, pal jump, morale boost, lesson step done (PackStash.cs:159; BodyFeedback.cs:449; SocialHands.cs:1082; UI/Status/StatusPatches.cs:82) | CLARIFY | Means both "try there" and "done" | Keep as the success chime only; drop it after refusals; cut it from morale boost (game shows it) |
| S3 | Notice bell | Inform, wall cue, controller lost, credits skippable, lunge/struggle prompt | KEEP | One meaning | Fewer users after R53a cut |
| S4 | Transmit | Push-to-talk open/close (VoiceRuntime.cs:246) | KEEP | Clear | none |
| S5 | Cancel (soft fall) | Released early, wheel closed on nothing, grip unlatched, sugar crash (InteractPatches.cs:108; RadialWheels.cs:345, :363; GripToggle.cs:68; Locomotion/EnvironmentCues.cs:263) | CLARIFY | A falling two-note like Refused (440→392 vs 520→390) | Silent, or a single short click |
| S6 | EndStop knock | Spool, zoom, cannon, rope end, passport cover | KEEP | Clear | none |
| S7 | Danger tremble | Lava sting, danger warnings | KEEP | Clear | none |
| S8 | Hover start sound | Each new hover, once per reason and hand per 0.9 s (AffordanceRuntime.cs:432-435) | CUT | Sweeping a hand across rock plays a stream of refusal notes | Hovers silent |
| H1 | TICK | Notices, contact, every new prompt target, menu hover, slice hover, climb hover, detents | CLARIFY | One pulse for "here", "hello" and "step" | Cut the new-target tick (U12) and the climb-hover tick on release (#172) |
| H2 | THUNK | Grab, place, holster, stash, toot | KEEP | Clear | none |
| H3 | DENY triple | Every refusal | KEEP | Clear | Once per attempt only (already) |
| H4 | SLIP triple | Torn off a hold (PhysicalInteraction.cs:2865, :3098) | CLARIFY | Three pulses 70 ms apart like DENY, only fading | One longer fading buzz, see #172 |
| H5 | RAMP | Holds that fill | KEEP | Clear | Keep off non-fills, see #172 |
| H6 | ALARM lub-dub | Danger, lava, cracking piton, breaking anchor | KEEP | Clear | none |
| H7 | RUMBLE | Environment, landing, shakes | KEEP | Immersion, not a cue; covered by #172 | none |
| H8 | Low-stamina beats | Heartbeat off the wall, alarm beat on a rope or wall under 15 % (BodyFeedback.cs:267; Climb/ClimbHands.cs:305; PhysicalInteraction.cs:2871) | CUT | Game's stamina bar, plus StatusAlerts' own tick (UI/Spatial/StatusAlerts.cs:49): three cues for one bar | Keep StatusAlerts only |
| U1 | Reason labels (first time) | First firing of each reason (AffordanceRuntime.cs:297-310) | KEEP | The legend for the glyphs | Only for kept reasons |
| U2 | Hint line ("next step") | Under every label (Core/Affordance.cs:252-302) | CUT (teaching lines) | "Rest to recover", "Free a pocket first", "Gather everyone here", "Take the pack off first", "Push or roll it", "A campfire lowers it", "Keep them safe instead" teach PEAK | Keep hints only for kept reasons ("Use your other hand", "Move 0.6 m closer") |
| U3 | Red tint (held item, UI graphic) | Any at-hand refusal (AffordanceRuntime.cs:315-327) | CLARIFY | Doubles the ring for every refusal | Keep for placement only (U4) |
| U4 | Red placement ghost | Piton preview refused (SpikeCue.cs:94, :182) | KEEP | The game's preview, refused | none |
| U5 | Edge copy of a ring | Refused spot out of view (Core/AffordanceCues.cs CueEdge; AffordanceRuntime.cs:758) | KEEP | VR field of view | none |
| U6 | Reach ray | While a hand points to interact (AffordanceRuntime.cs:581-665) | KEEP | Reach from the hand | none |
| U7 | Hover rings | Pre-emptive "can't" while aiming | KEEP | Before a VR attempt | Silent (S8); only for kept reasons |
| U8 | Climb chalk ring | Where a grip would catch (Climb/ClimbHover.cs) | KEEP | Stands in for the flat climb reticle (A/CharacterClimbing.cs:581) | none |
| U9 | Aim line | Finger on trigger of an aimed tool (Aim/AimReticle.cs) | KEEP | Aim from the hand | Its red state replaces the press refusal (R43, R44) |
| U10 | Hand reticle | `UI.HUD.Reticle` Hand (UI/World/HandReticle.cs) | KEEP | Game's reticle moved to the hand | none |
| U11 | Prompt verb glyphs (D8) | Every hovered target (UI/Spatial/TargetPrompt.cs:239; Core/PromptGlyph.cs) | CLARIFY | Invented pictures for words the player knows (EAT, CARRY, OPEN); they hide the campfire text and share strokes with refusal glyphs | Show the game's own localized prompt text by default |
| U12 | New-target tick | Each newly hovered target (TargetPrompt.cs:370) | CUT | GripGlow already lights it; fires constantly | Remove |
| U13 | Button labels | Held item's prompts by the hand (UI/Spatial/ButtonLabels.cs) | KEEP | Game's prompts with VR button names | none |
| U14 | Controller ghosts | While a button hint shows (UI/Controllers/) | KEEP | Which physical button | none |
| U15 | Grip glow | What a free hand would grab (UI/Spatial/GripGlow.cs) | KEEP | Game's highlight for the hand | none |
| U16 | Held gauges | Rope length, fuel arc, throw bar on the item (UI/Spatial/HeldGauges.cs) | KEEP | Game readouts moved | none |
| U17 | Wrist HUD and extras | Stamina, hotbar, mute, voice, quicksave on the wrist (UI/World/HudLayout.cs; UI/Spatial/WristExtras.cs) | KEEP | Game HUD moved | none |
| U18 | Status alerts | Low stamina or new affliction pulses the wrist bar (UI/Spatial/StatusAlerts.cs) | KEEP | The bar is out of sight on a climb | Sole low-stamina cue (H8) |
| U19 | Amulet pips | Air-jump charges on the wrist (UI/Status/AmuletPips.cs) | CUT | The flat game shows no charges | Remove, or opt-in |
| U20 | Peripheral rim | Status tint at the view edge (UI/Status/PeripheralRim.cs, StatusRuntime.cs) | KEEP | Replaces the game's screen overlays | none |
| U21 | Wall cue | Head in rock, view black (Rig/WallCue.cs) | KEEP | VR only | none |
| U22 | Emote hint | Thumb on the ping/emote button (UI/Wheels/EmoteHint.cs) | KEEP | VR long-press binding | none |
| U23 | World banners | Game titles and "fog rises" cards (UI/Spatial/WorldBanners.cs) | KEEP | Game's own | none |
| U24 | Danger rings at the feet | Falling far, bridge breaking, passing out (BodyFeedback.cs:199, :206; EnvironmentCues.cs:91) | CUT | The flat game gives no warning; the bridge shakes and the view darkens on its own | Keep the haptic only, per #172 |
| U25 | Hold rings | Hold fill, quarter ticks, emote hold (UI/HandWidgets/HandWidgetsRuntime.cs; TargetPrompt hold ring) | KEEP | Holds are VR gestures | none |

## Counts

126 rows: 54 KEEP, 47 CUT, 25 CLARIFY.

| Kind | Rows | KEEP | CUT | CLARIFY |
|---|---|---|---|---|
| Refusal and notice reasons (R, split by context) | 70 | 24 | 36 | 10 |
| Ring glyphs (G) | 15 | 1 | 5 | 9 |
| Cue sounds (S) | 8 | 5 | 1 | 2 |
| Haptic patterns (H) | 8 | 5 | 1 | 2 |
| Other surfaces (U) | 25 | 19 | 4 | 2 |

Three reasons (TooHeavy, CantCook, FuseLit) have no production raiser. Only one of the 15 ring glyphs (`!`) stays as it is. Most of what PeakXR moves from the flat HUD into VR (U rows) stays; most of what it adds on top to explain PEAK rules goes.

## Overlaps: one event, several cues

- **A refusal stacks up to eight channels** (see the first section). Proposed budget: ring with glyph, one sound, one haptic. The teal spot only where the hand should go. Tint only for placement ghosts.
- **Hover then Deny on the same thing**: wall grip (PhysicalInteraction.cs:2561-2565 then :1036/:1063/:1070), piton (SpikeCue.cs:164/:189 then :166/:181), laser and poke on a locked control (LaserPointer.cs:207/:218 then :372/:375; MenuPoke.cs:157 then :171), fire (FireGestures.cs:232 and :234 in one frame), pack (PackStash.cs:188 then :150), aim line then trigger (AimReticle.cs:102 then UseDenial.cs:26). With silent hovers the press refusal can drop to haptic only when its hover ring is already showing.
- **One pickup, up to three PocketsFull refusals** (PhysicalInteraction.cs:1232, :1328, InteractPatches.cs:422), then Occupied on another hand (#162).
- **Locked passport button**: LaserPointer.cs:375 and PassportLockPatch.cs:37 both deny the same press.
- **Low stamina**: DenyStamina ring, buzz, wrist raise, then a StatusAlerts tick (StatusAlerts.cs:22-49), plus heartbeat and climbing alarm beats (H8).
- **Notice pairs**: Contact plus Inform on every world notice (WorldHolds.Notices.cs:84-85, :173-174) and statue touch (RespawnStatue.cs:88-90, :161-163); lid Inform plus Mark in one frame (LidGesture.cs:176-177); credits Contact on both hands plus the bell (RunFlowRuntime.cs:471-475); TargetPrompt hover tick plus Contact for the piton prompt (:370, :440).
- **Success doubles**: THUNK plus WouldWork on stash, air jump, pal jump; THUNK plus chord on a morale boost (StatusPatches.cs:39, :82).
- **Refused key**: VRKeyboard.cs:541 denies and :614 still ticks.
- **Fall and passing out** can both raise Danger on the off hand in one frame (BodyFeedback.cs:199, :206).

## Fires too often

- Hover sounds while sweeping a hand over rock (S8).
- ItemWouldDrop per frame near every wall with a big item (R25); PackWouldDrop per frame while carrying (R35).
- New-target tick on every hovered target (U12), and the climb-hover tick when a hand leaves rock (#172).
- Render-scale notice per adaptive step (R53d).
- Cooking danger train while holding food over a fire (R47b).

## Reversals of earlier decisions

`docs/research/vr-affordance-audit.md` ranked stamina gates (rank 4), friends far at the campfire (6), full inventory (7), rope shooter ground and ammo (10), used-up items (12), holster rules (15) and slack rope (16) as cues to build, under "no silent failure". This audit cuts the reason layer of each and keeps at most the press haptic. That follows the narrower principle set on 2026-11-28. Rank 1 (wall angle and reach), 3 (piton reach), 5 (interaction reach), 8 (two hands), 11 (vine pitch), 13 (spool range) and 14 (opening the hand) stay.

## Open questions for the user

1. Does the bare DENY haptic stay for CUT reasons on a press or grip the hand made? Recommended: yes, once per attempt, no ring or sound.
2. Should the prompt show the game's own text (U11) instead of PeakXR's verb glyphs? Recommended: yes. It brings back the campfire's missing-player list and removes ten invented glyphs, some of which clash with refusal glyphs.
3. WouldPetrify and the lethal-item block (R47a, R56) refuse uses the game allows. Keeping the cue is clear; whether PeakXR should block at all is a parity question beyond this audit.

## Not checked

- No in-headset look: the clarity calls on glyph shapes come from the stroke data in `Core/AffordanceCues.cs` and `Core/PromptGlyph.cs`.
- Haptic intensity and timing are left to #172; this audit only flags meaning clashes.
- Call-site lines come from a grep inventory; the sites behind CUT verdicts were spot-checked, the rest were not each opened.
- Reasons picked inside Core helpers (`StowRefusal`, `CookCheck`, `BlockReason`, `WheelRefusal`, the PackStash verdicts, `TraversalRefusal`, `SocialIntent`) are filed under the reason they return, not listed per helper.
- U rows cite the file that draws each surface; their trigger conditions are in each file's header comment, not given line by line.
- Two facts behind the CUT verdicts were read in code: TargetPrompt sets all prompt text to alpha 0 in VR with `UI.ActionHintText` off (UI/Spatial/TargetPrompt.cs:239-240), and a button label shows only while the game's prompt object is active (UI/Spatial/ButtonLabels.cs:176-178), for a while after it changes and while the player looks at the controller (Core/SpatialUI.cs:199-203). The credits' 20 s is the game's rule (A/PeakHandler.cs:231).

## Implemented on feat/cue-trim

Built on master `c16ad599`. Both open questions above were answered yes: a CUT reason keeps the bare DENY haptic, once per attempt, and the VR prompt shows the game's own text. What changed, by area:

- One budget in Core. `CueBudget` (Core/Affordance.cs) holds the rules. `HapticOnly` lists every CUT reason, the retired ones and eight partial reasons (CantUse, TooSoon, PackFull, CantSwitch, Blocked, Locked, NotNow, NeedsFriend). The few KEEP sites with a partial reason opt in through `Affordance.DenyKept`, `DenyKeptAtHand` and `keep: true` on `Hover` and `Inform`. A site that was missed therefore falls back to fewer cues. `Tints` is true only for InTheWay, and `SoundFor` gives a coaching mark no sound. Placement ghosts keep their own red path.
- What a haptic-only refusal does. It plays the DENY triple (or SLIP, per `DenyHaptics.For`) once per attempt and writes a capture and a log line. It draws no ring, plays no sound, and shows no label, hint, tint or teal spot. Hovers, informs and marks of such a reason do nothing. NoStamina also pulses the wrist bar (`StatusAlerts.Raise`).
- Coaching marks get their own reason, `DenyReason.Coach`: a teal ring with no glyph. `Affordance.Mark(left, pos, hint, text)` draws it each frame it is called, with no haptic. A one-shot `Inform` with Coach adds one TICK, with no bell and no pin. A Coach cue with no text draws no label and leaves its first-time bit unset.
- Nothing is renumbered. ItemWouldDrop, Stowed, Dropped, PackWouldDrop, TooHeavy, CantCook, FuseLit, UseOtherHand and Revived keep their slots. Nothing raises them, and they have no label, hint or glyph. FriendsFar and NoRevive stay as Core return values with no cue. `CueGlyph` gains `None` (no strokes) and `Flame` (NotLit). Glyphs that no reason maps to any more keep their index and strokes.
  - Later (#211): TooHeavy is back for the snowball (R39). A grip on a ground snowball grown past the size the game lets a hand lift (the game blocks its pickup) gets the DENY triple once per attempt. TooHeavy leaves the retired reasons and joins `CueBudget.HapticOnly`, so it draws no ring, label or glyph; its label text ("Too heavy") is back in `DenyText` and it still has no hint.
- Runtime. Hovers are silent. No would-work note follows a refusal. The held item and UI graphics are no longer tinted. The cancel sound is one soft 1200 Hz click. SLIP is one 0.23 s buzz fading from 0.5 to 0.22. Danger at the feet (falling, the bridge, passing out) is the ALARM train alone.
- Prompt (U11, U12). In VR, `TargetPrompt` shows the game's prompt text, and the Hold ring is the only glyph left. A plain pickup with its name hidden stays glow-only. The verb glyphs, the wrist struggle glyphs, the new-target tick and the campfire text patch are gone. The struggle prompt gives one Contact per hand.
- Removed. The world notices (R53a: cannon shot, flag, checkpoint, countdown ticks, emote played), the heartbeat and climb ALARM beats (H8; StatusAlerts now ticks while climbing too), the amulet pips (U19), `MoraleBoostTextPatch` (the game's MORALEBOOST word shows again), the render-scale notice, the cooking danger train and the FriendsFar friend marks.
- Self-test. Steps judge a haptic-only refusal with `ExpectBuzz` (`CueCapture.Buzzed`). Hovers and marks are read with `AffordanceRuntime.HoverDrawn`. The amulet-pips and heartbeat steps are gone. `docs/testing.md` has the details.

### Correction to R20

The audit said the vine labels were inverted. They are not. The game accepts a shot only while the vertical part of the aim lies between -0.7 and 0.5 (A/VineShooter.cs:82-87). `UseDenial.Why` (UseDenial.cs:98-118) returns AimLower above 0.5 and AimHigher below -0.7, which is correct. The confusion came from AimHigher having three meanings:

1. Vine and chain shooter: it points too steeply down, so raise it.
2. A low grip on a closed suitcase (LidGesture.cs:176-177): grip higher, on the lid edge.
3. The summit altar (WorldHolds.Summit.cs:187-191): reach up to the higher socket.

Its first-time label, "Too steep down", fitted only the shooter. Now the lid and the altar draw a Coach mark, a teal ring where the hand should go. The arrows and the aim text belong to the shooter alone: AimHigher reads "Aimed too low" / "Point the shooter higher", and AimLower reads "Aimed too high" / "Point the shooter lower".

### Correction to R12

KeepHolding is not about a timed hold released early. Its only raiser is the hammer (Tools/SpikeHammer.cs:99-100): every strike is in, and the cast still fills at the capped pace. It is neither a refusal nor a cancel. `ParityFeedback` now draws it as a `Hover` each frame it is reported. That is a white ring (the prompt hold ring's colour) with the dark rim and no glyph. It plays no sound and no haptic, and it goes once the spike is in. The hover's "Keep holding" label still shows. `vr.44d-hammer-spike` checks it with `HoverDrawn` and checks that the hand stays quiet.

### Assumptions made while implementing

- TooSoon keeps the Wait glyph. Its only kept raiser, a bug report still being written, is a real wait. NotNow shares the glyph.
- HandsFull (R15, R49). The merged cue is HandsFull with a slash and `DenyHint.OtherHand(left)`, a teal spot on the free hand. UseOtherHand is retired, and HandsFull reads "This hand is busy" / "Use your other hand".
- NeedsTwoHands while holding an item. The refused hand gets DENY and the free hand gets the Contact TICK, once per attempt. The visible part is the second-grip ring with its label (#447, which reverses #252's ring-only for the text), which the refusal forces on for the refusal's fade. When the item has no second-grip spot, a Coach mark sits at the item centre for that fade. With the laser shown or `UI.ActionHints` off, only the buzz and the tick remain.
- NeedsTwoHands at the give-up chord (Social/SocialHands.cs, one grip closed while passed out) stays haptic-only and was not edited. No item is held there, so no second-grip ring can show. The DENY on the gripping hand and the TICK on the other hand already say "both hands", and the give-up ring is the visible part. This settles R6's "needs a cue" as "the other hand's tick is the cue". If players miss it in the headset, a Coach `Inform` on the free hand, as the carry nudge has, is a one-line follow-up.
- Carry nudge (`SocialHands.NudgeCarry`). The other hand gets a Coach `Inform` at the spot it should grip, with no refusal.
- The wrong piton slot (Tools/SpikeCue.cs) is a VR hold mismatch, so it stays KEEP: the hover is kept, and so is the press refusal with its ring at the slot that works, with no tint.
- The face-only trigger with the head untracked (Physical/HeldGestures.cs) is PeakXR's own refusal (`TriggerRefused`). A flat player would just use the item, so it stays KEEP, as NotNow, or as WouldPetrify when that applies, and loses its held-item tint.
- A bare grip on a skeleton (`SocialHands.Skeleton`, CantUse) is CUT. The game gives no feedback there either (A/Skelleton.cs:58-63).
- `PhysicalInteraction.PickupSwapped` stays a HappenedHere system notice.
- NoPath also covers a pointed backpack hidden behind a low wall (Core/PackDrop.cs). It goes haptic-only along with R43, except at the pointed pack: an armed point takes the free hand's trigger from the held item, so PackStash keeps the hover and the press refusal for every verdict there (PackFull too). The hand-in-pack stash and the belt slot stay haptic-only for PackFull.
- Later (#257): a copy of the game's backpack wheel in the world, picked with a hand laser, replaces PackStash, the pointed pack and the screen wheel. The same rule carries over: a wheel slice's refusal keeps its whole cue for every reason (`PackPanel.Refuse` through `Affordance.DenyKept`), since the wheel takes the grip or the release from the held item. That includes the Wear slice's refusals on a ground pack (PocketsFull, NotWhileClimbing, TooSoon). The game's own wheel sounds stay beside the haptics: the hover sound on a slice and the equip sound when a slice's icon changes. The new PocketFull (a filled pocket while another is free) is a mod-only gesture, so it is never haptic-only and draws the slash. The carry's own refusals (PocketsFull on a ground grip, NotWhileClimbing at the shoulder) follow the budget.
- Later (#270): `OutOfSight` (an item the pointing hand sees but the eyes do not) is a mod-only refusal on an attempt, so it keeps the full cue and draws the slash; `CueBudget` is unchanged.
- Later (#451): `ReachToward` (a grip nothing took while an open hand pointed at a friend in trouble whom the reach-out had not armed) is a mod-only refusal on an attempt, so it keeps the full cue, with the would-work ring on the friend's nearest part; `CueBudget` is unchanged.
- Later (#451, 2026-12-22): `ReachToward` and the teal ring on a friend's hand are gone, because an open palm held out is the reach and no grip is asked for. A reach that cannot work still gives its reason (HandsFull, OutOfReach, WrongAngle) once, after 0.4 s. The same hand then stays quiet about the same friend and reason until 10 s have passed in which that reason would not have played, so a resting stance hears it once. A grip asks on purpose and is always answered: with empty hands it clears the wait, and with an item in the other hand it gets HandsFull at once. `CueBudget` is unchanged.
- Morale boost. `MoraleBoostTextPatch` is deleted, so the game's MORALEBOOST word plays as in vanilla. `MoraleBoostPatch`, the controller pulse, stays.
- Credits. The skip-ready moment gives one Contact on the off hand, plus the bell.
- World notices (R53a) are removed. The statue touch keeps its Contact, and a lit cannon keeps its fuse progress ramp on the off hand.
- Amulet pips (U19) are removed rather than made opt-in.
- #162. The one-cue fix is already on master (`4adf816f`). This change also makes the PocketsFull reports a single buzz.
- Keyboard (R17b). `VRKeyboard.Press` returns whether the key took effect, and a poke ticks only on an accepted key. A refused key gets its kept PackFull cue and no tick.
- CantSwitch has no hint line. The lone-spectate refusal fires when there is nobody to point at, so its first-time label alone covers the spectate sites.

### Known gap

The NotHere hint, "Start it from the title", fits the training island's row. It is wrong for the two other NotHere raisers: the rope pump on someone else's rope (Climb/ClimbHands.cs) and the invite kiosk online (UI/Lobby/InviteNote.cs). The gap predates this branch. The hint stays so the refused start's test (`PracticeTests`) holds. A per-site hint text is the fix.

## 2026-12-28: hints at their target

A second audit asked which "put your hand here" cues a player can read. The belt slots, the grip glow and the friend prompts explained themselves. Most teal rings did not, and most coaching texts existed in the code but never showed at default settings. Every hint is now one plate over the thing it is about (`docs/design.md`, "Hint plates"), and a refusal always says why and what to do.

This replaces the ring, glyph and label parts of the verdicts above. `CueBudget` is unchanged: what was haptic-only still is. Hovers before an attempt stay small red rings.

| # | Before | Decision | Replaces |
|---|---|---|---|
| 1 | "Grip to hold with both hands" showed for almost every item, also while eating, cooking or stowing | Only for an item that is aimed or needs both hands under `Interaction.RequireTwoHands`, never while the item is busy. The text says what the second hand is for: to use it, or to steady your aim. The join itself is unchanged | Narrows #447, and with it R6: the label for every two-hand item |
| 2 | A suitcase marked the low grip, which opens it with no lift, and said nothing to a hand waiting on the lid | "Lift" on the lid once the hand has stopped rising for 0.5 s and the timer waits for it, in place of the case's own bar. The low-grip mark is gone | The lid mark of #127 |
| 3 | "Hold still", "Raise your hand", "Touch and lift thumb" needed `UI.ActionHintText`, which is off by default; the lid, altar socket, boarding card and carry marks had no text at all | Each says its text at its target whenever `UI.ActionHints` is on. The Book of Bones speaks at the skeleton. "Let go to stow" is gone, because the belt cell shows it | "Keep as teal marks" |
| 4 | A healing item said it heals you while the trigger would heal the friend you aim at | The friend's plate ("heal" and their name) shows before the pull, and the item's own steps aside | #415's ring |
| 5 | The feed ring showed on a friend whenever food was near them | The plate shows only when the item is held out, when its trigger could also be used on yourself, or once the use runs. The hand-over rules are unchanged | #415's ring |
| 6 | The trigger on food put a ring at your own mouth, too near to see | The plate over the food comes back with "hold it at your mouth"; a hand too low is told "Raise your hand" | The mouth ring |
| 7 | A torch resting by an unlit campfire showed a red "too far" ring | A navy plate on the fire, only while the flame comes closer; an unlit torch is told to light first | Both red hovers |
| 8 | The boarding card's ring showed from 3 m and did not say that it starts the run | A plate from 0.6 m with the pass's own Start text | The slot ring |

The known gap above is closed: a site whose stock next step would be wrong brings its own text (Core `HintText.Refusals`). `UI.FirstTimeRefusalLabels`, `UI.SeenRefusals` and their reset button are removed, because the reason is always written.

Only a headset can judge how often the pickup plate shows while walking, and whether 4 s for the held item, 0.3 s before a pickup's plate and 0.5 s before "Lift" feel right.
