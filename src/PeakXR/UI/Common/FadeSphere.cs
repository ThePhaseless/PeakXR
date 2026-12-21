using System.Collections.Generic;
using PeakXR.Render;
using PeakXR.Rig;
using PeakXR.VR;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace PeakXR.UI.Common;

/// <summary>
/// Head-locked fade: an inside-out sphere around the eyes, drawn after everything (UI included) with
/// depth testing off. A sphere instead of a quad so it covers any headset FOV in both eyes. Parented to a
/// transform that is never deactivated (the rig head, not the game's camera, which cutscenes switch off).
/// Drawn by one camera only (<see cref="EyeOnly"/>): mirrors and the photobooth never show it.
/// <para>It draws in the scene, so post-processing runs over it: the game's grade lifted a full fade's black to about
/// (13, 0, 0) of 255 (#234). While the rig head's sphere is fully black, the head camera renders without
/// post-processing. The flag is set when the headset's render context begins and put back when it ends, so no game
/// or PeakXR code that copies it (LoadingSpace, RigDriver.CopyToFallback) ever sees the temporary value, and URP reads
/// it only inside (UniversalRenderPipeline.RenderCameraStack and CreateCameraData). Not while the wall cue shows: it
/// draws over the fade and keeps its graded colour.</para>
/// </summary>
[DefaultExecutionOrder(32000)]
internal sealed class FadeSphere : MonoBehaviour
{
    private static Mesh mesh;
    private Material material;
    private MeshRenderer meshRenderer;

    /// <summary>The alpha this sphere last drew with, 0 while hidden.</summary>
    private float drawn;

    /// <summary>The sphere on the rig head, drawn by whatever camera feeds the headset; null when none.</summary>
    private static FadeSphere eyeSphere;
    private static bool hooked;
    private static UniversalAdditionalCameraData postOff;
    private static readonly int DstBlend = Shader.PropertyToID("_DstBlend");

    /// <summary>The headset's last render ran with post-processing off under the full fade (vr.560, #234).</summary>
    internal static bool PostOff { get; private set; }

    /// <summary>The rig head's sphere is drawn fully black: the level its post switch and the fade's dark proof both
    /// wait for. Read from what the sphere applied, not <see cref="FadeView.Alpha"/>, so a snap to black after this
    /// frame's apply cannot drop post under a sphere still drawn see-through.</summary>
    internal static bool EyeFull => eyeSphere != null && eyeSphere.drawn >= 1f;

    /// <summary>Self-test only: keep post-processing under the full fade, for vr.560's before-and-after read.</summary>
    internal static bool KeepPostForTest { get; set; }

    /// <param name="parent">The transform the sphere rides.</param>
    /// <param name="eye">The one camera that draws it; null means <c>rig.HeadCamera</c> at each render.</param>
    public static FadeSphere Attach(Transform parent, Camera eye = null)
    {
        if (mesh == null)
            mesh = UIMaterials.SphereMesh();

        var fadeMaterial = UIMaterials.Create(Color.clear, drawOnTop: true, renderQueue: 5000);
        if (!fadeMaterial.HasProperty(DstBlend))
            Plugin.Log.LogWarning(
                $"[ui] fade drawn with '{fadeMaterial.shader.name}', which has no blend setting: bright light can glow through a full fade"
            );
        var go = UIMaterials.MeshObject("PeakXR_Fade", mesh, fadeMaterial, parent);
        go.GetComponent<MeshRenderer>().sortingOrder = PeakXR.Core.DrawOrder.Fade;
        EyeOnly.Add(go, eye);
        // Radius 0.3 m: beyond every near plane in use (rig.camera's is 3 cm times the rig scale, under 0.1 m).
        go.transform.localScale = Vector3.one * 0.6f;

        var sphere = go.AddComponent<FadeSphere>();
        sphere.material = fadeMaterial;
        sphere.meshRenderer = go.GetComponent<MeshRenderer>();
        sphere.Apply();
        if (eye == null)
        {
            eyeSphere = sphere;
            if (!hooked)
            {
                hooked = true;
                RenderPipelineManager.beginContextRendering += BeginContext;
                RenderPipelineManager.endContextRendering += EndContext;
            }
        }
        return sphere;
    }

    private static void BeginContext(ScriptableRenderContext context, List<Camera> cameras)
    {
        var rig = VRRig.Instance;
        var cam = rig != null ? rig.HeadCamera : null;
        if (cam == null || !cameras.Contains(cam))
            return;
        PostOff = false;
        if (
            !VRSession.Active
            || KeepPostForTest
            || !EyeFull
            || WallCue.Showing
            || !cam.TryGetComponent(out UniversalAdditionalCameraData data)
            || !data.renderPostProcessing
        )
            return;
        data.renderPostProcessing = false;
        postOff = data;
        PostOff = true;
    }

    private static void EndContext(ScriptableRenderContext context, List<Camera> cameras) =>
        RestorePost();

    private static void RestorePost()
    {
        if (postOff != null)
            postOff.renderPostProcessing = true;
        postOff = null;
    }

    private void LateUpdate()
    {
        FadeView.Tick();
        Apply();
    }

    private void Apply()
    {
        var alpha = FadeView.Alpha;
        var visible = alpha > 0.001f;
        if (meshRenderer.enabled != visible)
            meshRenderer.enabled = visible;
        if (visible)
        {
            material.color = new Color(0f, 0f, 0f, alpha);
            // At full black the picture behind leaves the blend. With it in, a lit campfire read through in the sphere's
            // triangle pattern, single pixels up to 42 of 255 red, on an NVIDIA card only: likely the interpolated alpha a
            // hair under 1 times the fire's HDR light (#366).
            material.SetInt(
                DstBlend,
                (int)(alpha >= 1f ? BlendMode.Zero : BlendMode.OneMinusSrcAlpha)
            );
        }
        drawn = visible ? alpha : 0f;
    }

    private void OnDestroy()
    {
        if (eyeSphere == this)
        {
            eyeSphere = null;
            RestorePost();
        }
        if (material != null)
            Destroy(material);
    }
}
