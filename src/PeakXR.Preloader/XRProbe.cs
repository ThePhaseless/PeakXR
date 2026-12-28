using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using BepInEx;
using BepInEx.Logging;
using PeakXR.Core;

namespace PeakXR.Preloader;

/// <summary>
/// Auto's native side (#260): asks whether a running SteamVR has a headset without starting SteamVR or any other
/// runtime. Proton's helper already asked the host's OpenXR runtime and left the answer in the registry; on Windows,
/// while SteamVR runs, the shipped openxr_loader.dll asks SteamVR's own OpenXR runtime. Signatures and constants:
/// openxr.h 1.1.53. Sources: docs/research/xr-availability.md.
/// </summary>
internal static class XRProbe
{
    /// <summary>The probe's own log, appended line by line before each call into the OpenXR loader: BepInEx writes
    /// LogOutput.log only after the preloader, so a crash in the probe would leave nothing there.</summary>
    public const string ProbeLogName = "PeakXR-probe.log";

    /// <summary>There while the OpenXR probe runs; found at the next start, it means that probe ended the game.</summary>
    public const string RunningMarkerName = "PeakXR.probe-running";

    private static readonly TimeSpan ProtonPoll = TimeSpan.FromMilliseconds(100);

    private const string LoaderDll = "openxr_loader.dll";

    // openxr.h: XR_TYPE_INSTANCE_CREATE_INFO, XR_TYPE_SYSTEM_GET_INFO, XR_FORM_FACTOR_HEAD_MOUNTED_DISPLAY,
    // XR_MAKE_VERSION(1, 0, 0).
    private const int InstanceCreateInfoType = 3;
    private const int SystemGetInfoType = 4;
    private const int HeadMountedDisplay = 1;
    private const ulong ApiVersion10 = 1UL << 48;

    // Predefined keys are sign-extended on x64 (winreg.h); RRF_* from the RegGetValueW docs (learn.microsoft.com, winreg.h).
    private static readonly IntPtr CurrentUser = new(unchecked((int)0x80000001));
    private const uint RegSz = 0x00000002;
    private const uint RegDword = 0x00000010;

    /// <summary>Auto's verdict, with one <c>[detect]</c> line saying how it was reached.</summary>
    public static XRStartVerdict Detect(string openXRDepsDir, ManualLogSource log)
    {
        var clock = Stopwatch.StartNew();
        string proton = "none";
        ProbeResult result;
        long asked = 0;
        try
        {
            int? first = ProtonState();
            int? state = first;
            // 0: the helper's own init still runs, and any OpenXR load would block until it ends.
            while (state == 0 && clock.Elapsed < XRStartDecision.ProtonWait)
            {
                Thread.Sleep(ProtonPoll);
                state = ProtonState();
            }
            proton =
                first == 0
                    ? $"0 -> {Show(state)} after {clock.ElapsedMilliseconds} ms"
                    : Show(first);
            asked = clock.ElapsedMilliseconds;
            result = state.HasValue ? AskProton(state.Value) : AskSteamVR(openXRDepsDir, log);
        }
        catch (Exception e)
        {
            result = new ProbeResult(HeadsetProbe.Failed, $"{e.GetType().Name}: {e.Message}");
        }
        long probeMs = clock.ElapsedMilliseconds - asked;

        var verdict = XRStartDecision.Detect(result.Probe);
        log.LogInfo(
            UserPath.Redact(
                $"[detect] proton state {proton}; headset {result.Probe} in {probeMs} ms"
                    + (string.IsNullOrEmpty(result.Note) ? "" : $" ({result.Note})")
                    + $"; {verdict.Reason} {verdict.Runtime} after {clock.ElapsedMilliseconds} ms"
            )
        );
        return verdict;
    }

    /// <summary>Proton's own answer; loads nothing.</summary>
    private static ProbeResult AskProton(int state)
    {
        var probe = XRStartDecision.FromProton(state, HasProtonSystem());
        string note = probe switch
        {
            HeadsetProbe.TimedOut => "Proton still initialising",
            HeadsetProbe.NoHeadset =>
                "Proton's OpenXR found no headset; is SteamVR the active OpenXR runtime?",
            HeadsetProbe.Headset => null,
            _ => $"Proton state {Show(state)}",
        };
        return new ProbeResult(probe, note);
    }

