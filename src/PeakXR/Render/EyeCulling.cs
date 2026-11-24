using System;
using System.Reflection.Emit;
using HarmonyLib;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.VR;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace PeakXR.Render;

/// <summary>
/// Culls both MultiPass eyes with one frustum (Core <see cref="StereoCull"/>), so shadows match between the eyes.
/// Unity's XR display gives each MultiPass render pass its own culling pass (XRSystem.CreateDefaultLayout and
/// ReconfigurePass read <c>GetCullingParameters(camera, renderPass.cullingPassIndex)</c>, Core RP XRSystem.cs:254 and
/// :290), URP culls each eye with it (UniversalRenderPipeline.TryGetCullingParameters, URP UniversalRenderPipeline.cs:604)
/// and fits the directional shadow cascades to that eye's culling camera (ShadowUtils.ExtractDirectionalLightMatrix,
/// ShadowUtils.cs:37, called per cull from ShadowCulling.cs:50). Each eye's cascades then cover a different volume and
/// snap to a different texel grid, and casters, LODs and lights are chosen per eye. This XR layout override (the hook
/// <see cref="Rig.StereoWidth"/> also uses, chained after it so it sees the widened eyes) gives both passes the same
/// culling parameters: each eye's own (mask, layer distances, options) with the geometry of a hidden camera fitted
/// around both eyes. Rendering stays per eye; only culling is shared. The geometry carries the eye camera's identity:
/// a world-space canvas was observed to draw only for the camera named in the culling parameters
/// (<c>CameraProperties.coreCameraValues.instanceID</c>; the native side is closed), so with the hidden camera's id no
/// menu reached the headset (#131).
/// </summary>
internal static class EyeCulling
{
    private const string Tag = "[render.fixes]";

    private static AccessTools.FieldRef<Action<XRLayout, Camera>> layoutOverride;
    private static Action<XRPass, int, ScriptableCullingParameters> assign;
    private static SetCameraId setCameraId;
    private static readonly Action<XRLayout, Camera> Hook = OnLayout;
    private static Action<XRLayout, Camera> previous;
    private static bool installed;
    private static bool failed;
    private static bool logged;

    private static Camera cullCam;
    private static int frame = -1;
    private static int cameraId;
    private static bool ready;
    private static ScriptableCullingParameters shared;
    private static CullView held;

    /// <summary>Eyes (bit per multipassId) that URP reset to their own culling pass this frame and the hook shared
    /// again before their cull.</summary>
    private static int reshared;

    /// <summary>Finished frames whose two eyes both culled with the shared parameters (self-test vr.277).</summary>
    internal static int MatchedFrames { get; private set; }

    /// <summary>Finished frames that had two eye passes to share culling between.</summary>
    internal static int MultiPassFrames { get; private set; }

    /// <summary>False only while self-test vr.508 measures what an unheld union shape does to the shadows.</summary>
    internal static bool HoldShape { get; set; } = true;

    /// <summary>Why culling stays per eye, or null.</summary>
    internal static string Problem { get; private set; }

    /// <summary>The camera the shared properties come from, or null before the first share (self-test vr.277's note).</summary>
    internal static Camera HiddenCamera => cullCam;

    internal static bool Active => installed && !failed;

    private delegate void SetCameraId(ref CameraProperties properties, int instanceId);

    /// <summary>Resolves the URP internals; called from <see cref="RenderFixesFeature.Install"/>. A URP update that drops
    /// one leaves the eyes culling separately and says so, without rolling the whole feature back.</summary>
    internal static void Resolve()
    {
        try
        {
            // Core RP XRSystem.cs:28 (private static; XRSystem is a static class, so no GameMember.StaticField<T>),
            // XRPass.cs:258 (internal).
            layoutOverride = AccessTools.StaticFieldRefAccess<Action<XRLayout, Camera>>(
                AccessTools.Field(typeof(XRSystem), "s_LayoutOverride")
                    ?? throw new MissingFieldException(
                        typeof(XRSystem).FullName,
                        "s_LayoutOverride"
                    )
            );
            assign = GameMember.Delegate<Action<XRPass, int, ScriptableCullingParameters>>(
                typeof(XRPass),
                "AssignCullingParams"
            );
            setCameraId = CameraIdSetter();
        }
        catch (Exception e)
        {
            failed = true;
            Problem = $"URP internals missing ({e.GetType().Name}: {e.Message})";
            Plugin.Log.LogWarning(
                $"{Tag} shared eye culling off: {Problem}; the eyes cull separately"
            );
        }
    }

