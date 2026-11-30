using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// How much of a held page the left eye sees (#221): its size in the view and the share of it the drawn hands and
/// forearms leave uncovered. One measure for the open Guidebook and the passport canvas, in vr.587, vr.598 and vr.70.
/// It reads only what master 24b8542d also has (<c>Guidebook.bookTransform</c>, <c>VRRig.HeadCamera</c>, the ragdoll's
/// arm parts through <c>DrawnHands.DrawnBone</c>), so the same file measures master's page for the
/// <c>Master*</c> constants.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>The open Guidebook's page as master drew it, the share of the left eye's view it covers (clipped to the
    /// view), at <c>HoldNaturally</c>. NaN: measured on master in the next rig slot.</summary>
    const float MasterGuidebookPageAngle = float.NaN;

    /// <summary>The share of master's open Guidebook page the drawn hands and forearms left uncovered, at
    /// <c>HoldNaturally</c>. NaN: measured on master in the next rig slot.</summary>
    const float MasterGuidebookPageVisible = float.NaN;

    /// <summary>The passport canvas as master drew it, the share of the left eye's view it covers, in vr.70. NaN:
    /// measured on master in the next rig slot.</summary>
    const float MasterPassportPageAngle = float.NaN;

    /// <summary>The open Guidebook spread in <c>bookTransform</c>'s own frame, unscaled (book-grips.md, "Open centre"):
    /// its centre and half size at the open clip's last keyframe. <c>TransformPoint</c> carries any scale.</summary>
    static readonly Vector3 GuidebookPageCentre = new(0f, 0.0102f, -0.0278f);

    static readonly Vector2 GuidebookPageHalf = new(0.4069f, 0.2574f);

    /// <summary>The page's sample grid, columns by rows, each sample at its cell's centre.</summary>
    const int PageViewColumns = 9;

    const int PageViewRows = 6;

    // The drawn arm as capsules, metres: the upper arm and forearm about their drawn bones (the scout's arm meshes are
    // 0.08-0.10 thick), and the closed hand about the controller's grip frame, as the drawn hand is posed from it
    // (HandRig.BoneFromController: the wrist bone Avatar.WristBack back along the forearm). The fist is the scout's
    // palm (Core HandScale.References: 0.178 across the fingers, 0.106 thick) closed on the handle: a capsule along the
    // handle through a point a little toward the back of the hand, and the palm from the wrist to it, both drawn at
    // Avatar.HandScale about the grip. Core PageCoverTests mirrors these.
    const float PageUpperArmRadius = 0.05f;
    const float PageForearmRadius = 0.045f;
    const float PagePalmRadius = 0.055f;
    const float PageFistRadius = 0.065f;
    const float PageFistHalfLength = 0.035f;
    const float PageFistBack = 0.025f;

    /// <summary>How far short of the page a sample's line from the eye stops, metres: a capsule touching that line
    /// anywhere before it covers the sample, also one whose axis lies in or behind the page.</summary>
    const float PageRayStop = 0.005f;

    /// <summary>How far into a sample's line a capsule must reach before the sample counts as covered, metres: the
    /// capsules sit within about 0.03 m of the drawn mesh, so a graze is not judged.</summary>
    const float PageCoverSlack = 0.02f;

    /// <summary>The capsules a measure needs: four per arm (upper arm, forearm, palm, fist), both arms.</summary>
    const int PageArmCapsules = 8;

    static readonly Vector3[] pageCorners = new Vector3[4];
    static readonly Vector4[] pageClipA = new Vector4[16];
    static readonly Vector4[] pageClipB = new Vector4[16];
    static readonly Vector3[] pageArmA = new Vector3[PageArmCapsules];
    static readonly Vector3[] pageArmB = new Vector3[PageArmCapsules];
    static readonly float[] pageArmR = new float[PageArmCapsules];

    /// <summary>The most held-item boxes a measure counts: the passport and the Guidebook draw a handful of meshes.</summary>
    const int PageItemBoxes = 16;

    // The held item's drawn meshes as boxes: each renderer's local bounds in its own transform (null: a world-axis box,
    // for a renderer whose local bounds sit in another frame), with the scratch list they are read through.
    static readonly Transform[] pageBoxFrame = new Transform[PageItemBoxes];
    static readonly Bounds[] pageBoxBounds = new Bounds[PageItemBoxes];
    static readonly List<Renderer> pageItemRenderers = new();

    /// <summary>The open Guidebook's four page corners, world (bottom-left, top-left, top-right, bottom-right, as
    /// <c>RectTransform.GetWorldCorners</c> gives them); false without its <c>bookTransform</c>.</summary>
    static bool GuidebookPage(Guidebook book, Vector3[] corners)
    {
        if (book == null || book.bookTransform == null)
            return false;
        var t = book.bookTransform;
        var c = GuidebookPageCentre;
        var h = GuidebookPageHalf;
        corners[0] = t.TransformPoint(c + new Vector3(-h.x, -h.y, 0f));
        corners[1] = t.TransformPoint(c + new Vector3(-h.x, h.y, 0f));
        corners[2] = t.TransformPoint(c + new Vector3(h.x, h.y, 0f));
        corners[3] = t.TransformPoint(c + new Vector3(h.x, -h.y, 0f));
        return true;
    }

    /// <summary>
    /// The page with world <paramref name="corners"/> (bottom-left, top-left, top-right, bottom-right) as the left eye
    /// sees it: <paramref name="angle"/>, the share of that eye's view its outline covers (projected through the eye's
    /// own view and projection, clipped to the view); <paramref name="solid"/>, the solid angle it subtends,
    /// steradians; and <paramref name="visible"/>, the share of a <see cref="PageViewColumns"/> x
    /// <see cref="PageViewRows"/> grid of page points whose line from the eye no drawn upper arm, forearm, palm or fist
    /// of either side, and no drawn mesh of the held item (other than the page's own, under <paramref name="own"/>),
    /// reaches into by more than <see cref="PageCoverSlack"/> before the page. <paramref name="margin"/> is the least
    /// clearance between a sample's line and a capsule or box, metres (negative: it reaches into it), so a pass or
    /// failure near the model's error shows as such.
    /// <para>The arm is modelled as capsules: the upper arm and forearm about the drawn bones (<c>DrawnHands.DrawnBone</c>
    /// of the ragdoll's <c>Arm</c>, <c>Elbow</c> and <c>Hand</c> parts), the palm and the closed fist from the drawn
    /// wrist along the controller's grip frame (<see cref="PageArm"/>): within about 0.03 m of the drawn mesh's
    /// outline, so a sample that close to a hand's edge may be called either way. Every capsule surface between the eye
    /// and the page counts, also that of a fist whose axis lies in the page's plane. Raycasts against the ragdoll
    /// colliders were not used: the drawn arm is posed apart from the ragdoll's bodies (a stretched or proxied hand),
    /// and the eye sees the drawn one.</para>
    /// False with no rig, head camera or character, or with a drawn arm part or controller missing (not measured).
    /// </summary>
    static bool PageView(
        Vector3[] corners,
        Transform own,
        out float angle,
        out float visible,
        out float solid,
        out float margin
    )
    {
        angle = visible = solid = float.NaN;
        margin = float.PositiveInfinity;
        var rig = VRRig.Instance;
        var cam = rig != null ? rig.HeadCamera : null;
        var c = Character.localCharacter;
        if (cam == null || c == null)
            return false;
        Matrix4x4 view,
            proj;
        if (cam.stereoEnabled)
        {
            view = cam.GetStereoViewMatrix(Camera.StereoscopicEye.Left);
            proj = cam.GetStereoProjectionMatrix(Camera.StereoscopicEye.Left);
        }
        else
        {
            view = cam.worldToCameraMatrix;
            proj = cam.projectionMatrix;
        }
        int arms = 0;
        if (!PageArm(c, rig, true, ref arms) || !PageArm(c, rig, false, ref arms))
            return false;
        int boxes = PageItem(c, own);
        var eye = view.inverse.MultiplyPoint(Vector3.zero);
        var viewProj = proj * view;
        int n = 4;
        for (int i = 0; i < 4; i++)
        {
            var p = corners[i];
            pageClipA[i] = viewProj * new Vector4(p.x, p.y, p.z, 1f);
        }
        // Clipped in homogeneous space against w > 0 and the four sides of the view, then the area in NDC over the
        // view's own (2 x 2).
        n = ClipBy(pageClipA, n, pageClipB, 0f, 0f, 1f, 1e-4f);
        n = ClipBy(pageClipB, n, pageClipA, 1f, 0f, 1f, 0f);
        n = ClipBy(pageClipA, n, pageClipB, -1f, 0f, 1f, 0f);
        n = ClipBy(pageClipB, n, pageClipA, 0f, 1f, 1f, 0f);
        n = ClipBy(pageClipA, n, pageClipB, 0f, -1f, 1f, 0f);
        float area = 0f;
        for (int i = 0; i < n; i++)
        {
            var a = pageClipB[i];
            var b = pageClipB[(i + 1) % n];
            area += a.x / a.w * (b.y / b.w) - b.x / b.w * (a.y / a.w);
        }
        angle = Mathf.Abs(area) * 0.5f / 4f;
        solid =
            Mathf.Abs(TriangleSolidAngle(eye, corners[0], corners[1], corners[2]))
            + Mathf.Abs(TriangleSolidAngle(eye, corners[0], corners[2], corners[3]));
        int clear = 0;
        for (int i = 0; i < PageViewColumns; i++)
        {
            float u = (i + 0.5f) / PageViewColumns;
            var bottom = Vector3.Lerp(corners[0], corners[3], u);
            var top = Vector3.Lerp(corners[1], corners[2], u);
            for (int j = 0; j < PageViewRows; j++)
            {
                var p = Vector3.Lerp(bottom, top, (j + 0.5f) / PageViewRows);
                float least = float.PositiveInfinity;
                for (int k = 0; k < arms; k++)
                    least = Mathf.Min(
                        least,
                        PageMiss(eye, p, pageArmA[k], pageArmB[k], pageArmR[k])
                    );
                for (int k = 0; k < boxes; k++)
                    least = Mathf.Min(
                        least,
                        PageBoxMiss(eye, p, pageBoxFrame[k], pageBoxBounds[k])
                    );
                margin = Mathf.Min(margin, least);
                if (!(least < -PageCoverSlack))
                    clear++;
            }
        }
        visible = (float)clear / (PageViewColumns * PageViewRows);
        return true;
    }

    /// <summary>The <paramref name="left"/> drawn arm's four capsules (upper arm, forearm, palm, fist), added after
    /// <paramref name="count"/>; false, adding none, for a missing part or controller. The fist hangs off the drawn
    /// wrist as the drawn hand hangs off the controller (HandRig.BoneFromController), turned by the controller, so a
    /// hand drawn short of its controller carries its fist with it.</summary>
    static bool PageArm(Character c, VRRig rig, bool left, ref int count)
    {
        var parts = c.refs != null && c.refs.ragdoll != null ? c.refs.ragdoll.partDict : null;
        var controller = rig.Hand(left);
        if (
            parts == null
            || controller == null
            || !parts.TryGetValue(left ? BodypartType.Arm_L : BodypartType.Arm_R, out var upper)
            || !parts.TryGetValue(left ? BodypartType.Elbow_L : BodypartType.Elbow_R, out var fore)
            || !parts.TryGetValue(left ? BodypartType.Hand_L : BodypartType.Hand_R, out var hand)
            || upper == null
            || fore == null
            || hand == null
        )
            return false;
        var shoulder = DrawnHands.DrawnBone(upper.transform).position;
        var elbow = DrawnHands.DrawnBone(fore.transform).position;
        var wrist = DrawnHands.DrawnBone(hand.transform).position;
        var grip = controller.rotation;
        float size = AvatarConfig.Instance.HandScale;
        var fist =
            wrist
            - grip * Core.GripFrame.Forearm.U() * AvatarConfig.Instance.WristBack
            + grip * Core.GripFrame.BackOfHand(left).U() * (PageFistBack * size);
        var along = grip * Core.GripFrame.ThumbSide.U() * (PageFistHalfLength * size);
        PageCapsule(shoulder, elbow, PageUpperArmRadius, ref count);
        PageCapsule(elbow, wrist, PageForearmRadius, ref count);
        PageCapsule(wrist, fist, PagePalmRadius * size, ref count);
        PageCapsule(fist - along, fist + along, PageFistRadius * size, ref count);
        return true;
    }

    /// <summary>The held item's enabled mesh renderers as boxes (<see cref="pageBoxFrame"/>,
    /// <see cref="pageBoxBounds"/>), but none under <paramref name="own"/> (the open page itself); their count. A
    /// mesh renderer's local bounds sit in its own transform; any other renderer's world bounds stand in, axis-aligned.
    /// A renderer the game or HandBook turned off is not drawn, so it hides nothing.</summary>
    static int PageItem(Character c, Transform own)
    {
        var item = c.data != null ? c.data.currentItem : null;
        if (item == null)
            return 0;
        item.GetComponentsInChildren(false, pageItemRenderers);
        int n = 0;
        foreach (var r in pageItemRenderers)
        {
            if (n == PageItemBoxes)
                break;
            if (
                r == null
                || !r.enabled
                || r is not (MeshRenderer or SkinnedMeshRenderer)
                || (own != null && r.transform.IsChildOf(own))
            )
                continue;
            bool local = r is MeshRenderer;
            pageBoxFrame[n] = local ? r.transform : null;
            pageBoxBounds[n] = local ? r.localBounds : r.bounds;
            n++;
        }
        pageItemRenderers.Clear();
        return n;
    }

    /// <summary>How far the box <paramref name="bounds"/> in <paramref name="frame"/> (world axes when null) stays off
    /// the line from <paramref name="eye"/> to the page point <paramref name="p"/>, stopped
    /// <see cref="PageRayStop"/> short of the page, metres: the least growth of the box, every side moved out alike in
    /// world metres, at which the line touches it (negative: the box must shrink, so it reaches that far into the
    /// line; a side shrunk to nothing stays a face, so a thin cover reads by its outline). Found by halving between -0.1 and 0.2 m; past 0.2 m it reads infinite.</summary>
    static float PageBoxMiss(Vector3 eye, Vector3 p, Transform frame, Bounds bounds)
    {
        var to = p - eye;
        float length = to.magnitude;
        if (length <= PageRayStop)
            return float.PositiveInfinity;
        var end = eye + to * ((length - PageRayStop) / length);
        var a = frame != null ? frame.InverseTransformPoint(eye) : eye;
        var b = frame != null ? frame.InverseTransformPoint(end) : end;
        var scale = frame != null ? frame.lossyScale : Vector3.one;
        var perMetre = new Vector3(
            1f / Mathf.Max(Mathf.Abs(scale.x), 1e-6f),
            1f / Mathf.Max(Mathf.Abs(scale.y), 1e-6f),
            1f / Mathf.Max(Mathf.Abs(scale.z), 1e-6f)
        );
        float lo = -0.1f,
            hi = 0.2f;
        if (!SegmentHitsBox(a, b, bounds.center, bounds.extents + perMetre * hi))
            return float.PositiveInfinity;
        if (SegmentHitsBox(a, b, bounds.center, bounds.extents + perMetre * lo))
            return lo;
        for (int i = 0; i < 14; i++)
        {
            float mid = (lo + hi) * 0.5f;
            if (SegmentHitsBox(a, b, bounds.center, bounds.extents + perMetre * mid))
                hi = mid;
            else
                lo = mid;
        }
        return hi;
    }

    /// <summary>Whether segment <paramref name="a"/>-<paramref name="b"/> meets the box about
    /// <paramref name="centre"/> with half sizes <paramref name="half"/> (slabs). A side shrunk past nothing stays a
    /// flat face: a thin cover still hides what lies behind its outline.</summary>
    static bool SegmentHitsBox(Vector3 a, Vector3 b, Vector3 centre, Vector3 half)
    {
        half = Vector3.Max(half, Vector3.zero);
        float t0 = 0f,
            t1 = 1f;
        var d = b - a;
        for (int axis = 0; axis < 3; axis++)
        {
            float from = a[axis] - centre[axis];
            float along = d[axis];
            if (Mathf.Abs(along) < 1e-9f)
            {
                if (Mathf.Abs(from) > half[axis])
                    return false;
                continue;
            }
            float near = (-half[axis] - from) / along;
            float far = (half[axis] - from) / along;
            if (near > far)
                (near, far) = (far, near);
            t0 = Mathf.Max(t0, near);
            t1 = Mathf.Min(t1, far);
            if (t0 > t1)
                return false;
        }
        return true;
    }

    static void PageCapsule(Vector3 a, Vector3 b, float r, ref int count)
    {
        pageArmA[count] = a;
        pageArmB[count] = b;
        pageArmR[count] = r;
        count++;
    }

    /// <summary>How far the capsule <paramref name="a"/>-<paramref name="b"/> of radius <paramref name="r"/> stays off
    /// the line from <paramref name="eye"/> to the page point <paramref name="p"/>, stopped <see cref="PageRayStop"/>
    /// short of the page, metres; negative when it reaches into that line.</summary>
    static float PageMiss(Vector3 eye, Vector3 p, Vector3 a, Vector3 b, float r)
    {
        var to = p - eye;
        float length = to.magnitude;
        if (length <= PageRayStop)
            return float.PositiveInfinity;
        ClosestOnSegments(
            eye,
            eye + to * ((length - PageRayStop) / length),
            a,
            b,
            out _,
            out var onRay,
            out var onArm
        );
        return Vector3.Distance(onRay, onArm) - r;
    }

    /// <summary>The closest points of segments <paramref name="p0"/>-<paramref name="p1"/> and
    /// <paramref name="q0"/>-<paramref name="q1"/>, and the first one's parameter <paramref name="s"/>.</summary>
    static void ClosestOnSegments(
        Vector3 p0,
        Vector3 p1,
        Vector3 q0,
        Vector3 q1,
        out float s,
        out Vector3 onP,
        out Vector3 onQ
    )
    {
        var d1 = p1 - p0;
        var d2 = q1 - q0;
        var r = p0 - q0;
        float a = Vector3.Dot(d1, d1);
        float e = Vector3.Dot(d2, d2);
        float f = Vector3.Dot(d2, r);
        float t;
        if (e <= 1e-10f)
        {
            t = 0f;
            s = a > 1e-10f ? Mathf.Clamp01(-Vector3.Dot(d1, r) / a) : 0f;
        }
        else
        {
            float c = Vector3.Dot(d1, r);
            float b = Vector3.Dot(d1, d2);
            float denom = a * e - b * b;
            s = denom > 1e-10f ? Mathf.Clamp01((b * f - c * e) / denom) : 0f;
            t = (b * s + f) / e;
            if (t < 0f)
            {
                t = 0f;
                s = a > 1e-10f ? Mathf.Clamp01(-c / a) : 0f;
            }
            else if (t > 1f)
            {
                t = 1f;
                s = a > 1e-10f ? Mathf.Clamp01((b - c) / a) : 0f;
            }
        }
        onP = p0 + d1 * s;
        onQ = q0 + d2 * t;
    }

    /// <summary>Sutherland-Hodgman: the polygon <paramref name="from"/> (<paramref name="n"/> clip-space points) cut to
    /// where <c>kx x + ky y + kw w &gt;= min</c>, into <paramref name="into"/>; its point count.</summary>
    static int ClipBy(
        Vector4[] from,
        int n,
        Vector4[] into,
        float kx,
        float ky,
        float kw,
        float min
    )
    {
        int m = 0;
        for (int i = 0; i < n; i++)
        {
            var a = from[i];
            var b = from[(i + 1) % n];
            float da = kx * a.x + ky * a.y + kw * a.w - min;
            float db = kx * b.x + ky * b.y + kw * b.w - min;
            if (da >= 0f && m < into.Length)
                into[m++] = a;
            if (da >= 0f != db >= 0f && m < into.Length)
                into[m++] = Vector4.Lerp(a, b, da / (da - db));
        }
        return m;
    }

    /// <summary>The solid angle of triangle <paramref name="a"/>, <paramref name="b"/>, <paramref name="c"/> seen from
    /// <paramref name="eye"/> (Van Oosterom and Strackee), steradians, signed by winding.</summary>
    static float TriangleSolidAngle(Vector3 eye, Vector3 a, Vector3 b, Vector3 c)
    {
        var ra = a - eye;
        var rb = b - eye;
        var rc = c - eye;
        float la = ra.magnitude,
            lb = rb.magnitude,
            lc = rc.magnitude;
        float num = Vector3.Dot(ra, Vector3.Cross(rb, rc));
        float den =
            la * lb * lc
            + Vector3.Dot(ra, rb) * lc
            + Vector3.Dot(ra, rc) * lb
            + Vector3.Dot(rb, rc) * la;
        return 2f * Mathf.Atan2(num, den);
    }

    /// <summary>
    /// Measures the page (<paramref name="corners"/>) the <paramref name="left"/> hand holds and logs
    /// <c>[selftest] page-view &lt;item&gt; &lt;hand&gt;: angle &lt;share of the view&gt; (&lt;sr&gt;) visible
    /// &lt;share&gt;</c>, the uncovered share in <paramref name="visible"/> (NaN unmeasured). Returns why it falls
    /// short of master's <paramref name="masterAngle"/> or <paramref name="masterVisible"/> (NaN: not judged, said so
    /// in <paramref name="note"/>), or that it could not be measured (no head camera, character, drawn arm part or
    /// controller: a VR run always has them), else null.
    /// </summary>
    static string PageViewJudge(
        string item,
        bool left,
        Vector3[] corners,
        Transform own,
        float masterAngle,
        float masterVisible,
        string where,
        out string note,
        out float visible
    )
    {
        if (
            !PageView(corners, own, out float angle, out visible, out float solid, out float margin)
        )
        {
            note =
                "; page-view not measured (no head camera, character, drawn arm part or controller)";
            return item + ": the page was not measured" + note;
        }
        string hand = left ? "left" : "right";
        Plugin.Log.LogInfo(
            F(
                $"[selftest] page-view {item} {hand}: angle {angle:0.000} of the view ({solid:0.00} sr) visible {visible:0.00} (nearest arm or held item {margin:0.000} m off a sample's line) at {where}"
            )
        );
        string against =
            float.IsNaN(masterAngle) && float.IsNaN(masterVisible)
                ? "master's not measured yet, not judged"
                : F($"master's {masterAngle:0.000} and {masterVisible:0.00}");
        note = F(
            $"; page-view {item} {hand} at {where}: angle {angle:0.000} of the view ({solid:0.00} sr), visible {visible:0.00}, nearest arm or held item {margin:0.000} m off a sample's line ({against})"
        );
        if (!float.IsNaN(masterAngle) && !(angle >= masterAngle))
            return F($"{item} {hand}: the page fills less of the view than master's") + note;
        if (!float.IsNaN(masterVisible) && !(visible >= masterVisible))
            return F($"{item} {hand}: the hands cover more of the page than on master") + note;
        return null;
    }

    /// <summary>The hand not holding the book (<paramref name="bookLeft"/> is the holding hand) parked low at its own
    /// side, out of the page's view, before every page measure on both builds: the page-view counts both arms, and the
    /// free hand is otherwise wherever the steps before left it.</summary>
    IEnumerator ParkFreeHand(bool bookLeft)
    {
        HeadFrame(out var head, out var forward, out var right);
        var side = bookLeft ? right : -right;
        yield return MoveTrack(
            !bookLeft,
            head + side * 0.3f + Vector3.down * 0.6f + forward * 0.05f,
            0.3f
        );
    }

    /// <summary>The head turned to the open Guidebook's page centre and settled, twice (the page at the hand is posed
    /// from the eyes, so it moves a little as they turn): a reader looks at the page, not at the hand holding it. Used
    /// before every judged page-view on both builds.</summary>
    IEnumerator LookAtGuidebookPage(Guidebook book)
    {
        for (int i = 0; i < 2 && GuidebookPage(book, pageCorners); i++)
        {
            LookAtPoint((pageCorners[0] + pageCorners[2]) * 0.5f);
            yield return GlanceSettled(1f);
        }
    }

    /// <summary><see cref="PageViewJudge"/> on the open Guidebook (<see cref="GuidebookPage"/>).</summary>
    static string GuidebookPageViewJudge(
        Guidebook book,
        bool left,
        float masterAngle,
        float masterVisible,
        string where,
        out string note
    )
    {
        note = "; page-view not measured (no bookTransform)";
        return GuidebookPage(book, pageCorners)
            ? PageViewJudge(
                "Guidebook",
                left,
                pageCorners,
                book.bookTransform,
                masterAngle,
                masterVisible,
                where,
                out note,
                out _
            )
            : "Guidebook: the page was not measured" + note;
    }
}