    /// <summary>Asks SteamVR's OpenXR runtime for a headset, only while SteamVR already runs.</summary>
    private static ProbeResult AskSteamVR(string openXRDepsDir, ManualLogSource log)
    {
        if (File.Exists(MarkerPath))
        {
            // The last probe never finished: the game died inside it. Flat once, then the next launch tries again.
            log.LogWarning(
                $"[detect] the last OpenXR probe did not finish; its last step is in BepInEx/{ProbeLogName}. Starting flat; the next launch checks again"
            );
            TryIO(() => File.Delete(MarkerPath));
            return new ProbeResult(HeadsetProbe.Failed, "last probe did not finish");
        }
        string manifest = SteamVRManifest();
        if (manifest == null)
            return new ProbeResult(HeadsetProbe.NoServer, "vrserver not running");
        // A runtime the player set stays.
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("XR_RUNTIME_JSON")))
        {
            if (!File.Exists(manifest))
                return new ProbeResult(HeadsetProbe.NotInstalled, $"{manifest} not found");
            // For this process and the game it may restart: the headset is SteamVR's, whatever runtime is active.
            Environment.SetEnvironmentVariable("XR_RUNTIME_JSON", manifest);
            log.LogInfo(UserPath.Redact($"[detect] XR_RUNTIME_JSON={manifest}"));
        }
        return RunOpenXR(Path.Combine(openXRDepsDir, LoaderDll), XRStartDecision.OpenXRWait, log);
    }

    /// <summary>SteamVR's OpenXR manifest, found from the running vrserver.exe (<c>SteamVR\bin\win64</c>), or null when
    /// SteamVR does not run. Only a gate: xrCreateInstance may start a stopped SteamVR. It never says there is a
    /// headset, since SteamVR also runs with the headset off; OpenXR answers that (#260).</summary>
    private static string SteamVRManifest()
    {
        string manifest = null;
        foreach (var server in Process.GetProcessesByName("vrserver"))
            using (server)
                manifest ??= Path.GetFullPath(
                    Path.Combine(
                        Path.GetDirectoryName(server.MainModule.FileName),
                        "..",
                        "..",
                        "steamxr_win64.json"
                    )
                );
        return manifest;
    }

    /// <summary>Runs the probe on its own thread so a hung server cannot hold the launch past the budget. After a
    /// timeout the thread is abandoned with the DLL loaded and the marker in place; the verdict then never picks a
    /// runtime.</summary>
    private static ProbeResult RunOpenXR(string dllPath, TimeSpan wait, ManualLogSource log)
    {
        if (!File.Exists(dllPath))
            return new ProbeResult(HeadsetProbe.NotInstalled, $"{LoaderDll} not packaged");
        TryIO(() =>
            File.WriteAllText(
                ProbeLogPath,
                $"PeakXR OpenXR probe {DateTime.UtcNow.ToString("u", CultureInfo.InvariantCulture)}\n"
            )
        );
        TryIO(() => File.WriteAllText(MarkerPath, ""));
        // The probe thread deletes the marker when it returns. After a timeout it is still inside the runtime and
        // can still end the game, so the marker stays until then; a probe that never returns starts the next launch
        // flat once.
        var run = new OpenXRRun(dllPath, log);
        var thread = new Thread(run.Execute) { IsBackground = true, Name = "PeakXR.OpenXRProbe" };
        thread.Start();
        return thread.Join(wait) ? run.Result : new ProbeResult(HeadsetProbe.TimedOut, "no answer");
    }

    private static string ProbeLogPath => Path.Combine(Paths.BepInExRootPath, ProbeLogName);

    private static string MarkerPath => Path.Combine(Paths.BepInExRootPath, RunningMarkerName);

    /// <summary>The probe log and marker are aids only: a file that cannot be written must not change the verdict.</summary>
    private static void TryIO(Action write)
    {
        try
        {
            write();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Nothing to do: LogOutput.log still gets the same lines once the game is up.
        }
    }

    /// <summary>Proton's <c>HKCU\Software\Wine\VR</c> <c>state</c> (vrclient_main.c:284-294); null when absent,
    /// which is always the case on Windows.</summary>
    private static int? ProtonState()
    {
        var data = new byte[4];
        uint size = (uint)data.Length;
        if (
            RegGetValueW(CurrentUser, @"Software\Wine\VR", "state", RegDword, out _, data, ref size)
            != 0
        )
            return null;
        // REG_DWORD -1 is stored as 0xFFFFFFFF.
        return unchecked((int)BitConverter.ToUInt32(data, 0));
    }

    /// <summary>Whether Proton's helper found a headset on the host's OpenXR runtime: it writes this value only when
    /// xrGetSystem succeeded, before it sets <c>state</c> 1.</summary>
    private static bool HasProtonSystem()
    {
        uint size = 0;
        return RegGetValueW(
                CurrentUser,
                @"Software\Wine\VR",
                "openxr_vulkan_device_extensions",
                RegSz,
                out _,
                null,
                ref size
            ) == 0;
    }

    private static string Show(int? state) =>
        state.HasValue ? state.Value.ToString(CultureInfo.InvariantCulture) : "none";

    private sealed class ProbeResult(HeadsetProbe probe, string note)
    {
        public HeadsetProbe Probe { get; } = probe;
        public string Note { get; } = note;
    }

    /// <summary>One probe on <c>PeakXR.OpenXRProbe</c>. <see cref="Result"/> is assigned once, at the end; the
    /// caller reads it only after a successful Join.</summary>
    private sealed class OpenXRRun(string dllPath, ManualLogSource log)
    {
        public ProbeResult Result { get; private set; }

        public void Execute()
        {
            try
            {
                Result = Probe();
            }
            catch (Exception e)
            {
                // An exception escaping this thread would end the process.
                Result = new ProbeResult(HeadsetProbe.Failed, $"{e.GetType().Name}: {e.Message}");
            }
            finally
            {
                TryIO(() => File.Delete(MarkerPath));
            }
        }

        private ProbeResult Probe()
        {
            Call($"LoadLibraryW {LoaderDll}");
            IntPtr library = LoadLibraryW(dllPath);
            if (library == IntPtr.Zero)
                return new ProbeResult(
                    HeadsetProbe.Failed,
                    $"LoadLibraryW error {Marshal.GetLastWin32Error()}"
                );
            try
            {
                return Probe(library);
            }
            finally
            {
                Call("FreeLibrary");
                FreeLibrary(library);
            }
        }

        private ProbeResult Probe(IntPtr library)
        {
            // Every export is resolved before any is called: a marshalling or packaging mistake names itself.
            if (
                !Export(
                    library,
                    "xrCreateInstance",
                    out CreateInstanceFn createInstance,
                    out string missing
                )
                || !Export(library, "xrGetSystem", out GetSystemFn getSystem, out missing)
                || !Export(
                    library,
                    "xrDestroyInstance",
                    out DestroyInstanceFn destroyInstance,
                    out missing
                )
            )
                return new ProbeResult(HeadsetProbe.Failed, $"missing export {missing}");

            var create = new InstanceCreateInfo
            {
                Type = InstanceCreateInfoType,
                ApplicationName = "PEAK",
                EngineName = "PeakXR",
                ApiVersion = ApiVersion10,
            };
            Call("xrCreateInstance");
            int created = createInstance(ref create, out ulong instance);
            if (created != 0)
                return new ProbeResult(HeadsetProbe.Failed, $"xrCreateInstance {created}");
            try
            {
                var get = new SystemGetInfo
                {
                    Type = SystemGetInfoType,
                    FormFactor = HeadMountedDisplay,
                };
                Call("xrGetSystem");
                int found = getSystem(instance, ref get, out _);
                return new ProbeResult(XRStartDecision.FromSystem(found), $"xrGetSystem {found}");
            }
            finally
            {
                Call("xrDestroyInstance");
                destroyInstance(instance);
            }
        }

        // Named before each call into the OpenXR loader, so a crash there leaves its last step in the probe log
        // (docs/debugging.md, Startup: the [detect] line). The registry reads and GetProcAddress are system calls
        // that only read; logging the 100 ms Proton poll would spam.
        private void Call(string what)
        {
            string line = $"OpenXR probe: calling {what}";
            TryIO(() => File.AppendAllText(ProbeLogPath, line + "\n"));
            log.LogInfo(line);
        }

        private static bool Export<T>(
            IntPtr library,
            string name,
            out T function,
            out string missing
        )
            where T : Delegate
        {
            IntPtr address = GetProcAddress(library, name);
            function =
                address == IntPtr.Zero ? null : Marshal.GetDelegateForFunctionPointer<T>(address);
            missing = name;
            return function != null;
        }
    }

    // --- OpenXR loader exports (openxr.h 1.1.53). XRAPI_CALL is __stdcall, the one x64 convention.

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CreateInstanceFn(ref InstanceCreateInfo info, out ulong instance);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetSystemFn(ulong instance, ref SystemGetInfo info, out ulong system);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int DestroyInstanceFn(ulong instance);

    /// <summary>XrInstanceCreateInfo with XrApplicationInfo inlined: 328 bytes on x64, ApiVersion at 288. No layers
    /// and no extensions.</summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    private struct InstanceCreateInfo
    {
        public int Type;
        public IntPtr Next;
        public ulong Flags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string ApplicationName;
        public uint ApplicationVersion;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string EngineName;
        public uint EngineVersion;
        public ulong ApiVersion;
        public uint LayerCount;
        public IntPtr Layers;
        public uint ExtensionCount;
        public IntPtr Extensions;
    }

    /// <summary>XrSystemGetInfo: 24 bytes on x64.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct SystemGetInfo
    {
        public int Type;
        public IntPtr Next;
        public int FormFactor;
    }

    // --- Win32. Wide strings for these two only: every OpenXR string is a narrow char*.

    [DllImport("kernel32", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern IntPtr LoadLibraryW([MarshalAs(UnmanagedType.LPWStr)] string path);

    [DllImport("advapi32", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int RegGetValueW(
        IntPtr key,
        string subKey,
        string value,
        uint flags,
        out uint type,
        [Out] byte[] data,
        ref uint dataSize
    );

    [DllImport("kernel32", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FreeLibrary(IntPtr library);

    // Win32 has no GetProcAddressW: export names are ANSI.
    [DllImport(
        "kernel32",
        CharSet = CharSet.Ansi,
        ExactSpelling = true,
        BestFitMapping = false,
        ThrowOnUnmappableChar = true
    )]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern IntPtr GetProcAddress(
        IntPtr library,
        [MarshalAs(UnmanagedType.LPStr)] string name
    );
}