    /// <summary>Writes the private <c>coreCameraValues.instanceID</c> of <see cref="CameraProperties"/> (UnityEngine.CoreModule;
    /// <c>CoreCameraValues</c> is an internal struct) without boxing the struct: it runs once a frame.</summary>
    private static SetCameraId CameraIdSetter()
    {
        var core =
            AccessTools.Field(typeof(CameraProperties), "coreCameraValues")
            ?? throw new MissingFieldException(
                typeof(CameraProperties).FullName,
                "coreCameraValues"
            );
        var id =
            AccessTools.Field(core.FieldType, "instanceID")
            ?? throw new MissingFieldException(core.FieldType.FullName, "instanceID");
        // Stfld does no type check here: another type would write a wrong id and bring #131 back with no warning.
        if (id.FieldType != typeof(int))
            throw new MissingFieldException(core.FieldType.FullName, "instanceID");
        var method = new DynamicMethod(
            "PeakXR.EyeCulling.SetCameraId",
            typeof(void),
            new[] { typeof(CameraProperties).MakeByRefType(), typeof(int) },
            typeof(EyeCulling),
            skipVisibility: true
        );
        var il = method.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldflda, core);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Stfld, id);
        il.Emit(OpCodes.Ret);
        return (SetCameraId)method.CreateDelegate(typeof(SetCameraId));
    }

    /// <summary>Chains the hook after whatever override is set now; RenderDriver calls it once VR has started, so
    /// StereoWidth (installed on <see cref="VRSession.Started"/>) is already in place and runs first.</summary>
    internal static void Install()
    {
        if (installed || failed || !RenderFixesFeature.SharedEyeCulling.Value)
            return;
        previous = layoutOverride();
        layoutOverride() = Hook;
        installed = true;
    }

    internal static void Uninstall()
    {
        if (!installed)
            return;
        installed = false;
        if (layoutOverride() == Hook)
            layoutOverride() = previous;
        previous = null;
        frame = -1;
    }

    private static void OnLayout(XRLayout layout, Camera camera)
    {
        previous?.Invoke(layout, camera);
        if (!installed || failed || camera == null || !VRSession.Active)
            return;
        try
        {
            Share(layout, camera);
        }
        catch (Exception e)
        {
            failed = true;
            Problem = $"stopped: {e.GetType().Name}: {e.Message}";
            Plugin.Log.LogWarning($"{Tag} shared eye culling {Problem}; the eyes cull separately");
        }
    }

    private static void Share(XRLayout layout, Camera camera)
    {
        var passes = layout.GetActivePasses();
        XRPass a = null;
        XRPass b = null;
        for (int i = 0; i < passes.Count; i++)
        {
            var (cam, pass) = passes[i];
            if (cam != camera || pass == null || !pass.enabled)
                continue;
            if (pass.singlePassEnabled || pass.viewCount != 1)
                return; // single pass already culls both eyes at once
            if (a == null)
                a = pass;
            else if (b == null)
                b = pass;
            else
                return;
        }
        if (b == null)
            return;
        // The first call of a frame is CreateDefaultLayout: both passes are fresh there. Later calls (ReconfigurePass,
        // one per eye, right before that eye's cull) reset only their own pass to its display culling pass, so the shared
        // frustum is built once per frame and given back to the reset pass.
        int id = camera.GetInstanceID();
        bool fresh = Time.frameCount != frame || id != cameraId;
        if (fresh)
        {
            if (frame >= 0)
            {
                MultiPassFrames++;
                if (reshared == 3)
                    MatchedFrames++;
            }
            frame = Time.frameCount;
            cameraId = id;
            reshared = 0;
            ready = Build(a, b, camera);
        }
        if (!ready)
            return;
        if (!fresh)
        {
            if (a.cullingParams != shared)
                reshared |= 1 << (a.multipassId & 1);
            if (b.cullingParams != shared)
                reshared |= 1 << (b.multipassId & 1);
        }
        assign(a, a.cullingPassId, shared);
        assign(b, b.cullingPassId, shared);
    }

    private static bool Build(XRPass a, XRPass b, Camera camera)
    {
        if (
            !TryEye(a, out var ea)
            || !TryEye(b, out var eb)
            || !StereoCull.TryUnion(ea, eb, camera.nearClipPlane, camera.farClipPlane, out var u)
        )
        {
            Problem = "no union frustum for these eye views";
            return false;
        }
        // One shape from frame to frame, or the sun's shadow cascades are fitted anew every frame (StereoCull.Hold).
        if (HoldShape)
            u = held = StereoCull.Hold(held, u);
        var cull = CullCamera();
        cull.cullingMask = camera.cullingMask;
        cull.transform.SetPositionAndRotation(u.Position.U(), u.Rotation.U());
        cull.nearClipPlane = u.Near;
        cull.farClipPlane = u.Far;
        cull.aspect = (u.Right - u.Left) / (u.Top - u.Bottom);
        cull.fieldOfView = 2f * Mathf.Atan(Mathf.Max(u.Top, -u.Bottom)) * Mathf.Rad2Deg;
        cull.projectionMatrix = Matrix4x4.Frustum(
            u.Left * u.Near,
            u.Right * u.Near,
            u.Bottom * u.Near,
            u.Top * u.Near,
            u.Near,
            u.Far
        );
        if (!cull.TryGetCullingParameters(false, out var union))
        {
            Problem = "the cull camera gave no culling parameters";
            return false;
        }
        // The eye's own parameters keep its mask, layer distances and options, and the cull geometry below is the union's.
        // cameraProperties is the hidden camera's whole (screenRect, stereo matrices, velocity, implicit projection and
        // more), but for the id: told whose cull this is, or canvases were seen to draw for nobody (#131).
        var p = a.cullingParams;
        var properties = union.cameraProperties;
        setCameraId(ref properties, camera.GetInstanceID());
        p.cameraProperties = properties;
        p.cullingMatrix = union.cullingMatrix;
        p.cullingPlaneCount = union.cullingPlaneCount;
        for (int i = 0; i < union.cullingPlaneCount; i++)
            p.SetCullingPlane(i, union.GetCullingPlane(i));
        p.origin = union.origin;
        var lod = p.lodParameters;
        lod.cameraPosition = (Pos(a) + Pos(b)) * 0.5f;
        p.lodParameters = lod;
        shared = p;
        Problem = null;
        if (!logged)
        {
            logged = true;
            Plugin.Log.LogInfo(
                System.FormattableString.Invariant(
                    $"{Tag} MultiPass eyes cull as one: display culling passes {a.cullingPassId} and {b.cullingPassId} -> one frustum {u.Left:0.00}/{u.Right:0.00}/{u.Bottom:0.00}/{u.Top:0.00} (eye tangents {ea.Left:0.00}/{ea.Right:0.00} and {eb.Left:0.00}/{eb.Right:0.00}), apex {Vector3.Distance(u.Position.U(), lod.cameraPosition) * 1000f:0} mm behind the eyes; shadows, LODs and lights now match between the eyes"
                )
            );
        }
        return true;
    }

    private static bool TryEye(XRPass pass, out EyeView eye)
    {
        eye = default;
        var view = pass.GetViewMatrix(0);
        var proj = pass.GetProjMatrix(0);
        if (proj.m00 == 0f || proj.m11 == 0f)
            return false;
        var toWorld = view.inverse;
        // View space looks down -Z: the eye's forward is minus the third column.
        Vector3 forward = -(Vector3)toWorld.GetColumn(2);
        Vector3 up = toWorld.GetColumn(1);
        if (forward.sqrMagnitude < 1e-6f || up.sqrMagnitude < 1e-6f)
            return false;
        var rot = Quaternion.LookRotation(forward, up);
        var (l, r, bottom, top) = StereoCull.Tangents(proj.m00, proj.m02, proj.m11, proj.m12);
        eye = new EyeView(((Vector3)toWorld.GetColumn(3)).N(), rot.N(), l, r, bottom, top);
        return true;
    }

    private static Vector3 Pos(XRPass pass) => pass.GetViewMatrix(0).inverse.GetColumn(3);

    /// <summary>A disabled camera that never renders; only its culling parameters are read.</summary>
    private static Camera CullCamera()
    {
        if (cullCam != null)
            return cullCam;
        var go = new GameObject("PeakXR.EyeCulling") { hideFlags = HideFlags.HideAndDontSave };
        UnityEngine.Object.DontDestroyOnLoad(go);
        cullCam = go.AddComponent<Camera>();
        cullCam.enabled = false;
        cullCam.stereoTargetEye = StereoTargetEyeMask.None;
        return cullCam;
    }
}
