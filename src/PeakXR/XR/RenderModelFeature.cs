#if PEAKXR_OPENXR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using PeakXR.Core;
using UnityEngine.XR;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features;
using UnityEngine.XR.OpenXR.NativeTypes;
using Debug = System.Diagnostics.Debug;

namespace PeakXR.XR;

/// <summary>
/// The controllers' own models from the OpenXR runtime (XR_EXT_render_model, XR_EXT_interaction_render_model): which
/// of the listed ones a hand holds, its GLB, and how its parts stand now. Struct layouts and constants: openxr.h.
/// <para>
/// Threads: a worker runs <see cref="TryFind"/> under a lock, which <see cref="OnSessionDestroy"/> takes too, so the
/// session never goes away between its native calls. <see cref="Holds"/>, <see cref="ReadStates"/> and
/// <see cref="Release"/> take no lock, since the main thread would stall for a whole download. That is safe only because
/// the session is destroyed on the main thread and a handle that left <see cref="TryFind"/> is used and released there
/// alone: a worker never calls them.
/// </para>
/// </summary>
#pragma warning disable S6640 // the runtime takes and fills the structs through pointers
sealed unsafe class RenderModelFeature : OpenXRFeature
{
    internal const string Extension = "XR_EXT_interaction_render_model";

    /// <summary>The last one gives the XrTime that locating a model needs; Unity hands out none.</summary>
    internal const string Extensions =
        "XR_EXT_uuid XR_EXT_render_model "
        + Extension
        + " XR_KHR_win32_convert_performance_counter_time";

    // XrResult
    const int SizeInsufficient = -11;
    const int SessionNotRunning = -16;
    const int ModelIdInvalid = -1000300000;
    const int AssetUnavailable = -1000300001;

    // XrStructureType
    const int ActionSpaceCreateInfo = 38;
    const int SpaceLocation = 42;
    const int ModelCreateInfo = 1000300000;
    const int ModelPropertiesGetInfo = 1000300001;
    const int ModelProperties = 1000300002;
    const int ModelSpaceCreateInfo = 1000300003;
    const int ModelStateGetInfo = 1000300004;
    const int ModelState = 1000300005;
    const int AssetCreateInfo = 1000300006;
    const int AssetDataGetInfo = 1000300007;
    const int AssetData = 1000300008;
    const int AssetPropertiesGetInfo = 1000300009;
    const int AssetProperties = 1000300010;

    const ulong PoseValid = 3; // XrSpaceLocationFlags: orientation and position
    const int NodeNameSize = 64;

    internal enum Search
    {
        /// <summary>No model to show; <see cref="Found.Why"/> says why.</summary>
        None,

        /// <summary>The shown model is still the hand's.</summary>
        Unchanged,

        Found,
    }

    /// <summary>A hand's model as the runtime gave it.</summary>
    internal struct Found
    {
        /// <summary>Set as soon as a model is picked, so a later failure can name it.</summary>
        public RuntimeModelKey Key;

        /// <summary>The runtime's handle, for <see cref="Release"/>; 0 unless the search found a new model.</summary>
        public ulong Model;
        public byte[] Glb;

        /// <summary>The nodes the runtime moves, in the order of their <see cref="NodeState"/>s.</summary>
        public string[] Nodes;

        /// <summary>The model's place against the hand's grip pose, in OpenXR axes.</summary>
        public Vector3 Position;
        public Quaternion Rotation;

        /// <summary>For the log: why there is no model, or how many of the listed ones this hand holds.</summary>
        public string Why;
    }

    /// <summary>XrRenderModelNodeStateEXT: a node's transform in its parent, in place of the GLB's own.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct NodeState
    {
        public Quaternion Rotation;
        public Vector3 Position;

        // Not a one-byte bool nor "== 1": SteamVR writes 2 for visible.
        uint isVisible;

        public readonly bool Visible => isVisible != 0;

        /// <summary>States to read into: at rest and visible, because SteamVR leaves a node's entry unwritten when
        /// that node fails and still reports success.</summary>
        public static NodeState[] AtRest(int count)
        {
            var states = new NodeState[count];
            Array.Fill(states, new NodeState { Rotation = Quaternion.Identity, isVisible = 1 });
            return states;
        }
    }

