using System;
using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.UI.Passport;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>vr.598's natural-hold clauses (#221 round 8): each book held still at vr.599's natural hold, closed and
/// open, sits no nearer the eyes than master's in the same hand, and with every use reaching the game no read starts
/// and the player stays flesh. Round 7's left hold put the closed Book of Bones 0.007 m from the eyes, and in vr.599
/// (no use block) the left read started at rest and the player turned skeleton.</summary>
internal sealed partial class SelfTestRunner
{
    // Master 24b8542d's eye to nearest, world metres at rig x1.031, at vr.599's natural hold: vr.599's Measure (the
    // enabled non-particle renderers' world bounds, the nearest point to VRRig.Head), rig run 11-master-cover of
    // 2026-12-01 (.claude/runs/2026-11-29-grip-hands-check/11-master-cover).

    /// <summary>The rig scale (<c>VRRig.Scale</c>, world units per real metre) master's eye to nearest was read at: Auto
    /// before the scout's eye was measured (11-master-cover LogOutput.log:206, `rig x1.031`). The natural hold places the
    /// controller in real metres, so a full run's x0.911 (Auto 1.10 once 01c measures the scout) read 0.328 m world for
    /// the closed Book of Bones in the right hand against 0.376 alone at x1.031: the same 0.36 real m (#288). Judged in
    /// real metres, both sides divided by their rig scale.</summary>
    const float MasterRigScale = 1.031f;

    /// <summary>Master's closed Book of Bones in the right hand.</summary>
    const float MasterBookOfBonesNearestRightClosed = 0.390f;

    /// <summary>Master's open Book of Bones in the right hand.</summary>
    const float MasterBookOfBonesNearestRightOpen = 0.226f;

    /// <summary>Master's closed Book of Bones in the left hand.</summary>
    const float MasterBookOfBonesNearestLeftClosed = 0.354f;

    /// <summary>Master's open Book of Bones in the left hand.</summary>
    const float MasterBookOfBonesNearestLeftOpen = 0.246f;

    /// <summary>Master's closed Guidebook in the right hand.</summary>
    const float MasterGuidebookNearestRightClosed = 0.388f;

    /// <summary>Master's open Guidebook in the right hand.</summary>
    const float MasterGuidebookNearestRightOpen = 0.313f;

    /// <summary>Master's closed Guidebook in the left hand.</summary>
    const float MasterGuidebookNearestLeftClosed = 0.379f;

    /// <summary>Master's open Guidebook in the left hand.</summary>
    const float MasterGuidebookNearestLeftOpen = 0.325f;

    /// <summary>How much nearer the eyes than master's, in the same hand, an open Book of Bones at rest may sit,
    /// metres.</summary>
    const float BookNearestSlack = 0.03f;

    /// <summary>How much nearer the eyes than master's, in the same hand, a closed book at rest may sit, metres: the
    /// clause catches a book in the face (round 7: 0.007 m), not a centimetre of drift.</summary>
    const float BookNearestSlackClosed = 0.05f;

    /// <summary>The least distance from either eye to any sample of the open Guidebook's page at rest, real metres. Its
    /// bounds box can contain the eye (run 7 read 0.000) while the page itself stands off it, so the page is judged by
    /// its own samples (Core <see cref="PageCover.NearestSample"/>) and the bounds only noted.</summary>
    const float GuidebookPageEyeClear = 0.15f;

    /// <summary>How long the book rests in the natural hold with every use reaching the game, seconds, closed and
    /// open.</summary>
    const float BookRestSeconds = 3f;

    /// <summary>Master's eye to nearest for <paramref name="held"/> in that hand and state.</summary>
    static float MasterBookNearest(Item held, bool left, bool open) =>
        (held is Guidebook, left, open) switch
        {
            (false, false, false) => MasterBookOfBonesNearestRightClosed,
            (false, false, true) => MasterBookOfBonesNearestRightOpen,
            (false, true, false) => MasterBookOfBonesNearestLeftClosed,
            (false, true, true) => MasterBookOfBonesNearestLeftOpen,
            (true, false, false) => MasterGuidebookNearestRightClosed,
            (true, false, true) => MasterGuidebookNearestRightOpen,
            (true, true, false) => MasterGuidebookNearestLeftClosed,
            (true, true, true) => MasterGuidebookNearestLeftOpen,
        };

    /// <summary>vr.599's Measure: the eyes' distance to the nearest point of the held item's enabled non-particle
    /// renderers' world bounds, metres; NaN with none. Read where vr.599 reads it, in a coroutine resumed after
    /// Update, outside the headset render's shrink.</summary>
    static float EyeToNearest(Item held, VRRig rig)
    {
        bool any = false;
        var bounds = default(Bounds);
        foreach (var r in held.GetComponentsInChildren<Renderer>())
        {
            if (!r.enabled || r is ParticleSystemRenderer)
                continue;
            if (any)
                bounds.Encapsulate(r.bounds);
            else
                bounds = r.bounds;
            any = true;
        }
        var eye = rig.Head.position;
        return any ? Vector3.Distance(eye, bounds.ClosestPoint(eye)) : float.NaN;
    }

