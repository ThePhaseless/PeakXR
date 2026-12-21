# Reporting a bug

PeakXR always keeps a short history of what just happened: its last 500 log lines, every game error with its stack, your last 50 refused actions and the last grip decision for each hand. When something goes wrong, save a bug report right away. The report holds that history, so you can send it later.

## Save a report

- In play, on any controller: click both sticks in and keep holding them. At 1 s you recenter; then the off hand feels a second hold fill, and 1.5 s later the report is saved. Letting go before that saves nothing.
- In play, where Menu reaches the game (not Quest or Rift under SteamVR, whose Menu goes to the SteamVR dashboard): hold Menu on one controller and click the other controller's stick, then keep both held for 1.5 s. The Menu hand feels the hold fill up. This one does not recenter first.
- In a menu: open the VR tab in the game's settings, open Guide and help, then Troubleshooting, and press "Save bug report".

You hear the notice bell and feel a tick, a ring appears at your hand and "Bug report saved" shows next to it. While one report is still being written, a second try gets the wait cue.

The Menu gesture never pauses, recenters, sprints or crouches. Click the stick within a second of pressing Menu, though: once you have held Menu for a full second, the recenter has already happened.

## Drop a marker

Let go of the same gesture before 1.5 s, or press "Drop a marker" in the VR tab (Guide and help, Troubleshooting). It notes the moment in the log and the report ("Marker 1", "Marker 2" and so on), so you can carry on playing and save the report later. Write down roughly what you saw at each marker number.

## Debug mode

`Debug.Mode` (off by default) records more for a bug that is hard to catch:

- the detailed traces: leaning and room-scale walking, every grip decision, rope and vine grip checks, hammer swings, hand-aimed tools, items floating off the hand, refresh rate changes, and the frame-time line at least every 10 s, even when `Render.FrameTimingLogSeconds` turns it off or spaces it further apart;
- `BepInEx/PeakXR-trace.log`, written line by line, so it survives a crash;
- the last 30 s of head and hand poses, buttons, triggers, grips, finger curls, body state and held item, sampled 10 times a second and saved as `poses.csv` in each report.

The frame-time line (`[render.fixes] frames:`, with frame-time percentiles, GPU time and dropped frames) is written with debug mode off too, every `Render.FrameTimingLogSeconds` (10 s by default; 0 turns it off).

`Debug.ShowFrameStats` (off) adds frames per second and frame time on your off-hand wrist while debug mode is on.

`Debug.PingProbe` (off, read at launch) logs one `[debug.ping]` line a few frames after each ping this client receives: who pinged, how far apart the heads are, whether terrain blocks the line, whether the game's distance check keeps the marker, whether a marker exists and whether it is drawn (renderer on, layer in the camera's mask, scale, `renderer.isVisible`, in the view, clear line from the camera). It only reads. Turn it on when a friend's ping does not show. The self-test and the two-client test turn it on themselves.

Debug mode costs a little frame time, so turn it on, reproduce the bug, save a report and turn it off again. You can switch it in the VR tab (Guide and help, Troubleshooting) or in `BepInEx/config/com.thephaseless.peakxr.cfg` under `[Debug]`.

## Where the files go

Each report is a folder in `BepInEx/PeakXR-reports/`, named for the time you saved it, for example `20261023-140322`. PeakXR keeps the newest 20 and deletes older report folders when it saves a new one; move a report elsewhere to keep it. Each report folder holds:

| File | What it holds |
|---|---|
| `report.txt` | Mod version and build, game and Unity versions, VR runtime and why it started or stayed off (`start`), headset and controllers, refresh rate, render scale, frame times, scene, your position and state, multiplayer state, seated and comfort settings, any features that failed to load, recent refusals, grip decisions and markers |
| `log.txt` | The last PeakXR log lines and game errors, in time order |
| `poses.csv` | The pose recording (debug mode only) |
| `config.cfg` | A copy of your PeakXR settings |
| `screenshot.png` | The desktop mirror at the moment you saved |

## What to send

Zip the report folder and attach it to your bug report with a sentence or two: what you did, what you expected and what happened instead. If the game crashed, also send `BepInEx/LogOutput.log` and, if debug mode was on, `BepInEx/PeakXR-trace.log`. An uncaught error in PeakXR code is copied into `LogOutput.log` with its stack the first time (then with a count after 10, 100 and 1000 repeats), so you do not need the game's own `Player.log` for it.

