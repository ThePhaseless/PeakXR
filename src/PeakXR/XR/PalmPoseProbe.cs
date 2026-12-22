#if PEAKXR_OPENXR
using System;
using System.Runtime.InteropServices;

namespace PeakXR.XR;

/// <summary>
/// Asks the OpenXR runtime whether it accepts the palm pose paths for a controller profile, before Unity suggests them
/// (#423). OpenXR refuses a profile's whole suggestion for one path it does not know, which would leave the controllers
/// dead for the session, and Unity's native suggest call reports that refusal (XR_ERROR_PATH_UNSUPPORTED) as success
/// (UnityOpenXR.dll 1.16.1, 0x180031ea4), so Unity's own answer cannot be used. This suggests the paths alone with a
/// throwaway action and reads the runtime's result; Unity's full suggestion for the profile replaces it moments later.
/// Struct layouts and constants: openxr.h.
/// </summary>
#pragma warning disable S6640 // the bindings go to the runtime as a pointer to a stack array
static unsafe class PalmPoseProbe
{
    const int ActionSetCreateInfo = 28; // XrStructureType
    const int ActionCreateInfo = 29;
    const int SuggestedBindings = 51;
    const int PoseInput = 4; // XrActionType

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    struct SetInfo
    {
        public int Type;
        public IntPtr Next;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string Name;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string LocalizedName;
        public uint Priority;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    struct ActionInfo
    {
        public int Type;
        public IntPtr Next;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string Name;
        public int ActionType;
        public uint SubactionCount;
        public IntPtr Subactions;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string LocalizedName;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Suggestion
    {
        public int Type;
        public IntPtr Next;
        public ulong Profile;
        public uint Count;
        public IntPtr Bindings;
    }

    delegate int GetProc(
        ulong instance,
        [MarshalAs(UnmanagedType.LPStr)] string name,
        out IntPtr function
    );
    delegate int StringToPath(
        ulong instance,
        [MarshalAs(UnmanagedType.LPStr)] string text,
        out ulong path
    );
    delegate int CreateActionSet(ulong instance, in SetInfo info, out ulong set);
    delegate int CreateAction(ulong set, in ActionInfo info, out ulong action);
    delegate int SuggestBindings(ulong instance, in Suggestion suggestion);
    delegate int DestroyActionSet(ulong set);

    /// <summary>True when the runtime accepts both paths. Throws with the call and its XrResult when it refuses.
    /// </summary>
    public static bool Accepts(
        IntPtr getProcAddr,
        ulong instance,
        string profile,
        string leftPath,
        string rightPath
    )
    {
        var getProc = Marshal.GetDelegateForFunctionPointer<GetProc>(getProcAddr);
        T Function<T>(string name)
            where T : Delegate
        {
            Check(name, getProc(instance, name, out var pointer));
            return Marshal.GetDelegateForFunctionPointer<T>(pointer);
        }
        var toPath = Function<StringToPath>("xrStringToPath");
        ulong Path(string text)
        {
            Check(text, toPath(instance, text, out ulong path));
            return path;
        }
        var destroy = Function<DestroyActionSet>("xrDestroyActionSet");
        var createAction = Function<CreateAction>("xrCreateAction");
        var suggest = Function<SuggestBindings>("xrSuggestInteractionProfileBindings");
        var setInfo = new SetInfo
        {
            Type = ActionSetCreateInfo,
            Name = "peakxr_palm_probe",
            LocalizedName = "PeakXR palm probe",
        };
        Check(
            "xrCreateActionSet",
            Function<CreateActionSet>("xrCreateActionSet")(instance, setInfo, out ulong set)
        );
        try
        {
            var actionInfo = new ActionInfo
            {
                Type = ActionCreateInfo,
                Name = "palm_probe",
                ActionType = PoseInput,
                LocalizedName = "Palm probe",
            };
            Check("xrCreateAction", createAction(set, actionInfo, out ulong action));
            // XrActionSuggestedBinding pairs: action, path.
            ulong* bindings = stackalloc ulong[]
            {
                action,
                Path(leftPath),
                action,
                Path(rightPath),
            };
            var suggestion = new Suggestion
            {
                Type = SuggestedBindings,
                Profile = Path(profile),
                Count = 2,
                Bindings = (IntPtr)bindings,
            };
            Check("xrSuggestInteractionProfileBindings", suggest(instance, suggestion));
        }
        finally
        {
            destroy(set);
        }
        return true;
    }

    static void Check(string call, int result)
    {
        if (result < 0)
            throw new InvalidOperationException($"{call} returned XrResult {result}");
    }
}
#pragma warning restore S6640
#endif
