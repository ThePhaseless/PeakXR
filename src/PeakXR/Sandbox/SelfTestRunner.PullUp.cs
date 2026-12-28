using System;
using System.Collections;
using System.Text;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.Rig;
using PeakXR.VR;
using Photon.Pun;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// dummy.vr.451b to 451f: a climber on a real rock wall is pulled up until they stand on the ledge (#451), the friend by
/// A's reach and A by the friend's. The friend is a player who keeps the climb button held
/// (<see cref="DummyFriend.HoldsClimb"/>). vr.420's stage is a thin aircraft wing, where a pull ends in a fall whatever the
/// reach does.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>The drop under the wall's lip (m): the friend hangs half way, 1.5 m or more under the lip, and never
    /// past the game's 4 m reach.</summary>
    const float PullDropMin = 3f;

    const float PullDropMax = 4.5f;

    /// <summary>How far (m) from the spawn a wall is looked for: some beach spawns lie over 60 m from the rocks.</summary>
    const float PullRadius = 120f;

    /// <summary>Longest a pull may take to put the friend on the ledge (s).</summary>
    const float PullTopSeconds = 8f;

    /// <summary>The friend stands on the ledge this long before it counts (s).</summary>
    const float PullStands = 1.5f;

    /// <summary>No overhang (deg from up): lifted along one of 109 degrees, A swung in under the lip and slid off
    /// sideways.</summary>
    const float PullOverhang = 100f;

    /// <summary>A shoulder flatter than <see cref="MinWallAngle"/> under the lip will do: there the friend's pull takes A
    /// off the wall farthest out (#451). The friend slips on one in some runs with the game's button too.</summary>
    bool roundLip;

    /// <summary>Only a shelf within 18 degrees of level and 0.2 m of the lip's height will do. On a tilted basalt top the
    /// friend came up and slid along it or off it (2 of 3 runs, 2026-12-27).</summary>
    bool levelShelf;

    SlipperyJellyfish[] pullJellies = Array.Empty<SlipperyJellyfish>();

    /// <summary>Rock, not the plane wreck: a climbable face from the hanging friend up to just under the lip, and a level
    /// shelf behind it that two can stand on. On a narrow rock the friend ran off the far side and A slid off the lip.</summary>
    bool PullWall(Vector3 lip, Vector3 dir, Vector3 hang)
    {
        if (
            Terrain(lip + Vector3.up, Vector3.down, 2f, out var g)
            && (
                g.collider.name.Contains("Half", StringComparison.Ordinal)
                || g.collider.name.Contains("Wing", StringComparison.Ordinal)
            )
        )
            return false;
        // A jellyfish throws the local player up to 8 m into the air (SlipperyJellyfish.Trigger, SlipperyJellyfish.cs:35-46).
        foreach (var jelly in pullJellies)
            if (jelly != null && Vector3.Distance(jelly.transform.position, lip) < 3f)
                return false;
        var across = Vector3.Cross(Vector3.up, dir);
        // For A as wide as both hands: one line up the middle missed a 109 degree facet beside it.
        float half = roundLip ? 0.3f : 0f;
        for (float side = -half; side <= half + 0.05f; side += 0.3f)
        for (float y = hang.y; y < lip.y - 0.3f; y += 0.25f)
        {
            var from = new Vector3(lip.x, y, lip.z) + across * side + dir * 1.6f;
            if (
                !Terrain(from, -dir, 2.4f, out var face)
                || !ClimbRules.GrabAngleOk(Vector3.Angle(face.normal, Vector3.up))
                || (!roundLip && Vector3.Angle(face.normal, Vector3.up) < MinWallAngle)
                || Vector3.Angle(face.normal, Vector3.up) > PullOverhang
            )
                return false;
        }
        for (float back = 0f; back <= 1.2f; back += 0.6f)
        for (float side = -0.5f; side <= 0.5f; side += 0.5f)
        {
            if (
                !Terrain(
                    lip - dir * back + across * side + Vector3.up,
                    Vector3.down,
                    2f,
                    out var top
                )
                || top.normal.y < (levelShelf ? 0.95f : 0.85f)
                || Mathf.Abs(top.point.y - lip.y) > (levelShelf ? 0.2f : 0.4f)
            )
                return false;
        }
        return true;
    }

    /// <summary>Up: standing on top of the rock, off the wall, at most a sloping shoulder lower than the lip (two runs stood
    /// for 6 s on one 0.5 m down). Nobody hangs less than 1.5 m under it. The ground flag drops for single steps on a
    /// still stand (<see cref="GripIntent.OnFeet"/>).</summary>
    bool OnLedgeTop(Character who) =>
        GripIntent.OnFeet(who.data.isGrounded, who.data.sinceGrounded)
        && !who.data.isClimbing
        && who.data.groundPos.y > ledgeStand.y - 0.8f
        && who.Center.y > ledgeStand.y + 0.2f;

    (Vector3 Stand, Vector3 Outward, Vector3 Hang, string Ground)? pullShelf;

    /// <summary>The wall the pull steps use, with <see cref="ledgeFound"/> as <see cref="FindLedge"/> leaves it.</summary>
    IEnumerator FindPullWall(Character c, Vector3? avoid = null)
    {
        // The shelf an earlier pull step stood on: few on the beach will do, and the 1 m grid moves with A.
        if (pullShelf is { } kept && avoid == null)
        {
            (ledgeStand, ledgeOutward, ledgeHang, ledgeGround) = kept;
            ledgeFound = true;
            filmSpot = PullFilmSpot;
            yield break;
        }
        pullJellies = FindObjectsByType<SlipperyJellyfish>(FindObjectsSortMode.None);
        // A level shelf first; not every beach has one.
        foreach (bool level in new[] { true, false })
        {
            levelShelf = level;
            yield return FindLedge(
                c,
                PullDropMin,
                PullDropMax,
                radius: PullRadius,
                avoid: avoid,
                also: PullWall
            );
            if (ledgeFound)
                break;
        }
        if (ledgeFound)
            filmSpot = PullFilmSpot;
    }

    /// <summary>The step film's own spot: level with the lip, off to the side of it and out over the drop, so both
    /// climbers, the hand and the whole wall stay in the picture. The side with a clear line to both.</summary>
    (Vector3 At, Vector3 Aim) PullFilmSpot()
    {
        var aim = ledgeStand + ledgeOutward * 0.3f - Vector3.up * 0.4f;
        var across = Vector3.Cross(Vector3.up, ledgeOutward);
        Vector3 Spot(float side) =>
            aim + across * (4f * side) + ledgeOutward * 2.4f + Vector3.up * 0.9f;
        foreach (float side in new[] { 1f, -1f })
        {
            var at = Spot(side);
            if (
                Seen(at, ledgeHang + ledgeOutward * 0.2f)
                && Seen(at, ledgeStand + Vector3.up)
                && !Physics.CheckSphere(at, 0.3f, HelperFunctions.terrainMapMask)
            )
                return (at, aim);
        }
        return (Spot(1f), aim);

        static bool Seen(Vector3 from, Vector3 to) =>
            !Terrain(from, (to - from).normalized, Vector3.Distance(from, to), out _);
    }

    /// <summary>A at the wall's lip and the friend hanging below, holding climb.</summary>
    IEnumerator PullStage(Character c)
    {
        yield return FreeHands();
        if (!stepOk)
            yield break;
        yield return ReachOutPark();
        warpHome ??= c.Center;
        Vector3? slid = null;
        // Where A slides off the first shelf, the next one.
        for (int go = 0; go < 2; go++)
        {
            stepSkip = null;
            yield return FindPullWall(c, slid);
            slid = ledgeStand;
            yield return LedgeSpot(c, PullDropMin, PullDropMax, radius: PullRadius, search: false);
            if (!stepOk)
                yield break;
            if (stepSkip == null || !ledgeFound)
                break;
        }
        if (stepSkip != null)
            yield break;
        pullShelf = (ledgeStand, ledgeOutward, ledgeHang, ledgeGround);
        yield return PullHang();
        if (!stepOk)
            yield break;
        DummyFriend.HoldsClimb = true;
        var host = Host();
        StartCoroutine(
            EveryFrame(() => DummyFriend.HoldsClimb && host != null, () => FriendPushes(host))
        );
        yield return WaitFor(() => !host.warping, 3f);
        yield return Wait(0.5f);
        if (!host.data.isClimbing || !CharacterGrabbing.TargetCanBeHelped(host, c))
            SetupFailed("the friend does not hang below: " + LedgeHostState(c, host));
    }

    /// <summary>The friend pushes the stick at the wall while off it, as a player does who comes up over a lip, and stops
    /// once they stand past the edge (or came too far in). Never on the wall: there the stick climbs it with nobody's
    /// help.</summary>
    void FriendPushes(Character host)
    {
        float past = PastLip(host);
        bool there = (past < PullPast && OnLedgeTop(host)) || past < PullTooFar;
        host.input.movementInput = host.data.isClimbing || there ? Vector2.zero : Vector2.up;
    }

    /// <summary>Behind the lip by this much (m) the friend stops whatever their feet do: the shelf is 1.2 m deep.</summary>
    const float PullTooFar = -0.9f;

    /// <summary>How far (m, level) out over the drop a body is; negative behind the lip.</summary>
    float PastLip(Character who) => Vector3.Dot(who.Center - ledgeStand, ledgeOutward);

    /// <summary>Whoever comes up walks on until this far out.</summary>
    const float PullPast = -0.1f;

    /// <summary>The friend onto the face at <see cref="ledgeHang"/>, climbing and facing it.</summary>
    IEnumerator PullHang()
    {
        var host = Host();
        for (int go = 0; go < 2 && !host.data.isClimbing; go++)
        {
            yield return HostTo(ledgeHang, optional: false, near: SelfTestChecks.WarpIgnoredWithin);
            yield return WaitFor(() => Vector3.Distance(host.Center, ledgeHang) < 0.25f, 2f);
            host.data.lookValues = new Vector2(
                Mathf.Atan2(-ledgeOutward.x, -ledgeOutward.z) * Mathf.Rad2Deg,
                0f
            );
            yield return Ask(
                MpRequest.StartClimb,
                dir: -ledgeOutward,
                optional: true,
                afterWarp: false
            );
            // The game turns the fall after its warp into a slide down the wall (StartClimbRpc, CharacterClimbing.cs:386):
            // it took the friend 2 m down, past the 4 m reach.
            host.refs.climbing.playerSlide = Vector2.zero;
            yield return WaitFor(() => host.data.isClimbing, 0.5f);
        }
        if (!host.data.isClimbing)
            SetupFailed("the friend found no hold on the wall: " + askNote);
    }

    /// <summary>
    /// Holds <paramref name="pose"/> until the friend has stood on the ledge for <see cref="PullStands"/>, a line per
    /// 0.2 s in <paramref name="trace"/>.
    /// </summary>
    IEnumerator PullWatch(Character c, Action pose, float seconds, StringBuilder trace)
    {
        var host = Host();
        float start = Now;
        float y = host.Center.y;
        float next = 0f;
        float stood = -1f;
        bool climbed = true;
        int holds = 0;
        pullUpAt = -1f;
        while (Now - start < seconds)
        {
            pose();
            yield return null;
            float t = Now - start;
            if (!PalmsOpen(out var closed))
            {
                Fail(F($"staging: {closed} at {t:0.00} s"));
                yield break;
            }
            if (host.data.isClimbing && !climbed)
                holds++;
            climbed = host.data.isClimbing;
            if (t >= next)
            {
                next += 0.2f;
                trace.Append(
                    F(
                        $" {t:0.0}s rise {host.Center.y - y:0.00} out {PastLip(host):0.00} {(climbed ? "wall" : host.data.isGrounded ? "ground" : "air")} {(c.data.isReaching ? "reach" : "-")}{(c.data.sinceGrabFriend < 0.1f ? "+" : "")} look {ReachOutLookOff(c, host):0} pitch {c.data.lookValues.y:0} A {PastLip(c):0.00}/{c.Center.y - ledgeStand.y:0.00}{(c.data.isGrounded ? "" : " air")};"
                    )
                );
            }
            if (!OnLedgeTop(host))
                stood = -1f;
            else if (stood < 0f)
                stood = Now;
            else if (Now - stood >= PullStands)
            {
                pullUpAt = stood - start;
                break;
            }
        }
        trace.Append(F($" holds taken again {holds}, stamina {host.data.currentStamina:0.00}"));
    }

    /// <summary>When the friend came to stand on the ledge (s into the pull), -1 never.</summary>
    float pullUpAt;

    /// <summary>Both hands as the game was fed them this frame: grip and trigger at zero, and no grip took anything.</summary>
    static bool PalmsOpen(out string closed)
    {
        closed = null;
        for (int h = 0; h < 2; h++)
        {
            bool left = h == 0;
            ref var hand = ref VRInput.Hand(left);
            var action = PhysicalInteraction.HandAction(left);
            if (hand.Grip > 0f || hand.Trigger > 0f || action != GripPressAction.None)
                closed = F(
                    $"the {Side(left)} hand has grip {hand.Grip:0.00}, trigger {hand.Trigger:0.00}, {action}"
                );
        }
        return closed == null;
    }

    /// <summary>
    /// The pull itself. With <paramref name="left"/> null the game's own held reach button, hands parked: the reference.
    /// Else that hand's open palm, no grip or trigger on any frame. A stands at the lip and looks down at the friend; the
    /// arm goes out and down toward them once and stays there, as a person's does, while the head follows them. 2 s with
    /// no reach come first: the friend must not come up alone. Then the friend goes back onto the wall under the same
    /// still palm, which had let go of them, and must be up again.
    /// </summary>
    IEnumerator MpPullUp(bool? left)
    {
        var c = Character.localCharacter;
        try
        {
            yield return PullStage(c);
            if (!stepOk || stepSkip != null)
                yield break;
            string ledge = stepNote;
            string by = left is { } l ? $"the {Side(l)} palm" : "the reach button";
            var host = Host();
            void Look() => LookAtPoint(host.Center, exact: true);
            void Reach()
            {
                Look();
                if (left == null)
                    c.data.sincePressReach = 0f;
            }
            var trace = new StringBuilder();
            float hung = host.Center.y;
            yield return PullWatch(c, Look, 2f, trace);
            if (!stepOk)
                yield break;
            if (!host.data.isClimbing || Mathf.Abs(host.Center.y - hung) > 0.2f)
            {
                SetupFailed("the friend did not hang still with nobody reaching:" + trace);
                yield break;
            }
            trace.Clear();
            float below = ledgeStand.y - host.Center.y;
            if (left is { } hand)
            {
                var to = ReachOutDirection(hand, host.Center);
                var at = ReachOutAt(hand, host.Center, 0.9f);
                HoldTurn(hand, PalmTurn(hand, to, PitchedDown(to, 60f)));
                yield return MoveTrack(hand, at, 0.4f);
            }
            float up = -1f;
            for (int go = 0; go < 2; go++)
            {
                trace.Append(go == 0 ? " first:" : " again:");
                yield return PullWatch(c, Reach, PullTopSeconds, trace);
                if (!stepOk)
                    yield break;
                if (pullUpAt < 0f)
                {
                    Fail(
                        F(
                            $"{by}: the friend never came to stand on the ledge in {PullTopSeconds:0} s; {ledge};{trace}"
                        )
                    );
                    yield break;
                }
                if (go == 1)
                    break;
                up = pullUpAt;
                yield return PullHang();
                if (!stepOk)
                    yield break;
            }
            yield return ReachOutPark();
            // Up for good, with nobody holding them.
            yield return Wait(1f);
            if (!OnLedgeTop(host))
            {
                Fail($"{by}: the friend did not stay on the ledge;{trace}");
                yield break;
            }
            stepNote = F(
                $"{ledge}; {by}, grip and trigger 0 on every frame: the friend, {below:0.0} m under the lip, stood on the ledge after {up:0.0} s, put back on the wall after {pullUpAt:0.0} s;{trace}"
            );
        }
        finally
        {
            DummyFriend.HoldsClimb = false;
            if (Host() != null)
                Host().input.movementInput = Vector2.zero;
            ReachOutTidy();
        }
        yield return BringHostBack(c, Host());
    }

    /// <summary>
    /// The other way round (dummy.vr.451e): A hangs on the wall by both grips, the friend on the ledge holds the game's
    /// reach button and looks at A. A pulls down with both arms as the pull comes, as a climber does, and must end up
    /// standing on the ledge: the closed grips do not pin the body to its holds. <paramref name="still"/> (dummy.vr.451f): A
    /// only keeps both fists closed and must end up there too.
    /// </summary>
    IEnumerator MpPulledUp(bool still)
    {
        var c = Character.localCharacter;
        yield return FreeHands();
        if (!stepOk)
            yield break;
        yield return ReachOutPark();
        warpHome ??= c.Center;
        roundLip = true;
        pullShelf = null;
        yield return FindPullWall(c);
        roundLip = false;
        if (!ledgeFound)
        {
            SetupSkip(F($"no rock wall under a shelf within {PullRadius:0} m"));
            yield break;
        }
        var host = Host();
        bool helps = true;
        try
        {
            // Room to come up: a friend right at the lip stood in A's way for the whole top-out walk (1 of 6 runs).
            var stand = CentreOver(c, ledgeStand - ledgeOutward * 0.6f + Vector3.up * 0.1f);
            Face(VRRig.Instance.Head.position - ledgeOutward * 3f);
            yield return Wait(0.5f);
            yield return WaitStanceQuiet();
            SandboxActions.Warp(c, ledgeHang);
            yield return WaitFor(() => Vector3.Distance(c.Center, ledgeHang) < 0.25f, 3f);
            if (!Terrain(c.Center, -ledgeOutward, 1.5f, out wallBase))
            {
                SetupFailed("no wall in front of A");
                yield break;
            }
            // The game's own climb holds A there until the hands have the wall.
            c.refs.view.RPC("StartClimbRpc", RpcTarget.All, wallBase.point, wallBase.normal);
            yield return WaitFor(() => !c.warping, 3f);
            yield return Wait(1f);
            yield return WaitFor(() => RigDriver.ViewOnBody, 5f);
            yield return HostTo(stand, optional: false);
            yield return WaitFor(() => host.warping, 1f);
            yield return WaitFor(() => !host.warping && host.data.isGrounded, 3f);
            var into = -Flat(wallBase.normal);
            foreach (bool left in new[] { true, false })
            {
                var side = Vector3.Cross(Vector3.up, into) * (left ? -0.2f : 0.2f);
                if (!Terrain(c.Center + side + Vector3.up * 0.45f, into, 2f, out var hold))
                {
                    SetupFailed("no hold for the " + Side(left) + " hand");
                    yield break;
                }
                yield return MoveTo(left, () => hold.point + hold.normal * 0.04f, 0.4f);
                yield return GripTo(left, 1f, 0.1f);
                yield return Wait(0.2f);
            }
            static bool Holds(bool left) =>
                PhysicalInteraction.HandAction(left) == GripPressAction.Climb;
            if (!c.data.isClimbing || !Holds(true) || !Holds(false) || !OnLedgeTop(host))
            {
                SetupFailed(
                    $"A climbing {c.data.isClimbing}, hands {PhysicalInteraction.HandAction(true)}/{PhysicalInteraction.HandAction(false)}, the friend on the ledge {OnLedgeTop(host)}: {PhysicalInteraction.LastGripNote}"
                );
                yield break;
            }
            float hung = c.Center.y;
            float below = ledgeStand.y - hung;
            yield return Wait(1f);
            if (Mathf.Abs(c.Center.y - hung) > 0.2f)
            {
                SetupFailed("A did not hang still with nobody reaching");
                yield break;
            }
            StartCoroutine(
                EveryFrame(
                    () => helps && host != null,
                    () =>
                    {
                        var to = c.Center - host.Center;
                        host.data.lookValues = new Vector2(
                            Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg,
                            Mathf.Asin(to.normalized.y) * Mathf.Rad2Deg
                        );
                        host.data.sincePressReach = 0f;
                    }
                )
            );
            var trace = new StringBuilder();
            float start = Now;
            float next = 0f;
            float stood = -1f;
            while (Now - start < PullTopSeconds && (stood < 0f || Now - stood < PullStands))
            {
                if (!still && Now - start < 0.6f)
                    foreach (bool left in new[] { true, false })
                        SetHand(
                            left,
                            Script(left).Position + Vector3.down * (0.7f * Time.unscaledDeltaTime)
                        );
                yield return null;
                float t = Now - start;
                if (!OnLedgeTop(c))
                    stood = -1f;
                else if (stood < 0f)
                    stood = Now;
                if (t < next)
                    continue;
                next += 0.2f;
                trace.Append(
                    F(
                        $" {t:0.0}s rise {c.Center.y - hung:0.00} out {PastLip(c):0.00} {(c.data.isClimbing ? "wall" : c.data.isGrounded ? "ground" : "air")}{(c.data.sinceGrabFriend < 0.1f ? "+" : "")};"
                    )
                );
            }
            if (stood < 0f || Now - stood < PullStands)
            {
                Fail(F($"A never came to stand on the ledge in {PullTopSeconds:0} s;{trace}"));
                yield break;
            }
            stepNote = F(
                $"A, {below:0.0} m under the lip on both grips, stood on the ledge {stood - start:0.0} s after the friend reached; top-out walk {PhysicalInteraction.LastMantleEnd};{trace}"
            );
        }
        finally
        {
            helps = false;
            ReachOutTidy();
        }
        c.refs.climbing.StopAnyClimbing();
        yield return BringHostBack(c, host);
    }
}