    /// <summary>A listed model's handle during a search, beside its <see cref="RuntimeModelCandidate"/>.</summary>
    readonly record struct Model(ulong Handle, Quaternion Rotation, int NodeCount);

    [StructLayout(LayoutKind.Sequential)]
    struct Header
    {
        public int Type;
        public IntPtr Next;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ModelInfo
    {
        public Header Header;
        public ulong Id;
        public uint GltfExtensionCount;
        public IntPtr GltfExtensions;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Properties
    {
        public Header Header;
        public Guid Asset;
        public uint NodeCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ModelSpaceInfo
    {
        public Header Header;
        public ulong Model;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct AssetInfo
    {
        public Header Header;
        public Guid Asset;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Data
    {
        public Header Header;
        public uint Capacity;
        public uint Count;
        public byte* Buffer;
    }

    /// <summary>XrRenderModelAssetPropertiesEXT and XrRenderModelStateEXT: a count and an array of that length.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    struct NodeArray
    {
        public Header Header;
        public uint Count;
        public void* Nodes;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct StateInfo
    {
        public Header Header;
        public long DisplayTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ActionSpaceInfo
    {
        public Header Header;
        public ulong Action;
        public ulong Subaction;
        public Quaternion Rotation;
        public Vector3 Position;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Location
    {
        public Header Header;
        public ulong Flags;
        public Quaternion Rotation;
        public Vector3 Position;
    }

    delegate int GetProc(
        ulong instance,
        [MarshalAs(UnmanagedType.LPStr)] string name,
        out IntPtr function
    );
    delegate int PathOf(
        ulong instance,
        [MarshalAs(UnmanagedType.LPStr)] string text,
        out ulong path
    );
    delegate int ConvertCounter(ulong instance, long* counter, long* time);
    delegate int EnumerateIds(
        ulong session,
        IntPtr info,
        uint capacity,
        uint* count,
        ulong* modelIds
    );
    delegate int EnumeratePaths(ulong model, IntPtr info, uint capacity, uint* count, ulong* paths);
    delegate int CreateModel(ulong session, ModelInfo* info, ulong* model);
    delegate int GetProperties(ulong model, Header* info, Properties* properties);
    delegate int CreateModelSpace(ulong session, ModelSpaceInfo* info, ulong* space);
    delegate int CreateActionSpace(ulong session, ActionSpaceInfo* info, ulong* space);
    delegate int LocateSpace(ulong space, ulong baseSpace, long time, Location* location);
    delegate int CreateAsset(ulong session, AssetInfo* info, ulong* asset);
    delegate int GetAssetData(ulong asset, Header* info, Data* data);
    delegate int GetAssetProperties(ulong asset, Header* info, NodeArray* properties);
    delegate int GetState(ulong model, StateInfo* info, NodeArray* state);
    delegate int DestroyHandle(ulong handle);

    static readonly XrPollEventCallback ModelsChanged = OnModelsChanged;
    static int sessions;
    static int changes;

    /// <summary>Held by the worker for a whole search and by the destroy of the session.</summary>
    readonly object native = new();

    ulong instance;
    ulong session;
    ulong leftHand;
    ulong rightHand;

    ConvertCounter toTime;
    EnumerateIds enumerateIds;
    EnumeratePaths enumeratePaths;
    CreateModel createModel;
    DestroyHandle destroyModel;
    GetProperties getProperties;
    CreateModelSpace createModelSpace;
    CreateActionSpace createActionSpace;
    LocateSpace locateSpace;
    DestroyHandle destroySpace;
    CreateAsset createAsset;
    DestroyHandle destroyAsset;
    GetAssetData getAssetData;
    GetAssetProperties getAssetProperties;
    GetState getState;

    /// <summary>The feature of the running session, or null. Main thread.</summary>
    internal static RenderModelFeature Current { get; private set; }

    /// <summary>PeakXR's own number for the running session, never reused; 0 = none. Main thread, or under
    /// <see cref="native"/>.</summary>
    internal static int Session { get; private set; }

    /// <summary>Counts the runtime's news about its list; never reset.</summary>
    internal static int Changes => Volatile.Read(ref changes);

    /// <summary>Off when the runtime lacks one of the extensions.</summary>
    protected override bool OnInstanceCreate(ulong xrInstance)
    {
        // Inside the loader's native callback, and the models are only looks: nothing may escape.
        try
        {
            foreach (var extension in Extensions.Split(' '))
            {
                if (OpenXRRuntime.IsExtensionEnabled(extension))
                    continue;
                Plugin.Log.LogInfo(
                    $"[xr.bootstrap] controller models from the runtime are off: {extension} not offered"
                );
                return false;
            }
            CheckSizes();
            Resolve(xrInstance);
            return true;
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning(
                $"[xr.bootstrap] controller models from the runtime are off ({e.Message}); stand-ins show"
            );
            return false;
        }
    }

    void Resolve(ulong xrInstance)
    {
        var getProc = Marshal.GetDelegateForFunctionPointer<GetProc>(xrGetInstanceProcAddr);
        T Function<T>(string name)
            where T : Delegate
        {
            Check(name, getProc(xrInstance, name, out var pointer));
            return Marshal.GetDelegateForFunctionPointer<T>(pointer);
        }
        var toPath = Function<PathOf>("xrStringToPath");
        ulong Path(string text)
        {
            Check(text, toPath(xrInstance, text, out ulong path));
            return path;
        }
        instance = xrInstance;
        leftHand = Path(OpenXRInteractionFeature.UserPaths.leftHand);
        rightHand = Path(OpenXRInteractionFeature.UserPaths.rightHand);
        toTime = Function<ConvertCounter>("xrConvertWin32PerformanceCounterToTimeKHR");
        enumerateIds = Function<EnumerateIds>("xrEnumerateInteractionRenderModelIdsEXT");
        enumeratePaths = Function<EnumeratePaths>("xrEnumerateRenderModelSubactionPathsEXT");
        createModel = Function<CreateModel>("xrCreateRenderModelEXT");
        destroyModel = Function<DestroyHandle>("xrDestroyRenderModelEXT");
        getProperties = Function<GetProperties>("xrGetRenderModelPropertiesEXT");
        createModelSpace = Function<CreateModelSpace>("xrCreateRenderModelSpaceEXT");
        createActionSpace = Function<CreateActionSpace>("xrCreateActionSpace");
        locateSpace = Function<LocateSpace>("xrLocateSpace");
        destroySpace = Function<DestroyHandle>("xrDestroySpace");
        createAsset = Function<CreateAsset>("xrCreateRenderModelAssetEXT");
        destroyAsset = Function<DestroyHandle>("xrDestroyRenderModelAssetEXT");
        getAssetData = Function<GetAssetData>("xrGetRenderModelAssetDataEXT");
        getAssetProperties = Function<GetAssetProperties>("xrGetRenderModelAssetPropertiesEXT");
        getState = Function<GetState>("xrGetRenderModelStateEXT");
    }

    protected override void OnSessionBegin(ulong xrSession)
    {
        // In a native callback, as OnInstanceCreate is.
        try
        {
            // A begin after a headset sleep is the same session: its models are still good.
            if (xrSession != session)
            {
                lock (native)
                {
                    session = xrSession;
                    Session = ++sessions;
                }
            }
            Current = this;
            Interlocked.Increment(ref changes);
            // At every begin, since the loader drops its subscribers when it shuts down; twice does nothing.
            PollEventRouter.TrySubscribeToEventType(
                XrStructureType.EventDataInteractionRenderModelsChangedEXT,
                ModelsChanged
            );
        }
        catch (Exception e)
        {
            Plugin.Log.LogError(
                $"[xr.bootstrap] OpenXR events unavailable, a changed controller model may go unseen: {e}"
            );
        }
    }

    static void OnModelsChanged(XrEventDataBaseHeader* data) => Interlocked.Increment(ref changes);

    /// <summary>Called before xrDestroySession: waits for a running search, so none uses a dead session.</summary>
    protected override void OnSessionDestroy(ulong xrSession)
    {
        lock (native)
        {
            session = 0;
            Session = 0;
        }
        Current = null;
    }

    /// <summary>The action behind the device's grip pose, or 0 while Unity has none. Main thread.</summary>
    internal ulong GripAction(InputDevice device) => GetAction(device, "Device");

    /// <summary>Looks through every listed model for the one this hand holds and loads it when it is a new one. For a
    /// worker: it holds the lock through the download. Throws when the runtime fails; <paramref name="found"/> then
    /// still names the model picked, if any, and holds no handle.</summary>
    /// <param name="left">The hand.</param>
    /// <param name="gripAction">From <see cref="GripAction"/>.</param>
    /// <param name="shown">The hand's model on show, which is not loaded again.</param>
    /// <param name="refused">A model that could not be read, which is not loaded either.</param>
    /// <param name="found">The new model when the answer is <see cref="Search.Found"/>.</param>
    internal Search TryFind(
        bool left,
        ulong gripAction,
        RuntimeModelKey shown,
        RuntimeModelKey refused,
        out Found found
    )
    {
        found = default;
        lock (native)
        {
            if (session == 0)
            {
                found.Why = "no session";
                return Search.None;
            }
            var ids = ListIds(out found.Why);
            if (ids.Length == 0)
                return Search.None;

            var listed = new List<RuntimeModelCandidate>(ids.Length);
            var models = new List<Model>(ids.Length);
            ulong grip = 0;
            try
            {
                grip = CreateGrip(left, gripAction);
                long now = Now();
                string skipped = null;
                foreach (ulong id in ids)
                {
                    string failed = Ask(id, left, grip, now, listed, models);
                    skipped ??= failed;
                }

                int held = listed.Count(c => c.OnHand);
                int pick = RuntimeModelSlot.Pick(listed, shown);
                if (pick < 0)
                {
                    found.Why =
                        held > 0
                            ? "held but not located"
                            : $"{ids.Length} models listed, none held by this hand";
                    if (skipped != null)
                        found.Why += $"; one skipped: {skipped}";
                    return Search.None;
                }
                found.Key = listed[pick].Key;
                if (found.Key == shown)
                    return Search.Unchanged;
                if (found.Key == refused)
                {
                    found.Why = "this model could not be read";
                    return Search.None;
                }

                found.Position = listed[pick].Grip.GetValueOrDefault();
                found.Rotation = models[pick].Rotation;
                int result = Load(models[pick], ref found, out var call);
                if (result is ModelIdInvalid or AssetUnavailable)
                {
                    found.Why = "the list changed meanwhile";
                    return Search.None;
                }
                Check(call, result);
                found.Why = $"{held} of {ids.Length} listed";
                found.Model = models[pick].Handle;
                models.RemoveAt(pick); // the caller's now
                return Search.Found;
            }
            finally
            {
                foreach (var model in models)
                    destroyModel(model.Handle);
                if (grip != 0)
                    destroySpace(grip);
            }
        }
    }

    /// <summary>The ids of the listed models; empty with the reason when there are none.</summary>
    ulong[] ListIds(out string why)
    {
        const string Call = "xrEnumerateInteractionRenderModelIdsEXT";
        why = null;
        // Set before each call: SteamVR reports success without writing it before the first xrSyncActions.
        uint count = 0;
        int result = enumerateIds(session, IntPtr.Zero, 0, &count, null);
        var ids = Array.Empty<ulong>();
        if (result >= 0 && count > 0)
        {
            ids = new ulong[count];
            count = 0;
            fixed (ulong* into = ids)
                result = enumerateIds(session, IntPtr.Zero, (uint)ids.Length, &count, into);
            if (count < ids.Length)
                Array.Resize(ref ids, (int)count);
        }
        if (result is SessionNotRunning or SizeInsufficient)
        {
            why =
                result == SessionNotRunning
                    ? "the session is not running"
                    : "the list changed meanwhile";
            return [];
        }
        Check(Call, result);
        if (ids.Length == 0)
            why = "no models listed";
        return ids;
    }

    ulong CreateGrip(bool left, ulong gripAction)
    {
        var info = new ActionSpaceInfo
        {
            Header = { Type = ActionSpaceCreateInfo },
            Action = gripAction,
            Subaction = left ? leftHand : rightHand,
            Rotation = Quaternion.Identity,
        };
        ulong grip = 0;
        Check("xrCreateActionSpace", createActionSpace(session, &info, &grip));
        return grip;
    }

    /// <summary>Adds one listed model with its handle to the two lists. A model whose own call fails is left out, so
    /// another device's broken model cannot take this hand's away; the answer names that call, else null.</summary>
    string Ask(
        ulong id,
        bool left,
        ulong grip,
        long now,
        List<RuntimeModelCandidate> listed,
        List<Model> models
    )
    {
        var info = new ModelInfo { Header = { Type = ModelCreateInfo }, Id = id };
        ulong model = 0;
        int result = createModel(session, &info, &model);
        if (result < 0)
            return Failure("xrCreateRenderModelEXT", result);

        string failed = null;
        var getInfo = new Header { Type = ModelPropertiesGetInfo };
        var properties = new Properties { Header = { Type = ModelProperties } };
        var location = new Location { Header = { Type = SpaceLocation } };
        bool onHand = false;
        if ((result = getProperties(model, &getInfo, &properties)) < 0)
            failed = Failure("xrGetRenderModelPropertiesEXT", result);
        else if ((result = OnHand(model, left, out onHand)) < 0)
            failed = Failure("xrEnumerateRenderModelSubactionPathsEXT", result);
        // The hand first, the place second: SteamVR keeps giving a switched-off device a valid but wrong place.
        else if (onHand && (result = Locate(model, grip, now, &location)) < 0)
            failed = Failure("xrLocateSpace", result);
        if (failed != null)
        {
            destroyModel(model);
            return failed;
        }
        listed.Add(
            new RuntimeModelCandidate(
                new RuntimeModelKey(Session, id, properties.Asset),
                onHand,
                (location.Flags & PoseValid) == PoseValid ? location.Position : null
            )
        );
        models.Add(new Model(model, location.Rotation, (int)properties.NodeCount));
        return null;
    }

    /// <summary>Whether the model feeds this hand's actions now.</summary>
    int OnHand(ulong model, bool left, out bool holds)
    {
        const int Most = 16;
        ulong* paths = stackalloc ulong[Most];
        uint count = 0;
        int result = enumeratePaths(model, IntPtr.Zero, Most, &count, paths);
        ulong hand = left ? leftHand : rightHand;
        holds = false;
        if (result >= 0)
            for (int i = 0; i < count && i < Most; i++)
                holds |= paths[i] == hand;
        return result;
    }

    int Locate(ulong model, ulong grip, long now, Location* location)
    {
        var info = new ModelSpaceInfo { Header = { Type = ModelSpaceCreateInfo }, Model = model };
        ulong space = 0;
        int result = createModelSpace(session, &info, &space);
        if (result < 0)
            return result;
        result = locateSpace(space, grip, now, location);
        destroySpace(space);
        return result;
    }

    /// <summary>The picked model's GLB and node names, and one read of its states, so a model whose states cannot be
    /// read is never shown. Returns the last call's XrResult and its name.</summary>
    int Load(Model model, ref Found found, out string call)
    {
        var info = new AssetInfo { Header = { Type = AssetCreateInfo }, Asset = found.Key.Asset };
        ulong asset = 0;
        call = "xrCreateRenderModelAssetEXT";
        int result = createAsset(session, &info, &asset);
        if (result < 0)
            return result;
        try
        {
            call = "xrGetRenderModelAssetDataEXT";
            result = ReadGlb(asset, out found.Glb);
            if (result < 0)
                return result;

            call = "xrGetRenderModelAssetPropertiesEXT";
            result = ReadNodeNames(asset, model.NodeCount, out found.Nodes);
            if (result < 0)
                return result;
        }
        finally
        {
            destroyAsset(asset);
        }
        call = "xrGetRenderModelStateEXT";
        return ReadStates(model.Handle, NodeState.AtRest(found.Nodes.Length));
    }

    int ReadGlb(ulong asset, out byte[] glb)
    {
        glb = null;
        var info = new Header { Type = AssetDataGetInfo };
        var data = new Data { Header = { Type = AssetData } };
        int result = getAssetData(asset, &info, &data);
        if (result < 0)
            return result;
        glb = new byte[data.Count];
        fixed (byte* buffer = glb)
        {
            data.Capacity = data.Count;
            data.Buffer = buffer;
            return getAssetData(asset, &info, &data);
        }
    }

    int ReadNodeNames(ulong asset, int count, out string[] names)
    {
        names = new string[count];
        var info = new Header { Type = AssetPropertiesGetInfo };
        var text = new byte[count * NodeNameSize];
        fixed (byte* nodes = text)
        {
            var properties = new NodeArray
            {
                Header = { Type = AssetProperties },
                Count = (uint)count,
                Nodes = nodes,
            };
            int result = getAssetProperties(asset, &info, &properties);
            if (result < 0)
                return result;
        }
        for (int i = 0; i < count; i++)
        {
            int start = i * NodeNameSize;
            int end = Array.IndexOf(text, (byte)0, start, NodeNameSize);
            names[i] = Encoding.UTF8.GetString(text, start, end < 0 ? NodeNameSize : end - start);
        }
        return 0;
    }

    /// <summary>Whether this hand still holds the shown model. Asked once a second, because SteamVR sends its event up
    /// to 70 ms before the hand passes to the other device: a search right at the event still sees the old one. Main
    /// thread, no lock.</summary>
    internal bool Holds(in Found found, bool left) =>
        Alive(found) && OnHand(found.Model, left, out bool holds) >= 0 && holds;

    /// <summary>Reads how the shown model's nodes stand now. False when the session is gone or the runtime refuses.
    /// Main thread, no lock, no allocation.</summary>
    /// <param name="found">The shown model.</param>
    /// <param name="states">One per node, from <see cref="NodeState.AtRest"/> and kept between reads: a node the
    /// runtime could not read keeps its last state.</param>
    internal bool ReadStates(in Found found, NodeState[] states) =>
        Alive(found) && ReadStates(found.Model, states) >= 0;

    int ReadStates(ulong model, NodeState[] states)
    {
        if (!TryNow(out long now, out int result))
            return result;
        var info = new StateInfo { Header = { Type = ModelStateGetInfo }, DisplayTime = now };
        fixed (NodeState* nodes = states)
        {
            var state = new NodeArray
            {
                Header = { Type = ModelState },
                Count = (uint)states.Length,
                Nodes = nodes,
            };
            return getState(model, &info, &state);
        }
    }

    /// <summary>Gives the model back to the runtime. Main thread only (see the class comment). Nothing to do without a
    /// handle or once its session is gone, which took the handle with it.</summary>
    internal void Release(in Found found)
    {
        if (Alive(found))
            destroyModel(found.Model);
    }

    static bool Alive(in Found found) => found.Model != 0 && found.Key.Session == Session;

    long Now()
    {
        if (!TryNow(out long now, out int result))
            Check("xrConvertWin32PerformanceCounterToTimeKHR", result);
        return now;
    }

    /// <summary>The runtime's clock. From the raw counter: Mono's Stopwatch.GetTimestamp counts in 100 ns instead.
    /// </summary>
    bool TryNow(out long now, out int result)
    {
        QueryPerformanceCounter(out long counter);
        long time = 0;
        result = toTime(instance, &counter, &time);
        now = time;
        return result >= 0;
    }

    [DllImport("kernel32", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool QueryPerformanceCounter(out long counter);

    static string Failure(string call, int result) => $"{call} returned XrResult {result}";

    static void Check(string call, int result)
    {
        if (result < 0)
            throw new InvalidOperationException(Failure(call, result));
    }

    /// <summary>openxr.h's sizes on 64-bit.</summary>
    [System.Diagnostics.Conditional("DEBUG")]
    static void CheckSizes()
    {
        Debug.Assert(sizeof(ModelInfo) == 40, nameof(ModelInfo));
        Debug.Assert(sizeof(Properties) == 40, nameof(Properties));
        Debug.Assert(sizeof(ModelSpaceInfo) == 24, nameof(ModelSpaceInfo));
        Debug.Assert(sizeof(AssetInfo) == 32, nameof(AssetInfo));
        Debug.Assert(sizeof(Data) == 32, nameof(Data));
        Debug.Assert(sizeof(NodeArray) == 32, nameof(NodeArray));
        Debug.Assert(sizeof(StateInfo) == 24, nameof(StateInfo));
        Debug.Assert(sizeof(NodeState) == 32, nameof(NodeState));
        Debug.Assert(sizeof(ActionSpaceInfo) == 64, nameof(ActionSpaceInfo));
        Debug.Assert(sizeof(Location) == 56, nameof(Location));
    }
}
#pragma warning restore S6640
#endif