Reports stay on your computer. PeakXR sends nothing over the network. Player names become "player 2" or "character 1", Steam IDs and the user name in folder paths are blanked, and only player counts are kept. `PeakXR-trace.log` gets the same treatment line by line. The screenshot can still show names floating above other players, so check it before you share it.

## Startup: the `[detect]` line

With `Mode = Auto` (the default), the preloader checks once, before the game starts, whether SteamVR is running with a headset. It never starts SteamVR to find out. One line near the top of `BepInEx/LogOutput.log` gives the result:

```
[detect] proton state <state>; OpenVR <outcome> in <ms> ms (<note>); OpenXR runtime <kind> '<manifest>'; <reason> <runtime> after <ms> ms
```

- `proton state` is the value Proton's helper leaves in the registry: `none` outside Proton (always on Windows), `-1` when SteamVR was not running as the game started, `1` when it was ready. `0 -> 1 after <ms> ms` means the helper was still starting and PeakXR waited for it.
- `OpenVR` is what one Background init of the shipped `openvr_api.dll` found. That kind of init never starts SteamVR. The outcomes:
  - `Headset`: SteamVR runs and device 0 is a connected headset. VR starts.
  - `NoHeadset`: SteamVR runs, but device 0 is not a connected headset. The note gives what device 0 reported.
  - `NoServer`: SteamVR was not running. Under Proton with state `-1` no VR DLL is loaded at all, and the note says `Proton state -1`.
  - `NotInstalled`: no SteamVR is registered (`no OpenVR runtime registered`), or the package lacks the DLL (`openvr_api.dll not packaged`).
  - `Failed`: the init or a call after it failed. The note has OpenVR's error name or the cause. `last probe did not finish` means the previous launch died inside the check; this launch skipped it and plays flat, and the next launch checks again.
  - `TimedOut`: no answer in time (`no answer`, or `Proton still initialising`). Proton's helper gets up to 5 s, then the OpenVR check gets its own 4 s, so the launch waits at most 9 s. A timeout also ends as `NoHeadset Disabled`.
- `missing export <name>` in the note means the `openvr_api.dll` in `BepInEx/patchers/PeakXR/RuntimeDeps/OpenVR` lacks a function PeakXR calls. SteamVR may be fine: the file is damaged or replaced, or PeakXR has a bug. Reinstall PeakXR, and report it if the line stays.
- `OpenXR runtime` is the active OpenXR runtime's kind (`SteamVR`, `Wine` for Proton's bridge, `Other`, `Unreadable` or `None`) and its manifest path. With a headset, `SteamVR` and `Wine` start OpenXR, and the rest start OpenVR.
- The end is the verdict: `Detected OpenXR`, `Detected OpenVR` or `NoHeadset Disabled`.

Later in the preloader's output come `PEAKXR_START=<reason>` and `PEAKXR_RUNTIME=<runtime>`, which the plugin reads. They are there on every launch, also when `Mode`, `-peakxr-novr`, `-peakxr-openxr` or `-peakxr-openvr` settles the start without a check (`Flat` or `Forced`, no `[detect]` line). The plugin's first line repeats both as `runtime <runtime>, start <reason>`, and a bug report's `report.txt` has them too. A game that the collector step restarted logs `[detect] inherited <reason> <runtime>` and checks nothing again.

Before each call into Valve's DLL the preloader writes `OpenVR probe: calling <name>` to `BepInEx/PeakXR-probe.log`, one line at a time, so the file survives a crash (BepInEx writes `LogOutput.log` only later, after the preloader). If the game crashes while it starts, the last line of that file names the call it died in. The next launch notices the check did not finish, skips it once and starts flat, with a warning in the log; the launch after that checks again. `-peakxr-novr` starts the game without the check every time. Send `BepInEx/PeakXR-probe.log` with your report.

When the check found a headset but no runtime started after all, the log has one warning, `[xr.bootstrap] the headset was seen at launch but no XR runtime started`, with the runtime's error, and the game plays flat without a title notice. Restart the game once SteamVR and the headset are on. A forced start that fails logs `[xr.bootstrap] No XR runtime started` instead and says so on the title screen.
