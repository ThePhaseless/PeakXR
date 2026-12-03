using System.Collections;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Interact.Physical;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// vr.626 (#187): the self-use rest point (<see cref="HeldGestures.RestPoint"/>, HeldGestures.cs:131-137) is measured
/// from the neck the player set in <c>Avatar.NeckBack</c>/<c>Avatar.NeckDrop</c>, not from a fixed one. The Core test
/// covers the math; this proves the setting reaches the consumer in the game.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>How far the step moves each neck setting, metres: far over the 1 mm the check allows.</summary>
    const float NeckStep = 0.04f;

    /// <summary>vr.626: raises (or, near the top of its range, lowers) both neck settings and checks that
    /// <see cref="HeadNeck.Offset"/> follows and the rest point moves by exactly the head-rotated change.</summary>
    IEnumerator SetNeckStep()
    {
        if (
            !Plugin.Settings.TryGetEntry<float>("Avatar", "NeckBack", out var back)
            || !Plugin.Settings.TryGetEntry<float>("Avatar", "NeckDrop", out var drop)
        )
        {
            stepSkip = "no Avatar.NeckBack or Avatar.NeckDrop setting";
            yield break;
        }
        float wasBack = back.Value;
        float wasDrop = drop.Value;
        OnRestore(() =>
        {
            back.Value = wasBack;
            drop.Value = wasDrop;
        });
        bool hand = !VRInput.LeftHanded;
        HeadFrame(out var head, out var forward, out _);
        yield return MoveTrack(hand, head + forward * 0.35f + Vector3.down * 0.3f, 0.3f);
        yield return Wait(0.2f);

        // One frame from here: SettingChanged applies the neck at once (LocalAvatar.BindNeck), so both rest points read
        // the same head and hand and only the neck differs.
        var off0 = HeadNeck.Offset;
        var rest0 = HeldGestures.RestPoint(hand);
        back.Value = wasBack + (wasBack <= 0.1f ? NeckStep : -NeckStep);
        drop.Value = wasDrop + (wasDrop <= 0.125f ? NeckStep : -NeckStep);
        var off1 = HeadNeck.Offset;
        var moved = HeldGestures.RestPoint(hand) - rest0;
        var want = -UnityQuat.Rotate(VRInput.HeadRotation.N(), off1 - off0);
        string note = F(
            $"neck {off0:0.000} -> {off1:0.000} (NeckBack {wasBack:0.000} -> {back.Value:0.000}, NeckDrop {wasDrop:0.000} -> {drop.Value:0.000}); rest point moved {moved:0.0000}, want {want:0.0000} ({moved.Length():0.000} m)"
        );
        var set = new System.Numerics.Vector3(0f, -drop.Value, -back.Value);
        if ((off1 - set).Length() > 1e-5f)
            Fail("the setting did not reach the shared neck (HeadNeck.Offset): " + note);
        else if ((off1 - off0).Length() < 0.01f)
            Fail("the neck settings did not move: " + note);
        else if ((moved - want).Length() > 1e-3f)
            Fail("the self-use rest point ignores Avatar.NeckBack/NeckDrop (#187): " + note);
        else
        {
            yield return null;
            if (HeadNeck.Offset != off1)
                Fail(F($"the set neck did not hold a frame: {HeadNeck.Offset:0.000}: ") + note);
            else
                Note(note);
        }
    }
}
