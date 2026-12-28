using System.Collections;
using System.Collections.Generic;
using System.Linq;
using PeakXR.Interact.Climb;
using PeakXR.VR;
using Photon.Pun;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>vr.43d: from a rope to a chain or vine and back, as the game allows (RopeSegment.cs:49-56, JungleVine.cs:96-108);
/// vr.42f and vr.43f: from either to the rock beside it.</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>
    /// A test rope hanging ahead and a shooter's chain (a <see cref="JungleVine"/>, VineShooter.cs:61) running off at the
    /// free hand's side, both in reach. On the rope, the free hand closes on the chain: the game swaps the line
    /// (<c>GrabVineRpc</c>, CharacterVineClimbing.cs:155) with no moment off either and no fall, only that hand holds on
    /// (<c>ClimbHands.Adopt</c> holds on with the other only if it is at the new line too), and the other hand opening
    /// frees it and changes nothing else.
    /// Then hand over hand along the chain and back, the other hand closes on the rope, and hand over hand up that.
    /// </summary>
    IEnumerator RopeToVineStep()
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        if (!ClimbHands.RopeHands)
        {
            stepSkip = "Interaction.RopeHandOverHand off";
            yield break;
        }
        var shooter = FindItemComponent<VineShooter>();
        if (shooter == null || shooter.vinePrefab == null)
        {
            Fail("no vine shooter prefab to build a chain from");
            yield break;
        }
        yield return HangRope();
        if (testRope == null)
            yield break;
        var rope = testRope;
        bool first = VRInput.LeftHanded;
        bool second = !first;
        yield return GrabRope(first);
        if (!stepOk)
        {
            yield return LetGoAll(c);
            yield break;
        }
        yield return Wait(0.8f);

        // Off the rope's side, over the eye so the body hangs about as high as on the rope (a vine holds the torso 1 m
        // under it, CharacterVineClimbing.cs:150), running away from the rope so only the near end is in reach of both.
        HeadFrame(out _, out _, out var right);
        var side = rig.Origin.TransformDirection(second ? -right : right);
        side.y = 0f;
        side.Normalize();
        var ahead = Flat(rig.Head.forward);
        var near = rig.Head.position + ahead * 0.25f + side * 0.3f + Vector3.up * 0.3f;
        JungleVine vine = null;
        foreach (float turn in new[] { 0f, 30f, -30f, 60f })
        {
            vine = TestChain(shooter, near, near + Quaternion.Euler(0f, turn, 0f) * side * 6f);
            if (vine != null)
                break;
        }
        if (vine == null)
        {
            SetupSkip("no clear line for a test chain beside the rope");
            yield return LetGoAll(c);
            yield break;
        }
        yield return Wait(0.2f);

        // From here on there must be no frame off both lines, and no fall.
        float offLines = 0f;
        float fell = 0f;
        void Watch()
        {
            if (!c.data.isRopeClimbing && !c.data.isVineClimbing)
                offLines += Time.unscaledDeltaTime;
            fell = Mathf.Max(fell, c.data.fallSeconds);
        }
        string Lines() =>
            F(
                $"{(c.data.isRopeClimbing ? "rope" : "")}{(c.data.isVineClimbing ? "chain" : "")}, off both {offLines:0.00} s, fell {fell:0.00} s; hands anchored first {ClimbHands.HandAnchored(first)} second {ClimbHands.HandAnchored(second)}; {TraversalGrips.LastNote}; {Interact.PhysicalInteraction.LastGripNote}"
            );

        // The free hand closes on the chain.
        var spot = NearestVinePoint(vine, near);
        yield return Sampled(MoveTo(second, () => spot, 0.5f), Watch);
        if (OverReach(second) is { } far)
        {
            Fail(F($"{far}: the chain's near end is out of the free hand's reach"));
            yield return LetGoAll(c);
            yield break;
        }
        yield return Sampled(GripTo(second, 1f, 0.1f), Watch);
        yield return Sampled(
            Until(
                () => c.data.isVineClimbing && c.data.heldVine == vine,
                2f,
                "the free hand's grip on the chain did not take it from the rope: "
            ),
            Watch
        );
        if (!stepOk)
        {
            failNote += Lines();
            yield return LetGoAll(c);
            yield break;
        }
        yield return Sampled(WaitFor(() => !c.refs.vineClimbing.Sliding(), 4f), Watch);
        yield return Sampled(Wait(0.5f), Watch);
        // The game leaves heldRope and the rope's climber list set (GrabVineRpc clears only isRopeClimbing); nothing of
        // the mod's may read that as being on the rope.
        bool staleRope = c.data.heldRope == rope;
        bool staleClimber = rope.charactersClimbing.Contains(c);
        string toChain = F(
            $"rope to chain: heldRope still set {staleRope}, still on the rope's climber list {staleClimber}, the hand on the chain anchored {ClimbHands.HandAnchored(second)}"
        );
        // The other hand holds on too if it happened to be at the new line then (ClimbHands.Adopt: twice the grip radius).
        if (!ClimbHands.HandAnchored(second))
        {
            Fail("the hand that took the chain does not hold it: " + Lines());
            yield return LetGoAll(c);
            yield break;
        }
        // The hand left on the rope opens: the chain stays held.
        yield return Sampled(GripTo(first, 0f, 0.1f), Watch);
        yield return Sampled(Wait(0.3f), Watch);
        if (ClimbHands.HandAnchored(first) || !c.data.isVineClimbing)
        {
            Fail("the first hand's opening should free it and keep the chain: " + Lines());
            yield return LetGoAll(c);
            yield break;
        }

        // Hand over hand along the chain, away from the rope and back.
        var along = rig.Origin.InverseTransformVector(
            vine.GetPosition(0.6f, 1, 1) - vine.GetPosition(0.4f, 1, 1)
        );
        along.Normalize();
        var worldAlong = rig.Origin.TransformVector(along).normalized;
        float At() => Vector3.Dot(vine.GetPosition(c.data.vinePercent, 1, 1), worldAlong);
        IEnumerator Pull(bool hand, float sign)
        {
            // Pulling the hand back along the chain moves the body on along it.
            yield return Sampled(
                MoveTrack(hand, InReach(Script(hand).Position - along * sign * 0.4f), 0.6f),
                Watch
            );
            yield return Sampled(Wait(0.3f), Watch);
        }
        IEnumerator Regrip(bool hand, bool off, float sign)
        {
            var reach = NearestVinePoint(
                vine,
                rig.Head.position + worldAlong * sign * 0.2f + Vector3.up * 0.3f
            );
            yield return Sampled(MoveTo(hand, () => reach, 0.5f), Watch);
            yield return Sampled(GripTo(hand, 1f, 0.1f), Watch);
            yield return Sampled(Wait(0.1f), Watch);
            yield return Sampled(GripTo(off, 0f, 0.1f), Watch);
        }
        float a0 = At();
        yield return Pull(second, 1f);
        float pull1 = At() - a0;
        yield return Regrip(first, second, 1f);
        float a1 = At();
        yield return Pull(first, 1f);
        float pull2 = At() - a1;
        yield return Regrip(second, first, -1f);
        float a2 = At();
        yield return Pull(second, -1f);
        float pull3 = a2 - At();
        yield return Regrip(first, second, -1f);
        float a3 = At();
        yield return Pull(first, -1f);
        float pull4 = a3 - At();
        string along3 = F(
            $"along the chain {pull1:0.00} m, the other hand {pull2:0.00} m, and back {pull3:0.00} m and {pull4:0.00} m for 0.40 m pulls"
        );
        if (!c.data.isVineClimbing)
        {
            Fail($"fell off the chain hand over hand ({along3}): " + Lines());
            yield return LetGoAll(c);
            yield break;
        }
        if (
            pull1 < MinPullRise
            || pull2 < MinPullRise
            || pull3 < MinPullRise
            || pull4 < MinPullRise
        )
        {
            Fail($"hand over hand on the chain did not move: {along3}");
            yield return LetGoAll(c);
            yield break;
        }

        // Back: the hand that let go of the chain last closes on the rope.
        yield return Sampled(GrabRope(second), Watch);
        if (!stepOk || !c.data.isRopeClimbing || c.data.heldRope != rope)
        {
            if (stepOk)
                Fail("the grip on the rope did not take it from the chain: " + Lines());
            else
                failNote += " " + Lines();
            yield return LetGoAll(c);
            yield break;
        }
        yield return Sampled(Wait(0.8f), Watch);
        if (!ClimbHands.HandAnchored(second))
        {
            Fail("the hand that took the rope does not hold it: " + Lines());
            yield return LetGoAll(c);
            yield break;
        }
        yield return Sampled(GripTo(first, 0f, 0.1f), Watch);
        yield return Sampled(Wait(0.3f), Watch);

        // Hand over hand up the rope straight after.
        var api = rope.climbingAPI;
        float y0 = api.GetPosition(c.data.ropePercent).y;
        yield return Sampled(PullDown(second, 0.4f, 0.6f), Watch);
        yield return Sampled(Wait(0.3f), Watch);
        float rise1 = api.GetPosition(c.data.ropePercent).y - y0;
        var nextSegment = RopeSegmentNear(first, out _, out _);
        yield return Sampled(MoveTo(first, () => nextSegment.position, 0.5f), Watch);
        yield return Sampled(GripTo(first, 1f, 0.1f), Watch);
        yield return Sampled(GripTo(second, 0f, 0.1f), Watch);
        float y1 = api.GetPosition(c.data.ropePercent).y;
        yield return Sampled(PullDown(first, 0.4f, 0.6f), Watch);
        yield return Sampled(Wait(0.3f), Watch);
        float rise2 = api.GetPosition(c.data.ropePercent).y - y1;
        bool onRope = c.data.isRopeClimbing;
        var note = F(
            $"{toChain}; {along3}; chain to rope: then {rise1:0.00} m and {rise2:0.00} m up the rope for 0.40 m pulls, on the rope {onRope}, off both lines {offLines:0.00} s, fell {fell:0.00} s, rope's climber list holds the player {rope.charactersClimbing.FindAll(x => x == c).Count} time(s)"
        );
        if (offLines > 0f || fell > 0f)
            Fail("the swap dropped the player: " + note);
        else if (!onRope || rise1 < MinPullRise || rise2 < MinPullRise)
            Fail("hand over hand on the rope after the chain: " + note);
        else
            stepNote = note;
        yield return LetGoAll(c);
    }

    /// <summary>A shooter's chain between the two points; null when something is in its way.</summary>
    JungleVine TestChain(VineShooter shooter, Vector3 from, Vector3 to)
    {
        if (!JungleVine.CheckVinePath(from, to, 0.05f, out var mid))
            return null;
        var go = PhotonNetwork.Instantiate(shooter.vinePrefab.name, from, Quaternion.identity, 0);
        spawned.Add(go);
        var vine = go.GetComponent<JungleVine>();
        vine.photonView.RPC("ForceBuildVine_RPC", RpcTarget.All, from, to, 0.05f, mid);
        return vine;
    }

    /// <summary>How far behind the line vr.42f and vr.43f put their rock (m): in reach. Under a chain the body is pressed against
    /// it, and is pushed off as the chain is let go.</summary>
    const float RockBehindLine = 0.45f;

    /// <summary>How far before the rock a fist closes that is to take nothing (m): past the grab reach and its assist
    /// (<c>ClimbRadius</c> and <c>ClimbReachAssist</c>, 0.3 m).</summary>
    const float ShortOfRock = 0.5f;

    /// <summary>What becomes of the fist on the rock before the line is let go.</summary>
    enum RockFist
    {
        Stays,
        MovedAway,
        Opened,
        TooFar,

        /// <summary>The rock under it turns into a slope the game does not climb.</summary>
        TurnedFlat,

        /// <summary>The other hand goes from the rope to a chain that runs past this fist.</summary>
        SecondLine,
    }

    /// <summary>
    /// vr.42f and vr.43f: hanging from a rope, or from a shooter's chain (<paramref name="chain"/>), the free hand closes on
    /// a wall behind it. The game climbs no wall from a line (CharacterClimbing.cs:595-610), so the fist waits: it feels the
    /// rock, and pulled down it moves nothing. The other hand opens: the fist takes the rock, with the catch in that hand.
    /// A fist moved off the rock, opened again or closed short of it takes nothing, nor does one whose rock has become too flat,
    /// which is refused as any such grip is. Each with either hand.
    /// </summary>
    IEnumerator LineToRockStep(bool chain)
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        if (!ClimbHands.RopeHands || !Interact.InteractConfig.Instance.PhysicalClimb)
        {
            stepSkip = "RopeHandOverHand or GrabToClimb off";
            yield break;
        }
        // For its clear spot too: the chain hangs where the rope would. Short of the ground, where the shooter's own length
        // piles up and never lies still beside a wall.
        yield return HangRope(segments: 6.99f);
        if (testRope == null)
            yield break;
        var stand = c.Center;
        var ahead = Flat(rig.Head.forward);
        var line = NearestRopeSegment(rig.Head.position, out _).position;
        JungleVine vine = null;
        if (chain)
        {
            testAnchor.SetActive(false);
            testRope.gameObject.SetActive(false);
            var shooter = FindItemComponent<VineShooter>();
            var along = Vector3.Cross(Vector3.up, ahead) * 3f;
            // Well over the eye: the body hangs 1 m under it (CharacterVineClimbing.cs:150), and one with its feet in the
            // ground springs up as the chain is let go.
            line = rig.Head.position + ahead * 0.4f + Vector3.up * 0.75f;
            if (shooter != null)
                vine = TestChain(shooter, line - along, line + along);
            if (vine == null)
            {
                SetupSkip("no vine shooter, or no clear line for a test chain");
                yield break;
            }
        }
        // Its face half its 0.5 m before its middle.
        var wall = SandboxActions.PlaceWall(line + ahead * (RockBehindLine + 0.25f), ahead);
        if (wall == null)
        {
            Fail("no test wall");
            yield break;
        }
        OnRestore(() =>
        {
            if (wall != null)
                Destroy(wall);
        });
        yield return Wait(0.3f);

        var notes = new List<string>();
        foreach (
            var fist in new[]
            {
                RockFist.Stays,
                RockFist.MovedAway,
                RockFist.Opened,
                RockFist.TooFar,
                RockFist.TurnedFlat,
                RockFist.SecondLine,
            }
        )
        foreach (bool hold in new[] { true, false })
        {
            // Under a chain the eye is 0.2 m from the hand and looks along the slab, past the reach.
            if (chain && fist == RockFist.TurnedFlat)
                continue;
            if (chain && fist == RockFist.SecondLine)
                continue;
            yield return WarpTo(stand);
            yield return TurnToward(stand + ahead, "at the line");
            yield return TakeLine(hold);
            if (stepOk)
                yield return FromLineToRock(hold, fist, ahead, wall, notes);
            if (!stepOk)
            {
                failNote = $"{Side(!hold)} fist, {fist}: {failNote}";
                yield return LetGoAll(c);
                yield break;
            }
            Script(true).Grip = Script(false).Grip = 0f;
            yield return Wait(0.3f);
            if (c.data.isClimbingAnything)
                c.refs.climbing.StopAnyClimbing();
            yield return HandsRelease();
            yield return WaitFor(() => c.data.isGrounded, 3f);
            wall.SetActive(true);
        }
        stepNote = string.Join("; ", notes);
        yield return LetGoAll(c);

        IEnumerator TakeLine(bool hold)
        {
            if (!chain)
            {
                yield return RopeStill();
                yield return GrabRope(hold);
                if (stepOk)
                    yield return PullDown(hold, 0.2f, 0.4f);
                yield return Wait(0.5f);
                yield break;
            }
            var side = Vector3.Cross(Vector3.up, ahead) * (hold ? -0.15f : 0.15f);
            var spot = NearestVinePoint(vine, line + side);
            yield return MoveTo(hold, () => spot, 0.5f);
            yield return GripTo(hold, 1f, 0.1f);
            yield return Until(
                () => c.data.isVineClimbing,
                2f,
                "the grip does not take the chain: "
                    + TraversalGrips.LastNote
                    + "; "
                    + Interact.PhysicalInteraction.LastGripNote
            );
            if (stepOk)
                yield return WaitFor(() => !c.refs.vineClimbing.Sliding(), 4f);
            yield return Wait(0.5f);
        }
    }

    /// <summary>From the line in the <paramref name="hold"/> hand: the other hand's <paramref name="fist"/>, then the line let
    /// go, and what came of it.</summary>
    IEnumerator FromLineToRock(
        bool hold,
        RockFist fist,
        Vector3 outward,
        GameObject wall,
        List<string> notes
    )
    {
        var c = Character.localCharacter;
        bool free = !hold;
        bool OnLine() => c.data.isRopeClimbing || c.data.isVineClimbing;
        if (fist == RockFist.TooFar)
        {
            if (!RockBesideLine(free, outward, out var rock))
                yield break;
            yield return MoveTo(free, () => rock.point + rock.normal * ShortOfRock, 0.5f);
            yield return GripTo(free, 1f, 0.1f);
        }
        else
            yield return TakeRockFromLine(free, outward);
        if (!stepOk)
            yield break;
        yield return Wait(0.3f);
        if (!OnLine() || c.data.isClimbing)
        {
            Fail(
                $"the closed fist left the line: on it {OnLine()}, on the wall {c.data.isClimbing}"
            );
            yield break;
        }
        float moved = 0f;
        var at = Script(free).Position;
        switch (fist)
        {
            case RockFist.Stays:
                // Down along the rock: a hand that held the body would lift it by as much.
                var from = c.Center;
                yield return MoveTrack(free, at + Vector3.down * 0.2f, 0.4f);
                yield return Wait(0.3f);
                moved = c.Center.y - from.y;
                yield return MoveTrack(free, at, 0.3f);
                if (Mathf.Abs(moved) > 0.08f)
                {
                    Fail(F($"the waiting fist moves the body {moved:0.00} m for a 0.20 m pull"));
                    yield break;
                }
                break;
            case RockFist.MovedAway:
                var back = VRRig.Instance.Origin.InverseTransformDirection(-outward);
                yield return MoveTrack(free, at + back * ShortOfRock, 0.4f);
                break;
            case RockFist.Opened:
                yield return GripTo(free, 0f, 0.1f);
                break;
            case RockFist.TurnedFlat:
                // A slab through the same point, 40 degrees off the level: small, for the body hangs right before it.
                var hand = VRRig.Instance.Hand(free).position + outward * 0.04f;
                var up =
                    Vector3.up * Mathf.Cos(40f * Mathf.Deg2Rad)
                    - outward * Mathf.Sin(40f * Mathf.Deg2Rad);
                wall.SetActive(false);
                var slab = GameObject.CreatePrimitive(PrimitiveType.Cube);
                spawned.Add(slab);
                slab.name = "PeakXR_TestSlope";
                slab.layer = LayerMask.NameToLayer("Map");
                slab.transform.SetPositionAndRotation(
                    hand - up * 0.05f,
                    Quaternion.LookRotation(up)
                );
                slab.transform.localScale = new Vector3(0.4f, 0.4f, 0.1f);
                Physics.SyncTransforms();
                break;
            case RockFist.SecondLine:
                yield return ToSecondLine(hold, outward, notes);
                yield break;
        }
        yield return Wait(0.2f);
        float cues = CueMark();
        int mark = Interact.PulseTrace.Mark;
        float since = Time.unscaledTime;
        yield return GripTo(hold, 0f, 0.1f);
        yield return WaitFor(() => !OnLine(), 1f);
        float off = Now;
        var hung = c.Center;
        yield return WaitFor(() => c.data.isClimbing, 1f);
        float took = Now - off;
        var body = c.Center - hung;
        yield return Wait(0.1f);
        // The grab's own pulse: the surface's, or the catch of a fall.
        bool felt = Interact
            .PulseTrace.Since(mark, since)
            .Split(';')
            .Any(p => p.Contains(free ? " L " : " R ") && p.Contains("CatchPulse"));
        string note = F(
            $"{Side(free)} {fist}: off the line {!OnLine()}, on the wall {c.data.isClimbing} after {took:0.00} s, its hand on {Interact.PhysicalInteraction.HandAction(free)}, grab felt {felt}, waiting pull {moved:0.00} m, the body then moved {body.y:0.00} m up and {Vector3.Dot(body, outward):0.00} m to the rock, last refusal {UI.Affordances.Affordance.LastReason}"
        );
        notes.Add(note);
        bool takes = fist == RockFist.Stays;
        if (
            OnLine()
            || c.data.isClimbing != takes
            || (
                takes
                && (
                    !felt
                    || Interact.PhysicalInteraction.HandAction(free) != Core.GripPressAction.Climb
                )
            )
        )
            Fail(note + "; " + Interact.PhysicalInteraction.LastGripNote);
        else if (fist == RockFist.TurnedFlat)
            yield return ExpectCue(free, Core.DenyReason.TooFlat, cues, within: 3f, seen: false);
        foreach (var o in spawned)
            if (o != null && o.name == "PeakXR_TestSlope")
                Destroy(o);
    }

    /// <summary>A chain through the <paramref name="hold"/> hand on the rope and 0.15 m past the fist on the rock, nearer than a grab
    /// lets a closed hand hold on (<c>ClimbHands.Adopt</c>, 0.24 m). The hold hand opens and closes on it: that hand holds the
    /// chain, and the fist still waits.</summary>
    IEnumerator ToSecondLine(bool hold, Vector3 outward, List<string> notes)
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        bool free = !hold;
        var from = rig.Hand(hold).position;
        var past = rig.Hand(free).position - outward * 0.15f;
        var along = (past - from).normalized;
        var shooter = FindItemComponent<VineShooter>();
        var vine =
            shooter != null ? TestChain(shooter, from - along * 3f, past + along * 0.1f) : null;
        if (vine == null)
        {
            Fail("set-up: no chain past both hands");
            yield break;
        }
        yield return Wait(0.2f);
        yield return GripTo(hold, 0f, 0.05f);
        yield return GripTo(hold, 1f, 0.05f);
        yield return Until(
            () => c.data.isVineClimbing && ClimbHands.HandAnchored(hold),
            1f,
            "the hand does not go from the rope to the chain: "
                + TraversalGrips.LastNote
                + "; "
                + Interact.PhysicalInteraction.LastGripNote
        );
        if (!stepOk)
            yield break;
        float gap = ClimbHands.VineDistance(vine, rig.Hand(free).position);
        bool anchored = ClimbHands.HandAnchored(free);
        bool waits = Interact.PhysicalInteraction.WaitsOnRock(free);
        string note = F(
            $"{Side(free)} SecondLine: the chain {gap:0.00} m past the fist, which holds it {anchored} and waits {waits}"
        );
        notes.Add(note);
        if (gap > ClimbHands.LineRadius * 2f)
            Fail("set-up: too far to hold on by mistake: " + note);
        else if (anchored || !waits)
            Fail(note);
        yield return GripTo(hold, 0f, 0.05f);
        yield return Wait(0.4f);
        PhotonNetwork.Destroy(vine.gameObject);
    }

    /// <summary>The rock a hand on a rope or chain takes with the other one: under the eye and to its own side, off the
    /// line's reach (<see cref="ClimbHands.LineRadius"/>). Fails the step without any.</summary>
    bool RockBesideLine(bool left, Vector3 outward, out RaycastHit rock)
    {
        var rig = VRRig.Instance;
        var from =
            rig.Hand(!left).position
            - outward * 0.4f
            + Vector3.Cross(Vector3.up, outward)
                * ((ClimbHands.LineRadius + 0.2f) * (left ? -1f : 1f));
        from.y = rig.Head.position.y - 0.1f;
        if (Terrain(from, outward, 1.5f, out rock))
            return true;
        Fail("no rock beside the line");
        return false;
    }

    /// <summary>With the other hand on a rope or chain, the <paramref name="left"/> hand closes on the rock beside it and
    /// feels it.</summary>
    IEnumerator TakeRockFromLine(bool left, Vector3 outward)
    {
        if (!RockBesideLine(left, outward, out var rock))
            yield break;
        yield return MoveTo(left, () => rock.point + rock.normal * 0.04f, 0.5f);
        if (OverReach(left) is { } far)
        {
            Fail(far);
            yield break;
        }
        float mark = CueMark();
        // Kept on the rock while it closes: the body sways on the line.
        for (float start = Now, t = 0f; t < 1f; )
        {
            t = Mathf.Clamp01((Now - start) / 0.1f);
            SetHand(
                left,
                VRRig.Instance.Origin.InverseTransformPoint(rock.point + rock.normal * 0.04f)
            );
            Script(left).Grip = t;
            yield return null;
        }
        yield return ExpectFeel(left, Core.CueFeel.Contact, mark);
        if (!stepOk)
            failNote += "; " + Interact.PhysicalInteraction.LastGripNote;
    }

    /// <summary>The drawn chain's point nearest <paramref name="world"/>: its collider joints, as
    /// <see cref="ClimbHands.VineDistance"/> measures the grip against them.</summary>
    static Vector3 NearestVinePoint(JungleVine vine, Vector3 world)
    {
        var root = vine.colliderRoot;
        var down = Vector3.down * vine.colliderOffset;
        var best = world;
        float bestSq = float.MaxValue;
        for (int i = 0; root != null && i < root.childCount; i++)
        {
            var at = root.GetChild(i).position + down;
            float sq = (at - world).sqrMagnitude;
            if (sq < bestSq)
            {
                bestSq = sq;
                best = at;
            }
        }
        return best;
    }
}
