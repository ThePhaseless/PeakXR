# Changelog

Numbers like #355 are issues at https://github.com/ThePhaseless/PeakXR/issues. Releases before 0.4.0 are listed at https://github.com/ThePhaseless/PeakXR/releases.

## 0.6.0

### New

- At menus without your scout's hands (the title, a menu while spectating) your controllers now look like the real ones, with their own colours and letters, and the scene's light and shadows fall on them. The models come from your OpenXR runtime; SteamVR offers them. Where the runtime has none, you see a plain dark controller without letters, now lit by the scene too. A button you press still turns amber. `UI.ControllerModel` turns these off together with the see-through controller at button hints, which looks as before.
- Training island: a small beach with a campfire where you learn the VR controls by using them. Start it from Settings, Help, Training, or say yes when the title asks once. A signpost or a row in Help starts a lesson, a board shows the steps and a bar fills as you do them. The moves that take a knack, such as going from a rope to the rock, are done three times. There are six lessons, and you can repeat each of them: First steps, Hands and items, Climbing, Camp, Team (with a friend the game moves for you) and Tools. The island runs solo and offline and changes no badges, stats or quicksave. It replaces the VR Guide: its demos and the practice in the airport are gone.
- "Find a setting" in the VR settings: type part of a name and only the rows that match stay, the Advanced ones included. (#455)

### Changed

- Hints now stand on a small plate over the thing they are about, and all look alike. The first line says what happens, the next ones how, with the button drawn as a key. While you hold, a bar fills on the same plate where a ring used to.
- A refused action says why and what to do instead, every time, on a dark red plate. Before, the reason showed only once per kind. `UI.FirstTimeRefusalLabels` and its Reset button are gone.
- The labels and the see-through controller at your hand are gone in play. Take an item and a plate over it says for a few seconds what it does and how. The switch is still `UI.ButtonLabels`, now called "Held item hints".
- An item you are about to pick up shows its name again. `UI.TargetNames` is on by default, also for a saved config that has it off; turn it off again to see only the glow.
- With `UI.ButtonLabels` or `UI.TargetPrompt` off, or `UI.Hand.ProgressRing` on Hud, the game's own prompts or ring are on the HUD instead. `UI.Hand.ProgressRingSize` is removed.
- The hint to use both hands shows only for launchers and for items that need both, and not while you eat, cook, stow or feed. (#447)
- Suitcases: a hand that waits on the lid is told to lift.
- Feeding and healing: a plate on your friend names what they get before you pull the trigger, if that trigger could also use the item on you. Food at rest beside a friend shows nothing. (#415)
- "Hold still", "Raise your hand" and the other coaching texts now show by default; `UI.ActionHints` turns them off.
- A torch at rest beside a campfire no longer shows a red ring, and the boarding card's hint shows only near the pad and says that it starts the run.
- The settings in VR are one window with a new look. The game's sections and PeakXR's stand in one list on the left, all rows in one list on the right, and each PeakXR row says in its own line what it does. A click on a section takes you there. The game's own settings have the same rows, with the game's names, choices and order. PeakXR's Controls and Graphics are now called VR controls and VR graphics. (#455, #463)
- Numbers in the VR settings have small and big plus and minus buttons, a wide bar you can press or drag, and a number pad that opens from the number. With a gamepad, left and right on the bar change the number.
- Short choices in the VR settings are buttons, such as Off and On, where you used to open a list.
- The keyboard in the headset has the same look. A laser click between the keys or on its edge no longer goes through to the menu behind it and closes it.
- A setting of another mod that cannot be drawn in VR now shows its name and "Can't be shown here.", and the settings around it keep working.
- When VR stops, the game's settings page is its own again and the VR tab shows the same list with PeakXR's sections.
- PeakXR starts VR through OpenXR only; Valve's OpenVR plugin is gone. If OpenXR does not start on your PC, the game now plays flat where 0.5.0 tried OpenVR next.
- Your old settings carry over. `Mode = OpenVR` in `PeakXR.Preloader.cfg` becomes `Mode = OpenXR` once, and the launch option `-peakxr-openvr` does the same as `-peakxr-openxr`; the log has a warning for each. `OpenVRFallback` and `XR.FallbackToOpenVR` are removed from the config files. The first launch deletes the OpenVR files 0.5.0 left in the game's data folder.
- On Windows, a headset on SteamVR works even when another OpenXR runtime is active: PeakXR picks SteamVR's runtime for the game only and leaves your system setting alone. If PEAK runs as administrator, OpenXR ignores that choice and SteamVR has to be the active runtime.
- On Linux, SteamVR has to be set as the OpenXR runtime (SteamVR settings, OpenXR, "Set SteamVR as OpenXR runtime"). Otherwise the game starts flat, and the `[detect]` line in the log asks about it.
- On Windows, a launch with SteamVR running and the headset off can wait up to 10 s before the game goes on flat; it was 4 s. With SteamVR stopped there is no wait.
- When SteamVR quits during play, the game always keeps running flat. On OpenVR it used to close.
- Foveated rendering now works on Direct3D 12 and Vulkan, in the middle of your view or following your eyes on a headset with eye tracking. It needs an RTX 20 or RX 6000 card or newer. Before, it changed nothing on Direct3D 12 and filled Unity's log with errors, and it stayed off on Vulkan with most headsets. With the default `Render.Foveation` 0.5 the edges of your view are now coarser; menus and text stay sharp. Turning it on or off applies at once. While it runs, `Render.MSAA` is held at 1, now on Vulkan with any headset too. (#225, #6)
- On Direct3D 12 the loading picture stays up in the headset while the game loads. Before, a level load could leave the headset without a new picture for over 4 s. The loading room now stays in place when you turn your head, but its ring still stops during the longest part of a load. Direct3D 11 and Vulkan work as before. `XR.KeepPicture` in the config file turns it off. (#434)

### Fixed

- The flight to the island plays to its end in VR. The loading room used to close as soon as the level was ready, so on a fast PC you never saw the question marks that take the plane's place. Now it stays until the flight has faded out, as on the flat screen, which puts you on the beach about 3 s later than before. After a load your scout does not react to the sticks until you see it. (#231)
- The long stop while the level wakes no longer freezes the plane in mid-air: it now falls on the question marks. If you host for friends, the level still wakes as soon as it is loaded, because they wait for you, and the stop can hit the plane. (#434)
- The question marks, the red route and its dots are as much larger as the plane, and the LOADING text runs just over the route again. (#231)
- From a rope, vine or chain to the rock: close your free hand on the rock, then let the line go, and that hand holds you. Before, the grip on the rock was lost without a sign and you fell.
- Opening your hand drops the item it picked up, also one that had lain untouched since the level loaded. Some of those stayed in the open hand.

If you update by hand, delete `BepInEx/plugins/PeakXR` and `BepInEx/patchers/PeakXR` before you copy the new version.

## 0.5.0

You can play this version with friends who still have 0.4.0.

### New

- Each time VR starts, PeakXR asks you to stand straight and pull the trigger, then measures your eye height over 2 s and shows it. The other trigger skips it, and `Camera.CalibrateHeightOnStart` turns it off. (#456, #426)
- The first time you start in VR, the title opens a short setup page in the VR tab: comfort preset, turning, seated play, main hand, foveated rendering and anti-aliasing. Your current values are already picked, and leaving the page by any route counts as done. Players coming from 0.4.0 see it once too, with their own values kept. You can open it again under Help, VR setup. The practice offer comes after it. (#455)
- You can set your item belt: Belt size, Belt height and Belt distance are under Items > Belt, and they are the second step of the VR setup page. Hold the trigger on a slider and look down, and the belt moves as you drag. It shows on the title screen too, and while you are on these pages it shows even with `Inventory.SlotGhosts` off. (#462)
- Put your belt in your own order: let go of an item at any belt or chest slot and it stays there. Over an item already there, the two change places. Only you see the order; a new run starts with the game's. (#444)
- Your backpack has its own belt slot beside the item slots, on your main hand's side. Grip there to take the pack, let go there to put it back on, or let go of an item there to pack it. It shows only while you have a pack. `Inventory.BackpackSlot` (Items > Belt) turns it off, and the shoulder still works. (#464)
- The VR tab is one page in the settings window instead of a list of 21 config sections. Its seven categories (Comfort, Controls, Graphics, Interface, Items, Players, Help) stay in a column on the left, and the open category's pages are in a row above the settings, so any setting is two clicks away. A strip at the bottom explains the row you point at in one sentence. Fine-tuning settings sit behind an Advanced button on each page. (#455, #463)
- The see-through controller model moves with your real controller: trigger, grip, stick and buttons follow your fingers. A pressed button turns amber. The button a label means stays blue and turns green when you press it (a stick or touchpad when you click it). On controllers that sense touch, a small white dot with a dark rim shows where a finger rests. (#466)
- On a Steam Frame, the see-through controller is the real Steam Frame controller, read from your own SteamVR. A, B, X, Y, each D-pad direction and the bumpers move and light on their own. When PeakXR runs on OpenVR, B, X and Y light together, and so do the D-pad's up, left and right; the button labels there now name the Frame's buttons too, and a resting thumb no longer brings up the emote picture or the ping's dots. If the model cannot be read, a stand-in controller shows as before. (#467)

### Changed

- In VR the game's own settings tabs use the whole settings window, with larger text, and tabs, dropdowns and number boxes show clearly what your laser is on and what you press. The game's settings look the same as before without VR. (#463)
- The belt and chest slots follow you, not your character. They no longer drift ahead when your character stands a little off from you. The belt also sits 5 cm farther out by default. (#441)
- Belt slots show icons only; the 3D ghost of the item you hold is gone. A slot with no fill has its item put away, white means the item is in your hand, and grey means your hand is about to take or put something there. When you swap two items, both slots show their new icons before you let go. A red frame means the belt is full or doesn't take that item. The controller ticks once for each slot you could let go at. (#445)
- A backpack in your hand goes on your back when you let go of it slowly over the item slots, also one you took off your back, which used to drop there. A throw still throws it. (#464)
- `Inventory.SlotRadius` now goes from 0.08 to 0.13 m (it was 0.06 to 0.25) and `Inventory.SlotHeight` 15 cm up or down (it was 25). A saved value outside the new range moves to its nearest end. If you put the belt where your hand usually rests, letting go of an item there stows it. (#462)
- `Render.MSAA` is held at 1 (off) while foveated rendering is on and can run: on OpenXR with Direct3D 12 or Vulkan and a GPU that supports it. The saved MSAA value is kept and applies again when you turn foveated rendering off. On Direct3D 12 with default settings this changes the picture: foveated rendering now runs for the first time and MSAA is off, where 0.4.0 ran MSAA 2 and no foveation. On Vulkan, where both used to run together, MSAA is now off as well. Direct3D 11 and OpenVR cannot foveate and keep MSAA as set. (#6)
- A toss, a fall or a launch keeps you in your own eyes while you are awake, and the vignette closes in. When you pass out you still see your scout from outside. `Camera.DetachOnRagdoll` is now off and `ComfortEvents.Launch` is now a vignette pulse. A saved old default moves over once. For the old view behind your body, turn `Camera.DetachOnRagdoll` back on and set `ComfortEvents.Launch` to `ThirdPerson`. (#461)
- The pause menu and its pages are smaller: at the default size none is wider than 65° of your view. `UI.MenuWidth` is now 2.2 m (a saved 2.4 moves to 2.2 once), and the main page's text reads about 1.4° tall. Small text on the main, controls and accolades pages grows as far as its button or box has room. (#433)
- The reticle at your hand shows only over something that hand can use: what its grip would take, or rock in reach. Over plain ground or sky it is gone, and so are the game's reach, kick, boost, grasp, climb jump, rope, vine, spike and out-of-stamina marks there. A held launcher keeps its sight wherever you point it, because you aim with it. Set `UI.HUD.Reticle` to `Head` or `Hud` to keep the reticle on all the time. (#431)
- You feed and heal a friend from a normal distance. Hold food out about 40 cm from their mouth, or a bandage about 40 cm from their chest, keep still for half a second, and it starts. Or point the hand with the item at them from as far as the game itself lets you feed (2.5 m) and pull its trigger. A teal ring on their mouth or chest shows who gets the item and fills until they have it; with no ring, nothing is fed by itself. Food or a bandage in a resting hand does nothing by itself while you talk. From behind a friend both now say "Wrong angle"; before, a bandage worked from any side. Balloons, warp compasses and the healing amulet go to a friend only on the trigger. (#415)
- In VR the emote wheel shows all 16 emotes at once. The first page is the inner ring, where the wheel was before, and the second page is a closed ring around it, with pictures of the same size. Move your hand onto an emote or use the laser, then let go. The sticks no longer pick emotes or change the page. Without VR the wheel is as before. (#439)

### Fixed

- The emote wheel keeps its size. After you had pointed at an emote, it opened up to 9 % smaller the next time. (#439)
- Text in the settings was too small when you opened them, until you changed tabs. (#463)
- After VR stopped and started again, the game's Controls page showed no key names and yellow warnings on many rows. (#468)
- While one hand holds the open passport or the boarding pass, your other hand has the laser by itself. It no longer has to pull its trigger once first. Closing the passport or the pass gives the laser back to the hand that had it before. (#432)
- On Direct3D 12 with `Render.MSAA` 2 or 4, PeakXR no longer asks Unity for foveated rendering. Unity refused it in every pass there and wrote about 1,300 error lines a second to its log, so the picture stays the same. PeakXR now holds MSAA at 1 there instead, see Changed. (#6)
- On Direct3D 12 and 11, the perf line in the log names the GPU when the GPU misses the headset's frame budget. It used to blame the main thread on Direct3D 12 and judge nothing on Direct3D 11. (#6)
- Your character is your height from the moment you start. Until it had stood still on flat ground, PeakXR sized the world for a taller character, so you stood about 20 cm too low. (#426)
- The backpack spots over your shoulders now follow your own head, not your character. When your character walked ahead of you, their markers no longer show in front of your face, and an item let go near your mouth no longer goes into your pack. (#442)
- Passed out in VR, the give-up prompt names the controls to hold (both grips and both triggers), and closing both grips without the triggers tells you to pull the triggers too. The pass-out bar sits right above the stamina bar and its icons, wherever you show that bar, and the large dark sheet beside it is gone. (#437)
- On a Steam Frame, the labels by your buttons name the buttons you have: the left D-pad and the right B, X and Y. When you tap drop with nothing in hand, its label now shows every time and says which hand pings, such as "Ping: left D-PAD UP". With `UI.ActionHintText` on, the VR Guide's ping and emote captions name the button too. Left Touch, Reverb, Cosmos and Focus controllers show X and Y. Vive wands and WMR controllers, which have no such buttons, keep "Ping on the other hand", and their captions name the pad. (#448)
- The emote picture above your controller and the ping's aim dots no longer stay up while your thumb rests on the button. On a Steam Frame they show only while you press it. On other controllers a resting thumb shows them for about 1.5 s; lift your thumb and touch the button again to bring them back. (#438)
- The title menu no longer has a dark see-through panel behind it. The logo, signpost and buttons stand over the beach as they do without VR. The title's settings and first-time setup pages keep their background. The glow of the bright water no longer washes out the signpost's labels: the title scene has no bloom in VR. The PEAK logo has a stronger soft shadow, and the version text and studio logos are dark instead of white; both need `UI.TitleOnBeach` on, its default. (#435)
- When you grip a held item with your free hand, that hand now rests on the item's surface, whatever the item. Closed into the item, it used to sink in. Both hands still hold the item, and you can still pass it from hand to hand. (#452)
- Waving no longer plays the wave emote again and again, with a buzz in the controller each time, for as long as you keep waving. One wave plays it once. A raised hand held still no longer waves when you turn your head or walk. (#440)
- To help a friend up, hold an open, empty hand out with the palm toward them, with no grip and no ring to wait for. You feel a tick when you catch them. Draw the hand back or turn the palm away to let go. You can close the hand to keep hold; it lets go about a second after they are up. Reaching steeply down, turn the palm down to them: a hand hanging at your side no longer catches anyone. If it can't work, the hand says why once. (#451)
- When a friend pulls you up while you climb, you now walk onto the ledge by yourself as long as a grip stays closed, with no arm pull or stick, at rounded edges too. You used to be lifted past the edge and fall. (#451)
- Your character walks back under you when you stand more than 15 cm away from them. After a step that left them a little short, moving on by less than 15 cm used to leave them up to 30 cm away until you walked with the stick, while the step warning kept ticking for a step that never came. (#425)
- Campfires, torches, lanterns and other flames, and the Roots' spores, now look the same in both eyes. The game shapes them by where each eye is, so each eye saw a different flame. In VR they are shaped from the point between your eyes. (#5)
- The Warpsketball's stripes are one light colour in VR. The game paints a rainbow on them by screen position, so each eye saw other colours and they ran as you turned your head. `Render.SharedEyeEffects` switches this and the flames. (#5)
- The paper and wood look of menus and HUD panels no longer slides over them as you turn your head, and both eyes see the same. Panels keep the average tint and lose the fine grain and the darker patches; `UI.EvenPaper` switches it. (#5, #435)
- The end screen and menus no longer stay behind you when your laser happens to rest on a panel. They follow you again once you look or step away, and hold still only while you press, touch a control or type. (#8)
- The reticle at your hand no longer jumps to the far distance and back when your aim slips off an edge. It keeps its depth for a moment, then glides. The menu laser, the fingertip press and the reticle are hidden while the headset's own menu has focus. (#430)
- The teal ring on a held item's second grip now says what it is for: "Grip to hold with both hands". (#447)
- On Steam Frame controllers your scout's hands point where your own hands point. They used to point about 47° too low. Held items turn with the hands, so a torch stands upright when your hand is level. The laser, throws and shots go where they went before. If you set `Avatar.HandPitch` to tilt the hands up, put it back to 0, because it now adds to the fix. Other controllers are unchanged. (#423)
- With your hands close to your body, your elbows hang down instead of rising over your fists or standing level with your hands. (#424)
- The climbing rope on the airport's wall is back after a run when the host plays in VR, and friends without VR see it too. The game hangs it only when you first join a room, so on every later visit the wall was bare. When the host plays without PeakXR in VR, it still is. (#453)
- What glows is what your grip takes, on every controller and with your finger on or off the trigger. An open hand aimed at an item lights that item, not the one you look at. What you look at glows only while neither free hand aims at something of its own, and it stays dark when no grip would take it, such as with both hands full. (#429)
- With both fists closed and the right one aimed at an item, the item no longer lands in the left hand, and the hold ring and its ticks no longer play there. (#429)
- Landing from a jump no longer stretches the reticle at your hand into a wide bar. (#431)
- Food held to a friend's lips feeds them. The spot it had to reach was inside their neck, 43 cm behind the mouth you see, so you had to push the food into their face. The spot for bandages was inside the chest too. (#415)
- A bandage on your own chest or forearm treats you, also right next to a friend. (#415)
- The ring on loading screens, and the recenter ring at the title, have sharp edges. The game's ring picture they used is blurred itself. Foveated rendering is off while a loading screen shows, so the ring and the art stay sharp there. (#434)
- Aim marks far away no longer look metres wide. The launcher's sight, the red ring of a refused aim and the ping's dot grow much less past 8 m: at 40 m a launcher's sight is about 0.5 m wide, where it was 1.3 m. A label at a far spot stands above its ring instead of on it. (#446)
- The small second line of hint labels, such as the one you get when you tap drop with nothing in hand, is large enough to read. (#459)
- When the game moves you only a short way, for example a Warpsketball that lands at your feet or your own checkpoint flag beside you, the view stays with your body. It used to hang at the target and then slide back. (#472)

### Removed

- Nine settings are now fixed values: `Camera.BodySmoothing` (20), `Camera.NearClip` (0.03 m), `Comfort.VignetteStartSpeed` (0.2 m/s), `Comfort.VignetteFullSpeed` (2.5 m/s), `Multiplayer.PoseSendRate` (25 a second), `XR.RuntimePredictedTime` (off), `XR.LogInputDevices` (on), `UI.Lobby.InviteNoteSeconds` (8 s) and `Social.ReachOutStretch` (0.6). A config file that still holds one loads as before and drops it at its next save; the log names any you had changed. (#455, #451)

## 0.4.0

You can play this version with friends who still have 0.3.3. The eye gaze and the matching lean need 0.4.0 on both sides.

### New

- On an eye-tracked headset your scout's eyes follow your own. Friends with PeakXR see it too, in VR or flat. Turn it off with `SendEyeGaze` under Multiplayer. (#303)
- Both controllers show on the title menu and on the pause menu while you spectate, and the laser has a dark edge, so you can find it over bright water. (#338)
- The title menu comes along when you step away from it and stop. (#342)
- Recentering from the SteamVR or headset menu works like PeakXR's own recenter: your character stays under you and the title or loading screen is in front of you again. (#341)
- Settings for slower PCs, all under Render: `ShadowResolution`, `ShadowCascades` and `ShadowSoftness` make shadows cheaper. `HiddenAreaMask` skips the corners the lenses never show; it is off until we know how much it saves. (#6)

### Better

- A few more frames per second with the same picture: PeakXR skips passes the game draws for nothing in VR and draws the sun's shadow map once for both eyes. (#6)
- Your hands and the item you hold follow the controllers about 28 ms sooner, as measured on our test PC. (#308)
- Only you change the render scale now. The automatic scaling is gone, with its settings (`AdaptiveQuality`, `DynamicResolution` and the ones beside them). If you drop frames, lower `RenderScale`, down to 0.5. A change applies the next time you start the game. (#305, #316)
- Your character always steps under your head when you move around the room. The `RoomScaleWalking` switch is gone, because turning it off left your view up to a metre away from your body. (#52)
- Your character leans as far as you do, and friends with PeakXR see the same lean. (#293, #346)
- Belt slots are sharp up close. The item you hold keeps its icon in its slot, and slots fade behind your hands and the held item. (#302, #313)
- Fades are black, where they used to be very dark red, and a lit campfire no longer glows through them. (#234, #366)
- The title and loading screens sit at your eye height when you play seated, lie down or use a headset without floor tracking. (#52, #343)
- Recentering while you lie down no longer changes the size of the world. (#343)
- An open book or the passport looks the same size whatever your height. (#288)
- Menu backgrounds in VR have rounded corners with a soft edge, like the game's own panels. (#420)

### Fixed

Hands and arms:

- Taking an item while you walk no longer pulls your view a little off your body. (#392)
- Your own hands no longer vanish when your character stands a little behind your eyes. (#355)
- A friend who stood still for a while and then moves no longer shows it up to half a second late.
- A friend's outstretched arm no longer disappears at the edge of your view. (#363)
- Reaching behind your back or hip, your hand no longer gets stuck on your own chest or legs, and friends no longer see your wrist wind a full turn. (#362, #289, #351)
- Your arm no longer stays folded the wrong way when you move a hand quickly past your shoulder. (#289)
- With your arms held out to the sides, a hand no longer jumps back behind you. (#381)
- With both arms straight out to the sides, your body no longer turns to one side. (#387)
- When you spin round fast with both hands in front of you and nothing held in both, your chest follows your head. It could stay turned away until you moved a hand. (#183)
- With your arms held out to the sides, your elbows hang under your arms. They used to end up on top. (#199)
- With your hands out to the sides close to your shoulders, the elbow rises a little so the wrist no longer bends further than a wrist can. (#199)
- Your arm stays round at the elbow when you roll your hand. It used to look wrung at the strap, worst with the palm down or the arms out. Friends with PeakXR see the same. (#388)
- The arm that holds an item in front of you keeps a natural bend at the elbow. You used to see it locked straight. (#199)
- A held torch no longer stays behind in the air when you stoop. (#193)
- A held item pushed against a wall or a thin prop no longer slips through, gets stuck or shoots off. (#295)
- A long item taken out of a suitcase comes to your hand in about a second. It could hang between the suitcase and a tree for over ten. (#383)
- A stutter during a teleport no longer leaves an arm folded behind your back. (#297)
- At a low frame rate an item you take goes straight to the hand that took it. It could land in the other hand first and fly across. (#351)
- Taking an item into your other hand while you turn that hand no longer spins the item around it and throws your body. (#230)
- Taking an item next to a wall no longer yanks it onto your hand and shoves your body. (#393)
- A short stutter at the moment you let go no longer loses a throw or a climbing jump. (#298)

Climbing, items and the world:

- On the Mesa, the Astronomy badge comes from looking at the sun through the binoculars. It used to follow your head, wherever the binoculars pointed. (#401)
- On a wall, the hand beside your face grips the rock when your head is close to it. It used to find nothing there.
- A gentle pull along a rope or vine moves you at any frame rate. At 72 fps and up it could do nothing at all. (#357)
- Food no longer starts a bite when it passes your face on the way to a backpack or a friend. (#359)
- Food or an item a friend's body holds back just short of their mouth now gets its "closer" or "can't use" cue. It used to get nothing. (#112)
- An item a friend can't take, resting just off their mouth after it touched it, now always gets the "can't use" buzz. It could stay silent while your hand sat a little off the mouth. (#112)
- You no longer feed a friend from behind by reaching through their head, and feeding from the front no longer stalls when their body holds the food back. Stand in front with your hand at their mouth and it feeds, even with the bag caught on their shoulder. When it can't feed from where you hold it, it buzzes "Wrong angle" where it used to do nothing. (#119)
- Food held still at a friend's mouth from behind their shoulder now says "Wrong angle" too. It used to do nothing there. (#119)
- Food or a drink in your hand no longer feeds a friend you stand close to while you look somewhere else. Pulling the trigger at their mouth still feeds them. (#372)
- Food or a healing item held still at a friend's mouth or chest now feeds or heals them when your hand is also near one of your own belt slots, and pulling the trigger there works too. It used to do nothing and say nothing. Carrying an item to your belt away from a friend still never uses it. (#147, #119)
- A dropped backpack stays where you drop it and no longer shoves you. It used to land up to 6 m away now and then. (#354)
- Taking the jetpack off your back no longer throws you. It knocked you a little every time, and up to 2.5 m at a low frame rate. (#317)
- The hand that carries a backpack while your other hand is full stays on its strap. (#317)
- With two packs lying together, your hand takes the one it is on. (#353)
- A grip on the middle of a friend's backpack opens it. Only a grip near the bottom of the pack used to. (#411)
- You can pick up an item lying at a friend's feet or beside their arm. The grip used to answer "Nobody needs help".
- You can light your own worn rocket pack whatever your height, and walking in the room no longer steers the burn. (#352, #300)
- You can pull a thorn out of your own arm without your chest turning away from the hand. (#350)
- On a wall, a belt slot no longer ticks under your free hand as if you could draw from it there; the grip takes the wall. (#398)
- A piton pressed while you fall is refused with "Not now" at your hand, where it used to blame a wall or a belt slot. (#129)
- The soul pillar takes your palms on the statue, at a height you can reach. (#348)
- The hand holding the boarding card no longer covers START, and the card sits above your hand, clear of the wrist. (#360)
- The glove that holds the open guidebook or passport no longer covers the end of the page. The page hangs a little further to the side, at the same size, and the glove keeps clear of it while your body turns. Turning a page no longer shrinks the guidebook's text. Pulled in close to your face, the book stays in front of you. (#377, #394)
- Belt slots, the stamina bar and the other displays at your hands no longer show through the boarding card, the open passport or the open guidebook you hold in front of them. (#371, #374, #375)
- A grip just after the reach-out ring goes out no longer catches the friend. (#79)

View and comfort:

- With `RenderScale` below 1, the picture fills the headset again. With SteamVR on Linux it sat in the top-left corner of each eye. (#316)
- Turning your head on a slope no longer lifts or drops the view. (#107)
- When you turn round quickly, your character's hips keep up, and a forearm no longer swings into your face. (#199)
- The view no longer steps or drifts when you lean over a turned body, swing both arms, grab something or recenter. (#356, #299, #290)
- Your character no longer stays bent after you reach behind your back, or lean, look down or take a short step and stand straight again. Standing up after such a step could also black out the view for a moment. (#318, #368, #384)
- Dropping an item on your own foot no longer slides the view a few centimetres. (#382)
- Your own arms no longer move your character: with an arm against a wall, a tree or the boarding kiosk, your character stays under you at any moment, right after a hard landing too, and a hand on a ledge no longer pushes you back off it before the climb takes over. It used to slide up to a quarter of a metre aside. (#378)
- Walking with the stick, your character no longer jerks its back several times a second, for you and for your friends. (#380)
- A long walk around your room no longer fades the view as if something blocked you. (#344)
- After a short step in the room your character finishes the step, and the warning tick stops. (#123)
- Turning VR on after you moved around flat no longer fades the view for a moment, and after VR goes off and on again both eyes still show the same shadow edges. (#404)

Menus, sound and controllers:

- The studio logos at the start look as they do on the monitor: after the burst the screen turns cream at once, where it stayed nearly black for about 4 s, the LANDCRAB logo is black, a grey hand shape no longer covers the merging logos, and the sparks and the black hole draw over the logos. (#421)
- Arriving in a new place no longer plays the pal jump's note or a false head-in-the-wall warning. (#358)
- A note such as "Mic is always on" no longer shows up right after a refusal as if it were the reason. (#365)
- At the edge of a body slot the light no longer flickers when your hand shakes. (#324)
- A refused ping at the sky, and other cues far away, can be heard. (#358)
- OpenVR: controllers left idle before the start show up without a button press. (#349)
- The preview card in the VR settings no longer jumps sides or covers the menu header, and a note about restarting stays up long enough to read. (#316)
- The one-time note that your graphics card is too slow no longer gets lost. (#323)

Multiplayer:

- When the VR player hosts with the PEAK_MX mod, friends no longer bounce back to the airport and lose the host. (#345)
