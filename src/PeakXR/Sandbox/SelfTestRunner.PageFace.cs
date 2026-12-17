using System;
using System.Collections;
using System.Collections.Generic;
using PeakXR.Core;
using PeakXR.Inventory;
using PeakXR.UI.Common;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>Nothing of our own UI may lie over the face of a page a hand holds up (#371, #374, #375): read from the
/// pixels, so it holds whatever the mechanism that hides the UI.</summary>
internal sealed partial class SelfTestRunner
{
    const int FaceProbeSize = 1024;
    const int FaceAcross = 120;
    const int FaceUp = 50;

    /// <summary>The page's outermost share left out: the card's rounded rim is see-through in its last 1 %.</summary>
    const float FaceRim = 0.02f;

    /// <summary>Why <see cref="PageFace"/> is red, or null, and what it read.</summary>
    string faceWhy;
    string faceNote = "";

    /// <summary>
    /// The page at <paramref name="corners"/> drawn from each eye with our UI and without it, in one frame: a sample of
    /// its face that changes has UI over it. A third render, without the page, leaves out the samples where a glove hides
    /// the page anyway: the UI on that glove is in its place. Two more, with a black and then a white plate behind the
    /// page, leave out the samples the page does not fill (<see cref="FaceSeen"/>). The UI is everything that sorts over the world (the belt slots, rings,
    /// labels and wrist display are meshes and canvases at <see cref="DrawOrder.HandUi"/>), less the page itself
    /// (<paramref name="page"/>) and the laser and comfort overlays over <see cref="DrawOrder.Keyboard"/>. Sets
    /// <see cref="faceWhy"/> and <see cref="faceNote"/>, naming what lies there.
    /// </summary>
    IEnumerator PageFace(string where, Func<Vector3[], bool> corners, Transform page)
    {
        faceWhy = null;
        faceNote = "";
        yield return new WaitForEndOfFrame();
        var cam = VRRig.Instance != null ? VRRig.Instance.HeadCamera : null;
        var at = new Vector3[4];
        if (cam == null || page == null || !corners(at))
        {
            faceWhy = $"the page or the head camera is gone at {where}";
            yield break;
        }
        var ui = UiOffPage(page);
        var paper = PaperOf(page);
        var go = new GameObject("PeakXR.SelfTest.PageFaceProbe");
        var probe = go.AddComponent<Camera>();
        probe.enabled = false;
        probe.stereoTargetEye = StereoTargetEyeMask.None;
        probe.cullingMask = cam.cullingMask;
        probe.nearClipPlane = cam.nearClipPlane;
        var texture = new RenderTexture(FaceProbeSize, FaceProbeSize, 24);
        var plate = UIMaterials.Create(Color.black, drawOnTop: true, renderQueue: 3000);
        var behind = PlateBehindPage(probe, plate);
        probe.targetTexture = texture;
        var all = new RectInt(0, 0, FaceProbeSize, FaceProbeSize);
        try
        {
            int worst = 0;
            int noise = 0;
            int least = FaceAcross * FaceUp;
            var over = new SortedSet<string>(StringComparer.Ordinal);
            foreach (
                var which in new[] { Camera.StereoscopicEye.Left, Camera.StereoscopicEye.Right }
            )
            {
                var centre = (at[0] + at[2]) * 0.5f;
                go.transform.position = cam.GetStereoViewMatrix(which)
                    .inverse.MultiplyPoint(Vector3.zero);
                go.transform.LookAt(centre, cam.transform.up);
                probe.fieldOfView =
                    2.2f
                    * Mathf.Rad2Deg
                    * Mathf.Atan(
                        Vector3.Distance(at[0], at[2])
                            * 0.5f
                            / Vector3.Distance(go.transform.position, centre)
                    );
                probe.Render();
                var first = ReadRect(texture, all);
                probe.Render();
                var shown = ReadRect(texture, all);
                foreach (var one in ui)
                    Enable(one, false);
                probe.Render();
                var bare = ReadRect(texture, all);
                behind.enabled = true;
                plate.color = Color.black;
                probe.Render();
                var onBlack = ReadRect(texture, all);
                plate.color = Color.white;
                probe.Render();
                var onWhite = ReadRect(texture, all);
                behind.enabled = false;
                foreach (var one in paper)
                    Enable(one, false);
                probe.Render();
                var gone = ReadRect(texture, all);
                foreach (var one in paper)
                    Enable(one, true);
                foreach (var one in ui)
                    Enable(one, true);
                var face = FaceSeen(probe, at, bare, gone, onBlack, onWhite);
                least = Mathf.Min(least, face.Count);
                noise = Mathf.Max(noise, FaceChanged(face, first, shown, out _));
                int changed = FaceChanged(face, shown, bare, out _);
                worst = Mathf.Max(worst, changed);
                if (changed == 0)
                    continue;
                foreach (var one in ui)
                {
                    Enable(one, false);
                    probe.Render();
                    Enable(one, true);
                    int its = FaceChanged(face, shown, ReadRect(texture, all), out var middle);
                    if (its > 0)
                        over.Add(
                            F(
                                $"{one.transform.root.name}/{one.name} ({its} at {middle.x:0.00},{middle.y:0.00})"
                            )
                        );
                }
            }
            faceNote = F(
                $"; our own UI ({ui.Count} parts) lies over {worst} of the page's {least} visible samples at {where}{(noise > 0 ? F($" ({noise} change by themselves)") : "")}"
            );
            Plugin.Log.LogInfo("[selftest] page-face" + faceNote + " " + string.Join(", ", over));
            if (least < FaceAcross * FaceUp / 4)
                faceWhy = "staging: most of the page is hidden" + faceNote;
            else if (worst > noise)
                faceWhy =
                    "our own UI is drawn over the page: " + string.Join(", ", over) + faceNote;
        }
        finally
        {
            foreach (var one in ui)
                Enable(one, true);
            foreach (var one in paper)
                Enable(one, true);
            Destroy(go);
            Destroy(plate);
            texture.Release();
            Destroy(texture);
        }
    }

    /// <summary>A plate that fills <paramref name="probe"/>'s picture behind the page: over the world and the gloves, as
    /// our UI draws, and under every canvas and page (<see cref="DrawOrder"/>). Off until used.</summary>
    static Renderer PlateBehindPage(Camera probe, Material material)
    {
        var primitive = GameObject.CreatePrimitive(PrimitiveType.Quad);
        var mesh = primitive.GetComponent<MeshFilter>().sharedMesh;
        DestroyImmediate(primitive);
        var plate = UIMaterials
            .MeshObject("Plate", mesh, material, probe.transform)
            .GetComponent<Renderer>();
        plate.transform.localPosition = Vector3.forward;
        plate.transform.localScale = new Vector3(100f, 100f, 1f);
        plate.sortingOrder = 1;
        plate.enabled = false;
        return plate;
    }

    static List<Component> UiOffPage(Transform page)
    {
        var ui = new List<Component>();
        foreach (var r in FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            if (r.enabled && r.sortingOrder is > 0 and < DrawOrder.Keyboard && Off(r))
                ui.Add(r);
        foreach (var c in FindObjectsByType<Canvas>(FindObjectsSortMode.None))
            if (
                c.enabled
                && (c.isRootCanvas || c.overrideSorting)
                && c.rootCanvas.renderMode == RenderMode.WorldSpace
                && Off(c)
            )
                ui.Add(c);
        return ui;

        bool Off(Component one) => !one.transform.IsChildOf(page) && !page.IsChildOf(one.transform);
    }

    static void Enable(Component one, bool on)
    {
        if (one is Renderer r)
            r.enabled = on;
        else if (one is Canvas c)
            c.enabled = on;
    }

    /// <summary>What draws the page: its canvases, or the book's meshes.</summary>
    static List<Component> PaperOf(Transform page)
    {
        var paper = new List<Component>();
        var canvas = page.GetComponentInParent<Canvas>();
        if (canvas != null)
        {
            foreach (var c in canvas.rootCanvas.GetComponentsInChildren<Canvas>())
                if (c.enabled)
                    paper.Add(c);
            return paper;
        }
        foreach (var r in page.GetComponentsInChildren<Renderer>())
            if (r.enabled)
                paper.Add(r);
        return paper;
    }

    /// <summary>The samples of the page the eye sees: each one's place on the page (0 to 1) and its pixel. The page is
    /// drawn there (<paramref name="bare"/> is not what shows once it is <paramref name="gone"/>) and fills the pixel: a
    /// plate behind it shows the same black (<paramref name="onBlack"/>) as white (<paramref name="onWhite"/>), so nothing
    /// behind the page can change it. A belt slot shows, as it should, through the gap between the guidebook's pages and
    /// on a glove in front of the page (#371), and below render scale 1 the stretched picture mixes both into the page's
    /// edge: without the plates 1 of 5800 samples went red there in half of the launches (vr.587).</summary>
    static List<(Vector2 On, int Pixel)> FaceSeen(
        Camera probe,
        Vector3[] at,
        byte[] bare,
        byte[] gone,
        byte[] onBlack,
        byte[] onWhite
    )
    {
        var face = new List<(Vector2, int)>(FaceAcross * FaceUp);
        for (int i = 0; i < FaceAcross; i++)
        {
            for (int j = 0; j < FaceUp; j++)
            {
                var on = new Vector2(
                    Mathf.Lerp(FaceRim, 1f - FaceRim, (i + 0.5f) / FaceAcross),
                    Mathf.Lerp(FaceRim, 1f - FaceRim, (j + 0.5f) / FaceUp)
                );
                Vector2 v = probe.WorldToViewportPoint(
                    at[0] + (at[3] - at[0]) * on.x + (at[1] - at[0]) * on.y
                );
                int x = (int)(v.x * FaceProbeSize);
                int y = (int)(v.y * FaceProbeSize);
                if (x < 0 || y < 0 || x >= FaceProbeSize || y >= FaceProbeSize)
                    continue;
                int pixel = 4 * (y * FaceProbeSize + x);
                if (Differs(bare, gone, pixel) && !Differs(onBlack, onWhite, pixel))
                    face.Add((on, pixel));
            }
        }
        return face;
    }

    static bool Differs(byte[] a, byte[] b, int pixel) =>
        Math.Abs(a[pixel] - b[pixel])
            + Math.Abs(a[pixel + 1] - b[pixel + 1])
            + Math.Abs(a[pixel + 2] - b[pixel + 2])
        > 12;

    /// <summary>How many of the page's samples differ between two renders, and their middle on it.</summary>
    static int FaceChanged(
        List<(Vector2 On, int Pixel)> face,
        byte[] was,
        byte[] now,
        out Vector2 middle
    )
    {
        int changed = 0;
        middle = default;
        foreach (var (on, pixel) in face)
        {
            if (!Differs(was, now, pixel))
                continue;
            changed++;
            middle += on;
        }
        if (changed > 0)
            middle /= changed;
        return changed;
    }

    /// <summary>How many look-measure-move legs <see cref="PageOverSlot"/> takes at most.</summary>
    const int SlotLegs = 6;

    /// <summary>How far from the page's middle the slot may lie behind it to stop moving, a share of its width and
    /// height each way: well inside, so the last look or settle cannot carry it past an edge.</summary>
    const float SlotMargin = 0.3f;

    /// <summary>The hand that holds the page brings it between the eyes and the nearest belt slot, then
    /// <see cref="PageFace"/> judges it there: where the page hangs over the belt by itself depends on the body's bend
    /// and the world scale, so a pose that misses the belt proves nothing. Each leg looks at the slot and lets the look
    /// settle before it measures, since the page is posed from the eyes; it stops once the slot lies behind the page's
    /// middle (<see cref="SlotMargin"/>). At 0.97 the slot ended past the page's edge in 5 of 7 card reads while the
    /// pose maths alone converges in 3-4 legs, so each leg logs how far the eye and the slot moved since the last
    /// measure, to show what the move disturbs.</summary>
    IEnumerator PageOverSlot(bool left, Func<Vector3[], bool> corners, Transform page, string shot)
    {
        var rig = VRRig.Instance;
        var inv = BodyInventory.Instance;
        int slot = -1;
        faceNote = "";
        var legs = new System.Text.StringBuilder();
        Vector3 lastEye = default,
            lastSlot = default,
            lastGoal = default;
        for (int leg = 0; leg < SlotLegs && corners(cardCorners); leg++)
        {
            var eye = rig.Head.position;
            var centre = (cardCorners[0] + cardCorners[2]) * 0.5f;
            if (leg == 0)
            {
                float nearest = 180f;
                for (int i = 0; i < inv.Count; i++)
                {
                    var drawn = SlotGhosts.Drawn(i);
                    if (
                        drawn == null
                        || Vector3.Angle(drawn.position - eye, centre - eye) >= nearest
                    )
                        continue;
                    nearest = Vector3.Angle(drawn.position - eye, centre - eye);
                    slot = i;
                }
            }
            var ghost = slot >= 0 ? SlotGhosts.Drawn(slot) : null;
            if (ghost == null)
                break;
            LookAtPoint(ghost.position);
            yield return GlanceSettled(1f);
            yield return Wait(0.2f);
            if (!corners(cardCorners))
                break;
            eye = rig.Head.position;
            centre = (cardCorners[0] + cardCorners[2]) * 0.5f;
            bool there = BehindCard(eye, ghost.position, 0f, out var at);
            legs.Append(
                F(
                    $" leg {leg}: slot {(ghost.position - eye).magnitude:0.000} m from the eye, {(there ? "" : "not ")}behind ({at.x:0.00},{at.y:0.00}), page centre {Vector3.Distance(centre, eye):0.000} m, {Vector3.Angle(centre - eye, ghost.position - eye):0.0} deg off the slot, hand {Vector3.Distance(Script(left).Position, VRInput.HeadPosition):0.000} m from the eye, since the last move the eye moved {(leg > 0 ? Vector3.Distance(eye, lastEye) : 0f):0.000} m and the slot {(leg > 0 ? Vector3.Distance(ghost.position, lastSlot) : 0f):0.000} m, page {(leg > 0 ? Vector3.Distance(centre, lastGoal) : 0f):0.000} m off its aim;"
                )
            );
            lastEye = eye;
            lastSlot = ghost.position;
            if (
                there
                && Mathf.Abs(at.x - 0.5f) <= SlotMargin
                && Mathf.Abs(at.y - 0.5f) <= SlotMargin
            )
                break;
            var to = ghost.position - eye;
            float far = Mathf.Min(Vector3.Distance(centre, eye), to.magnitude - 0.05f);
            lastGoal = eye + to.normalized * far;
            var goal = rig.Origin.TransformPoint(Script(left).Position) + lastGoal - centre;
            yield return MoveTo(left, () => goal, 0.4f);
            yield return Wait(0.2f);
        }
        Plugin.Log.LogInfo("[selftest] page over slot " + slot + ":" + legs);
        var shown = slot >= 0 ? SlotGhosts.Drawn(slot) : null;
        if (shown == null || !corners(cardCorners))
        {
            Fail("staging: no belt slot is drawn to hold the page in front of");
            yield break;
        }
        bool behind = BehindCard(rig.Head.position, shown.position, 0f, out var on);
        // Before the shot, as in WristBehindPage.
        yield return PageFace($"belt slot {slot}", corners, page);
        yield return ShotAt(shot, (cardCorners[0] + cardCorners[2]) * 0.5f);
        faceNote += F($" (the slot behind it at {on.x:0.00},{on.y:0.00})");
        if (faceWhy != null)
            Fail(faceWhy);
        else if (!behind)
            Fail(F($"staging: belt slot {slot} at {shown.position} is not behind the page:{legs}"));
    }
}
