# XR availability: how the preloader tells whether VR can start without starting anything

Researched 2026-11-28 for #260 ("Flat play with PeakXR installed must match vanilla exactly"). Before Unity loads an XR provider, the preloader has to learn whether a headset is ready right now, without launching SteamVR or any other runtime. The findings feed `XRStartDecision` (Core) and `XRProbe` (preloader).

Clean room: every fact below comes from Khronos, Valve (OpenVR SDK, Proton, Proton's Wine fork), Unity's OpenXR package, runtime vendors' own open-source runtimes or docs, and the DLLs we ship. No source from PeakVR (Andrey04o), PEAK_VR, LCVR, CWVR or RepoXR was read.

## OpenXR only (2026-12-27)

PeakXR no longer has an OpenVR backend and ships no OpenVR library, so the check no longer runs `VR_InitInternal2(Background)`. OpenXR now says whether there is a headset. Everything below about OpenVR calls is the record of the 2026-11-28 design; "Chosen order" is the current one.

**Decision on the process check (user, 2026-12-27).** On Windows PeakXR may look for a running `vrserver.exe` before it asks OpenXR, so that asking does not start SteamVR. It is only a gate: OpenXR's answer decides whether there is a headset. This replaces the "never by checking whether a process is running" line of #260.

**Proton already asks OpenXR.** Read on `proton_11.0`, `proton_10.0` and `proton_9.0`.

- Proton's helper creates a host OpenXR instance and calls `xrGetSystem` for a head-mounted display (`wineopenxr/openxr_loader.c`, `get_extensions`).
- It writes `openxr_vulkan_device_extensions` under `HKCU\Software\Wine\VR` only when that succeeds (`wineopenxr_init_registry`; in 9.0 `steam_helper/steam.cpp:903-920`).
- It sets `state = 1` after that call returns (`vrclient_x64/vrclient_main.c`, `initialize_vr_data`; in 9.0 `steam.cpp:951`), so a reader that sees 1 can trust the value.
- With `state = 1` and no value, wineopenxr refuses to start (`get_vulkan_extensions`), so flat is the right answer there.
- `state` still depends on OpenVR: the helper asks the Linux vrclient first, and -1 means that failed. While SteamVR runs, a host whose active OpenXR runtime is missing or has no headset gives `state = 1` without the value.

Reading two registry values replaces the OpenVR init that took 2.1 s ("Measured").

**Windows, SteamVR running, no headset.** Two outcomes are known, and both give flat:

- `xrGetSystem` returns `XR_ERROR_FORM_FACTOR_UNAVAILABLE` (-35). Valve changed SteamVR so that `xrCreateInstance` works without a headset: https://steamcommunity.com/app/250820/discussions/8/3783625016029084617/
- `xrCreateInstance` itself fails. #152 has a Windows log with `XR_ERROR_RUNTIME_FAILURE` 5.5 s after the attempt began, with the headset not connected. The 10 s limit (`XRStartDecision.OpenXRWait`) leaves room for that.

**Windows, SteamVR stopped.** Public sources disagree on whether `xrCreateInstance` starts SteamVR, so PeakXR does not call it then.

**Where SteamVR's manifest is.** `vrserver.exe` runs from `<SteamVR>\bin\win64\` (SteamVR's own logs), and `steamxr_win64.json` lies in `<SteamVR>` (seen on a test PC, below). PeakXR takes the folder from the running process, so it is the SteamVR that really runs.

**`XR_RUNTIME_JSON`.**

- The loader reads it before the registry (`manifest_file.cpp`, `FindManifestFiles`, release 1.1.53) and ignores it in an elevated process (`platform_utils.hpp`, `PlatformUtilsGetSecureEnv`).
- On Windows, while SteamVR runs, PeakXR sets it for its own process to that `steamxr_win64.json`, after checking that the file exists. A value the player set stays. The collector restart passes the environment on, so the restarted game keeps the choice.
- Proton 10 and later (also Experimental and Proton-CachyOS) do not hand `XR_*` variables from Linux to the game: `is_ignored_env_var` in Wine's `dlls/ntdll/unix/env.c`, commit `365e3b1451` "ntdll: Don't pass OpenXR environment variables from Linux". Proton 9, 8 and 7 have no such rule. A Linux path then reaches the game's Windows loader, which takes it instead of wineopenxr, and OpenXR fails.
- So a launch that starts OpenXR clears a value that begins with `/`. `SetEnvironmentVariable` changes only the Windows-side copy: Wine keeps the Unix `environ` apart and copies back only two Ubisoft names when a process starts (`kernelbase/process.c`, `sync_env_var_to_unix`; Proton 9 has no such copy). The host's Linux loader inside wineopenxr still sees the player's choice.
- `WINEXR_RUNTIME_JSON` forces a value into the game on any Proton (`get_initial_environment`), which tests the clearing without an old Proton.

