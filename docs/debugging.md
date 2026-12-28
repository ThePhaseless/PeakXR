# Reporting a bug

PeakXR always keeps a short history of what just happened: its last 500 log lines, every game error with its stack, your last 50 refused actions and the last grip decision for each hand. When something goes wrong, save a bug report right away. The report holds that history, so you can send it later.

## Save a report

- In play, on any controller: click both sticks in and keep holding them. At 1 s you recenter; then the off hand feels a second hold fill, and 1.5 s later the report is saved. Letting go before that saves nothing.
- In play, where Menu reaches the game (not Quest or Rift under SteamVR, whose Menu goes to the SteamVR dashboard): hold Menu on one controller and click the other controller's stick, then keep both held for 1.5 s. The Menu hand feels the hold fill up. This one does not recenter first.
- In a menu: open the settings, click Help, and press "Save bug report" under Problems. On the monitor (a forced start without a headset, or after VR stopped) the same rows are on the VR tab.

You hear the notice bell and feel a tick, and a plate at your hand says "Bug report saved". While one report is still being written, a second try is told "Still saving / Wait a moment".

The Menu gesture never pauses, recenters, sprints or crouches. Click the stick within a second of pressing Menu, though: once you have held Menu for a full second, the recenter has already happened.

## Drop a marker

Let go of the same gesture before 1.5 s, or press "Drop a marker" in the settings (Help, Problems). It notes the moment in the log and the report ("Marker 1", "Marker 2" and so on), so you can carry on playing and save the report later. Write down roughly what you saw at each marker number.

## Debug mode

`Debug.Mode` (off by default) records more for a bug that is hard to catch:

- the detailed traces: leaning and room-scale walking, every grip decision, rope and vine grip checks, hammer swings, hand-aimed tools, items floating off the hand, refresh rate changes, and the frame-time line at least every 10 s, even when `Render.FrameTimingLogSeconds` turns it off or spaces it further apart;
- `BepInEx/PeakXR-trace.log`, written line by line, so it survives a crash;
- the last 30 s of head and hand poses, buttons, triggers, grips, finger curls, body state and held item, sampled 10 times a second and saved as `poses.csv` in each report.

The frame-time line (`[render.fixes] frames:`, with frame-time percentiles, GPU time and dropped frames) is written with debug mode off too, every `Render.FrameTimingLogSeconds` (10 s by default; 0 turns it off).

`Debug.ShowFrameStats` (off) adds frames per second and frame time on your off-hand wrist while debug mode is on.

`Debug.PingProbe` (off, read at launch) logs one `[debug.ping]` line a few frames after each ping this client receives: who pinged, how far apart the heads are, whether terrain blocks the line, whether the game's distance check keeps the marker, whether a marker exists and whether it is drawn (renderer on, layer in the camera's mask, scale, `renderer.isVisible`, in the view, clear line from the camera). It only reads. Turn it on when a friend's ping does not show. The self-test and the two-client test turn it on themselves.

Debug mode costs a little frame time, so turn it on, reproduce the bug, save a report and turn it off again. You can switch it in the settings (Help, Problems) or in `BepInEx/config/com.thephaseless.peakxr.cfg` under `[Debug]`.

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

## A setting that can't be shown

A row in the settings that reads "Can't be shown here." belongs to a setting that failed when PeakXR asked for its name, choices or control, usually one of another mod. `BepInEx/LogOutput.log` has one line for it per launch: `[ui.settings] Row <type> failed: <reason>`. Send that line with your report. If the log has `[ui.settings] settings window failed`, the window itself broke: the game's own settings page is back for the rest of that launch, and every PeakXR setting is still in the config file.

## Startup: the `[detect]` line

With `Mode = Auto` (the default), the preloader checks once, before the game starts, whether SteamVR is running with a headset. It never starts SteamVR to find out. One line near the top of `BepInEx/LogOutput.log` gives the result:

```
[detect] proton state <state>; headset <outcome> in <ms> ms (<note>); <reason> <runtime> after <ms> ms
```

