using System.Collections.Generic;
using PeakXR.Core;
using PeakXR.Render;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.UI.World;

/// <summary>
/// Status-effect quads (<see cref="CameraQuad"/>) size themselves to the mono camera frustum, which is
/// wrong for each eye. In VR they become real head-locked quads just past the near plane, big enough to
/// cover any headset FOV. Re-posed right before rendering so they do not lag behind head motion. That pose is centred
/// on the head, 6 cm away on the default near plane, so a pattern read from the quad's UV sits 0.063 / 0.06 = 1.05 tan
/// apart between the eyes (measured 1.05 in vr.480, issue #5), so
/// <see cref="EyeMatrixFeature"/> then moves them ahead of each eye before that eye's cull (Core
/// <see cref="EyeOverlayFit"/>). The size stays, so density and strength do; with no XR pass or
/// <c>Render.EyeLockedOverlays</c> off, the head-centred pose is the picture. Drawn by the eye camera only
/// (<see cref="EyeOnly"/>): mirrors and the photobooth would otherwise draw them round the player's head (#204).
/// </summary>
internal static class StatusOverlays
{
    private const float Cover = 6f;
    private static readonly List<Transform> placed = new();

    /// <summary>Quads that carry an <see cref="EyeOnly"/> gate, so a frame needs no <c>GetComponent</c>. The gate also
    /// keeps the quad out of the GPU Resident Drawer, which takes a transform once a frame (GPUResidentDrawer.cs:458,
    /// :583-586) and so would hold one pose for both eyes. Quads that died with their scene leave at the next load
    /// (<see cref="ForgetDead"/>).</summary>
    private static readonly HashSet<Transform> gated = new();

    /// <summary>Drops the quads that died with the last scene; on each scene load.</summary>
    public static void ForgetDead() =>
        LastForgotten = gated.RemoveWhere(static quad => quad == null);

    /// <summary>Self-test reads (vr.480, #397): the quads gated now, how many of them are destroyed, and how many
    /// the last scene load forgot (0 also when none died, so a 0 there proves nothing).</summary>
    internal static int Gated => gated.Count;

    internal static int DeadGated
    {
        get
        {
            int dead = 0;
            foreach (var quad in gated)
                if (quad == null)
                    dead++;
            return dead;
        }
    }

    internal static int LastForgotten { get; private set; }

    private static int placedFrame = -1;

    public static void Place(Transform quad, VRRig rig, StatusOverlayMode mode)
    {
        if (mode == StatusOverlayMode.Off)
        {
            quad.localScale = Vector3.zero;
            return;
        }
        if (placedFrame != Time.frameCount)
        {
            placed.Clear();
            placedFrame = Time.frameCount;
        }
        if (gated.Add(quad))
            EyeOnly.Add(quad.gameObject);
        Pose(quad, rig);
        placed.Add(quad);
    }

    public static void Repose(VRRig rig)
    {
        if (placedFrame != Time.frameCount)
            return;
        foreach (var quad in placed)
            if (quad != null)
                Pose(quad, rig);
    }

    /// <summary>Moves this frame's quads ahead of the eye that is about to cull, parallel to the head.</summary>
    public static void PoseForEye(Matrix4x4 view, Camera cam)
    {
        if (placedFrame != Time.frameCount || cam == null)
            return;
        Vector3 eye = view.inverse.GetColumn(3);
        var head = cam.transform.rotation;
        var p = EyeOverlayFit.Position(
            new System.Numerics.Vector3(eye.x, eye.y, eye.z),
            new System.Numerics.Quaternion(head.x, head.y, head.z, head.w),
            cam.nearClipPlane + 0.03f
        );
        var position = new Vector3(p.X, p.Y, p.Z);
        foreach (var quad in placed)
            if (quad != null)
                quad.SetPositionAndRotation(position, head);
    }

    private static void Pose(Transform quad, VRRig rig)
    {
        var head = rig.Head;
        var near = rig.HeadCamera != null ? rig.HeadCamera.nearClipPlane : 0.05f;
        var distance = near + 0.03f;
        quad.SetPositionAndRotation(head.position + head.forward * distance, head.rotation);
        quad.localScale = new Vector3(distance * Cover, distance * Cover, 1f);
    }
}
