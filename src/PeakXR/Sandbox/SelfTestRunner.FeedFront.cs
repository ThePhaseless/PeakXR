using System.Collections;
using System.Collections.Generic;
using PeakXR.Core;
using PeakXR.Social;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// vr.618 (#119): food feeds a friend only from their front half, judged on the level along their own look
/// (<c>lookDirection_Flat</c>, which every client recomputes from the synced <c>lookValues</c>, decomp
/// Character.cs:1387-1393). Offline there is no friend, so the local character stands in: three points around its
/// head go through <see cref="SocialHands.OffFront"/>, and its published look must follow the HMD yaw, which PeakXR
/// writes into <c>lookValues</c> (LookPatches). The chest spot (<see cref="SocialHands.Spot"/>, #415) lies on its shirt; the
/// mouth's is judged on the dummy (<c>dummy.feed</c>), since the local face is hidden.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Degrees the published level look may sit off the HMD's level forward.</summary>
    const float FeedFrontLookSlack = 20f;

    IEnumerator FeedFrontStep()
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        if (c == null || rig == null || rig.Head == null)
        {
            SetupSkip(
                c == null ? "no local character"
                : rig == null ? "no rig"
                : "no tracked head"
            );
            yield break;
        }
        yield return Wait(0.2f);

        // The head as SocialHands judges it: the ragdoll's Head part, else the character centre.
        var h =
            c.refs.ragdoll != null
            && c.refs.ragdoll.partDict.TryGetValue(BodypartType.Head, out var head)
                ? head.transform.position
                : c.Center;
        var f = c.data.lookDirection_Flat;
        var right = Vector3.Cross(Vector3.up, f).normalized;
        float ahead = SocialHands.OffFront(c, h + f * 0.25f - Vector3.up * 0.05f);
        float behind = SocialHands.OffFront(c, h - f * 0.25f);
        float cheek = SocialHands.OffFront(c, h + (f + right).normalized * 0.25f);
        float yawGap = Vector3.Angle(Flat(rig.Head.forward), Flat(f));
        float chestAhead =
            c.refs.ragdoll != null
            && c.refs.ragdoll.partDict.TryGetValue(BodypartType.Torso, out var torso)
                ? Vector3.Dot(
                    SocialHands.Spot(c, chest: true) - torso.transform.position,
                    torso.transform.forward
                )
                : 0f;
        stepNote = F(
            $"ahead {ahead:0} deg, behind {behind:0}, cheek {cheek:0}; look {yawGap:0} deg off the HMD yaw; the chest spot {chestAhead:0.00} m before the torso bone"
        );

        var fails = new List<string>();
        if (ahead > FeedZone.FeederDegrees)
            fails.Add(F($"ahead of the face reads {ahead:0} deg off front"));
        if (!FeedZone.FeederBehind(behind))
            fails.Add(F($"behind the head reads {behind:0} deg, not behind them"));
        if (cheek > FeedZone.FeederDegrees)
            fails.Add(F($"the cheek diagonal reads {cheek:0} deg off front"));
        if (yawGap > FeedFrontLookSlack)
            fails.Add(F($"the published look is {yawGap:0} deg off the HMD yaw"));
        if (chestAhead is < 0.2f or > 0.32f)
            fails.Add(F($"the chest spot is {chestAhead:0.00} m before the torso bone"));
        if (fails.Count > 0)
            Fail(string.Join("; ", fails));
    }
}