    /// <summary>
    /// The book held by the <paramref name="left"/> hand's edge, at vr.599's natural hold (<see cref="HoldNaturally"/>,
    /// entered with no glance left from the pickup, the free hand parked by <see cref="ParkFreeHand"/>), closed, then
    /// open (the Book of Bones by its clip, <c>Open(usingOnSkeleton: true)</c>; the Guidebook by its trigger), then
    /// closed again: closed, the eyes no nearer its bounds (<see cref="EyeToNearest"/>) than master's in the same hand
    /// less <see cref="BookNearestSlackClosed"/>; the open Book of Bones less <see cref="BookNearestSlack"/>; the open
    /// Guidebook's page centre at least <c>BookPose.OpenNearest</c> (less the usual 0.01 m) from the eyes and no page
    /// sample within <see cref="GuidebookPageEyeClear"/> of either eye (its bounds distance noted only). Through <see cref="BookRestSeconds"/> with the use block off no
    /// read starts (no <c>Item.StartUsePrimary</c>, <c>isUsingPrimary</c> and <c>castProgress</c> stay 0) and the player
    /// is no skeleton. The use block is back on after each window; a skeleton is put back to flesh.
    /// </summary>
    IEnumerator BookNaturalRest(Item held, bool left, List<string> failures, Action<string> note)
    {
        var rig = VRRig.Instance;
        string what = F($"{held.name} {(left ? "left" : "right")} at rest");
        if (glanceHeading is { } heading)
            VRInput.HeadRotation = Quaternion.LookRotation(heading, Vector3.up);
        EndGlance();
        yield return HoldNaturally(left);
        yield return ParkFreeHand(left);
        yield return Wait(0.6f);
        yield return BookRestState(held, rig, left, open: false, what, failures, note);

        var anim = BookAnim(held);
        bool opened;
        if (anim != null)
        {
            anim.Open(usingOnSkeleton: true);
            yield return Wait(2.2f);
            // Judged open only once the clip runs: the animator's Using flag (Action_BookOfBonesAnim.cs:42-46).
            opened = anim.anim != null && anim.anim.GetBool("Using");
        }
        else if (held is Guidebook book)
        {
            yield return BookGuidebookToggle(book, left, open: true);
            yield return Wait(1.5f);
            opened = HandBook.OpenGuidebook() != null;
        }
        else
            opened = false;
        if (!opened)
        {
            failures.Add(what + ": the book did not open at the natural hold");
            yield break;
        }
        yield return BookRestState(held, rig, left, open: true, what, failures, note);

        if (anim != null)
        {
            anim.Close();
            var info = HeldItemPoints.Info(held);
            float still = Now;
            for (float end = Now + 3f; Now < end && Now - still < 0.3f; )
            {
                yield return null;
                if (info != null && info.BookMoving)
                    still = Now;
            }
        }
        else if (held is Guidebook shut)
        {
            yield return BookGuidebookToggle(shut, left, open: false);
            yield return Wait(BookPose.CloseSeconds + 0.3f);
            if (HandBook.OpenGuidebook() != null)
                failures.Add(what + ": the second squeeze did not close the guidebook");
        }
    }

