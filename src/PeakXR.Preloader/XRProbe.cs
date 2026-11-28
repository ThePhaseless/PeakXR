using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using BepInEx;
using BepInEx.Logging;
using PeakXR.Core;

namespace PeakXR.Preloader;

/// <summary>
/// Auto's native side (#260): asks whether a running SteamVR tracks a headset without starting SteamVR or any other
/// runtime, then reads which OpenXR runtime is active. Proton's helper already ran a Background init and left the
/// answer in the registry; otherwise the shipped openvr_api.dll does one Background init. Signatures, constants and
/// table indices: openvr.h / openvr_capi.h 2.12.14, as cited in docs/research/xr-availability.md.
/// </summary>
internal static class XRProbe
{
    /// <summary>The Proton poll's limit; the OpenVR probe gets what is left of it, but never less than
    /// <see cref="OpenVRFloor"/>.</summary>
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(5);

    /// <summary>A slow Proton helper must not leave a running headset too little time to answer (about 2 s).</summary>
    private static readonly TimeSpan OpenVRFloor = TimeSpan.FromSeconds(3);

    /// <summary>The probe's own log, appended line by line before each call into Valve's DLL: BepInEx writes
    /// LogOutput.log only after the preloader, so a crash in the probe would leave nothing there.</summary>
    public const string ProbeLogName = "PeakXR-probe.log";

    /// <summary>There while the OpenVR probe runs; found at the next start, it means that probe ended the game.</summary>
    public const string RunningMarkerName = "PeakXR.probe-running";

    private static readonly TimeSpan ProtonPoll = TimeSpan.FromMilliseconds(100);

    private const string OpenVRDll = "openvr_api.dll";

    // openvr.h:1673 VRApplication_Background: never starts SteamVR, fails with 121 when no server runs (openvr.h:1799).
    private const int BackgroundApp = 3;
    private const int NoServerForBackgroundApp = 121;

    // openvr.h:2587 IVRSystem_Version; openvr_capi.h:2878 VR_IVRSystem_FnTable, zero-based fields :2899/:2900.
    // Proton's vrclient serves the same table (vrclient_generated.c:224, winIVRSystem.c:13213-13243).
    private const string SystemTable = "FnTable:IVRSystem_023";
    private const int GetTrackedDeviceClassField = 19;
    private const int IsTrackedDeviceConnectedField = 20;

    // openvr.h:290 k_unTrackedDeviceIndex_Hmd, openvr.h:299 TrackedDeviceClass_HMD.
    private const uint HmdIndex = 0;
    private const int HmdClass = 1;

    // Predefined keys are sign-extended on x64 (winreg.h); RRF_* from the RegGetValueW docs (learn.microsoft.com, winreg.h).
    private static readonly IntPtr CurrentUser = new(unchecked((int)0x80000001));
    private static readonly IntPtr LocalMachine = new(unchecked((int)0x80000002));
    private const uint RegSz = 0x00000002;
    private const uint RegDword = 0x00000010;
    private const uint Wow6464Key = 0x00010000;