**SteamVR on Linux, measured 2026-12-27** (Proton-CachyOS 11.0, SteamVR 2.19.7, ALVR's virtual headset): with SteamVR up and the headset there, `Auto` gives `headset Headset`, `Detected OpenXR` and VR. With no headset registered it gives `NoServer` and the game stays flat. With ALVR registered and its client never connected, or dropped after streaming, it gives `Headset`: VR starts and the session stops at `SYNCHRONIZED` with no picture. 0.5.0 does the same in all three cases, because ALVR keeps OpenVR's device 0 connected.

**Windows, measured 2026-12-28** (Windows 11, SteamVR 2.19.7, Steam Frame, `Mode = Auto`):

| Setup | `[detect]` | Result |
| --- | --- | --- |
| SteamVR stopped | `NoServer in 19 ms (vrserver not running)` | flat, SteamVR not started |
| SteamVR up, headset not connected | `Failed in 238 ms (xrCreateInstance -2)`; SteamVR's log says `WirelessHmdNotConnected` | flat |
| SteamVR up, Steam Frame connected, not worn | `Headset in 2492 ms (xrGetSystem 0)` | VR on `SteamVR/OpenXR`; the session waits at `SYNCHRONIZED` until someone wears it |
| A stand-in `vrserver.exe` whose `steamxr_win64.json` names another runtime | `Headset in 59 ms` | VR on that runtime; the system's `ActiveRuntime` unchanged |

**Not measured yet:** a worn headset on Windows, and SteamVR beside another vendor's active runtime.

## Sources and versions

| Source | Ref | Files |
|---|---|---|
| OpenVR SDK | tag `v2.12.14` (commit `91825305`) | `headers/openvr.h`, `headers/openvr_capi.h`, `src/openvr_api_public.cpp`, `src/vrcore/vrpathregistry_public.cpp` |
| Proton | branch `proton_11.0` (`e78e1232`) and `experimental_11.0` (`7d2df865`), read 2026-11-28 | `steam_helper/steam.c`, `vrclient_x64/vrclient_main.c`, `vrclient_x64/unixlib.cpp`, `vrclient_x64/winIVRSystem.c`, `vrclient_x64/vrclient_generated.c`, `vrclient_x64/flatapi.c`, `wineopenxr/openxr_loader.c`, `wineopenxr/wineopenxr64.json`, `proton` |
| Proton's Wine | `ValveSoftware/wine` branch `proton_11.0` (`957ac7cf`) | `loader/wine.inf.in` |
| OpenXR loader doc | `KhronosGroup/OpenXR-SDK-Source` tag `release-1.1.53` (`3328fc9b`) | `specification/loader/runtime.adoc` |
| OpenXR spec | registry.khronos.org, OpenXR 1.1 man page `xrGetSystem` | |
| Unity OpenXR | `com.unity.xr.openxr` 1.16.1 tarball (our `deps/src`) | `Runtime/NativeTypes/Core/XrResult.cs` |
| VDXR | `mbucchia/VirtualDesktop-OpenXR` (MIT) at `6da20fe4` | `virtualdesktop-openxr/instance.cpp`, `system.cpp` |
| openvr#428 | GitHub issue, Valve replies 2017-05-04 | |

Line numbers cite these refs. On both Proton branches `steam.c` and `unixlib.cpp` are byte-identical. `vrclient_main.c` differs only after line 606 (two DXGI format cases), so every line cited below holds on both branches. `openxr_loader.c` lines are given for `proton_11.0`; `experimental_11.0` has the same code shifted by up to 2 lines in the parts cited (`:79`-`:179`, `:198`) and by about 250 lines further down.

### The DLLs we ship (main checkout `deps/`)

| File | Version resource | SHA-256 | Exports that matter |
|---|---|---|---|
| `deps/openvr/native/openvr_api.dll` | FileVersion 2.12.14.0, "OpenVR Loader DLL", Valve | `e61701f7...6e2e` | `VR_InitInternal`, `VR_InitInternal2`, `VR_ShutdownInternal`, `VR_GetGenericInterface`, `VR_IsInterfaceVersionValid`, `VR_IsRuntimeInstalled`, `VR_GetRuntimePath`, `VR_RuntimePath`, `VR_IsHmdPresent`, `VR_GetVRInitErrorAsSymbol`, `VR_GetVRInitErrorAsEnglishDescription`, `VR_GetStringForHmdError`, `VR_GetInitToken` (plus data exports such as `VRPaths`) |
| `deps/xr/native/openxr_loader.dll` | FileVersion 1.1.53.0, "OpenXR Loader" | `fed37528...8528` | 56 exports, including `xrCreateInstance`, `xrDestroyInstance`, `xrGetSystem`, `xrGetInstanceProcAddr`, `xrEnumerateInstanceExtensionProperties`, `xrEnumerateApiLayerProperties` |

All six exports the probe needs are present in `openvr_api.dll`. The OpenVR DLL matches the SDK tag the headers come from (Valve unity-xr-plugin 1.2.4, `deps/versions.txt`).

## Native signatures (OpenVR 2.12.14) and the C# marshalling

2026-12-27: history. PeakXR no longer ships or calls OpenVR; see "OpenXR only" at the top.

Linkage macros (`openvr.h:2225-2256`): on Windows `VR_INTERFACE` is `extern "C" __declspec(dllimport)` (`dllexport` when building the DLL) and `VR_CALLTYPE` is `__cdecl`. In `openvr_capi.h:20-24`, `OPENVR_FNTABLE_CALLTYPE` is `__stdcall` on `_WIN32`. On x64 Windows, `__cdecl` and `__stdcall` are both the single Microsoft x64 convention, so `CallingConvention.Cdecl` and `CallingConvention.StdCall` produce the same call.

| Export | C declaration (`openvr.h`) | C# (A10) | Difference |
|---|---|---|---|
| `VR_IsRuntimeInstalled` | `:5657` `VR_INTERFACE bool VR_CALLTYPE VR_IsRuntimeInstalled();` | `[return: MarshalAs(UnmanagedType.U1)] bool ()`, Cdecl | none. C++ `bool` is one byte, so `U1` is required |
| `VR_GetRuntimePath` | `:5660` `VR_INTERFACE bool VR_GetRuntimePath( VR_OUT_STRING() char *pchPathBuffer, uint32_t unBufferSize, uint32_t *punRequiredBufferSize );` | `[return: MarshalAs(UnmanagedType.U1)] bool (byte[] buffer, uint size, out uint required)`, Cdecl | **No `VR_CALLTYPE`** on this one. Harmless on x64 (one convention). Behaviour, see below |
| `VR_InitInternal2` | `:6026` `VR_INTERFACE uint32_t VR_CALLTYPE VR_InitInternal2( EVRInitError *peError, EVRApplicationType eApplicationType, const char *pStartupInfo );` | `uint (out int err, int type, IntPtr startupInfo)`, called with `IntPtr.Zero`, Cdecl | **The return is `uint32_t`, not `intptr`.** Confirmed in the implementation (`openvr_api_public.cpp:56`, returns `0` on error and `++g_nVRToken` on success). The third `const char *pStartupInfo` is confirmed. `openvr_capi.h:3366` declares only the legacy two-argument `S_API intptr_t VR_InitInternal(...)` and no `VR_InitInternal2`, so the "intptr" wording in A10's body comes from the capi header's legacy export. Use `uint`; the probe reads only `err` anyway |
| `VR_GetGenericInterface` | `:5672` `VR_INTERFACE void *VR_CALLTYPE VR_GetGenericInterface( const char *pchInterfaceVersion, EVRInitError *peError );` | `IntPtr ([MarshalAs(UnmanagedType.LPStr)] string, out int)`, Cdecl | none |
| `VR_ShutdownInternal` | `:6027` `VR_INTERFACE void VR_CALLTYPE VR_ShutdownInternal();` | `void ()`, Cdecl | none |
| `VR_GetVRInitErrorAsSymbol` | `:5663` `VR_INTERFACE const char *VR_CALLTYPE VR_GetVRInitErrorAsSymbol( EVRInitError error );` | `IntPtr (int)`, read with `Marshal.PtrToStringAnsi`, never freed | none. It may be called outside init (`:5663` comment); without init it returns a static string (`openvr_api_public.cpp:321-329`) |

`EVRInitError`, `EVRApplicationType` and `ETrackedDeviceClass` are plain C++ enums with small values, so they are 32-bit `int`. `TrackedDeviceIndex_t` is `uint32_t` (`openvr.h:289`).

`kernel32`/`advapi32` side (A10, no change): `LoadLibraryW` (`CharSet.Unicode`, LPWStr), `GetProcAddress` (`CharSet.Ansi`, LPStr name: Win32 has only an ANSI form), `FreeLibrary`, `RegGetValueW` (`CharSet.Unicode`). Every OpenVR string is narrow `char*`, so `CharSet.Unicode` belongs on those two Win32 calls only.

### `VR_GetRuntimePath` behaviour (`openvr_api_public.cpp:286-317`)

- It always writes `*punRequiredBufferSize` (0 first, then path length + 1), so the `out uint` is never null-dereferenced on our side, but the pointer must be valid.
- It returns false when `openvrpaths.vrpath` cannot be read or its runtime folder does not exist.
- It returns true with an empty buffer (`*pchPathBuffer = '\0'`) when the buffer is too small. A 1024-byte buffer covers every real path. Check `required <= size` before trusting the text.
- The path comes from `%LOCALAPPDATA%\openvr\openvrpaths.vrpath`, or from `VR_PATHREG_OVERRIDE` if that is set (`vrpathregistry_public.cpp:42`, `:136-147`), with no side effects beyond `SHGetFolderPathW(CSIDL_FLAG_CREATE)` on the AppData folder.
- Under Proton the prefix's `openvrpaths.vrpath` is rewritten at every launch with `runtime = ["C:\\vrclient\\", "C:\\vrclient"]` (`proton:387`), so `VR_GetRuntimePath` returns `C:\vrclient\` there and never the host SteamVR folder. The Proton script writes the file only when the host has `~/.config/openvr/openvrpaths.vrpath` (`proton:357-398`).

`VR_IsRuntimeInstalled` (`:227-257`) reads the same file and checks that the folder exists. Nothing else.

### Constants

| Name | Value | Source |
|---|---|---|
| `VRApplication_Background` | 3. "Application should not start SteamVR if it's not already running, and should not keep it running if everything else quits." | `openvr.h:1673-1674` |
| `VRInitError_Init_NoServerForBackgroundApp` | 121 | `openvr.h:1799` |
| `VRInitError_Init_InterfaceNotFound` | 105 | `openvr.h:1783` |
| `VRInitError_Init_PathRegistryNotFound` / `InstallationNotFound` / `VRClientDLLNotFound` | 110 / 100 / 102 | `openvr.h:1788`, `:1778`, `:1780` |
| `TrackedDeviceClass_HMD` | 1 | `openvr.h:299` |
| `k_unTrackedDeviceIndex_Hmd` | 0 | `openvr.h:290` |
| `IVRSystem_Version` | `"IVRSystem_023"` | `openvr.h:2587`, `openvr_capi.h:121` |

The probe asks for `"FnTable:IVRSystem_023"`.

### IVRSystem methods

| Method | `openvr.h` (class order) | `openvr_capi.h` `VR_IVRSystem_FnTable` (`:2878`) | Zero-based index |
|---|---|---|---|
| `GetTrackedDeviceClass` | `:2433` `virtual ETrackedDeviceClass GetTrackedDeviceClass( vr::TrackedDeviceIndex_t unDeviceIndex ) = 0;` | `:2899` `ETrackedDeviceClass (OPENVR_FNTABLE_CALLTYPE *GetTrackedDeviceClass)(TrackedDeviceIndex_t unDeviceIndex);` | **19** |
| `IsTrackedDeviceConnected` | `:2436` `virtual bool IsTrackedDeviceConnected( vr::TrackedDeviceIndex_t unDeviceIndex ) = 0;` | `:2900` `bool (OPENVR_FNTABLE_CALLTYPE *IsTrackedDeviceConnected)(TrackedDeviceIndex_t unDeviceIndex);` | **20** |

The struct has 47 function pointers (indices 0-46). The `openvr.h` class `IVRSystem` (`:2286`) declares the same 47 virtual methods in the same order, so the vtable slots are also 19 and 20. Both tables have no virtual destructor, so no slot shift. C# delegates: `[UnmanagedFunctionPointer(CallingConvention.StdCall)] int GetTrackedDeviceClass(uint index)` and `[return: MarshalAs(UnmanagedType.U1)] bool IsTrackedDeviceConnected(uint index)`. Field address: `Marshal.ReadIntPtr(table, index * IntPtr.Size)`.

### Does Proton's vrclient serve `FnTable:`? Yes

- `vrclient_generated.c:224` registers `"FnTable:IVRSystem_023"` → `create_winIVRSystem_IVRSystem_023_FnTable`.
- `winIVRSystem.c:13213-13243` builds that table: 47 thunks, with `thunks[19]` = `GetTrackedDeviceClass` and `thunks[20]` = `IsTrackedDeviceConnected`. Each thunk binds the object, and `flatapi.c` (`call_flat_method`) inserts `this` before jumping to the `__thiscall` method, so the table is called without `this`, exactly like `openvr_capi.h`.
- `vrclient_main.c:765` strips the `FnTable:` prefix for the Linux-side call. `:525-526` then returns `*(void **)win_object`, which is the function-pointer array.

The vtable route is not needed. If it ever were: slots 19 and 20 with a leading `IntPtr self`.

## Proton: `HKCU\Software\Wine\VR`

### Who writes it, and when

1. The `steam.exe` helper runs VR setup only for the game process (`SteamGameId` set, `steam.c:930-958`). It calls `setup_vr_registry()` before it starts the game (`steam.c:985-989`). That function loads `vrclient_x64` and calls its `vrclient_init_registry` export (`steam.c:184-204`). If the DLL does not load, nothing is written and the key stays absent (`:195`).
2. `vrclient_init_registry` (`vrclient_main.c:334-400`) creates `HKCU\Software\Wine\VR` with `REG_OPTION_VOLATILE` (`:342-343`). If the key already exists (`disp != REG_CREATED_NEW_KEY`), it returns at once and writes nothing (`:348-353`). The key therefore lives as long as the prefix's wineserver, and it is written once per key creation, not once per game start.
3. It then writes synchronously, before the game process exists:
   - `PROTON_VR_RUNTIME` (`REG_SZ`), the host runtime path, from the env var the `proton` script sets from the host `openvrpaths.vrpath` (`proton:381-385`);
   - `state` (`REG_DWORD`, written by `set_vr_status`, `:284-294`):
     - -1 (stored as `0xFFFFFFFF`) when `PROTON_VR_RUNTIME` is unset ("Linux OpenVR runtime is not available", `:366-372`) or the Linux vrclient fails to load (`:374-380`);
     - otherwise 0, after which it starts the `initialize_vr_data` thread (`:382-396`).
4. The thread (`:298-332`) runs the Linux-side `vrclient_init_registry` (`unixlib.cpp:141-280`). That call does `IVRClientCore_003::Init(VRApplication_Background, NULL)` (`unixlib.cpp:190`). On error 121 it logs "VR server is not available" (`:192`), and failure leads to `state = -1` (`vrclient_main.c:306-309`). On success it writes:
   - `is_hmd_present` (`REG_DWORD`, `unixlib.cpp:198-200`, via `set_reg_ascii_dword` `:71-75`);
   - `openvr_vulkan_instance_extensions` and `PCIID:vvvv:dddd` device-extension strings (`REG_SZ`, `:213`, `:259`);
   - then, through `wineopenxr_init_registry` (`openxr_loader.c:1704-1737`), `openxr_vulkan_instance_extensions` and `openxr_vulkan_device_extensions` (`REG_SZ`) and `openxr_vulkan_device_vid` and `openxr_vulkan_device_pid` (`REG_DWORD`);
   - and finally `state = 1` (`vrclient_main.c:325`).

So the helper itself runs our exact signal, a Background init that never starts SteamVR, once at game start, and stores the answer in `state`.

### What readers in the game process do

- **Key or `state` missing:** `get_vulkan_extensions_from_registry` (`vrclient_main.c:69-94`) returns FALSE, so `load_vrclient` fails (`:205-209`) and `VRClientCoreFactory` returns NULL (`:275-282`). `openvr_api.dll` then returns **`VRInitError_Init_InterfaceNotFound` (105)** (`openvr_api_public.cpp:162-167`), not 121. wineopenxr's `get_vulkan_extensions` returns FALSE the same way (`openxr_loader.c:90-105`), so `xrNegotiateLoaderRuntimeInterface` returns `XR_ERROR_INITIALIZATION_FAILED` (`:1601-1603`, via `:206-207`). Nothing waits.
- **`state` = -1:** the same result (105 from OpenVR; `XR_ERROR_INITIALIZATION_FAILED` from wineopenxr, `:177`).
- **`state` = 0:** both readers block inside the call with no time limit: `RegNotifyChangeKeyValue` plus `WaitForSingleObject(event, 1000)` in a loop that only logs on each timeout (`vrclient_main.c:96-123`, `openxr_loader.c:111-135`). This is why the probe must never load `openvr_api.dll` while `state` is 0.
- **`state` = 1:** OpenVR loads the Linux vrclient and the probe's own Background init goes to the real server. wineopenxr reads the extension values and negotiates.
- `BIsHmdPresent` before init returns TRUE if `is_hmd_present` says so (`vrclient_main.c:420-491`, `:699-715`). The comment at `:706` says the Linux client otherwise "always returns FALSE on Linux if called before Init()".

### What this means for the plan

2026-12-27: history. PeakXR no longer ships or calls OpenVR; see "OpenXR only" at the top.

- The Decision 2a rules hold. -1 gives `NoServer` with no DLL load. 0 means poll inside the budget. 1 means go on to the OpenVR probe.
- **"Absent" goes to (b) and logs `Failed` ("VRInitError_Init_InterfaceNotFound"), not `NoServer`, under Proton.** The verdict is the same (NoHeadset). On Windows the key is absent by design, and (b) behaves normally there.
- Read `state` with `RRF_RT_REG_DWORD` and convert it with `unchecked((int)value)`, so `0xFFFFFFFF` becomes -1 (plan minor 1).
- The probe could also read `is_hmd_present`, but that value comes from `BIsHmdPresent`, which this doc rejects as a headset signal. The probe ignores it.

## OpenXR: active runtime and the headset signal

- **Active runtime (Windows):** the `XR_RUNTIME_JSON` env var wins; if it is set, "the loader will not look in the standard location" (`runtime.adoc:680-692`). Otherwise the `ActiveRuntime` string value under `HKEY_LOCAL_MACHINE\SOFTWARE\Khronos\OpenXR\1` holds the manifest's full path (`runtime.adoc:84-118`). A 32-bit app sees `WOW6432Node` (`:95-100`), so the 64-bit PEAK reads the 64-bit view (`RRF_SUBKEY_WOW6464KEY` is correct and harmless).
- **Manifest format:** `"runtime"` object with `"library_path"` (required) and optional `"name"` (`runtime.adoc:486-545`).
- **SteamVR on Windows:** SteamVR writes `ActiveRuntime = <SteamVR folder>\steamxr_win64.json` when it is the active runtime, and lists the same file under `...\OpenXR\1\AvailableRuntimes` (seen on a Windows test PC, 2026-11-28). The file is:

  ```json
  { "file_format_version": "1.0.0",
    "runtime": { "library_path": "bin\\vrclient_x64.dll", "name": "SteamVR", "VALVE_runtime_is_steamvr": true } }
  ```

  It sits directly inside the folder `VR_GetRuntimePath` returns (the `runtime[0]` entry of `openvrpaths.vrpath`, by default `C:\Program Files (x86)\Steam\steamapps\common\SteamVR`). All three of Classify's SteamVR rules match it: the folder, the `steamxr` file-name prefix, and `name` = "SteamVR". `library_path` is relative and does not start with `steamxr`. `VALVE_runtime_is_steamvr: true` is a fourth signal Classify may use. The Linux manifests have the same shape (`steamxr_linux64.json`, `library_path` `.../bin/linux64/vrclient.so`).
- **Proton:** the prefix registry sets `ActiveRuntime = C:\openxr\wineopenxr64.json` for both views (`wine.inf.in:1542-1543`), and the `proton` script copies the manifest there (`proton:1158-1160`). The manifest is `{"runtime": {"library_path": "C:\\windows\\system32\\wineopenxr.dll"}}`, with **no `name`** (`wineopenxr64.json`). The plan's Classify test row uses a `system32\wineopenxr64.json` path. That still classifies as Wine by the file-name prefix, but the real path is `C:\openxr\wineopenxr64.json`, so add that row too.
- **Headset signal:** the only spec-level one is `xrGetSystem` with `XR_FORM_FACTOR_HEAD_MOUNTED_DISPLAY`: "If the form factor is supported but temporarily unavailable, xrGetSystem must return XR_ERROR_FORM_FACTOR_UNAVAILABLE", and a later call may succeed (OpenXR 1.1 `xrGetSystem`). Unity 1.16.1: `FormFactorUnavailable = -35` "e.g. not plugged in or powered off", `FormFactorUnsupported = -34`, `RuntimeUnavailable = -51`, `InitializationFailed = -6` (`XrResult.cs:205-214`, `:283-289`). It needs an `XrInstance`, so `xrCreateInstance` must run first.
- **Linux SteamVR:** "Linux SteamVR's xrCreateInstance will hang forever if SteamVR hasn't already been launched by the user" (`openxr_loader.c:79-84`). Proton works around it with the `state` key above.

## Runtime x platform x call

| Runtime / platform | Call | Blocks? | Starts anything? | Time | Source |
|---|---|---|---|---|---|
| Any | `RegGetValueW` on `HKCU\Software\Wine\VR` or the Khronos key; reading the manifest file | no | no | <1 ms | Win32 |
| Any | `VR_IsRuntimeInstalled`, `VR_GetRuntimePath` | no (file read) | no | <10 ms (assumption) | `openvr_api_public.cpp:227-317` |
| SteamVR, Windows | `VR_InitInternal2(Background)`, server down | no | no: Background "should not start SteamVR" | fast; N1 measures it | `openvr.h:1673` |
| SteamVR, Windows | `VR_InitInternal2(Background)`, server up | short | no | assumption: up to about 2 s ("Without overriding the app_key vrclient waits 2 seconds", `unixlib.cpp:189`); R4/N2 measure it | |
| SteamVR, Windows | `xrCreateInstance` (`steamxr_win64.json`) | yes | with SteamVR stopped: sources disagree, so PeakXR does not call it then | seconds; a failing call took 5.5 s | #152 |
| Proton, `state` -1 or key absent | `VR_InitInternal2` | no | no | fast | `vrclient_main.c:69-94` |
| Proton, `state` 0 | `VR_InitInternal2` or wineopenxr negotiate | forever, until `state` changes | no | unbounded | `vrclient_main.c:96-123`, `openxr_loader.c:111-135` |
| Proton, `state` 1 | `VR_InitInternal2(Background)` | short | no | assumption ≤2 s, R4 measures it | |
| Proton, `state` 1 | `xrCreateInstance` via wineopenxr | short | follows the host runtime | assumption | |
| Linux SteamVR, native | `xrCreateInstance` with SteamVR down | forever | n/a | unbounded | `openxr_loader.c:79-84` |
| VDXR, Windows | `xrCreateInstance` | no | no process start found in source; loads `VirtualDesktop.Injector64.dll` only for apps that carry `OVRPlugin.dll` (`instance.cpp:246-292`) | fast | VDXR source |
| VDXR, Windows | `xrGetSystem(HMD)` | can | streamer not running: falls back to the Oculus runtime through LibOVR (`system.cpp` `initializeOVR`), whose process behaviour is unsourced | unknown | VDXR source |
| Meta (Oculus PC), WMR, Pimax Play, Varjo Base | `xrCreateInstance` / `xrGetSystem` | unknown | unknown: no vendor source found | unknown | see allow-list |

## Chosen order

Replaced on 2026-12-27; the first version ran an OpenVR Background init and picked the runtime from the active OpenXR manifest.

1. Read Proton's `state`. While it is 0, poll every 100 ms for up to 5 s.
2. `state` has a value (Proton): -1 gives NoServer, a lasting 0 gives TimedOut, and 1 gives Headset when `openxr_vulkan_device_extensions` exists, else NoHeadset. No DLL loads.
3. No value (Windows): without a running `vrserver.exe` the result is NoServer. Otherwise point `XR_RUNTIME_JSON` at that SteamVR's `steamxr_win64.json`, unless the player set the variable.
4. Then, on the `PeakXR.OpenXRProbe` background thread, call `xrCreateInstance`, `xrGetSystem` and `xrDestroyInstance` through the shipped `openxr_loader.dll`, for up to 10 s. Each call is first appended to `BepInEx/PeakXR-probe.log`. `BepInEx/PeakXR.probe-running` exists while the probe runs, also past a timeout until the abandoned thread returns: a launch that finds it skips the probe once and starts flat, because the last one ended the game.
5. `Detect`. Only `Headset` starts VR, through OpenXR.

## Rejected signals

- **Process checks** (vrserver, vrmonitor, OVRServer) as a headset signal: a process can run while the headset is off (#260 body). Since 2026-12-27 `vrserver.exe` is allowed as a gate only, before PeakXR asks OpenXR on Windows.
- **`VR_IsHmdPresent`, with or without init.**
  - Before init, it loads vrclient and calls `IVRClientCore::BIsHmdPresent` (`openvr_api_public.cpp:200-224`); after init, it calls the same method (`:204-208`).
  - Valve's reply on openvr#428 (2017-05-04) says `BIsHmdPresent` matches the USB VID/PID pairs listed in the installed drivers' manifests. Installed Oculus drivers alone made it return true on a PC with no headset, and later replies through 2026 still report true with nothing attached.
  - A USB match also says nothing about wireless or streamed headsets (ALVR, Steam Link, Virtual Desktop).
  - Under Proton it returns the helper's cached `is_hmd_present` (`vrclient_main.c:706-714`).
- **`xrEnumerateInstanceExtensionProperties`.** It makes the loader negotiate with the runtime (on Proton that blocks while `state` is 0, `openxr_loader.c:1601`) and says nothing about a headset.
- **App types other than Background.**
  - `Scene` (1) and `Overlay` (2) may start SteamVR (openvr#428: "VR_Init starts SteamVR unconditionally").
  - `Utility` (4) loads no drivers, so it cannot see a headset (`openvr.h:1675-1676`).
  - `Other` (0) is unspecified.
- **`xrCreateInstance` against a runtime that is not allow-listed.** It may start SteamVR on Windows, hangs on native Linux SteamVR, and its behaviour on other vendors is unsourced.

## Allow-list verdict (OpenXR `xrCreateInstance` + `xrGetSystem` probe)

The bar for an entry: a cited source shows that, on every path the probe takes, `xrCreateInstance` starts nothing and `xrGetSystem` returns -35 while the headset is not ready.

| Candidate | Verdict | Why |
|---|---|---|
| SteamVR (Windows) | only while `vrserver.exe` runs (2026-12-27) | `xrCreateInstance` may start a stopped SteamVR; sources disagree |
| wineopenxr (Proton) | no | Blocks while `state` is 0. The registry values Proton's helper leaves already answer the question |
| Virtual Desktop (VDXR) | no, for now | The source has no process start in `xrCreateInstance` (`instance.cpp`; a repo code search finds no `CreateProcess` or `ShellExecute`), and it shows that `xrGetSystem` returns -35 when `ensureOVRSession()` fails (`system.cpp:59-62`). But with the Streamer not running, `initializeOVR` falls back to the Oculus runtime (default `allow_oculus_runtime = true`), whose start behaviour is unsourced, and `ovr_Create` errors other than `ovrError_NoHmd` go to `CHECK_OVRCMD`, not -35. Assumption A-VDXR below |
| Meta (Oculus PC / Horizon Link) | no | Closed runtime, no vendor doc on process start or the no-headset `xrGetSystem` result. The one Meta forum thread found only reports that `xrGetSystem` blocks about 0.5 s with AirLink off (2022) |
| Windows Mixed Reality | no | No Microsoft doc found on either point. WMR is deprecated |
| Pimax (Pimax Play runtime) | no | Closed runtime with no doc. The older open-source PimaxXR (`mbucchia/Pimax-OpenXR`, MIT) has a -35 path in `system.cpp`, but it is not the runtime Pimax ships now |
| Varjo (Varjo Base) | no | Varjo docs cover setup only (the runtime installs with Varjo Base; toggles under System > Compatibility). Nothing on process start or `xrGetSystem` |

**Allow-list: SteamVR only, behind the process gate.** Players of the other runtimes set `Mode = OpenXR` (A3).

## Assumptions and the runs that settle them

2026-12-27: history where they name the OpenVR probe. A-state0 and A-wineserver still hold for the registry read.

- **A-timing.** A Background init with the server up takes about 2 s at most, and with the server down it fails fast (Windows). Settled by the `[detect]` ms in R4 (Proton, up), N1 (Windows, down) and N2 (Windows, up).
- **A-state0.** At preloader time under Proton, `state` is usually still 0, because the helper's thread does a Background init, a Vulkan instance and extension queries (`unixlib.cpp:179-271`). It turns 1 within the 5 s budget when SteamVR is up. Settled by R4: the Proton state and poll ms in `[detect]`.
- **A-wineserver.** The key is volatile and written once per key creation (`vrclient_main.c:342-353`). A game restarted while the prefix's wineserver is still alive reuses the old `state`. A player who quits, starts SteamVR and relaunches within the wineserver's idle window may still read -1 and get flat. Settled by a rig run: launch with SteamVR stopped, quit, start SteamVR, relaunch at once and again after 30 s, and compare the `[detect]` state lines. The `IncrementalGcSetup` relaunch child is not affected, because it inherits `PEAKXR_START` and probes nothing.
- **A-sleep.** `IsTrackedDeviceConnected(0)` is false, or the class is not HMD, while the headset sleeps or is off but the server runs. ALVR or the Steam Frame may keep device 0 connected. Settled by N3 (Windows, Frame off with SteamVR up) and a rig run with SteamVR up and ALVR disconnected.
- **A-reload.** Loading and freeing `openvr_api.dll` (and under Proton, `C:\vrclient\bin\vrclient_x64.dll`) in the preloader leaves no state that breaks Unity's later OpenVR or OpenXR start. `VR_ShutdownInternal` unloads vrclient (`openvr_api_public.cpp:88-109`), and Proton's `DLL_PROCESS_DETACH` calls `vrclient_unload` (`vrclient_main.c:51-63`). Settled by R4 and N2 (VR starts after the probe).
- **A-VDXR.** VDXR could join the allow-list if the Oculus fallback is disabled or proven inert, and every `ovr_Create` failure maps to -35. Settled only by a Windows machine with Virtual Desktop, which the project does not have. It stays out until then.
- **A-GE.** Under GE-Proton with WiVRn or Monado and no SteamVR, `state` may be -1 or the OpenVR probe fails. Either way the result is NoHeadset and flat, and the player forces `Mode = OpenXR`. Not tested.

## Measured

2026-12-27: these runs used the OpenVR probe, since removed. The Proton `state` times still apply.

Proton runs from 2026-11-28 on branch `fix/flat-vanilla` at `2d459b67`. The rig is Linux with Proton-CachyOS 11.0 and SteamVR plus ALVR (a virtual headset), and PEAK 3.1.0 renders on the integrated GPU. Every ms below comes from the run's `[detect]` line.

| Run | SteamVR | Proton state | OpenVR probe | OpenXR kind | Verdict, total |
|---|---|---|---|---|---|
| R4 (second launch) | up | 0 -> 1 after 3410 ms | Headset in 2133 ms (device 0 connected, class 1) | Wine | Detected OpenXR, 5548 ms |
| A-wineserver, relaunch at once | up | 0 -> 1 after 1810 ms | Headset in 2185 ms | Wine | Detected OpenXR, 4006 ms |
| A-wineserver, relaunch after 30 s | up | 0 -> 1 after 3518 ms | Headset in 2151 ms | Wine | Detected OpenXR, 5674 ms |
| R1, R2, P1, P2, R5 cleanup, R6 | stopped | -1 | NoServer, no DLL loaded | Wine | NoHeadset Disabled, 4 ms |

What the runs settle:

- **A-state0 holds.** At preloader time `state` was 0 in all three SteamVR-up launches. It turned 1 after 1.8 to 3.5 s.
- **A-timing holds only just.** Under Proton, the Background init with the server up took 2133 to 2185 ms, slightly over the "about 2 s" assumed. The whole detect took 4.0 to 5.7 s, which is past the 5 s budget twice. The probe still finished each time, but only because of its 3 s floor, with about 0.85 s to spare; a slower machine would have ended in `TimedOut` and started flat with SteamVR up. Since then the OpenVR probe has its own 4 s after the Proton wait of up to 5 s (`XRStartDecision.OpenVRWait`), so a launch waits at most 9 s. With SteamVR stopped, detect takes 4 ms.
- **A-reload holds on Proton.** `vr.00-session` passed after the probe in R4 and in both A-wineserver launches. The probe loaded `openvr_api.dll`, ran the Background init and freed the DLL, and OpenXR then started.
- **A-wineserver: not reproduced on direct Proton launches.** In seven timed quits, the prefix's wineserver exited 1 to 2 s after the game. The quit itself was either the self-test's own quit or a SIGTERM. A relaunch 26 s after a SteamVR-stopped quit (SteamVR was started in between) and one 36 s after a quit read a fresh key: 0, then 1. So the stale `state` window is about 2 s after the game exits, shorter than SteamVR takes to start. The runs used direct Proton launches, not Steam's own launch. Nothing in a Steam launch is known to keep the wineserver alive, but that path was not timed.
- **`FnTable:IVRSystem_023` works under Proton.** The probe log lists every call through `GetTrackedDeviceClass(0)` and `VR_ShutdownInternal`. No "missing export" note appeared.
- **N1 to N3 of the OpenVR probe were never measured on Windows**, and that probe is gone. What OpenXR answers there is in the table above. ALVR keeps device 0 connected without its client.
