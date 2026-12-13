using System.Collections.Generic;
using BepInEx.Configuration;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.VR;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR;

namespace PeakXR.Render;

/// <summary>
/// Render.HiddenAreaMask (#6): each eye skips the pixels its lens never shows. The runtime gives a mesh of them per
/// eye (OpenXR XR_KHR_visibility_mask through Unity's provider, on <c>XRPass.GetOcclusionMesh</c>), and URP would
/// draw it at the near plane before the opaques (UniversalRenderer.cs:1635-1637), but its XROcclusionMesh shader has
/// no code in this build (docs/research/stack.md section 4), so xr.bootstrap keeps URP's draw off
/// (<c>occlusionMeshScale</c> 0). This pass draws the same mesh at the same point with a shader the build has
/// (<see cref="ReachGhost.DepthMaterial"/>: depth only, no colour): each vertex is put on its view ray in eye space,
/// in front of the scene, and drawn with the eye's own view and projection, so it lands where URP's shader would put
/// it whatever the graphics API's Y flip and depth direction. Opaques, the skybox and transparents then fail the depth
/// test there; the full-screen passes still shade every pixel. The desktop mirror shows a whole eye, so its corners
/// keep the cleared colour.
/// </summary>
internal static class HiddenAreaMask
{
    /// <summary>How far past the near plane the mask sits at least: inside the frustum.</summary>
    private const float PastNear = 1.01f;

    /// <summary>Nearest the mask sits, in metres. Its vertices go to world space and back through the eye's view, in
    /// floats: 2 km from the origin a float is 0.24 mm, which at the default near plane would move the mask's edge by
    /// about 2 px. At 0.2 m that is a quarter pixel; geometry nearer than that in a hidden corner still draws.</summary>
    private const float MinDepth = 0.2f;

    /// <summary>Most of the mask that may have shown picture farther out before it counts as cut for a narrower view
    /// (<see cref="HiddenArea.ShownOutside"/>: a real one reads about 0, a misfit about 1).</summary>
    private const float MaxShownOutside = 0.25f;

    /// <summary>Projection change (in tangents or metres of near plane) below which the built mask is kept.</summary>
    private const float Same = 1e-4f;

    internal static ConfigEntry<bool> Setting;

    internal static readonly MaskPass Pass = new();

    /// <summary>Eye passes that drew the mask, and that had no mesh to draw, while the switch was on.</summary>
    internal static int Drawn { get; private set; }

    internal static int NoMesh { get; private set; }

    /// <summary>XR eye passes in which the runtime gave a mesh, and gave none, whatever the switch (vr.477: whether
    /// <c>XRSettings.useOcclusionMesh</c> gates it, and whether it comes only from a session's start).</summary>
    internal static int MeshSeen { get; private set; }

    internal static int MeshMissing { get; private set; }

    /// <summary>Times an eye's mask was built: a runtime that hands over a new mesh each frame would show here as a
    /// count that keeps rising (each build allocates).</summary>
    internal static int Builds { get; private set; }

    /// <summary>One eye's mask as last built, for the self-test (vr.477) and the log.</summary>
    internal sealed class EyeMask
    {
        public Mesh Source;
        public int SourceVertices;
        public Vector4 Tangents;
        public float Near;
        public Mesh Built;

        /// <summary>Vertex count and refusal of the last logged build.</summary>
        public int LoggedVertices = -1;
        public string LoggedRefusal;
        public float[] U;
        public float[] V;
        public int[] Triangles;
        public float Fraction;
        public Vector2 Hole;
        public Vector2 Axis;

        /// <summary>Why the mesh is not drawn, or null.</summary>
        public string Refused;

        /// <summary>It is refused because the runtime cut it for another view than the one this eye draws.</summary>
        public bool WrongView;
    }

    /// <summary>By multipass id: left, right.</summary>
    internal static readonly EyeMask[] Eyes = { new(), new() };

    private static Material material;
    private static int shaderPass = -1;
    private static bool materialLooked;

    /// <summary>Why the mask cannot draw at all (no URP/Unlit in the build), or null.</summary>
    internal static string Problem { get; private set; }

    internal static void Bind(string section)
    {
        Setting = Plugin.Settings.Bind(
            section,
            "HiddenAreaMask",
            false,
            new ConfigDescription(
                "Skip drawing the corners of each eye that the lenses never show (#6), using the shape the headset "
                    + "reports. Off until a test shows how much it saves; turn on to compare."
            )
        );
        Setting.SettingChanged += (_, _) => ApplyDisplay();
    }

