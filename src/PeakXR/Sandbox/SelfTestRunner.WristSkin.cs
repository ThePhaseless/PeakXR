using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Locomotion;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// <c>vr.503-wrist-skin</c>: the wrist as drawn in the poses a player's hands rest in. The scout has no twist bones,
/// so a roll between the forearm and the hand wrings the glove's cuff like a sweet wrapper. Each pose logs how the
/// hand's twist is split between forearm and wrist, judges what is left on the wrist and what the elbow is drawn with
/// (#388), and takes a first-person shot aimed at each wrist and elbow; the arms on the game's own animation come
/// first, as the reference picture. Last, the player is drawn as a friend sees them, from outside.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Most twist a drawn wrist may carry in a pose hands rest in, degrees: the scout's glove cuff is skinned
    /// to the wrist joint alone, and from about 60 it folds into a fin and a waist (the pictures of #207; the game's
    /// own idle arm carries 5).</summary>
    const float MaxRestWristTwist = 30f;

    /// <summary>The poses read: hands resting at the sides and in front, and the quarter turns each way.</summary>
    static readonly string[] WristSkinPoses =
    {
        "sides",
        "hips",
        "front",
        "forward",
        "roll+90",
        "roll-90",
        "pitch-down",
        ArmsOut,
    };

    /// <summary>Arms out to the sides: judged on the elbow alone. Its wrist carries 51-55 degrees (#388).</summary>
    const string ArmsOut = "out-side";

    /// <summary>The poses the friend's copy is read in: those whose elbow rolls furthest.</summary>
    static readonly string[] FriendSkinPoses = { ArmsOut, "pitch-down", "roll-90", "sides" };

    IEnumerator WristSkinStep()
    {
        const string id = "vr.503-wrist-skin";
        var c = Character.localCharacter;
        var driver = c != null ? AvatarPoseDriver.Of(c) : null;
        if (!VRSession.Active || driver == null || c.refs.ragdoll == null)
        {
            stepSkip = "flat play, or no pose driver or ragdoll";
            yield break;
        }
        var fails = new List<string>();
        var notes = new List<string>();
        yield return WaitFor(() => driver.ArmWeight >= 1f, ArmTrackedWait);
        HeadFrame(out var eye, out var forward, out var right);
        bool gestures = Emotes.EmotesFeature.Gestures.Value;
        Emotes.EmotesFeature.Gestures.Value = false;
        var walk = LocomotionInput.StanceWalkForTrace;
        float savedWalkDelay = walk.Delay;
        walk.Delay = float.PositiveInfinity;
        var endOfFrame = new WaitForEndOfFrame();
        try
        {
            // The game's own arms first: the hands off the controllers, on the idle animation.
            var sides = ArmPoseCatalog.Sides;
            yield return ArmSweepTo(c, driver, eye, forward, right, sides, sides, 0f, 0f);
            driver.ArmsSuspended = true;
            yield return Wait(1f);
            yield return endOfFrame;
            for (int i = 0; i < 2; i++)
                LogWristSkin(id, "game-arms", c, driver, i == 0, false, fails);
            yield return WristShots("game-arms", c);
            driver.ArmsSuspended = false;
            yield return WaitFor(() => driver.ArmWeight >= 1f, ArmTrackedWait);
            foreach (string poseName in WristSkinPoses)
            {
                var pose = ArmPoseNamed(poseName);
                yield return ArmSweepTo(c, driver, eye, forward, right, pose, pose, 0f, 0f);
                yield return Wait(ArmPoseSettle);
                yield return endOfFrame;
                for (int i = 0; i < 2; i++)
                    LogWristSkin(id, poseName, c, driver, i == 0, true, fails);
                yield return WristShots(poseName, c);
            }
            driver.DrawnAsFriend = true;
            foreach (string poseName in FriendSkinPoses)
            {
                var pose = ArmPoseNamed(poseName);
                yield return ArmSweepTo(c, driver, eye, forward, right, pose, pose, 0f, 0f);
                yield return Wait(ArmPoseSettle);
                yield return endOfFrame;
                for (int i = 0; i < 2; i++)
                    JudgeFriendElbow(id, "friend-" + poseName, c, driver, i == 0, fails);
                yield return Witness("friend-" + poseName);
            }
            driver.DrawnAsFriend = false;
            yield return ArmSweepTo(c, driver, eye, forward, right, sides, sides, 0f, 0f);
        }
        finally
        {
            driver.DrawnAsFriend = false;
            driver.ArmsSuspended = false;
            Emotes.EmotesFeature.Gestures.Value = gestures;
            walk.Delay = savedWalkDelay;
        }
        notes.Add(
            "every pose a [selftest] wrist-skin line a hand and first-person shots aimed at each wrist and elbow"
        );
        Conclude(fails, notes);
    }

    /// <summary>A first-person shot aimed at each drawn wrist.</summary>
    IEnumerator WristShots(string name, Character c)
    {
        for (int i = 0; i < 2; i++)
        {
            if (!DrawnArm(c, i == 0, out _, out var fore, out var hand))
                continue;
            yield return ShotAt(
                name + (i == 0 ? "-wrist-L" : "-wrist-R"),
                DrawnHands.DrawnBone(hand.transform).position
            );
            yield return ShotAt(
                name + (i == 0 ? "-elbow-L" : "-elbow-R"),
                DrawnHands.DrawnBone(fore.transform).position
            );
        }
    }

    /// <summary>Logs one arm's twist, split and joint angles as drawn, and with <paramref name="judge"/> holds the
    /// wrist's twist to <see cref="MaxRestWristTwist"/> and the elbow's to
    /// <see cref="ArmPoseJudge.ElbowTwistLimit"/>.</summary>
    static void LogWristSkin(
        string id,
        string pose,
        Character c,
        AvatarPoseDriver driver,
        bool left,
        bool judge,
        List<string> fails
    )
    {
        string key = pose + (left ? ".L" : ".R");
        if (!DrawnArm(c, left, out var upper, out var fore, out var hand))
        {
            fails.Add(key + ": no arm bodyparts");
            return;
        }
        var up = DrawnHands.DrawnBone(upper.transform);
        var mid = DrawnHands.DrawnBone(fore.transform);
        var tip = DrawnHands.DrawnBone(hand.transform);
        driver.JointAngles(left, false, mid, tip, out float wristTwist, out float wristBend);
        driver.JointAngles(left, true, up, mid, out float elbowTwist, out float elbowBend);
        var state = driver.TwistOf(left);
        Plugin.Log.LogInfo(
            F(
                $"[selftest] wrist-skin {id} {key} suspended {driver.ArmsSuspended} hand twist {state.Total * Mathf.Rad2Deg:0} deg off the forearm's animated roll, forearm takes {state.Forearm * Mathf.Rad2Deg:0}; drawn wrist twist {wristTwist:0} bend {wristBend:0}, elbow twist {elbowTwist:0} bend {elbowBend:0} deg; drawn arm x{up.localScale.y / upper.transform.lossyScale.y:0.00}, hand x{DrawnHands.Factor:0.00}"
            )
        );
        if (!judge)
            return;
        if (up == upper.transform)
            fails.Add(key + ": the arms are not drawn by their proxies");
        JudgeElbowSkin(id, key, elbowTwist, elbowBend, fails);
        if (pose != ArmsOut)
            ArmClause(
                id,
                key + ".wrist-twist",
                Mathf.Abs(wristTwist) <= MaxRestWristTwist,
                F(
                    $"{wristTwist:0} deg (the forearm takes {state.Forearm * Mathf.Rad2Deg:0} of {state.Total * Mathf.Rad2Deg:0})"
                ),
                F($"{MaxRestWristTwist:0} deg"),
                fails
            );
    }

    static void JudgeElbowSkin(
        string id,
        string key,
        float twist,
        float bend,
        List<string> fails
    ) =>
        ArmClause(
            id,
            key + ".elbow-twist",
            Mathf.Abs(twist) <= ArmPoseJudge.ElbowTwistLimit(bend),
            F($"{twist:0} deg at a bend of {bend:0}"),
            F($"{ArmPoseJudge.ElbowTwistLimit(bend):0} deg"),
            fails
        );

    /// <summary>The elbow a friend's client draws: its rolled upper arm against the ragdoll's own forearm.</summary>
    static void JudgeFriendElbow(
        string id,
        string pose,
        Character c,
        AvatarPoseDriver driver,
        bool left,
        List<string> fails
    )
    {
        string key = pose + (left ? ".L" : ".R");
        var upper = driver.FriendUpper(left);
        if (
            upper == null
            || !DrawnArm(c, left, out _, out var fore, out _)
            || System.Array.IndexOf(c.refs.customization.refs.mainRenderer.bones, upper) < 0
            || !driver.JointAngles(
                left,
                true,
                upper,
                fore.transform,
                out float twist,
                out float bend
            )
        )
        {
            fails.Add(key + ": the body mesh draws no rolled upper arm");
            return;
        }
        JudgeElbowSkin(id, key, twist, bend, fails);
    }
}
