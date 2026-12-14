using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// How much of a held page the left eye sees (#221): its size in the view and the share of it the drawn hands and
/// forearms leave uncovered. One measure for the open Guidebook, its closed front cover and the passport canvas, in
/// vr.587, vr.598 and vr.70.
/// It reads only what master 24b8542d also has (<c>Guidebook.bookTransform</c>, <c>VRRig.HeadCamera</c>, the ragdoll's
/// arm parts through <c>DrawnHands.DrawnBone</c>) and Core <see cref="PageCover"/> (copied along), so the same file
/// measures master's page for the <c>Master*</c> constants.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>The open Guidebook's page as master drew it, the share of the left eye's view it covers (clipped to the
    /// view), at <c>HoldNaturally</c>. Measured on master 24b8542d in the rig run of 2026-12-01 (the lower of the two hands).</summary>
    const float MasterGuidebookPageAngle = 0.305f;

    /// <summary>The share of master's open Guidebook page the drawn hands and forearms left uncovered, at
    /// <c>HoldNaturally</c>. Measured on master 24b8542d in the rig run of 2026-12-01 (the lower of the two hands).</summary>
    const float MasterGuidebookPageVisible = 0.99f;

    /// <summary>The passport canvas as master drew it, the share of the left eye's view it covers, in vr.70. Measured on
    /// master 24b8542d in the rig run of 2026-12-01.</summary>
    const float MasterPassportPageAngle = 0.086f;

    /// <summary>The closed Guidebook's front cover as master drew it in the right hand, the share of the left eye's view
    /// it covers, at <c>HoldNaturally</c> with the time of day pinned at midday. Measured on master 24b8542d in the rig
    /// run of 2026-12-01; each hand is judged against master's own.</summary>
    const float MasterGuidebookCoverAngleRight = 0.081f;

    /// <summary>As <see cref="MasterGuidebookCoverAngleRight"/>, in the left hand.</summary>
    const float MasterGuidebookCoverAngleLeft = 0.067f;

    /// <summary>The share of master's closed Guidebook cover the drawn hands and forearms left uncovered (1.00 in both
    /// hands on master; 0.99 leaves one grazed sample in a hundred).</summary>
    const float MasterGuidebookCoverVisible = 0.99f;

    /// <summary>The closed Guidebook's front cover (cover L, on the reader's side) in <c>bookTransform</c>'s own frame,
    /// which rests on the item root while the book is closed (book-grips.md, bookTransform and Points on the covers):
    /// the spine at x -0.1938 to the free edge at 0.2093, the cover's full height about y 0.0102, its outer face at
    /// z -0.015 (cover L's vertices lie 0.0005-0.0149 m before the bones' origin, toward the reader at -z).</summary>
    static readonly Vector3 GuidebookCoverCentre = new(0.00775f, 0.0102f, -0.015f);

    static readonly Vector2 GuidebookCoverHalf = new(0.20155f, 0.2574f);

    /// <summary>The closed Guidebook's front cover's four corners, world (bottom-left, top-left, top-right,
    /// bottom-right as the reader sees it), and how squarely it faces the eyes (<c>VRRig.Head</c>): the cosine between
    /// its outward normal and the way to the eyes, negative when the back cover faces them. False without its
    /// <c>bookTransform</c> or the rig.</summary>
    static bool GuidebookClosedCover(Guidebook book, Vector3[] corners, out float facing)
    {
        facing = float.NaN;
        var rig = VRRig.Instance;
        if (book == null || book.bookTransform == null || rig == null || rig.Head == null)
            return false;
        var t = book.bookTransform;
        var c = GuidebookCoverCentre;
        var h = GuidebookCoverHalf;
        corners[0] = t.TransformPoint(c + new Vector3(-h.x, -h.y, 0f));
        corners[1] = t.TransformPoint(c + new Vector3(-h.x, h.y, 0f));
        corners[2] = t.TransformPoint(c + new Vector3(h.x, h.y, 0f));
        corners[3] = t.TransformPoint(c + new Vector3(h.x, -h.y, 0f));
        facing = Vector3.Dot(
            t.rotation * Vector3.back,
            (rig.Head.position - t.TransformPoint(c)).normalized
        );
        return true;
    }

    /// <summary>The last <see cref="GuidebookClosedView"/>: why it fell short (or null) and its note.</summary>
    string guidebookClosedWhy,
        guidebookClosedNote;

    /// <summary>
    /// The closed Guidebook in the <paramref name="left"/> hand at the natural hold (<see cref="HoldNaturally"/>, the
    /// free hand parked by <see cref="ParkFreeHand"/>, the head turned to the cover twice), its front cover measured as
    /// the open page is (<see cref="PageViewJudge"/>, logged <c>[selftest] page-view Guidebook-closed &lt;hand&gt;</c>)
    /// against <see cref="MasterGuidebookCoverAngleRight"/> or <see cref="MasterGuidebookCoverAngleLeft"/> and
    /// <see cref="MasterGuidebookCoverVisible"/>. A cover turned away from the eyes counts as none of the view. Reads only what master 24b8542d has, so
    /// the same coroutine measures master's cover. Sets <see cref="guidebookClosedWhy"/> and
    /// <see cref="guidebookClosedNote"/>.
    /// </summary>
    IEnumerator GuidebookClosedView(Guidebook book, bool left, string where)
    {
        guidebookClosedWhy = null;
        guidebookClosedNote = "";
        yield return HoldNaturally(left);
        yield return ParkFreeHand(left);
        for (int i = 0; i < 2 && GuidebookClosedCover(book, pageCorners, out _); i++)
        {
            LookAtPoint((pageCorners[0] + pageCorners[2]) * 0.5f);
            yield return GlanceSettled(1f);
        }
        yield return Wait(0.3f);
        if (!GuidebookClosedCover(book, pageCorners, out float facing))
        {
            guidebookClosedNote = "; page-view Guidebook-closed not measured (no bookTransform)";
            guidebookClosedWhy =
                "Guidebook-closed: the cover was not measured" + guidebookClosedNote;
            yield break;
        }
        guidebookClosedWhy = PageViewJudge(
            "Guidebook-closed",
            left,
            pageCorners,
            book.bookTransform,
            left ? MasterGuidebookCoverAngleLeft : MasterGuidebookCoverAngleRight,
            MasterGuidebookCoverVisible,
            where,
            out guidebookClosedNote,
            out _
        );
        guidebookClosedNote += F($", the front cover facing the eyes at {facing:0.00}");
        // The angle and solid angle are unsigned: a back cover turned to the eyes would score as the front.
        if (guidebookClosedWhy == null && !(facing > 0f))
            guidebookClosedWhy =
                F($"Guidebook-closed {(left ? "left" : "right")}: the front cover faces away")
                + guidebookClosedNote;
    }

    /// <summary>The open Guidebook spread in <c>bookTransform</c>'s own frame, unscaled (book-grips.md, "Open centre"):
    /// its centre and half size at the open clip's last keyframe. <c>TransformPoint</c> carries any scale.</summary>
    static readonly Vector3 GuidebookPageCentre = new(0f, 0.0102f, -0.0278f);

    static readonly Vector2 GuidebookPageHalf = new(0.4069f, 0.2574f);

    /// <summary>The capsules a measure needs: four per arm (upper arm, forearm, palm, fist), both arms.</summary>
    const int PageArmCapsules = 8;

    static readonly Vector3[] pageCorners = new Vector3[4];
    static readonly Vector4[] pageClipA = new Vector4[16];
    static readonly Vector4[] pageClipB = new Vector4[16];
    static readonly PageCapsule[] pageArms = new PageCapsule[PageArmCapsules];

    /// <summary>The most held-item boxes a measure counts: the passport and the Guidebook draw a handful of meshes.</summary>
    const int PageItemBoxes = 16;

    // The held item's drawn meshes as boxes, with the scratch list they are read through.
    static readonly PageBox[] pageBoxes = new PageBox[PageItemBoxes];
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
    /// The page with world <paramref name="corners"/> (bottom-left, top-left, top-right, bottom-right), held at its
    /// <paramref name="left"/> edge, as the left eye sees it: <paramref name="angle"/>, the share of that eye's view its
    /// outline covers (projected through the eye's own view and projection, clipped to the view);
    /// <paramref name="solid"/>, the solid angle it subtends, steradians; and <paramref name="cover"/>, Core
    /// <see cref="PageCover.Measure"/> of the page sampled edge to edge against the drawn upper arm, forearm, palm and
    /// fist of either side and the held item's drawn meshes (other than the page's own, under <paramref name="own"/>):
    /// only the holding arm may cover it, inside <see cref="PageCover.RimStrip"/> along the holding edge (the fingers
    /// wrap the rim). <paramref name="visible"/> is the share of samples left uncovered or covered only by that allowed
    /// rim cover, so a page whose hand wraps the rim reads 1, as master's page clear of the hand does.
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
        bool left,
        out float angle,
        out float visible,
        out float solid,
        out PageCoverResult cover
    )
    {
        angle = visible = solid = float.NaN;
        cover = default;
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
        if (!PageArm(c, rig, true, left, ref arms) || !PageArm(c, rig, false, left, ref arms))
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
        cover = PageCover.Measure(
            eye.N(),
            corners[0].N(),
            corners[1].N(),
            corners[2].N(),
            corners[3].N(),
            left,
            pageArms,
            arms,
            pageBoxes,
            boxes
        );
        visible = (float)(cover.Clear + cover.Rim) / cover.Samples;
        return true;
    }

    /// <summary>The <paramref name="left"/> drawn arm's four capsules (upper arm, forearm, palm, fist,
    /// <see cref="PageCover.AddHand"/>), added after <paramref name="count"/>, marked as the holding arm when it is the
    /// <paramref name="holdingLeft"/> one; false, adding none, for a missing part or controller.</summary>
    static bool PageArm(Character c, VRRig rig, bool left, bool holdingLeft, ref int count)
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
        bool rim = left == holdingLeft;
        pageArms[count++] = new PageCapsule(shoulder.N(), elbow.N(), PageCover.UpperArmRadius, rim);
        pageArms[count++] = new PageCapsule(elbow.N(), wrist.N(), PageCover.ForearmRadius, rim);
        count = PageCover.AddHand(
            wrist.N(),
            controller.rotation.N(),
            left,
            AvatarConfig.Instance.HandScale,
            AvatarConfig.Instance.WristBack,
            rim,
            pageArms,
            count
        );
        return true;
    }

    /// <summary>The held item's drawn mesh renderers as boxes (<see cref="pageBoxes"/>), but none under
    /// <paramref name="own"/> (the open page itself); their count. A mesh renderer's local bounds sit in its own
    /// transform; any other renderer's world bounds stand in, axis-aligned. A renderer the game turned off
    /// (<c>enabled</c>) or HeldPassport hid (<c>forceRenderingOff</c>) is not drawn, so it hides nothing.</summary>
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
                || r.forceRenderingOff
                || r is not (MeshRenderer or SkinnedMeshRenderer)
                || (own != null && r.transform.IsChildOf(own))
            )
                continue;
            if (r is MeshRenderer)
            {
                var t = r.transform;
                var b = r.localBounds;
                pageBoxes[n++] = new PageBox(
                    NumericsMatrix(t.worldToLocalMatrix),
                    b.center.N(),
                    b.extents.N(),
                    PerMetre(t.lossyScale).N()
                );
            }
            else
            {
                var b = r.bounds;
                pageBoxes[n++] = new PageBox(
                    System.Numerics.Matrix4x4.Identity,
                    b.center.N(),
                    b.extents.N(),
                    System.Numerics.Vector3.One
                );
            }
        }
        pageItemRenderers.Clear();
        return n;
    }

    /// <summary>A Unity matrix (column vectors) as System.Numerics takes it (row vectors): its transpose.</summary>
    static System.Numerics.Matrix4x4 NumericsMatrix(Matrix4x4 m) =>
        new(
            m.m00,
            m.m10,
            m.m20,
            m.m30,
            m.m01,
            m.m11,
            m.m21,
            m.m31,
            m.m02,
            m.m12,
            m.m22,
            m.m32,
            m.m03,
            m.m13,
            m.m23,
            m.m33
        );

    /// <summary>A frame's own units per world metre along each axis, for its lossy <paramref name="scale"/>.</summary>
    static Vector3 PerMetre(Vector3 scale) =>
        new(
            1f / Mathf.Max(Mathf.Abs(scale.x), 1e-6f),
            1f / Mathf.Max(Mathf.Abs(scale.y), 1e-6f),
            1f / Mathf.Max(Mathf.Abs(scale.z), 1e-6f)
        );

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
    /// &lt;share&gt;, rim &lt;samples&gt;, covered &lt;samples&gt; of &lt;samples&gt;</c>, the cover in
    /// <paramref name="cover"/> (its <see cref="PageCoverResult.Covered"/> is what the rim rule fails on; the caller
    /// judges it). Returns why it falls short of master's <paramref name="masterAngle"/> or
    /// <paramref name="masterVisible"/> (NaN: not judged, said so in <paramref name="note"/>), or that it could not be
    /// measured (no head camera, character, drawn arm part or controller: a VR run always has them), else null.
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
        out PageCoverResult cover
    )
    {
        if (
            !PageView(
                corners,
                own,
                left,
                out float angle,
                out float visible,
                out float solid,
                out cover
            )
        )
        {
            note =
                "; page-view not measured (no head camera, character, drawn arm part or controller)";
            return item + ": the page was not measured" + note;
        }
        string hand = left ? "left" : "right";
        string covers = F(
            $"visible {visible:0.00}, rim {cover.Rim}, covered {cover.Covered} of {cover.Samples} samples (deepest cover {cover.Reach:0.000} m in from the holding edge; nearest arm or held item {cover.Least:0.000} m off a sample's line)"
        );
        Plugin.Log.LogInfo(
            F(
                $"[selftest] page-view {item} {hand}: angle {angle:0.000} of the view ({solid:0.00} sr) {covers} at {where}"
            )
        );
        string against =
            float.IsNaN(masterAngle) && float.IsNaN(masterVisible)
                ? "master's not measured yet, not judged"
                : F($"master's {masterAngle:0.000} and {masterVisible:0.00}");
        note = F(
            $"; page-view {item} {hand} at {where}: angle {angle:0.000} of the view ({solid:0.00} sr), {covers} ({against})"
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
    /// <param name="exact">Straight at it, as a reader faces a page: with part of the turn left to the eyes, the page's share
    /// of the view follows where it hangs, not how large it is.</param>
    IEnumerator LookAtGuidebookPage(Guidebook book, bool exact = false)
    {
        for (int i = 0; i < 2 && GuidebookPage(book, pageCorners); i++)
        {
            LookAtPoint((pageCorners[0] + pageCorners[2]) * 0.5f, exact);
            yield return GlanceSettled(1f);
        }
    }

    /// <summary>Master's open Guidebook at <c>HoldNaturally</c>, steradians (book-grips.md, "The open book at the hand"):
    /// the page's own size to the eye, whatever the head faces.</summary>
    const float MasterGuidebookPageSolid = 1.49f;

    /// <summary>A page's blank border, a share of its width and height: the Guidebook's printed frame sits 5 % in, the
    /// text inside that.</summary>
    const float PageBorder = 0.05f;

    /// <summary><see cref="TextHidden"/> for each page of the open Guidebook on its own.</summary>
    static string PagesHidden(Guidebook book, string where, out string note)
    {
        note = "";
        if (!GuidebookPage(book, pageCorners))
            return "the book is gone";
        var why = TextHidden("left page", pageCorners, 0f, 0.5f, where, ref note);
        return TextHidden("right page", pageCorners, 0.5f, 1f, where, ref note) ?? why;
    }

    /// <summary>Why the arms as drawn hide part of a page's text from an eye (the worse of the two), or null: at most the
    /// 0.01 <see cref="MasterGuidebookPageVisible"/> leaves of the part of <paramref name="corners"/> from
    /// <paramref name="from"/> to <paramref name="to"/> of its width, less its border. <see cref="PageView"/>'s capsules
    /// are half as thick as the drawn glove and passed one over the end of the right page's lines (#377). Read it with
    /// the eyes on the page.</summary>
    static string TextHidden(
        string page,
        Vector3[] corners,
        float from,
        float to,
        string where,
        ref string note
    )
    {
        var cam = VRRig.Instance != null ? VRRig.Instance.HeadCamera : null;
        var c = Character.localCharacter;
        if (cam == null || c == null)
            return "the head camera or the character is gone";
        var arms = DrawnArms(c);
        if (arms.Length == 0)
            return "no drawn arm was found: the page's cover was not measured";
        float inset = PageBorder * (to - from);
        var text = new[]
        {
            At(from + inset, PageBorder),
            At(from + inset, 1f - PageBorder),
            At(to - inset, 1f - PageBorder),
            At(to - inset, PageBorder),
        };
        int hidden = HiddenByArms(cam, text, arms, out int samples);
        string read = F(
            $"; as drawn, the arms hide {hidden} of {samples} text samples of the {page} at {where}"
        );
        Plugin.Log.LogInfo("[selftest] text-view" + read);
        note += read;
        return 1f - (float)hidden / samples >= MasterGuidebookPageVisible
            ? null
            : $"the drawn glove or sleeve hides text of the {page}" + read;

        Vector3 At(float u, float v) =>
            Vector3.Lerp(
                Vector3.Lerp(corners[0], corners[3], u),
                Vector3.Lerp(corners[1], corners[2], u),
                v
            );
    }

    /// <summary>How far past the page's outer edge the drawn arm's outline stops, metres on the page as the worse eye sees
    /// it, beside the page's text height; below 0 it lies over the page.</summary>
    static float GloveGap(Guidebook book, bool left)
    {
        var cam = VRRig.Instance.HeadCamera;
        if (!GuidebookPage(book, pageCorners))
            return float.NaN;
        var arms = DrawnArms(Character.localCharacter);
        var edge = left ? pageCorners[0] : pageCorners[3];
        var across = (
            left ? pageCorners[0] - pageCorners[3] : pageCorners[3] - pageCorners[0]
        ).normalized;
        var up = pageCorners[1] - pageCorners[0];
        var plane = new Plane(pageCorners[0], pageCorners[1], pageCorners[2]);
        float least = float.PositiveInfinity;
        foreach (var which in new[] { Camera.StereoscopicEye.Left, Camera.StereoscopicEye.Right })
        {
            var eye = cam.GetStereoViewMatrix(which).inverse.MultiplyPoint(Vector3.zero);
            foreach (var corner in arms)
            {
                var ray = new Ray(eye, corner.U() - eye);
                if (!plane.Raycast(ray, out float at) || at < Vector3.Distance(eye, corner.U()))
                    continue;
                var on = ray.GetPoint(at) - edge;
                float v = Vector3.Dot(on, up) / up.sqrMagnitude;
                float gap = Vector3.Dot(on, across);
                // The other arm, on the page's far side.
                if (
                    v < PageBorder
                    || v > 1f - PageBorder
                    || gap < -0.5f * Vector3.Distance(pageCorners[0], pageCorners[3])
                )
                    continue;
                least = Mathf.Min(least, gap);
            }
        }
        return least;
    }

    /// <summary>A texture's pixels, read back at once: for a step's single look, never per frame.</summary>
    static Color32[] Pixels(RenderTexture from)
    {
        var was = RenderTexture.active;
        var read = new Texture2D(from.width, from.height, TextureFormat.RGBA32, false);
        RenderTexture.active = from;
        read.ReadPixels(new Rect(0f, 0f, from.width, from.height), 0, 0, false);
        RenderTexture.active = was;
        var pixels = read.GetPixels32();
        Destroy(read);
        return pixels;
    }

    static int PixelsChanged(Color32[] was, Color32[] now)
    {
        int changed = 0;
        for (int i = 0; i < was.Length; i++)
        {
            int off =
                Mathf.Abs(was[i].r - now[i].r)
                + Mathf.Abs(was[i].g - now[i].g)
                + Mathf.Abs(was[i].b - now[i].b);
            if (off > 24)
                changed++;
        }
        return changed;
    }

    /// <summary>The least <see cref="GloveGap"/> <see cref="GloveSweep"/> saw, metres.</summary>
    float gloveSwept;

    /// <summary>The eyes go to the open guidebook's page, and for 1.5 s the glove's gap to it is read at each frame's end,
    /// as rendered: the body turns after the head and takes the arm along. A frame read earlier pairs the new head with
    /// the last frame's page and shows a glove over it that nobody saw.</summary>
    IEnumerator GloveSweep(Guidebook book, bool left)
    {
        gloveSwept = float.PositiveInfinity;
        if (!GuidebookPage(book, pageCorners))
            yield break;
        LookAtPoint((pageCorners[0] + pageCorners[2]) * 0.5f, exact: true);
        var rendered = new WaitForEndOfFrame();
        for (float until = Now + 1.5f; Now < until; )
        {
            yield return rendered;
            gloveSwept = Mathf.Min(gloveSwept, GloveGap(book, left));
        }
    }

    /// <summary>How many of a page's samples the <paramref name="arms"/> (<see cref="DrawnArms"/>) hide from the worse
    /// eye.</summary>
    static int HiddenByArms(
        Camera cam,
        Vector3[] corners,
        System.Numerics.Vector3[] arms,
        out int samples
    )
    {
        int worst = 0;
        samples = 1;
        foreach (var which in new[] { Camera.StereoscopicEye.Left, Camera.StereoscopicEye.Right })
        {
            var view = cam.stereoEnabled ? cam.GetStereoViewMatrix(which) : cam.worldToCameraMatrix;
            int hidden = PageCover.MeshHides(
                view.inverse.MultiplyPoint(Vector3.zero).N(),
                corners[0].N(),
                corners[1].N(),
                corners[2].N(),
                corners[3].N(),
                arms,
                out samples
            );
            worst = Mathf.Max(worst, hidden);
        }
        return worst;
    }

    /// <summary>The head turned to the passport page's centre and settled, twice (the pose follows the eyes). Used
    /// before every judged passport page-view on both builds.</summary>
    IEnumerator LookAtPassport(Canvas canvas)
    {
        for (int i = 0; i < 2; i++)
        {
            LookAtPoint(CentreOf(canvas.transform));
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
        if (!GuidebookPage(book, pageCorners))
            return "Guidebook: the page was not measured" + note;
        var why = PageViewJudge(
            "Guidebook",
            left,
            pageCorners,
            book.bookTransform,
            masterAngle,
            masterVisible,
            where,
            out note,
            out _
        );
        // The share of the view follows the head; the solid angle is the page's own size to the eye.
        if (
            why == null
            && !float.IsNaN(masterAngle)
            && PageView(pageCorners, book.bookTransform, left, out _, out _, out float solid, out _)
            && solid < MasterGuidebookPageSolid
        )
            why =
                F(
                    $"Guidebook: the page is drawn smaller to the eye than master's {MasterGuidebookPageSolid:0.00} sr"
                ) + note;
        return why;
    }
}