    /// <summary>Auto's verdict, with one <c>[detect]</c> line saying how it was reached.</summary>
    public static XRStartVerdict Detect(string openVRDepsDir, ManualLogSource log)
    {
        var clock = Stopwatch.StartNew();
        string proton = "none";
        OpenVRResult openVR;
        long openVRMs = 0;
        string manifestPath = null;
        var kind = XRRuntimeKind.None;
        try
        {
            int? first = ProtonState();
            int? state = first;
            // 0: the helper's own init still runs, and any OpenVR or OpenXR load would block until it ends.
            while (state == 0 && clock.Elapsed < Budget)
            {
                Thread.Sleep(ProtonPoll);
                state = ProtonState();
            }
            proton =
                first == 0
                    ? $"0 -> {Show(state)} after {clock.ElapsedMilliseconds} ms"
                    : Show(first);

            OpenVRProbe? early =
                state == 0 ? OpenVRProbe.TimedOut : XRStartDecision.FromProtonState(state);
            if (early.HasValue)
                openVR = new OpenVRResult(
                    early.Value,
                    state == 0 ? "Proton still initialising" : "Proton state -1"
                );
            else if (File.Exists(MarkerPath))
            {
                // The last probe never finished: the game died inside it. Flat once, then the next launch tries again.
                log.LogWarning(
                    $"[detect] the last OpenVR probe did not finish; its last step is in BepInEx/{ProbeLogName}. Starting flat; the next launch checks again"
                );
                TryIO(() => File.Delete(MarkerPath));
                openVR = new OpenVRResult(OpenVRProbe.Failed, "last probe did not finish");
            }
            else
            {
                var started = clock.ElapsedMilliseconds;
                var remaining = Budget - clock.Elapsed;
                if (remaining < OpenVRFloor)
                    remaining = OpenVRFloor;
                openVR = RunOpenVR(Path.Combine(openVRDepsDir, OpenVRDll), remaining, log);
                openVRMs = clock.ElapsedMilliseconds - started;
            }
        }
        catch (Exception e)
        {
            openVR = new OpenVRResult(OpenVRProbe.Failed, $"{e.GetType().Name}: {e.Message}");
        }
        try
        {
            manifestPath = ActiveRuntime();
            kind = XRStartDecision.Classify(
                manifestPath,
                ManifestText(manifestPath),
                openVR.RuntimePath
            );
        }
        catch (Exception e)
        {
            // Only picks OpenXR over OpenVR after a headset; None sends that headset through OpenVR.
            log.LogWarning($"[detect] could not read the active OpenXR runtime: {e.Message}");
        }

        var verdict = XRStartDecision.Detect(openVR.Probe, kind);
        log.LogInfo(
            UserPath.Redact(
                $"[detect] proton state {proton}; OpenVR {openVR.Probe} in {openVRMs} ms"
                    + (string.IsNullOrEmpty(openVR.Note) ? "" : $" ({openVR.Note})")
                    + $"; OpenXR runtime {kind} '{manifestPath}'; {verdict.Reason} {verdict.Runtime} after {clock.ElapsedMilliseconds} ms"
            )
        );
        return verdict;
    }

