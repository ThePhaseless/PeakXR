using System;
using System.Collections;
using PeakXR.Core;
using PeakXR.UI.Passport;
using PeakXR.VR;
using Photon.Pun;
using UnityEngine;

namespace PeakXR.Sandbox;

internal sealed partial class SelfTestRunner
{
    /// <summary>Most the page centre may sit off the head's level forward at <see cref="NearPose"/>, degrees: the
    /// natural hold's turn (#394; Core <c>Edge_AHandPulledInClose_TurnsThePageNoFurtherAsideThanTheNaturalHold</c>).</summary>
    const float NearPoseMaxTurn = 55f;

    /// <summary>The share of the page the drawn arms must leave uncovered at <see cref="NearPose"/> (#394).</summary>
    const float NearPoseVisible = 0.9f;

    /// <summary>
    /// #394, in vr.587 (<paramref name="passport"/> false) and vr.70: the head level and facing forward (no glance),
    /// the <paramref name="left"/> book hand's controller 0.18 m before the eyes and 0.12 m below them, under the
    /// chin. Read at <see cref="GuidebookFrames"/> frame ends: the hand too near the eyes for the edge
    /// (<see cref="EdgeHoldMoved"/>) on most of them, or the pose was never reached and the clause fails; the page
    /// centre's level angle off the head's level forward, as a median, at most <see cref="NearPoseMaxTurn"/>; then the
    /// page as the left eye sees it (<see cref="PageViewJudge"/>) at least <see cref="NearPoseVisible"/> uncovered.
    /// Logs <c>[selftest] near-pose &lt;item&gt;</c> with the turn. Red when the edge hold's wrist term swings the page
    /// aside for a hand held in close (PassportBook's <c>ahead</c> without its smallest-page floor, before 561be8d1).
    /// The hand goes back where it was after.
    /// </summary>
    IEnumerator NearPose(
        bool left,
        bool passport,
        string item,
        Func<Vector3[], bool> page,
        Transform own
    )
    {
        var rig = VRRig.Instance;
        var heldAt = Script(left).Position;
        EndGlance();
        yield return Wait(0.3f);
        HeadFrame(out var head, out var forward, out _);
        yield return MoveTrack(left, head + forward * 0.18f + Vector3.down * 0.12f, 0.3f);
        yield return Wait(0.6f);
        var corners = new Vector3[4];
        var turns = new float[GuidebookFrames];
        var endOfFrame = new WaitForEndOfFrame();
        int n = 0,
            near = 0;
        while (n < GuidebookFrames)
        {
            yield return endOfFrame;
            if (!page(corners))
                break;
            if (EdgeHoldMoved(rig, left, passport) is not (null or "no pose"))
                near++;
            var to = (corners[0] + corners[2]) * 0.5f - rig.Head.position;
            turns[n++] = Vector3.Angle(Flat(rig.Head.forward), Flat(to));
        }
        float turn = n > 0 ? ReadableText.Median(turns, n) : float.NaN;
        string why = null,
            view = "";
        if (n > 0 && page(corners))
            why = PageViewJudge(
                item,
                left,
                corners,
                own,
                float.NaN,
                NearPoseVisible,
                "the near pose under the chin, head level",
                out view,
                out _
            );
        var note = F(
            $"; near pose (hand 0.18 m before the eyes, under the chin, head level): the hand too near the eyes for the edge on {near} of {n} frames, page centre {turn:0.0} deg off the head's forward (median, at most {NearPoseMaxTurn:0}){view}"
        );
        Plugin.Log.LogInfo($"[selftest] near-pose {item}{note}");
        if (n == 0)
            Fail(item + ": the page was not measured at the near pose" + note);
        else if (near * 2 <= n)
            Fail(item + ": the near pose never reached the too-near-for-the-edge case" + note);
        else if (!(turn <= NearPoseMaxTurn))
            Fail(item + ": the page swung aside for the hand held in close (#394)" + note);
        else if (why != null)
            Fail(why);
        else
            stepExtras.Add(note.TrimStart(';', ' '));
        yield return MoveTrack(left, heldAt, 0.3f);
    }

    /// <summary>
    /// #396, at the end of vr.587: the Guidebook opened again by its trigger, its page parts counted
    /// (<c>HandBook.PageDepthMaterialCount</c>, <c>PageInstanceCount</c>; none is a setup miss), then destroyed while
    /// open and still the held item, as a scene teardown or another client's destroy leaves it: within 3 frames both
    /// counts are 0 (<c>HandBook.DrawAsPage</c> reached its cleanup for the dead book). Red when DrawAsPage compares the
    /// book with Unity's <c>==</c>, which calls the dead book null and skips the cleanup (before 1c817596).
    /// </summary>
    IEnumerator DestroyOpenGuidebook(Guidebook guidebook, bool left)
    {
        Script(left).Trigger = 1f;
        yield return WaitFor(
            () => HandBook.OpenGuidebook() != null,
            GameTiming.Budget(GameTiming.UseSeconds(guidebook), 1f)
        );
        Script(left).Trigger = 0f;
        yield return Frames(2);
        int depth = HandBook.PageDepthMaterialCount,
            instances = HandBook.PageInstanceCount;
        if (HandBook.OpenGuidebook() == null || depth + instances == 0)
        {
            Fail(
                F(
                    $"setup: the guidebook opened again {HandBook.OpenGuidebook() != null}, page depth materials {depth}, material instances {instances}: no page parts to free"
                )
            );
            yield break;
        }
        PhotonNetwork.Destroy(guidebook.gameObject);
        yield return Frames(3);
        int depthAfter = HandBook.PageDepthMaterialCount,
            instancesAfter = HandBook.PageInstanceCount;
        var note = F(
            $"destroyed open: page depth materials {depth} -> {depthAfter}, material instances {instances} -> {instancesAfter}"
        );
        // The hand and slot still name the dead book: let go of it (CharacterItems.UnAttachEquippedItem ends so, :718-722,
        // without touching the dead transform) and empty the slot, as the game does before it destroys a held item
        // (Backpack.cs:134).
        var c = Character.localCharacter;
        if (c != null)
        {
            c.data.currentItem = null;
            c.player.EmptySlot(c.refs.items.currentSelectedSlot);
        }
        if (depthAfter + instancesAfter > 0)
            Fail("the destroyed open guidebook's page materials were not freed (#396): " + note);
        else
            stepExtras.Add(note);
    }
}