    /// <summary>The runtime's occlusion mesh is asked for only while the mask is wanted; URP's own draw of it stays off
    /// (<c>XRSRPSettings.occlusionMeshScale</c> 0, set by xr.bootstrap), so nothing else reads it.</summary>
    internal static void ApplyDisplay() =>
        XRSettings.useOcclusionMesh = Setting != null && Setting.Value;

    /// <summary>For the perf sweep's line: how the mask ran over <paramref name="frames"/> frames.</summary>
    internal static string Readback(int drawn0, int noMesh0, int frames)
    {
        if (Setting == null || !Setting.Value)
            return "off";
        if (Problem != null)
            return "unavailable";
        int drawn = Drawn - drawn0;
        if (drawn == 0)
            return NoMesh - noMesh0 > 0 ? "no mesh" : "not drawn";
        return string.Format(
            System.Globalization.CultureInfo.InvariantCulture,
            "{0:0.00}/frame, {1:0.0}% L {2:0.0}% R, {3} builds",
            frames > 0 ? (float)drawn / frames : 0f,
            Eyes[0].Fraction * 100f,
            Eyes[1].Fraction * 100f,
            Builds
        );
    }

    private static bool Material()
    {
        if (!materialLooked)
        {
            materialLooked = true;
            material = ReachGhost.DepthMaterial();
            shaderPass = material != null ? material.FindPass("Unlit") : -1;
            if (shaderPass < 0)
            {
                Problem = "no URP/Unlit forward pass in this build";
                Plugin.Log.LogWarning(
                    $"[render.fixes] Render.HiddenAreaMask unavailable: {Problem}"
                );
            }
        }
        return shaderPass >= 0;
    }

    /// <summary>The eye's mask in eye space, rebuilt only when the runtime's mesh or the eye's projection changes;
    /// null when refused.</summary>
    private static Mesh EyeMesh(int eye, Mesh source, Matrix4x4 proj)
    {
        var e = Eyes[eye];
        var (left, right, bottom, top) = StereoCull.Tangents(
            proj.m00,
            proj.m02,
            proj.m11,
            proj.m12
        );
        var tangents = new Vector4(left, right, bottom, top);
        // The projection's own near plane (OpenGL convention: m22 = -(f+n)/(f-n), m23 = -2fn/(f-n)).
        float near = proj.m23 / (proj.m22 - 1f);
        var moved = tangents - e.Tangents;
        if (
            e.Source == source
            && e.SourceVertices == source.vertexCount
            && Mathf.Max(
                Mathf.Max(Mathf.Abs(moved.x), Mathf.Abs(moved.y)),
                Mathf.Max(Mathf.Abs(moved.z), Mathf.Abs(moved.w))
            ) < Same
            && Mathf.Abs(near - e.Near) < Same
        )
            return e.Refused == null ? e.Built : null;

        Builds++;
        e.Source = source;
        e.SourceVertices = source.vertexCount;
        e.Tangents = tangents;
        e.Near = near;
        var vertices = source.vertices;
        e.Triangles = source.triangles;
        e.U = new float[vertices.Length];
        e.V = new float[vertices.Length];
        for (int i = 0; i < vertices.Length; i++)
        {
            e.U[i] = vertices[i].x;
            e.V[i] = vertices[i].y;
        }
        var axis = HiddenArea.PrincipalPoint(left, right, bottom, top);
        var scan = HiddenArea.Scan(e.U, e.V, e.Triangles, 64);
        e.Fraction = scan.Hidden;
        e.Axis = new Vector2(axis.U, axis.V);
        // Logged for the headset check of the mesh's v convention; nothing ties the hole's centre to the axis exactly.
        e.Hole = new Vector2(scan.HoleU, scan.HoleV);
        // Monado's virtual headset cuts its mesh for a fixed 85 degrees whatever its eyes render, which put four black
        // triangles in the middle of the picture (vr.477 on the second rig, b61).
        float outside = HiddenArea.ShownOutside(e.U, e.V, e.Triangles, axis.U, axis.V, 64);
        bool covers = HiddenArea.Covers(e.U, e.V, e.Triangles, axis.U, axis.V);
        e.WrongView = !covers && outside > MaxShownOutside;
        e.Refused =
            e.Triangles.Length < 3 ? "the mesh has no triangles"
            : covers ? "the mesh covers the eye's forward axis"
            : e.WrongView
                ? System.FormattableString.Invariant(
                    $"the runtime cut the mesh for a narrower view than this eye draws: it spans {Mathf.Min(e.U):0.000}-{Mathf.Max(e.U):0.000} by {Mathf.Min(e.V):0.000}-{Mathf.Max(e.V):0.000} of the view, with picture farther out past {outside * 100f:0}% of it"
                )
            : null;

        if (e.Built == null)
            e.Built = new Mesh
            {
                name = "PeakXR hidden area",
                hideFlags = HideFlags.HideAndDontSave,
            };
        e.Built.Clear();
        var points = new List<Vector3>(vertices.Length);
        float depth = Mathf.Max(near * PastNear, MinDepth);
        for (int i = 0; i < vertices.Length; i++)
        {
            var p = HiddenArea.EyePoint(e.U[i], e.V[i], left, right, bottom, top, depth);
            points.Add(new Vector3(p.X, p.Y, p.Z));
        }
        e.Built.SetVertices(points);
        e.Built.SetTriangles(e.Triangles, 0);
        e.Built.RecalculateBounds();
        if (e.LoggedVertices == vertices.Length && e.LoggedRefusal == e.Refused)
            return e.Refused == null ? e.Built : null;
        e.LoggedVertices = vertices.Length;
        e.LoggedRefusal = e.Refused;
        Plugin.Log.LogInfo(
            $"[render.fixes] hidden-area mask {(eye == 0 ? "left" : "right")}: {vertices.Length} vertices, {e.Triangles.Length / 3} triangles, {e.Fraction * 100f:0.0}% of the view, hole centre ({scan.HoleU:0.000}, {scan.HoleV:0.000}) against the axis ({axis.U:0.000}, {axis.V:0.000}){(e.Refused != null ? "; not drawn: " + e.Refused : "")}"
        );
        return e.Refused == null ? e.Built : null;
    }

