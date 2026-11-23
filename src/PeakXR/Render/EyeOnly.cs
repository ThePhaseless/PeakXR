using System.Collections.Generic;
using PeakXR.VR;
using UnityEngine;
using UnityEngine.Rendering;

namespace PeakXR.Render;

/// <summary>
/// Keeps a head-locked overlay (fade, vignette, status rim, hazes, wall cue, binocular lens quad, the game's status
/// quads) out of every camera but the eye's: mirrors (Mirror.cs:7), the airport photobooth
/// (AirportPhotoboothKiosk.cs:11, :13), cutscene and lens cameras and the self-test probe drew it round the local
/// player's head (#174, #204). Switched off with forceRenderingOff for each other camera's render and back on after
/// it, so between renders it holds the eye's state, as OwnHead does. Only undoes what it set: a renderer another
/// system hides (StatusRuntime's Peripheral mode) stays hidden. Passive outside VR, so a game quad keeps its flat
/// picture. Opted out of the GPU Resident Drawer, which keeps one state a frame for every camera.
/// One static handler pair, hooked once and never removed, walks the live gates: turning a gate on adds no
/// delegate, so a gate never lands behind a later beginCameraRendering subscriber (vr.247's probe reads after it).
/// </summary>
internal sealed class EyeOnly : MonoBehaviour
{
    private static readonly List<EyeOnly> live = new();
    private static bool hooked;

    private Renderer target;
    private Camera eye;
    private bool lens;

    /// <summary>This gate switched the renderer off for the camera rendering now.</summary>
    private bool forced;

    /// <summary>The binocular lens camera while one exists; gates added with lens: true draw for it too.</summary>
    internal static Camera Lens { get; set; }

    /// <summary>Gates the renderer on <paramref name="go"/>. <paramref name="eye"/>: the one camera that draws it;
    /// null means rig.HeadCamera at each render. <paramref name="lens"/>: the binocular lens camera draws it too.</summary>
    internal static EyeOnly Add(GameObject go, Camera eye = null, bool lens = false)
    {
        var gate = go.AddComponent<EyeOnly>();
        gate.eye = eye;
        gate.lens = lens;
        return gate;
    }

    private void Awake()
    {
        target = GetComponent<Renderer>();
        if (target != null)
            ResidentDrawer.Allow(target, false);
    }

    private void OnEnable()
    {
        Hook();
        live.Add(this);
    }

    private void OnDisable()
    {
        live.Remove(this);
        Restore();
    }

    private void Restore()
    {
        if (!forced)
            return;
        forced = false;
        if (target != null)
            target.forceRenderingOff = false;
    }

    private static void Hook()
    {
        if (hooked)
            return;
        hooked = true;
        RenderPipelineManager.beginCameraRendering += Begin;
        RenderPipelineManager.endCameraRendering += End;
    }

    private static void Begin(ScriptableRenderContext context, Camera cam)
    {
        if (!VRSession.Active)
            return;
        var rig = VRRig.Instance;
        var head = rig != null ? rig.HeadCamera : null;
        var lensCam = Lens;
        for (int i = 0; i < live.Count; i++)
        {
            var g = live[i];
            var r = g.target;
            // No rig: nothing to follow for a gate without its own eye (a game quad between scenes).
            if (r == null || !r.enabled || (g.eye == null && rig == null))
                continue;
            var allowed = g.eye != null ? g.eye : head;
            bool off = !(
                (allowed != null && cam == allowed) || (g.lens && lensCam != null && cam == lensCam)
            );
            if (!off)
                g.Restore();
            else if (!r.forceRenderingOff)
            {
                r.forceRenderingOff = true;
                g.forced = true;
            }
        }
    }

    /// <summary>Back to the eye's state after every render: should the drawer still hold a renderer (no setter),
    /// the headset keeps it.</summary>
    private static void End(ScriptableRenderContext context, Camera cam)
    {
        for (int i = 0; i < live.Count; i++)
            live[i].Restore();
    }
}
