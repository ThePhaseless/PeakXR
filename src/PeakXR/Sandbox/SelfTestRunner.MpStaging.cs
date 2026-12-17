using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Rig;
using PeakXR.VR;
using Photon.Pun;
using UnityEngine;
using Vector3 = UnityEngine.Vector3;

namespace PeakXR.Sandbox;

/// <summary>
/// What the two-client steps stand on: A's eye model learned before the first peer step (#346), B on open level ground
/// before a feed (#119), a walk planned round what stands in the way (#96), and B moved by whichever client hosts (#347).
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>How long (s) the hands stay in for the eye model: a still stand, the first sample's fade wait
    /// (<see cref="EyeCalibration.FadeWaitSeconds"/>) and its blink, and time to converge.</summary>
    const float MpEyesWait = 15f;

    /// <summary>
    /// <c>eyes-airport</c> and <c>eyes-beach</c> (#346): both hands in at the idle pose, 0.39 m (level) from the head,
    /// until the eye model has learned with them there (<see cref="RigDriver.EyesLearnedHandsIn"/>). The script's rest
    /// pose holds them 0.49 m out, past <see cref="EyeCalibration.MaxHandReach"/>: the first sample lands there too, with
    /// the arms' pull in it, and the first still stand with the hands in would then fade the lean out for about 2 s in the
    /// middle of a peer step. Once per character: the island brings a new one, which learns again. FAIL names what held
    /// the sample back.
    /// </summary>
    IEnumerator MpEyesLearned()
    {
        float start = Now;
        HeadFrame(out var head, out var forward, out var right);
        yield return MoveTrack(true, Idle(head, forward, -right, 0f).Position, 0.3f);
        yield return MoveTrack(false, Idle(head, forward, right, 0f).Position, 0.3f);
        yield return WaitFor(() => RigDriver.EyesLearnedHandsIn, MpEyesWait);
        string hands = F(
            $"hands {RigDriver.EyeReach:0.00} m from the head (limit {EyeCalibration.MaxHandReach:0.00}), {RigDriver.EyeSamples} samples"
        );
        if (!RigDriver.EyesLearnedHandsIn)
            Fail(
                F(
                    $"the eye model was not learned with the hands in within {MpEyesWait:0} s ({(RigDriver.EyeCalibrated ? "only with them out, the arms' pull in it" : RigDriver.EyesSampled ? "sampled, not settled: the lean stays off" : "no sample: the lean, the stance walk and the pivot stay off")}): gate now {RigDriver.EyeGate ?? "open"}, last still stand {RigDriver.EyeStillGate ?? "sampled"}, {hands}"
                )
            );
        else
            stepNote = F($"eye model learned after {Now - start:0.0} s, {hands}");
    }

    // ---------------------------------------------------------------- moving B

    /// <summary>B's centre to <paramref name="to"/> by the game's own warp RPC, which counts only from the master
    /// (Character.cs:1867-1876): A sends it under <c>-mprole a-host</c>, else B is asked to
    /// (<see cref="MpRequest.StandAt"/>). Ends as <see cref="Ask"/> does (<see cref="AskFailed"/>).</summary>
    /// <param name="near">How near (m, level) B counts as there already (<see cref="PastWarpLimit"/>).</param>
    IEnumerator HostTo(Vector3 to, bool optional, float near = MpWarpNear)
    {
        to = PastWarpLimit(Host(), to, near);
        if (!PhotonNetwork.IsMasterClient)
        {
            yield return Ask(MpRequest.StandAt, from: to, optional: optional);
            yield break;
        }
        askResult = AskResult.Ok;
        askNote = null;
        SandboxActions.Warp(Host(), to);
    }

    /// <summary>How near (m, level) its target a body counts as there, so a warp leaves it.</summary>
    const float MpWarpNear = 0.05f;

    /// <summary><paramref name="target"/> raised when the game's warp would ignore it as too near
    /// (<see cref="SelfTestChecks.ShortWarpLift"/>): corrections of 0.04-0.2 m left A and B where they stood (#112). Not
    /// under a ceiling, where the raised head would end in it.</summary>
    static Vector3 PastWarpLimit(Character c, Vector3 target, float near)
    {
        if (c == null)
            return target;
        float lift = SelfTestChecks.ShortWarpLift(c.Center.N(), target.N(), near);
        if (lift <= 0f)
            return target;
        var aim = target + Vector3.up * lift;
        bool room = !Physics.CheckCapsule(
            aim,
            aim + Vector3.up * 0.5f,
            0.2f,
            HelperFunctions.terrainMapMask,
            QueryTriggerInteraction.Ignore
        );
        Plugin.Log.LogInfo(
            F(
                $"[mptest] short warp of {c.name}, {FlatDistance(c.Center, target):0.00} m: {(room ? F($"aimed {lift:0.00} m higher, past the game's limit") : "no room to aim higher, the game ignores it")}"
            )
        );
        return room ? aim : target;
    }

    /// <summary>B onto A's head: asked of a hosting B (<see cref="MpRequest.StandOn"/>), sent by a hosting A, since the
    /// game refuses the warp from any client but the master (#347).</summary>
    IEnumerator HostOntoA(bool optional = false) =>
        PhotonNetwork.IsMasterClient
            ? HostTo(Character.localCharacter.Head + Vector3.up * 0.6f, optional)
            : Ask(MpRequest.StandOn, optional: optional);

    /// <summary>How far round B (m) the ground must be open and level for a feed: A's walk round to B's front and its
    /// stand-off.</summary>
    const float MpOpenRadius = 1.5f;

    /// <summary>How far (m) from where B stands the open ground is looked for.</summary>
    const float MpOpenSearch = 14f;

    /// <summary>
    /// Before a feed step, B on open level ground, as two players step clear of a wreck to hand something over. With A
    /// hosting B wakes beside the plane wreck, and the walks in push it about: in b60 the wreck's 45 degree hull stood
    /// between the two, A slid off it on every step in and stopped 1.66 m from the mouth, and the hull held the food
    /// back (#119). Stays when the ground is open already; with none near, the feed runs where B is and the log says so.
    /// </summary>
    IEnumerator HostOnOpenGround(string before)
    {
        var host = Host();
        if (host == null || OpenGround(host.Center, out _))
            yield break;
        Vector3? best = null;
        float bestSq = MpOpenSearch * MpOpenSearch;
        for (float x = -MpOpenSearch; x <= MpOpenSearch; x++)
        {
            for (float z = -MpOpenSearch; z <= MpOpenSearch; z++)
            {
                float sq = x * x + z * z;
                if (sq >= bestSq || !OpenGround(host.Center + new Vector3(x, 0f, z), out var feet))
                    continue;
                bestSq = sq;
                best = feet;
            }
            yield return null;
        }
        if (best is not { } spot)
        {
            Plugin.Log.LogInfo(
                F(
                    $"[mptest] before {before}: no open level ground within {MpOpenSearch:0} m of the host at {host.Center:F1}"
                )
            );
            yield break;
        }
        var from = host.Center;
        yield return HostTo(CentreOver(host, spot + Vector3.up * 0.1f), optional: true);
        yield return WaitFor(() => FlatDistance(host.Center, spot) < 0.5f, 5f);
        yield return Wait(1f);
        if (FlatDistance(host.Center, spot) > MpOpenRadius)
        {
            Plugin.Log.LogWarning(
                F(
                    $"[mptest] before {before}: the host did NOT reach the open ground at {spot:F1}: asked from {from:F1}, now at {host.Center:F1} (climbing {host.data.isClimbing}, warping {host.warping}, asked {!AskFailed}); the step runs where they are"
                )
            );
            yield break;
        }
        // A beside them on the same ground: what kept the two apart may lie in between, and the steps fail on a walk that
        // sticks.
        var c = Character.localCharacter;
        if (!AskFailed && FlatDistance(c.Center, spot) > 2.5f)
            yield return MpWarp(
                c,
                CentreOver(c, spot + Flat(c.Center - spot) * 1.2f + Vector3.up * 0.1f),
                "the open ground beside the host"
            );
        Plugin.Log.LogInfo(
            F(
                $"[mptest] before {before}: the host moved from {from:F1} to open ground at {spot:F1}, now at {host.Center:F1}"
            )
        );
    }

    /// <summary>Level ground (no more than <see cref="MpFlatSlope"/>, within 1.5 m of the height at
    /// <paramref name="centre"/>) with room for a body at <paramref name="centre"/> and all round it
    /// <see cref="MpOpenRadius"/> m out; <paramref name="feet"/> is the ground there.</summary>
    static bool OpenGround(Vector3 centre, out Vector3 feet)
    {
        feet = default;
        if (!Terrain(centre + Vector3.up * 1.5f, Vector3.down, 4f, out var ground))
            return false;
        feet = ground.point;
        if (!Standable(ground))
            return false;
        for (int ring = 1; ring <= 2; ring++)
        {
            for (int i = 0; i < 8; i++)
            {
                var at =
                    feet
                    + Quaternion.Euler(0f, i * 45f, 0f)
                        * Vector3.forward
                        * (MpOpenRadius * ring * 0.5f);
                if (
                    !Terrain(at + Vector3.up, Vector3.down, 2f, out var round)
                    || Mathf.Abs(round.point.y - feet.y) > 0.4f
                    || !Standable(round)
                )
                    return false;
            }
        }
        return true;

        static bool Standable(RaycastHit on) =>
            Vector3.Angle(on.normal, Vector3.up) <= MpFlatSlope && RoomForBody(on.point);
    }

    /// <summary>How far apart (m, level) A and B stand on <see cref="HostDownSlope"/>'s slope: the stand-off A offers from.</summary>
    const float MpSlopeApart = 1f;

    /// <summary>The steepest ground (degrees) <see cref="HostDownSlope"/> stands either on; the game slides past 50
    /// (CharacterMovement.cs:132).</summary>
    const float MpSlopeSteep = 30f;

    /// <summary>How far (m) from A <see cref="HostDownSlope"/> looks: the beach round the spawn is level near the plane
    /// wreck, whose slanting wings were the only slopes within 14 m (dummy runs, A slid on Wings.003).</summary>
    const float MpSlopeSearch = 30f;

    /// <summary>
    /// feed-refuse's stage (#112): B down a slope from A, as in MP run 17, where the item never reached the mouth of a
    /// host 0.2 m lower. The open level ground every feed starts on (<see cref="HostOnOpenGround"/>) never showed that.
    /// Looks on a 1 m grid round A for a spot with ground <see cref="SelfTestChecks.DownhillSpot"/> lower
    /// <see cref="MpSlopeApart"/> along one of 8 headings (<see cref="DownSlope"/>), nearest first. A is warped onto the
    /// upper spot (the game's warp carries the held item, Character.cs:1934-1937 and 1961-1976), turned downhill first as
    /// at the lip (<see cref="LedgeSpot"/>), and B onto the lower (<see cref="HostTo"/>), so with either side hosting.
    /// SKIP by name with no slope, or with B not lower once both stand.
    /// </summary>
    IEnumerator HostDownSlope()
    {
        var c = Character.localCharacter;
        var host = Host();
        var from = c.Center;
        Vector3? upper = null;
        var lower = default(Vector3);
        var down = default(Vector3);
        float drop = 0f;
        float nearest = float.NegativeInfinity;
        float bestSq = MpSlopeSearch * MpSlopeSearch;
        for (float x = -MpSlopeSearch; x <= MpSlopeSearch; x++)
        {
            for (float z = -MpSlopeSearch; z <= MpSlopeSearch; z++)
            {
                float sq = x * x + z * z;
                if (sq >= bestSq)
                    continue;
                for (int o = 0; o < 8; o++)
                {
                    var dir = Quaternion.Euler(0f, o * 45f, 0f) * Vector3.forward;
                    if (!DownSlope(from + new Vector3(x, 0f, z), dir, out var a, out var b))
                        continue;
                    float d = a.y - b.y;
                    if (!SelfTestChecks.DownhillSpot(d))
                    {
                        if (d < SelfTestChecks.DownhillLeast)
                            nearest = Mathf.Max(nearest, d);
                        continue;
                    }
                    bestSq = sq;
                    upper = a;
                    lower = b;
                    down = dir;
                    drop = d;
                    break;
                }
            }
            yield return null;
        }
        if (upper is not { } spot)
        {
            SetupSkip(
                F(
                    $"no slope within {MpSlopeSearch:0} m of A with the ground {SelfTestChecks.DownhillLeast:0.00}-{SelfTestChecks.DownhillMost:0.00} m lower {MpSlopeApart:0.0} m along one of 8 headings, both spots standable and open round about (1 m grid; the largest drop under that {(float.IsNegativeInfinity(nearest) ? "none" : F($"{nearest:0.00} m"))})"
                )
            );
            yield break;
        }
        slopeLower = lower;
        slopeUpper = spot;
        slopeDown = down;
        string place = F(
            $"the slope at ({spot.x:0.0}, {spot.y:0.0}, {spot.z:0.0}) on {GroundName(spot)}, the ground {drop:0.00} m lower {MpSlopeApart:0.0} m along ({down.x:0.00}, {down.z:0.00}) on {GroundName(lower)}, {FlatDistance(from, spot):0.0} m from A"
        );
        Face(VRRig.Instance.Head.position + down * 3f);
        yield return Wait(0.5f);
        yield return WaitStanceQuiet();
        if (FlatDistance(c.Center, spot) > 0.3f)
        {
            yield return MpWarp(c, CentreOver(c, spot + Vector3.up * 0.1f), place);
            if (!stepOk || stepSkip != null)
                yield break;
        }
        yield return HostTo(CentreOver(host, lower + Vector3.up * 0.1f), optional: false);
        if (AskFailed)
            yield break;
        yield return WaitFor(() => FlatDistance(host.Center, lower) < 0.5f, 5f);
        yield return Wait(1f);
        Face(HostPart(host, BodypartType.Head));
        yield return WaitStanceQuiet();
        float now = DownhillDrop(c, host);
        slopeNote = F(
            $"staged on {place}: A {FlatDistance(c.Center, spot):0.00} m off its spot, the host {FlatDistance(host.Center, lower):0.00} m off theirs, their ground {now:0.00} m under A's"
        );
        Plugin.Log.LogInfo("[mptest] feed-refuse " + slopeNote);
        if (!SelfTestChecks.DownhillAtHold(now))
            SetupSkip("the host is not down the slope from A once both stand: " + slopeNote);
    }

    /// <summary>
    /// Both back on <see cref="HostDownSlope"/>'s slope for the hold, A facing the host: the walks before it moved them
    /// off the slope. In the guard pass A's step-ins shoved the host 0.49 m and slid round them to 68 degrees off the
    /// uphill line, onto level ground (worn-pack, 0.07 m lower). A warp, not a walk, as at the stage; the host only when
    /// moved, as each warp asks a hosting B.
    /// </summary>
    IEnumerator SlopeHoldStand()
    {
        var c = Character.localCharacter;
        var host = Host();
        if (FlatDistance(host.Center, slopeLower) > 0.15f)
        {
            yield return HostTo(CentreOver(host, slopeLower + Vector3.up * 0.1f), optional: false);
            if (AskFailed)
                yield break;
            yield return WaitFor(() => FlatDistance(host.Center, slopeLower) < 0.3f, 5f);
            yield return Wait(1f);
        }
        // MpSlopeHold up the slope from where the host stands now: from the stage's 1 m A's eye stood 0.83-0.95 m from
        // their mouth, past the 0.82 m feed reach, and a host settled 0.17 m further down left it 0.84 m (rig runs).
        var stand = Terrain(
            host.Center - slopeDown * MpSlopeHold + Vector3.up * 1.5f,
            Vector3.down,
            3f,
            out var on
        )
            ? on.point
            : slopeUpper;
        float off = FlatDistance(c.Center, stand);
        if (off > 0.15f)
        {
            Face(VRRig.Instance.Head.position + slopeDown * 3f);
            yield return Wait(0.5f);
            yield return WaitStanceQuiet();
            yield return MpWarp(
                c,
                CentreOver(c, stand + Vector3.up * 0.1f),
                "the slope's hold spot"
            );
            if (!stepOk || stepSkip != null)
                yield break;
        }
        Face(HostPart(host, BodypartType.Head));
        yield return WaitStanceQuiet();
        // The eye has to be in reach, not the middle: 0.76-0.96 m between middles left A's eye 0.57-0.84 m from the mouth
        // (rig runs), past the 0.82 m feed reach at the far end. Warped in along the level line until it is MpSlopeEye.
        var rig = VRRig.Instance;
        var mouth = HostPart(host, BodypartType.Head);
        float eyeWas = Vector3.Distance(rig.Head.position, mouth);
        float closer = SelfTestChecks.LevelStepToGap(
            eyeWas,
            rig.Head.position.y - mouth.y,
            MpSlopeEye
        );
        if (closer > MpSlopeEyeSlack)
        {
            var nearer = Terrain(
                c.Center + Flat(mouth - rig.Head.position).normalized * closer + Vector3.up * 1.5f,
                Vector3.down,
                3f,
                out var under
            )
                ? under.point
                : c.Center;
            yield return MpWarp(
                c,
                CentreOver(c, nearer + Vector3.up * 0.1f),
                "nearer the host's mouth",
                MpSlopeEyeSlack
            );
            if (!stepOk || stepSkip != null)
                yield break;
            Face(HostPart(host, BodypartType.Head));
            yield return WaitStanceQuiet();
        }
        mouthStepNote = F(
            $"back on the slope for the hold, {MpSlopeHold:0.00} m up from the host: A was {off:0.00} m off its spot, now {FlatDistance(c.Center, stand):0.00} m, the host {FlatDistance(host.Center, slopeLower):0.00} m off theirs, {FlatDistance(c.Center, host.Center):0.00} m apart level, A's eye {Vector3.Distance(rig.Head.position, HostPart(host, BodypartType.Head)):0.00} m from the mouth{(closer > MpSlopeEyeSlack ? F($" after a warp {closer:0.00} m in from {eyeWas:0.00} m") : "")}"
        );
        Plugin.Log.LogInfo("[mptest] feed-refuse stand: " + mouthStepNote);
    }

    /// <summary>How far (m, level) up the slope from the host A stands for the hold (<see cref="SlopeHoldStand"/>), on the
    /// ground <see cref="DownSlope"/> checked between the two spots.</summary>
    const float MpSlopeHold = 0.88f;

    /// <summary>How far (m) A's eye stands from the host's mouth for the hold (<see cref="SlopeHoldStand"/>): inside the
    /// 0.82 m feed reach, and with the mouth 0.55 m under the eye still 0.77 m between middles, where the bodies do not
    /// meet (<see cref="MpBodiesMeet"/>).</summary>
    const float MpSlopeEye = 0.72f;

    /// <summary>How much farther (m, level) than <see cref="MpSlopeEye"/> the eye may stand before the stand warps in.</summary>
    const float MpSlopeEyeSlack = 0.04f;

    /// <summary>What <see cref="HostDownSlope"/> found, for feed-refuse's note.</summary>
    string slopeNote;

    /// <summary><see cref="HostDownSlope"/>'s spot for the host, and the level heading down to it from A's.</summary>
    Vector3 slopeLower;

    /// <summary><see cref="HostDownSlope"/>'s spot for A.</summary>
    Vector3 slopeUpper;

    Vector3 slopeDown;

    /// <summary>How far (m) the ground under the host's middle lies under the ground under A's; NaN with either over no
    /// ground.</summary>
    static float DownhillDrop(Character c, Character host) =>
        Terrain(c.Center, Vector3.down, 3f, out var a)
        && Terrain(host.Center, Vector3.down, 3f, out var b)
            ? a.point.y - b.point.y
            : float.NaN;

    /// <summary>The collider under <paramref name="feet"/>, for the note: the slope of a wreck's wing is no hillside.</summary>
    static string GroundName(Vector3 feet) =>
        Terrain(feet + Vector3.up * 0.5f, Vector3.down, 1f, out var on)
            ? on.collider.name
            : "nothing";

    /// <summary>A's spot on standable ground under <paramref name="centre"/>, and B's <see cref="MpSlopeApart"/> along
    /// <paramref name="down"/>, both no steeper than <see cref="MpSlopeSteep"/> with room for a body. Between them the
    /// ground keeps falling (A's hold after the step-ins, 0.3 m down, still <see cref="SelfTestChecks.DownhillAtHold"/>
    /// over B's), behind A it holds for the stand-off back, and the two heads see each other. Round both spots the ground
    /// goes on, no steeper than the slope itself (<c>OpenSlope</c>): off the edge of a wreck's slanting wing it fell
    /// away 1.5 m, and A slid on it (dummy runs).</summary>
    static bool DownSlope(Vector3 centre, Vector3 down, out Vector3 a, out Vector3 b)
    {
        a = b = default;
        if (!Ground(centre, out var top))
            return false;
        a = top;
        if (
            !Ground(a + down * MpSlopeApart, out b)
            || !Ground(a + down * (MpSlopeApart * 0.3f), out var hold)
            || hold.y > a.y + 0.05f
            || !SelfTestChecks.DownhillAtHold(hold.y - b.y)
            || !Ground(a - down * 0.4f, out var back)
            || back.y < a.y - 0.15f
        )
            return false;
        return !Physics.Linecast(
                a + Vector3.up * 1.5f,
                b + Vector3.up * 1.4f,
                HelperFunctions.terrainMapMask,
                QueryTriggerInteraction.Ignore
            )
            && OpenSlope(a)
            && OpenSlope(b);

        // 8 points 0.75 m round, each standable and within the steepest slope's rise of the spot.
        static bool OpenSlope(Vector3 feet)
        {
            float rise = 0.75f * Mathf.Tan(MpSlopeSteep * Mathf.Deg2Rad) + 0.05f;
            for (int i = 0; i < 8; i++)
            {
                if (
                    !Ground(
                        feet + Quaternion.Euler(0f, i * 45f, 0f) * Vector3.forward * 0.75f,
                        out var round
                    )
                    || Mathf.Abs(round.y - feet.y) > rise
                )
                    return false;
            }
            return true;
        }

        static bool Ground(Vector3 at, out Vector3 feet)
        {
            feet = default;
            if (
                !Terrain(at + Vector3.up * 1.5f, Vector3.down, 4f, out var hit)
                || Vector3.Angle(hit.normal, Vector3.up) > MpSlopeSteep
                || !RoomForBody(hit.point)
            )
                return false;
            feet = hit.point;
            return true;
        }
    }

    /// <summary>Nothing solid but characters where a body standing at <paramref name="feet"/> would be, from over a
    /// step's height to the head.</summary>
    static bool RoomForBody(Vector3 feet) =>
        !Physics.CheckCapsule(
            feet + Vector3.up * 0.55f,
            feet + Vector3.up * 1.4f,
            0.35f,
            HelperFunctions.AllPhysicalExceptCharacter,
            QueryTriggerInteraction.Ignore
        );

    // ---------------------------------------------------------------- moving A

    /// <summary>How near (m) a route passes another player: two bodies and an arm.</summary>
    const float MpPlayerRoom = 0.9f;

    /// <summary>How often <see cref="MpWalkPlanned"/> plans: once, and again after each place the body stuck at.</summary>
    const int MpRoutePlans = 4;

    /// <summary>
    /// <see cref="MpWalkAround"/> along a planned route (<see cref="GridWalk"/>) on the airport's level floor. The chess
    /// set between the spawn and the kiosk stopped three of b60's seven walks: the detours judge one heading at a time and
    /// went in between the pieces (#96). The route keeps off the other players too, whom <see cref="RoomForBody"/> leaves
    /// out: in b62 its first corner was the host's own spot, A was pushed off the line and stood against something the
    /// plan had gone round for 130 s. Where the body sticks, that place is shut and the route is planned again from there.
    /// What the route leaves, or a walk with no route, is <see cref="MpWalkAround"/>'s.
    /// </summary>
    IEnumerator MpWalkPlanned(Func<Vector3> target, float stop, float seconds, int detours = 3)
    {
        var c = Character.localCharacter;
        var shut = new List<System.Numerics.Vector2>();
        bool stuck = true;
        for (int plan = 0; plan < MpRoutePlans && stuck; plan++)
        {
            if (!Terrain(c.Center, Vector3.down, 3f, out var floor))
                break;
            var route = PlanRoute(c, target(), floor.point.y, stop, shut);
            if (route == null)
                break;
            stuck = false;
            foreach (var p in route)
            {
                var leg = new Vector3(p.X, c.Center.y, p.Y);
                // A leg's own time at half the walking speed, so a blocked one gives up.
                yield return MpWalkBounded(() => leg, 0.3f, 4f + FlatDistance(c.Center, leg));
                stuck = FlatDistance(c.Center, leg) > 1f;
                if (!stuck)
                    continue;
                var block = c.Center + Flat(leg - c.Center) * 0.5f;
                shut.Add(new System.Numerics.Vector2(block.x, block.z));
                Plugin.Log.LogInfo(
                    F(
                        $"[mptest] the walk stuck at {c.Center:F1}, short of {leg:F1}: that place is shut"
                    )
                );
                break;
            }
        }
        if (FlatDistance(c.Center, target()) > stop)
            yield return MpWalkAround(target, stop, seconds, detours);
    }

    /// <summary>The route of <see cref="MpWalkPlanned"/> from where <paramref name="c"/> stands now, off every other player
    /// and off the places in <paramref name="shut"/>; null with none. Logged.</summary>
    static IReadOnlyList<System.Numerics.Vector2> PlanRoute(
        Character c,
        Vector3 goal,
        float floorY,
        float stop,
        List<System.Numerics.Vector2> shut
    )
    {
        var from = new System.Numerics.Vector2(c.Center.x, c.Center.z);
        var players = new List<System.Numerics.Vector2>();
        foreach (var other in Character.AllCharacters)
        {
            if (other != null && other != c && other.gameObject.activeInHierarchy)
                players.Add(new System.Numerics.Vector2(other.Center.x, other.Center.z));
        }
        var route = GridWalk.Route(
            from,
            new System.Numerics.Vector2(goal.x, goal.z),
            // A stand 0.45 m off a face leaves a body 0.1 m of room: the last steps are the plain walk's.
            Mathf.Max(stop, 0.4f),
            0.3f,
            40000,
            p =>
                players.TrueForAll(o => GridWalk.Passes(p, from, o, MpPlayerRoom))
                && shut.TrueForAll(o => GridWalk.Passes(p, from, o, 0.6f))
                && Terrain(new Vector3(p.X, floorY + 1f, p.Y), Vector3.down, 1.5f, out var on)
                && on.point.y < floorY + 0.5f
                && RoomForBody(on.point)
        );
        Plugin.Log.LogInfo(
            F(
                $"[mptest] route from {c.Center:F1} to {goal:F1}, {players.Count} other player(s), {shut.Count} place(s) shut: {(route == null ? "none" : string.Join(" ", route.Select(p => F($"({p.X:0.0}, {p.Y:0.0})"))))}"
            )
        );
        return route;
    }

    /// <summary>
    /// Sidesteps on the stick, the look unchanged, until A's eye stands within 0.12 m of <paramref name="eyeAt"/> on the
    /// level: up to four short pushes, each read again once the stance has settled. A walk stops on the body, and the eye
    /// is up to 0.35 m off it toward where the walk came from.
    /// </summary>
    IEnumerator MpEyeTo(Func<Vector3> eyeAt)
    {
        var rig = VRRig.Instance;
        bool hand = !VRInput.LeftHanded;
        Vector3 Gap()
        {
            var gap = eyeAt() - rig.Head.position;
            gap.y = 0f;
            return gap;
        }
        for (int i = 0; i < 4 && Gap().magnitude > 0.12f; i++)
        {
            for (float end = Now + 1.5f; Now < end && Gap().magnitude > 0.1f; )
            {
                var local =
                    Quaternion.Inverse(Quaternion.LookRotation(Flat(rig.Head.forward))) * Gap();
                Script(hand).Stick = new Vector2(local.x, local.z).normalized * 0.5f;
                yield return null;
            }
            Script(hand).Stick = Vector2.zero;
            yield return Wait(0.3f);
            yield return WaitStanceQuiet();
        }
    }
}
