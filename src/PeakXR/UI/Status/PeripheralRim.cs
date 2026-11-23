using PeakXR.Core;
using PeakXR.Render;
using PeakXR.UI.Common;
using PeakXR.VR;
using UnityEngine;
using UnityEngine.Rendering;

namespace PeakXR.UI.Status;

/// <summary>
/// Head-locked glow at the edge of the view: a spherical band around the camera (see <see cref="RimMesh"/>)
/// that is transparent within 35 degrees of the view centre, drawn over the world and UI but under the fade.
/// One tint at a time; the vertex alpha shapes it, the material colour sets hue and strength. Parented to the rig
/// head, which is never deactivated (the game's camera is switched off by cutscenes and dies with its scene).
/// Drawn by the eye camera (<c>rig.HeadCamera</c>) only: mirrors (Mirror.cs:7), the airport photobooth
/// (AirportPhotoboothKiosk.cs:11, :13), the self-test witness and probe get it switched off for their own render
/// (#174). Opted out of the GPU Resident Drawer, which keeps one state a frame for every camera. The other
/// head-locked overlays (vignette, wall cue, hazes, fade) still reach those cameras: #204.
/// </summary>
internal sealed class PeripheralRim
{
    private const int Segments = 48;
    private static Mesh mesh;

    private readonly GameObject go;
    private readonly MeshRenderer meshRenderer;
    private readonly Material material;
    private Color shown = Color.clear;

    public PeripheralRim(Transform head, float nearClip)
    {
        if (mesh == null)
            mesh = BuildMesh();
        material = UIMaterials.Create(Color.clear, drawOnTop: true, renderQueue: 4500);
        go = UIMaterials.MeshObject("PeakXR_StatusRim", mesh, material, head);
        meshRenderer = go.GetComponent<MeshRenderer>();
        meshRenderer.sortingOrder = DrawOrder.Rim;
        meshRenderer.enabled = false;
        // Per-camera state never reaches a renderer the drawer holds (ResidentDrawer).
        ResidentDrawer.Allow(meshRenderer, false);
        RenderPipelineManager.beginCameraRendering += Begin;
        RenderPipelineManager.endCameraRendering += End;
        go.transform.localScale = Vector3.one * Mathf.Max(0.5f, nearClip * 8f);
    }

    public bool Alive => go != null;

    /// <summary>The rim's renderer, for self-test vr.247.</summary>
    internal Renderer Renderer => meshRenderer;

    public void Show(Color color)
    {
        var visible = color.a > 0.002f;
        if (meshRenderer.enabled != visible)
            meshRenderer.enabled = visible;
        if (visible && color != shown)
        {
            material.color = color;
            shown = color;
        }
    }

    public void Destroy()
    {
        RenderPipelineManager.beginCameraRendering -= Begin;
        RenderPipelineManager.endCameraRendering -= End;
        if (go != null)
            Object.Destroy(go);
        if (material != null)
            Object.Destroy(material);
    }

    /// <summary>Off for every camera but the eye's, for that camera's render only.</summary>
    private void Begin(ScriptableRenderContext context, Camera cam)
    {
        // The object can die with the rig before Destroy runs.
        if (meshRenderer == null || !meshRenderer.enabled)
            return;
        var rig = VRRig.Instance;
        bool off = rig == null || cam != rig.HeadCamera;
        if (meshRenderer.forceRenderingOff != off)
            meshRenderer.forceRenderingOff = off;
    }

    /// <summary>Back to the eye's state between renders, as OwnHead does: should the drawer still hold the rim
    /// (no setter), the headset keeps it.</summary>
    private void End(ScriptableRenderContext context, Camera cam)
    {
        if (meshRenderer != null && meshRenderer.forceRenderingOff)
            meshRenderer.forceRenderingOff = false;
    }

    private static Mesh BuildMesh()
    {
        RimMesh.Build(Segments, 1f, out var points, out var alpha, out var triangles);
        var vertices = new Vector3[points.Length];
        var colors = new Color[points.Length];
        for (int i = 0; i < points.Length; i++)
        {
            vertices[i] = points[i].ToUnity();
            colors[i] = new Color(1f, 1f, 1f, alpha[i]);
        }
        var m = new Mesh { name = "PeakXR_StatusRim" };
        m.vertices = vertices;
        m.colors = colors;
        m.triangles = triangles;
        m.bounds = new Bounds(Vector3.zero, Vector3.one * 2f);
        return m;
    }
}
