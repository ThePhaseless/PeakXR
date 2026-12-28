using System.Collections;
using PeakXR.Avatar;
using PeakXR.VR;
using Vector3 = UnityEngine.Vector3;

namespace PeakXR.Sandbox;

/// <summary>vr.14d / vr.580b: pictures of the second-grip cue for a before/after comparison (#252).</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Seconds each picture pose holds still: a headset screenshot through the stream takes 3-12 s.</summary>
    const float GripShotHold = 12f;

    /// <summary>
    /// The ChainShooter in the right hand, the free left hand 0.20 m from its second-grip line's middle on the side it rests on,
    /// the eyes on the grip, with the player's own hint settings: first in the natural hold (ground behind), then
    /// held up before the face (sky behind). Each pose logs <c>vr.14d shot &lt;where&gt; &lt;pose&gt;</c> and holds
    /// <see cref="GripShotHold"/> s, then takes its own eye shot. It judges nothing: it uses only what every build
    /// has, so the same step runs on a build before the change. A launcher, because only an item that is aimed or needs
    /// both hands asks for the second one.
    /// </summary>
    IEnumerator GripRingShotsStep(string id, string where)
    {
        if (filter == null || !filter.Matches(id))
        {
            stepSkip =
                $"runs only when chosen by name ({SelfTestFeature.OnlyFlag} ...,{id}): pictures for a comparison, it judges nothing";
            yield break;
        }
        var launcher = FindItem(SandboxActions.Items, "ChainShooter");
        if (launcher == null)
        {
            stepSkip = "no ChainShooter item";
            yield break;
        }
        yield return GiveAndHold(launcher);
        if (!stepOk)
            yield break;
        LocalHold.ItemInLeftHand = false;
        LocalHold.TwoHand = false;
        yield return Wait(0.8f);
        var info = new ItemHoldInfo();
        var held = HeldItem();
        if (held == null || !info.Bind(held) || !info.SecondLineWorld(false, out _, out _))
        {
            Fail("the ChainShooter has no second-grip line");
            yield break;
        }
        var rig = VRRig.Instance;
        var rest = Script(true).Position;
        yield return GripTo(true, 0f, 0.05f);
        yield return GripTo(false, 1f, 0.1f);
        Vector3 Grip()
        {
            info.SecondLineWorld(false, out var a, out var b);
            return (a + b) * 0.5f;
        }
        Vector3 Near()
        {
            var g = Grip();
            var dir = rig.Origin.TransformPoint(rest) - g;
            return g + (dir.sqrMagnitude > 1e-6f ? dir.normalized : -rig.Head.right) * 0.2f;
        }
        string note = "";
        IEnumerator Pose(string pose)
        {
            LookAtPoint(Grip());
            yield return MoveTo(true, Near, 0.4f);
            yield return Wait(0.8f);
            Plugin.Log.LogInfo($"[selftest] vr.14d shot {where} {pose}");
            yield return Wait(GripShotHold);
            note += F(
                $"{pose}: hand {Vector3.Distance(rig.Hand(true).position, Grip()):0.00} m from the grip line's middle; "
            );
            yield return ShotAt($"vr-14d-{where}-{pose}", Grip());
        }
        yield return HoldNaturally(false);
        yield return Pose("ground");
        // Up before the face, so the eyes look up at it against the sky.
        HeadFrame(out var eyes, out var forward, out _);
        yield return MoveTrack(false, eyes + forward * 0.35f + Vector3.up * 0.35f, 0.5f);
        yield return Pose("sky");
        yield return MoveTrack(true, rest, 0.3f);
        yield return ReleaseHeld();
        stepNote = note;
    }
}