    /// <summary>Runs the probe on its own thread so a hung server cannot hold the launch past the budget. After a
    /// timeout the thread is abandoned with the DLL loaded and the marker in place; the verdict then never picks a
    /// runtime.</summary>
    private static OpenVRResult RunOpenVR(string dllPath, TimeSpan remaining, ManualLogSource log)
    {
        if (!File.Exists(dllPath))
            return new OpenVRResult(OpenVRProbe.NotInstalled, $"{OpenVRDll} not packaged");
        TryIO(() =>
            File.WriteAllText(
                ProbeLogPath,
                $"PeakXR OpenVR probe {DateTime.UtcNow.ToString("u", CultureInfo.InvariantCulture)}\n"
            )
        );
        TryIO(() => File.WriteAllText(MarkerPath, ""));
        // The probe thread deletes the marker when it returns. After a timeout it is still inside Valve's DLL and
        // can still end the game, so the marker stays until then; a probe that never returns starts the next launch
        // flat once.
        var run = new OpenVRRun(dllPath, log);
        var thread = new Thread(run.Execute) { IsBackground = true, Name = "PeakXR.OpenVRProbe" };
        thread.Start();
        return thread.Join(remaining)
            ? run.Result
            : new OpenVRResult(OpenVRProbe.TimedOut, "no answer");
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

    /// <summary>The active OpenXR manifest: XR_RUNTIME_JSON wins, else the 64-bit ActiveRuntime value
    /// (OpenXR loader runtime.adoc:84-118, :680-692). Reading it loads nothing.</summary>
    private static string ActiveRuntime()
    {
        string env = Environment.GetEnvironmentVariable("XR_RUNTIME_JSON");
        if (!string.IsNullOrEmpty(env))
            return env;
        // shortcut: a path longer than 2047 characters reads as no runtime; read the size first if one ever is.
        var data = new byte[4096];
        uint size = (uint)data.Length;
        if (
            RegGetValueW(
                LocalMachine,
                @"SOFTWARE\Khronos\OpenXR\1",
                "ActiveRuntime",
                RegSz | Wow6464Key,
                out _,
                data,
                ref size
            ) != 0
        )
            return null;
        return Encoding.Unicode.GetString(data, 0, (int)size).TrimEnd('\0');
    }

    private static string Show(int? state) =>
        state.HasValue ? state.Value.ToString(CultureInfo.InvariantCulture) : "none";

    private static string ManifestText(string path)
    {
        try
        {
            return string.IsNullOrEmpty(path) || !File.Exists(path) ? "" : File.ReadAllText(path);
        }
        catch (Exception)
        {
            // Unreadable counts as no file: Classify gives None and a headset goes through OpenVR.
            return "";
        }
    }

    private sealed class OpenVRResult(OpenVRProbe probe, string note, string runtimePath = null)
    {
        public OpenVRProbe Probe { get; } = probe;
        public string Note { get; } = note;

        /// <summary>The SteamVR folder <c>VR_GetRuntimePath</c> reported, for Classify.</summary>
        public string RuntimePath { get; } = runtimePath;
    }

    /// <summary>One probe on <c>PeakXR.OpenVRProbe</c>. <see cref="Result"/> is assigned once, at the end; the
    /// caller reads it only after a successful Join.</summary>
    private sealed class OpenVRRun(string dllPath, ManualLogSource log)
    {
        public OpenVRResult Result { get; private set; }

        public void Execute()
        {
            try
            {
                Result = Probe();
            }
            catch (Exception e)
            {
                // An exception escaping this thread would end the process.
                Result = new OpenVRResult(OpenVRProbe.Failed, $"{e.GetType().Name}: {e.Message}");
            }
            finally
            {
                TryIO(() => File.Delete(MarkerPath));
            }
        }

        private OpenVRResult Probe()
        {
            Call($"LoadLibraryW {OpenVRDll}");
            IntPtr library = LoadLibraryW(dllPath);
            if (library == IntPtr.Zero)
                return new OpenVRResult(
                    OpenVRProbe.Failed,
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

        private OpenVRResult Probe(IntPtr library)
        {
            // Every export is resolved before any is called: a marshalling or packaging mistake names itself.
            if (
                !Export(
                    library,
                    "VR_IsRuntimeInstalled",
                    out IsRuntimeInstalledFn isRuntimeInstalled,
                    out string missing
                )
                || !Export(
                    library,
                    "VR_GetRuntimePath",
                    out GetRuntimePathFn getRuntimePath,
                    out missing
                )
                || !Export(
                    library,
                    "VR_InitInternal2",
                    out InitInternal2Fn initInternal2,
                    out missing
                )
                || !Export(
                    library,
                    "VR_GetGenericInterface",
                    out GetGenericInterfaceFn getGenericInterface,
                    out missing
                )
                || !Export(
                    library,
                    "VR_ShutdownInternal",
                    out ShutdownInternalFn shutdownInternal,
                    out missing
                )
                || !Export(
                    library,
                    "VR_GetVRInitErrorAsSymbol",
                    out GetVRInitErrorAsSymbolFn errorSymbol,
                    out missing
                )
            )
                return new OpenVRResult(OpenVRProbe.Failed, $"missing export {missing}");

            Call("VR_IsRuntimeInstalled");
            if (!isRuntimeInstalled())
                return new OpenVRResult(OpenVRProbe.NotInstalled, "no OpenVR runtime registered");

            Call("VR_GetRuntimePath");
            var buffer = new byte[1024];
            string runtimePath = null;
            // A too-small buffer comes back true and empty (openvr_api_public.cpp:286-317).
            if (
                getRuntimePath(buffer, (uint)buffer.Length, out uint required)
                && required <= buffer.Length
            )
            {
                int end = Array.IndexOf(buffer, (byte)0);
                runtimePath = Encoding.UTF8.GetString(buffer, 0, end < 0 ? buffer.Length : end);
            }

            Call("VR_InitInternal2 Background");
            initInternal2(
                out int error,
                BackgroundApp,
                IntPtr.Zero /* pStartupInfo: init with none */
            );
            if (error != 0)
            {
                Call("VR_GetVRInitErrorAsSymbol");
                string symbol = Marshal.PtrToStringAnsi(errorSymbol(error));
                return new OpenVRResult(
                    error == NoServerForBackgroundApp ? OpenVRProbe.NoServer : OpenVRProbe.Failed,
                    symbol,
                    runtimePath
                );
            }
            try
            {
                Call($"VR_GetGenericInterface {SystemTable}");
                IntPtr table = getGenericInterface(SystemTable, out int tableError);
                if (table == IntPtr.Zero || tableError != 0)
                    return new OpenVRResult(
                        OpenVRProbe.Failed,
                        $"no IVRSystem ({Marshal.PtrToStringAnsi(errorSymbol(tableError))})",
                        runtimePath
                    );
                IntPtr connectedField = Marshal.ReadIntPtr(
                    table,
                    IsTrackedDeviceConnectedField * IntPtr.Size
                );
                IntPtr classField = Marshal.ReadIntPtr(
                    table,
                    GetTrackedDeviceClassField * IntPtr.Size
                );
                if (connectedField == IntPtr.Zero || classField == IntPtr.Zero)
                    return new OpenVRResult(OpenVRProbe.Failed, "no IVRSystem method", runtimePath);

                Call("IVRSystem IsTrackedDeviceConnected(0)");
                bool connected = Marshal.GetDelegateForFunctionPointer<IsTrackedDeviceConnectedFn>(
                    connectedField
                )(HmdIndex);
                Call("IVRSystem GetTrackedDeviceClass(0)");
                int deviceClass = Marshal.GetDelegateForFunctionPointer<GetTrackedDeviceClassFn>(
                    classField
                )(HmdIndex);
                return new OpenVRResult(
                    connected && deviceClass == HmdClass
                        ? OpenVRProbe.Headset
                        : OpenVRProbe.NoHeadset,
                    $"device 0 connected {connected}, class {deviceClass}",
                    runtimePath
                );
            }
            finally
            {
                Call("VR_ShutdownInternal");
                shutdownInternal();
            }
        }

        // Named before each call into Valve's DLL, so a crash there leaves its last step in the probe log
        // (docs/debugging.md, Startup: the [detect] line). The registry reads and GetProcAddress are system calls
        // that only read; logging the 100 ms Proton poll would spam.
        private void Call(string what)
        {
            string line = $"OpenVR probe: calling {what}";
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

    // --- OpenVR exports (openvr.h 2.12.14). VR_CALLTYPE is __cdecl (openvr.h:2225-2256), the one x64 convention.

    /// <summary>openvr.h:5657 <c>bool VR_IsRuntimeInstalled()</c>; C++ bool is one byte.</summary>
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    private delegate bool IsRuntimeInstalledFn();

    /// <summary>openvr.h:5660 <c>bool VR_GetRuntimePath(char *pchPathBuffer, uint32_t unBufferSize,
    /// uint32_t *punRequiredBufferSize)</c>.</summary>
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    private delegate bool GetRuntimePathFn([Out] byte[] buffer, uint size, out uint required);

    /// <summary>openvr.h:6026 <c>uint32_t VR_InitInternal2(EVRInitError *peError, EVRApplicationType eType,
    /// const char *pStartupInfo)</c>. Three parameters: with two, pStartupInfo would be whatever the register
    /// holds.</summary>
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate uint InitInternal2Fn(out int error, int type, IntPtr startupInfo);

    /// <summary>openvr.h:5672 <c>void *VR_GetGenericInterface(const char *pchInterfaceVersion,
    /// EVRInitError *peError)</c>.</summary>
    [UnmanagedFunctionPointer(
        CallingConvention.Cdecl,
        CharSet = CharSet.Ansi,
        BestFitMapping = false,
        ThrowOnUnmappableChar = true
    )]
    private delegate IntPtr GetGenericInterfaceFn(
        [MarshalAs(UnmanagedType.LPStr)] string version,
        out int error
    );

    /// <summary>openvr.h:6027 <c>void VR_ShutdownInternal()</c>.</summary>
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void ShutdownInternalFn();

    /// <summary>openvr.h:5663 <c>const char *VR_GetVRInitErrorAsSymbol(EVRInitError)</c>: a static string, never
    /// freed.</summary>
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr GetVRInitErrorAsSymbolFn(int error);

    // --- VR_IVRSystem_FnTable fields (openvr_capi.h:2899-2900); OPENVR_FNTABLE_CALLTYPE is __stdcall (:20-24).

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetTrackedDeviceClassFn(uint deviceIndex);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    [return: MarshalAs(UnmanagedType.U1)]
    private delegate bool IsTrackedDeviceConnectedFn(uint deviceIndex);

    // --- Win32. Wide strings for these two only: every OpenVR string is a narrow char*.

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