    /// <summary>One state of <see cref="BookNaturalRest"/>: the eye to nearest judged, then the rest window.</summary>
    static IEnumerator BookRestState(
        Item held,
        VRRig rig,
        bool left,
        bool open,
        string what,
        List<string> failures,
        Action<string> note
    )
    {
        string state = open ? "open" : "closed";
        // The open Guidebook as rendered: HandBook poses it in LateUpdate and before the render.
        bool page = open && held is Guidebook;
        if (page)
            yield return new WaitForEndOfFrame();
        float world = EyeToNearest(held, rig);
        // Real metres: the hold is placed in tracking space (#288).
        float nearest = world / rig.Scale;
        float master = MasterBookNearest(held, left, open) / MasterRigScale;
        float least = master - (open ? BookNearestSlack : BookNearestSlackClosed);
        string pageNote = "";
        string pageWhy = page ? GuidebookPageClear((Guidebook)held, rig, out pageNote) : null;
        var c = Character.localCharacter;
        bool wasSkeleton = c.data.isSkeleton;
        SelfTestInputPatch.BlockUse = false;
        int starts = SelfTestUseProbe.Starts;
        bool inUse = false,
            skeleton = false;
        float cast = 0f;
        for (float end = Now + BookRestSeconds; Now < end && held != null; )
        {
            yield return null;
            if (held == null)
                break;
            inUse |= held.isUsingPrimary;
            cast = Mathf.Max(cast, held.castProgress);
            skeleton |= !wasSkeleton && c.data.isSkeleton;
        }
        SelfTestInputPatch.BlockUse = true;
        int started = SelfTestUseProbe.Starts - starts;
        if (skeleton && c.data.isSkeleton)
            c.data.SetSkeleton(false);
        var line = F(
            $"; at rest {state}: eye to nearest {nearest:0.000} real m ({world:0.000} world at rig x{rig.Scale:0.000}; master's {master:0.000}, {(page ? "noted" : F($"least {least:0.000}"))}){pageNote}, over {BookRestSeconds:0.0} s with every use reaching the game {started} use(s) started, using {inUse}, cast {cast:0.00}, skeleton {skeleton}"
        );
        note(line);
        if (held == null)
        {
            failures.Add(what + ": the book left the hand" + line);
            yield break;
        }
        if (page)
        {
            if (pageWhy != null)
                failures.Add(F($"{what} {state}: {pageWhy}") + line);
        }
        else if (!(nearest >= least))
            failures.Add(F($"{what} {state}: the book sits nearer the eyes than master's") + line);
        if (started > 0 || inUse || cast > 0f || skeleton)
            failures.Add(F($"{what} {state}: a read started at rest") + line);
    }

    /// <summary>Why the open Guidebook's page is too near the eyes, or null: its centre nearer the head than
    /// <c>BookPose.OpenNearest</c> less <see cref="OpenNearestSlack"/> (option B's floor), or a page sample within
    /// <see cref="GuidebookPageEyeClear"/> of either eye (the head camera's stereo eyes, else the head for both).
    /// <paramref name="note"/> gives the numbers.</summary>
    static string GuidebookPageClear(Guidebook book, VRRig rig, out string note)
    {
        note = "; page not found";
        if (!GuidebookPage(book, pageCorners))
            return "the open page could not be read";
        var head = rig.Head.position;
        var eyeL = head;
        var eyeR = head;
        var cam = rig.HeadCamera;
        if (cam != null && cam.stereoEnabled)
        {
            eyeL = cam.GetStereoViewMatrix(Camera.StereoscopicEye.Left)
                .inverse.MultiplyPoint(Vector3.zero);
            eyeR = cam.GetStereoViewMatrix(Camera.StereoscopicEye.Right)
                .inverse.MultiplyPoint(Vector3.zero);
        }
        // Reading distances, so real metres (world over the rig scale, #288).
        float real = rig.Scale;
        float centre = Vector3.Distance(head, (pageCorners[0] + pageCorners[2]) * 0.5f) / real;
        float l =
            PageCover.NearestSample(
                eyeL.N(),
                pageCorners[0].N(),
                pageCorners[1].N(),
                pageCorners[2].N(),
                pageCorners[3].N()
            ) / real;
        float r =
            PageCover.NearestSample(
                eyeR.N(),
                pageCorners[0].N(),
                pageCorners[1].N(),
                pageCorners[2].N(),
                pageCorners[3].N()
            ) / real;
        note = F(
            $"; page centre {centre:0.000} real m from the eyes (least {BookPose.OpenNearest - OpenNearestSlack:0.000}), nearest page sample {l:0.000} real m from the left eye and {r:0.000} from the right (least {GuidebookPageEyeClear:0.00}), rig x{real:0.000}"
        );
        if (!(centre >= BookPose.OpenNearest - OpenNearestSlack))
            return "the page centre came nearer the eyes than BookPose.OpenNearest";
        return Mathf.Min(l, r) >= GuidebookPageEyeClear ? null : "a page sample lies near an eye";
    }

    /// <summary>The Guidebook in the <paramref name="left"/> hand opened or closed by its trigger, the use block lifted
    /// for the squeeze and put back after.</summary>
    IEnumerator BookGuidebookToggle(Guidebook book, bool left, bool open)
    {
        SelfTestInputPatch.BlockUse = false;
        yield return GripForUse(left);
        Script(left).TriggerTouch = true;
        Script(left).Trigger = 1f;
        yield return WaitFor(
            () => (HandBook.OpenGuidebook() != null) == open,
            GameTiming.Budget(GameTiming.UseSeconds(book), 1f)
        );
        Script(left).Trigger = 0f;
        // The squeeze's own use ends with the trigger, before any rest window reads the book.
        yield return WaitFor(() => book == null || !book.isUsingPrimary, 1f);
        Script(left).TriggerTouch = false;
        SelfTestInputPatch.BlockUse = true;
    }
}