    /// <summary>Enqueued by <see cref="EyeMatrixFeature"/> for XR cameras. Runs where URP records its own occlusion
    /// mesh pass: after the prepasses, before the opaques (UniversalRenderer.cs:1633-1637), into the same
    /// attachments (XROcclusionMeshPass.Render).</summary>
    internal sealed class MaskPass : ScriptableRenderPass
    {
        private sealed class PassData
        {
            public Mesh Mesh;
            public Matrix4x4 EyeToWorld;
            public Material Material;
            public int ShaderPass;
            public bool BackBuffer;
            public Rect Viewport;
        }

        public MaskPass()
        {
            renderPassEvent = RenderPassEvent.AfterRenderingPrePasses;
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            var xr = frameData.Get<UniversalCameraData>().xr;
            if (!xr.enabled || xr.singlePassEnabled || xr.viewCount != 1)
                return;
            var source = xr.GetOcclusionMesh(0);
            bool present = source != null && source.vertexCount > 0;
            if (present)
                MeshSeen++;
            else
                MeshMissing++;
            if (!Setting.Value || !VRSession.Active || !Material())
                return;
            if (!present)
            {
                NoMesh++;
                return;
            }
            var mesh = EyeMesh(xr.multipassId & 1, source, xr.GetProjMatrix(0));
            if (mesh == null)
                return;
            var resources = frameData.Get<UniversalResourceData>();
            using var builder = renderGraph.AddRasterRenderPass<PassData>(
                "PeakXR hidden-area mask",
                out var data
            );
            data.Mesh = mesh;
            // The view matrix URP binds for this eye (after StereoWidth's rewrite), so the eye-space mesh lands on
            // the eye's own rays.
            data.EyeToWorld = xr.GetViewMatrix(0).inverse;
            data.Material = material;
            data.ShaderPass = shaderPass;
            data.BackBuffer = resources.isActiveTargetBackBuffer;
            data.Viewport = xr.GetViewport(0);
            builder.SetRenderAttachment(resources.activeColorTexture, 0);
            builder.SetRenderAttachmentDepth(resources.activeDepthTexture);
            // As the opaque pass sets it on desktop (canFoveateIntermediatePasses is always true there,
            // XRPassUniversal.cs:22), so the two can merge into one native render pass.
            builder.EnableFoveatedRasterization(xr.supportsFoveatedRendering);
            builder.AllowPassCulling(false);
            Drawn++;
            builder.SetRenderFunc(
                static (PassData d, RasterGraphContext context) =>
                {
                    // As XROcclusionMeshPass.ExecutePass: a back buffer target holds both eyes.
                    if (d.BackBuffer)
                        context.cmd.SetViewport(d.Viewport);
                    context.cmd.DrawMesh(d.Mesh, d.EyeToWorld, d.Material, 0, d.ShaderPass);
                }
            );
        }
    }
}