- `proton state` is the value Proton's helper leaves in the registry: `none` outside Proton (always on Windows), `-1` when SteamVR was not running as the game started, `1` when it was ready. `0 -> 1 after <ms> ms` means the helper was still starting and PeakXR waited for it.
- `headset` is what OpenXR said about a headset. Under Proton that is the answer its helper already got from the host's OpenXR runtime, so PeakXR loads nothing. On Windows PeakXR first looks for a running `vrserver.exe`, so that asking never starts SteamVR, and then asks SteamVR's OpenXR runtime itself. The outcomes:
  - `Headset`: SteamVR runs and OpenXR has a headset. VR starts. The note is `xrGetSystem 0` on Windows, and there is none under Proton.
  - `NoHeadset`: OpenXR reports no headset. On Windows the note is `xrGetSystem -35`. Under Proton it is `Proton's OpenXR found no headset; is SteamVR the active OpenXR runtime?`: turn the headset on, and check that SteamVR is set as the OpenXR runtime in its settings.
  - `NoServer`: SteamVR was not running (`vrserver not running`, or `Proton state -1`).
  - `NotInstalled`: a file is missing: SteamVR's OpenXR manifest (`<path>steamxr_win64.json not found`) or PeakXR's own loader (`openxr_loader.dll not packaged`).
  - `Failed`: the check itself failed, and the note has the call and its OpenXR result, such as `xrCreateInstance -2`, or the error. SteamVR can answer with a failed `xrCreateInstance` when the headset is off. An access error can mean that SteamVR runs as administrator and PEAK does not. `last probe did not finish` means the previous launch died inside the check; this launch skipped it and plays flat, and the next launch checks again.
  - `TimedOut`: no answer in time (`no answer` on Windows, `Proton still initialising` under Proton).
- `missing export <name>` in the note means the `openxr_loader.dll` in `BepInEx/patchers/PeakXR/RuntimeDeps/OpenXR` lacks a function PeakXR calls. SteamVR may be fine: the file is damaged or replaced, or PeakXR has a bug. Reinstall PeakXR, and report it if the line stays.
- The end is the verdict: `Detected OpenXR`, or `NoHeadset Disabled` for every outcome but `Headset`.

The check waits up to 5 s for Proton's helper. On Windows it takes up to 10 s, only while SteamVR runs; several seconds are normal there with the headset off. `Mode = OpenXR` and `-peakxr-novr` skip it.

Two more lines are about `XR_RUNTIME_JSON`, the variable that picks an OpenXR runtime for one program:

- `[detect] XR_RUNTIME_JSON=<path>` (Windows): PeakXR chose SteamVR's OpenXR runtime for this game, so VR works when another runtime is active. The system setting stays. The line is missing when you set the variable yourself, because PeakXR then keeps your value. When PEAK runs as administrator, OpenXR ignores the variable and uses the active runtime.
- `XR_RUNTIME_JSON names a Linux runtime the game cannot load; ignored in the game, which uses Proton's`: your launch options or environment set the variable to a Linux file, and Proton 9 or older passed it to the game. Newer Proton keeps it from the game, so the line does not appear there. SteamVR and Proton still see your value.

Later in the preloader's output come `PEAKXR_START=<reason>` and `PEAKXR_RUNTIME=<runtime>`, which the plugin reads. They are there on every launch, also when `Mode`, `-peakxr-novr` or `-peakxr-openxr` settles the start without a check (`Flat` or `Forced`, no `[detect]` line). The plugin's first line repeats both as `runtime <runtime>, start <reason>`, and a bug report's `report.txt` has them too. A game that the collector step restarted logs `[detect] inherited <reason> <runtime>` and checks nothing again.

On Windows, while SteamVR runs, the preloader writes `OpenXR probe: calling <name>` before each call into the OpenXR loader to `BepInEx/PeakXR-probe.log`, one line at a time, so the file survives a crash (BepInEx writes `LogOutput.log` only later, after the preloader). If the game crashes while it starts, the last line of that file names the call it died in. The next launch notices the check did not finish, skips it once and starts flat, with a warning in the log; the launch after that checks again. `-peakxr-novr` starts the game without the check every time. Send `BepInEx/PeakXR-probe.log` with your report. Under Proton the check loads no DLL and writes no such file: one you find there comes from 0.5.0 or older, so send `LogOutput.log` alone.

When the check found a headset but OpenXR did not start after all, the log has one warning, `[xr.bootstrap] the headset was seen at launch but no XR runtime started`, with the runtime's error, and the game plays flat without a title notice. Restart the game once SteamVR and the headset are on. A forced start that fails logs `[xr.bootstrap] No XR runtime started` instead and says so on the title screen.
