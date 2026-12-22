using System;
using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.Interact.Physical;
using PeakXR.UI.Affordances;
using PeakXR.UI.HandWidgets;
using PeakXR.VR;
using UnityEngine;
using Vector3 = UnityEngine.Vector3;

namespace PeakXR.Sandbox;

/// <summary>
/// vr.602b and dummy.look-feed: what glows is what the gripping hand takes (#429), on a controller without finger curls.
/// Each case is staged fresh in open air, for the left and the right hand, and runs whatever the ones before it did, so
/// one run names every broken rule. Nothing here uses a member the fix added: the same steps run on the build before it.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Frames after a staged change before the glow is judged: the game lights its hover a frame after picking
    /// it (GUIManager.LateUpdate, GUIManager.cs:383-392).</summary>
    const int GlowSettleFrames = 3;

    readonly List<string> glowFaults = new();
    readonly List<string> glowNotRun = new();

    /// <summary>Where each hand (left, right) aims every frame of a glow case; null leaves its rotation alone.</summary>
    readonly Func<Vector3>[] glowAims = new Func<Vector3>[2];

    /// <summary>The stage of the running case: the eye, the level view and the tested hand's side, in the world.</summary>
    Vector3 glowEye,
        glowAhead,
        glowSide;

    IEnumerator GlowTakesStep()
    {
        glowFaults.Clear();
        glowNotRun.Clear();
        foreach (bool left in new[] { true, false })
        {
            foreach (bool touch in new[] { false, true })
            {
                string finger = touch ? "finger on the trigger" : "finger off";
                yield return GlowCase("a, " + finger, left, GlowAimed(left, touch));
                yield return GlowCase("c, " + finger, left, GlowHeadFallback(left, touch));
                yield return GlowCase("h, " + finger, left, GlowOwnArrow(left, touch));
                yield return GlowCase("j, " + finger, left, GlowEachOwn(left, touch));
            }
            yield return GlowCase("b", left, GlowSuitcase(left));
            yield return GlowCase("d", left, GlowOtherFist(left));
            yield return GlowCase("d2 slab", left, GlowRefusedSlab(left));
            yield return GlowCase("d2 too far", left, GlowRefusedFar(left));
            yield return GlowCase("e", left, GlowHandsBusy(left));
            yield return GlowCase("f", left, GlowWhileHanging(left));
            yield return GlowCase("g", left, GlowFarRope(left));
            yield return GlowCase("i", left, GlowPosed(left));
        }
        string skipped =
            glowNotRun.Count > 0 ? "NOT RUN: " + string.Join("; ", glowNotRun) : "every case ran";
        if (glowFaults.Count > 0)
            Fail($"{glowFaults.Count} parts failed: {string.Join(" | ", glowFaults)}; {skipped}");
        else
            Note(skipped);
    }

    /// <summary>Runs one part and keeps its verdict apart: a failure is listed and the step goes on, a fixture the level
    /// cannot give is listed as not run.</summary>
    IEnumerator GlowPart(string name, bool left, IEnumerator body)
    {
        yield return body;
        string who = $"({name}, {(left ? "left" : "right")})";
        if (!stepOk)
            glowFaults.Add($"{who} {failNote}");
        else if (stepSkip != null)
            glowNotRun.Add($"{who} {stepSkip}");
        stepOk = true;
        failNote = stepSkip = null;
    }

    /// <summary><see cref="GlowPart"/>, then hands open and empty and everything it spawned gone.</summary>
    IEnumerator GlowCase(string name, bool left, IEnumerator body)
    {
        yield return GlowPart(name, left, body);
        glowAims[0] = glowAims[1] = null;
        var c = Character.localCharacter;
        if (c.data.isRopeClimbing || c.data.isClimbing)
            yield return LetGoAll(c);
        yield return GripTo(true, 0f, 0.05f);
        yield return GripTo(false, 0f, 0.05f);
        yield return DropHeld();
        EmptyHotbar(c);
        Script(true).ThumbrestTouch = Script(false).ThumbrestTouch = false;
        Script(true).StickTouch = Script(false).StickTouch = false;
        Script(true).SkeletalCurls = Script(false).SkeletalCurls = null;
        Script(true).TriggerTouch = Script(false).TriggerTouch = true;
        SweepNewItems();
        Despawn();
        yield return Wait(0.1f);
        if (spawnedCase != null)
        {
            UnityEngine.Object.Destroy(spawnedCase.gameObject);
            UnityEngine.Object.Destroy(caseFloor);
            WarpToSpawn(c);
            yield return Wait(0.5f);
            yield return WaitFor(() => !c.warping, 3f);
            yield return Wait(1.5f);
        }
        // A cleanup that failed is this case's too.
        if (!stepOk)
            glowFaults.Add($"({name}, {(left ? "left" : "right")}) cleanup: {failNote}");
        stepOk = true;
        failNote = stepSkip = null;
    }

    // ---------------------------------------------------------------- stage

    /// <summary>Both open hands beside the head, aimed at the sky, no finger curls, thumbs on the rest (no thumbs-up),
    /// the head level. <paramref name="turn"/>: first toward open ground.</summary>
    IEnumerator GlowStage(bool left, bool touch, bool turn = true)
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        LookAtPoint(EyeNow() + Flat(rig.Head.forward) * 2f, exact: true);
        yield return Wait(0.3f);
        if (turn && !FaceOpenGround(c, rig))
        {
            WarpToSpawn(c);
            yield return Wait(0.5f);
            yield return WaitFor(() => !c.warping, 3f);
            yield return Wait(1.5f);
            if (!FaceOpenGround(c, rig))
            {
                Fail("setup: no open, level ground ahead, here or at the spawn");
                yield break;
            }
        }
        for (int h = 0; h < 2; h++)
        {
            bool hand = h == 0;
            ref var s = ref Script(hand);
            s.Grip = s.Trigger = 0f;
            s.TriggerTouch = touch;
            s.StickTouch = false;
            s.ThumbrestTouch = true;
            s.SkeletalCurls = null;
            HandBesideHead(hand);
        }
        GlowFrame(left);
        yield return GlowHold(0.4f);
        GlowFrame(left);
    }

    /// <summary>Reads the stage from where the player stands now and aims both hands at the sky.</summary>
    void GlowFrame(bool left)
    {
        var rig = VRRig.Instance;
        HeadFrame(out _, out var forward, out var right);
        glowEye = EyeNow();
        glowAhead = Flat(rig.Origin.TransformDirection(forward));
        glowSide = Flat(rig.Origin.TransformDirection(left ? -right : right));
        glowAims[0] = Sky(true, left);
        glowAims[1] = Sky(false, left);
        LookAtPoint(glowEye + glowAhead * 2f, exact: true);
    }

    /// <summary>Up, out to that hand's own side and a little back: about 28 degrees off straight up, where the game picks
    /// stuck items whatever the ray meets (Interaction.cs:165), and clear of the pick sphere of anything ahead.</summary>
    Func<Vector3> Sky(bool hand, bool tested) =>
        () =>
            VRRig.Instance.Aim(hand).position
            + (glowSide * (hand == tested ? 0.45f : -0.45f) + Vector3.up - glowAhead * 0.3f) * 3f;

    /// <summary>A stage point: metres to the tested hand's side, ahead and up from the eye.</summary>
    Vector3 GlowSpot(float side, float ahead, float up) =>
        glowEye + glowSide * side + glowAhead * ahead + Vector3.up * up;

    /// <summary>A still Apple in the air with its middle at the point; null after a <see cref="Fail"/>.</summary>
    Item GlowApple(Vector3 at)
    {
        var apple = SpawnTestItem(AppleFragment, at);
        if (apple != null)
            GlowPlace(apple, at);
        return apple;
    }

    static void GlowPlace(Item item, Vector3 at)
    {
        item.transform.position += at - CentreOf(item);
        if (item.rig != null)
            item.rig.position = item.transform.position;
        Physics.SyncTransforms();
    }

    void GlowAim(bool hand, Vector3 at) => glowAims[hand ? 0 : 1] = () => at;

    /// <summary>Turns both hands onto their targets, every frame of a case.</summary>
    void GlowPose()
    {
        for (int h = 0; h < 2; h++)
            if (glowAims[h] != null)
                AimHand(VRRig.Instance, h == 0, glowAims[h]());
    }

    IEnumerator GlowHold(float seconds, Func<bool> done = null)
    {
        for (float until = Now + seconds; Now < until; )
        {
            GlowPose();
            yield return null;
            if (done != null && done())
                yield break;
        }
    }

    IEnumerator GlowGrip(bool hand, float value)
    {
        float from = Script(hand).Grip;
        for (float start = Now, t = 0f; t < 1f; )
        {
            t = Mathf.Clamp01((Now - start) / 0.1f);
            Script(hand).Grip = Mathf.Lerp(from, value, t);
            GlowPose();
            yield return null;
        }
    }

    // ---------------------------------------------------------------- judging

    static bool Lit(Item item) => Glow(item) > 0.5f;

    /// <summary>What is wrong with the glow now, or null: the hover (unless <paramref name="anyHover"/>), one that must be
    /// lit and ones that must be dark.</summary>
    static string GlowFault(IInteractible hover, Item lit, bool anyHover, params Item[] dark)
    {
        if (!anyHover && !ReferenceEquals(Interaction.instance.currentHovered, hover))
            return $"the hover is not {Label(hover)}";
        if (lit != null && !Lit(lit))
            return $"{GlowWhere(lit)} is dark";
        foreach (var item in dark)
            if (Lit(item))
                return $"{GlowWhere(item)} glows";
        return null;
    }

    static string GlowWhere(Item item) =>
        F(
            $"{item.name} {Vector3.Angle(MainCamera.instance.transform.forward, CentreOf(item) - EyeNow()):0} deg off the look"
        );

    /// <summary>Judges every frame from <see cref="GlowSettleFrames"/> after now, for <paramref name="seconds"/>.</summary>
    IEnumerator GlowWatch(string when, float seconds, Func<string> fault)
    {
        int frame = 0;
        for (float until = Now + seconds; Now < until || frame <= GlowSettleFrames; frame++)
        {
            GlowPose();
            yield return null;
            if (frame < GlowSettleFrames || fault() is not { } wrong)
                continue;
            Fail(
                F(
                    $"{when}: {wrong} on frame {frame} (hovered {Label(Interaction.instance.currentHovered)}, the game lit {Label(GuiHovered(GUIManager.instance))}, previews L {Label(PhysicalInteraction.GripPreview(true))} R {Label(PhysicalInteraction.GripPreview(false))}, grips L {PhysicalInteraction.HandAction(true)} R {PhysicalInteraction.HandAction(false)})"
                )
            );
            yield break;
        }
    }

    /// <summary>The <paramref name="hand"/> grips: <paramref name="want"/> lands in it and <paramref name="stay"/>
    /// do not move.</summary>
    IEnumerator GlowTake(bool hand, Item want, params Item[] stay)
    {
        ushort id = want.itemID;
        yield return GlowGrip(hand, 1f);
        // A posed fist waits up to GripIntent.GestureMaxWait first.
        yield return GlowHold(2f, () => Gone(want) && HoldsId(id));
        // One Update, so the holding hand has been picked.
        yield return GlowHold(0.05f);
        int gone = 0;
        foreach (var item in stay)
            if (Gone(item))
                gone++;
        if (!Gone(want) || gone > 0 || !HoldsId(id) || LocalHold.ItemInLeftHand != hand)
            Fail(
                F(
                    $"the {(hand ? "left" : "right")} grip: its Apple gone {Gone(want)}, others gone {gone}, held {Label(HeldItem())} in the {(LocalHold.ItemInLeftHand ? "left" : "right")} hand; {PhysicalInteraction.LastGripNote}"
                )
            );
    }

    /// <summary>The game's own pick from the head camera, whatever a hand aims at. The override distance keeps the mod's
    /// patches out of the call.</summary>
    static IInteractible HeadSees()
    {
        var interaction = Interaction.instance;
        interaction.DoInteractableRaycasts(out var seen, interaction.distance);
        return seen;
    }

    /// <summary>The head on <paramref name="at"/>, both hands on their aims, until the turn has settled.</summary>
    IEnumerator GlowLook(Vector3 at)
    {
        LookAtPoint(at, exact: true);
        yield return GlowHold(0.7f);
    }

    /// <summary>Fails the setup unless the head's own ray meets <paramref name="want"/>.</summary>
    bool HeadOn(IInteractible want)
    {
        var seen = HeadSees();
        if (!ReferenceEquals(seen, want))
            Fail($"setup: the head sees {Label(seen)}, not {Label(want)}");
        return stepOk;
    }

    /// <summary>Fails the setup unless the hand's aim line meets <paramref name="want"/> first.</summary>
    bool AimOn(bool hand, Item want)
    {
        if (AimLineMeets(VRRig.Instance, hand, want, CentreOf(want)) is { } other)
            Fail($"setup: the {(hand ? "left" : "right")} aim line meets {other}");
        return stepOk;
    }

    // ---------------------------------------------------------------- cases

    /// <summary>(a) The head on one Apple, the open hand on another: the hand's glows and is taken.</summary>
    IEnumerator GlowAimed(bool left, bool touch)
    {
        yield return GlowStage(left, touch);
        if (!stepOk)
            yield break;
        var a = GlowApple(GlowSpot(0f, 1.3f, -0.1f));
        var b = GlowApple(GlowSpot(0.9f, 1.2f, -0.2f));
        if (a == null || b == null)
            yield break;
        GlowAim(left, CentreOf(b));
        yield return GlowLook(CentreOf(a));
        if (!HeadOn(a) || !AimOn(left, b))
            yield break;
        yield return GlowWatch("aimed at B, looking at A", 0.5f, () => GlowFault(b, b, false, a));
        if (stepOk)
            yield return GlowTake(left, b, a);
    }

    /// <summary>(c) Both hands at the sky: the head's Apple glows and either grip takes it.</summary>
    IEnumerator GlowHeadFallback(bool left, bool touch)
    {
        yield return GlowStage(left, touch);
        if (!stepOk)
            yield break;
        var a = GlowApple(GlowSpot(0f, 1.3f, -0.1f));
        if (a == null)
            yield break;
        yield return GlowLook(CentreOf(a));
        if (!HeadOn(a))
            yield break;
        yield return GlowWatch("both hands at the sky", 0.5f, () => GlowFault(a, a, false));
        if (stepOk)
            yield return GlowTake(left, a);
    }

    /// <summary>(b) A closed suitcase under the hand's aim, an Apple under the look: the suitcase is hovered, glows and
    /// keeps its glow through its hold. (b2) The same after the other fist closed at the sky: the ring is on the hand
    /// that holds.</summary>
    IEnumerator GlowSuitcase(bool left)
    {
        var source = SlowCaseSource();
        if (source == null)
        {
            SetupSkip("no Luggage to copy loaded");
            yield break;
        }
        yield return GlowStage(left, touch: true);
        if (!stepOk)
            yield break;
        yield return SpawnSlowCase(source, 0f);
        if (!stepOk)
            yield break;
        var lug = spawnedCase;
        var spots = new List<Vector3>();
        LevelSpotsBeside(lug, spots);
        if (spots.Count == 0)
        {
            Fail("setup: no level spot beside the test case");
            yield break;
        }
        yield return WarpTo(spots[0]);
        var rig = VRRig.Instance;
        rig.RotateYaw(
            Vector3.SignedAngle(
                Flat(rig.Head.forward),
                Flat(lug.Center() - rig.Head.position),
                Vector3.up
            )
        );
        yield return Wait(0.5f);
        yield return GlowStage(left, touch: true, turn: false);
        if (!stepOk)
            yield break;
        var a = GlowApple(GlowSpot(-0.5f, 1f, 0.1f));
        if (a == null)
            yield break;
        var renderers = lug.GetComponentsInChildren<Renderer>();
        // The solids' middle: the render centre lies over a LuggageClown's solid top (vr.82b), where the aim meets nothing.
        var at = SolidBounds(lug).center;
        GlowAim(left, at);
        yield return GlowLook(CentreOf(a));
        if (!HeadOn(a))
            yield break;
        var aim = rig.Aim(left);
        float reach =
            Interaction.instance.distance - Vector3.Distance(EyeNow(), aim.position) - 0.05f;
        if (
            !HandAim.FirstHit(
                Character.localCharacter,
                aim.position,
                aim.forward,
                reach,
                out var hit
            )
            || hit.collider.GetComponentInParent<Luggage>() != lug
        )
        {
            Fail(
                F(
                    $"setup: the aim line does not meet the case within {reach:0.00} m, its middle is {Vector3.Distance(aim.position, at):0.00} m off"
                )
            );
            yield break;
        }
        string Fault() =>
            GlowFault(lug, null, false, a) ?? (CaseLit(renderers) ? null : "the case is dark");
        yield return GlowPart("b, open hand", left, GlowWatch("aimed at the case", 0.5f, Fault));
        yield return GlowPart("b, hold", left, GlowCaseHold(left, lug, a, Fault, null));
        foreach (bool touch in new[] { true, false })
        {
            Script(!left).TriggerTouch = touch;
            Script(left).TriggerTouch = true;
            yield return GlowGrip(!left, 1f);
            yield return GlowPart(
                "b2, the other fist first, its finger " + (touch ? "on" : "off"),
                left,
                GlowCaseHold(left, lug, a, Fault, left ? 0 : 1)
            );
            yield return GlowGrip(!left, 0f);
            yield return GlowHold(0.2f);
        }
        yield return GlowPart("b3, a spent fist", left, GlowSpentFist(left, lug, a));
    }

    /// <summary>The case's highlight (Luggage.HoverEnter, Luggage.cs:173-187) on any renderer it writes.</summary>
    static bool CaseLit(Renderer[] renderers)
    {
        foreach (var r in renderers)
        {
            if (r == null)
                continue;
            r.GetPropertyBlock(glowBlock);
            if (glowBlock.GetFloat(Item.PROPERTY_INTERACTABLE) > 0.5f)
                return true;
        }
        return false;
    }

    /// <summary>The grip starts the case's hold, which keeps its glow; with <paramref name="ring"/> (0 left, 1 right) the
    /// hold's ring sits on that hand.</summary>
    IEnumerator GlowCaseHold(bool left, Luggage lug, Item stays, Func<string> fault, int? ring)
    {
        bool Holds() => ReferenceEquals(Interaction.instance.currentHeldInteractible, lug);
        yield return GlowGrip(left, 1f);
        yield return GlowHold(1f, Holds);
        int seen = 0,
            wrong = 0;
        if (!Holds())
            Fail(
                $"the grip did not start the case's hold, Apple gone {Gone(stays)}; {PhysicalInteraction.LastGripNote}"
            );
        else
            yield return GlowWatch(
                "holding the case",
                0.8f,
                () =>
                {
                    int on = HandWidgetsRuntime.RingHand;
                    if (on >= 0)
                        seen++;
                    if (on >= 0 && on != ring)
                        wrong++;
                    return Holds() ? fault() : "the hold ended";
                }
            );
        if (stepOk && Gone(stays))
            Fail("the grip on the case took the Apple");
        else if (stepOk && ring != null && (seen == 0 || wrong > 0))
            Fail($"the hold's ring: shown {seen} frames, {wrong} of them off the holding hand");
        yield return GlowGrip(left, 0f);
        yield return GlowHold(0.4f, () => !Holds());
        if (stepOk && Holds())
            Fail("the hold ran on after its hand opened");
    }

    /// <summary>(b3) A fist closed on the case by the look starts its hold; the look moves on to an Apple. The game has
    /// acted on that interact, so the fist takes nothing more and the Apple is dark.</summary>
    IEnumerator GlowSpentFist(bool left, Luggage lug, Item apple)
    {
        bool Holds() => ReferenceEquals(Interaction.instance.currentHeldInteractible, lug);
        glowAims[left ? 0 : 1] = Sky(left, left);
        yield return GlowLook(SolidBounds(lug).center);
        if (!HeadOn(lug))
            yield break;
        yield return GlowGrip(left, 1f);
        yield return GlowHold(1f, Holds);
        if (!Holds())
        {
            Fail(
                "setup: the look's grip did not start the hold; " + PhysicalInteraction.LastGripNote
            );
            yield break;
        }
        yield return GlowLook(CentreOf(apple));
        yield return GlowHovers(apple);
        if (!stepOk)
            yield break;
        yield return GlowWatch(
            "the spent fist looking at an Apple",
            0.5f,
            () => Gone(apple) ? "the spent fist took it" : GlowFault(apple, null, false, apple)
        );
    }

    /// <summary>(d) One hand on B, the other at the sky, the head on A: only B glows, also once the other fist has
    /// closed; that fist takes nothing, not even an Apple its aim sweeps over later, and the first grip takes B.</summary>
    IEnumerator GlowOtherFist(bool left)
    {
        yield return GlowStage(left, touch: true);
        if (!stepOk)
            yield break;
        var a = GlowApple(GlowSpot(0f, 1.3f, 0.3f));
        var b = GlowApple(GlowSpot(0.9f, 1.2f, -0.2f));
        var third = GlowApple(GlowSpot(-0.9f, 1.2f, -0.2f));
        if (a == null || b == null || third == null)
            yield break;
        GlowAim(left, CentreOf(b));
        yield return GlowLook(CentreOf(a));
        if (!HeadOn(a) || !AimOn(left, b))
            yield break;
        yield return GlowWatch("both open", 0.5f, () => GlowFault(b, b, false, a));
        if (!stepOk)
            yield break;
        string Taken() =>
            Gone(a) || Gone(b) || Gone(third) || HeldItem() != null
                ? $"the fist on nothing took something: {PhysicalInteraction.LastGripNote}"
                : null;
        yield return GlowGrip(!left, 1f);
        yield return GlowWatch(
            "the other fist closed at the sky",
            0.5f,
            () => Taken() ?? GlowFault(null, b, true, a)
        );
        if (!stepOk)
            yield break;
        GlowAim(!left, CentreOf(third));
        yield return GlowWatch("that fist swept over a third Apple", 0.7f, Taken);
        if (stepOk)
            yield return GlowTake(left, b, a, third);
    }

    /// <summary>(d2) The other hand closes on a slab too flat to climb while this one aims at an Apple: one refusal, and
    /// the Apple stays.</summary>
    IEnumerator GlowRefusedSlab(bool left)
    {
        if (!InteractConfig.Instance.PhysicalClimb)
        {
            SetupSkip("Interaction.GrabToClimb off");
            yield break;
        }
        yield return GlowStage(left, touch: true);
        if (!stepOk)
            yield break;
        var a = GlowApple(GlowSpot(0.15f, 1.3f, 0.3f));
        var b = GlowApple(GlowSpot(0.9f, 1.2f, -0.2f));
        if (a == null || b == null)
            yield break;
        GlowAim(left, CentreOf(b));
        var slab = GameObject.CreatePrimitive(PrimitiveType.Cube);
        slab.name = "PeakXR_TestSlab";
        slab.layer = LayerMask.NameToLayer("Map");
        // The case's own cleanup takes it with the Apples.
        spawned.Add(slab);
        var slope =
            Vector3.up * Mathf.Cos(40f * Mathf.Deg2Rad)
            - glowAhead * Mathf.Sin(40f * Mathf.Deg2Rad);
        var onSlope = GlowSpot(-0.4f, 0.5f, -0.4f);
        PlaceSlab(slab, onSlope, slope);
        // The hand looks along the arm, as the rest pose vr.48 grips with.
        glowAims[left ? 1 : 0] = null;
        HeadFrame(out var head, out _, out _);
        yield return MoveTo(!left, () => onSlope + slope * 0.03f, 0.3f);
        Script(!left).Rotation = HandLook(Script(!left).Position - head, Vector3.up);
        yield return GlowLook(CentreOf(a));
        if (HeadOn(a) && AimOn(left, b))
            yield return GlowRefused(!left, DenyReason.TooFlat, a, b);
    }

    /// <summary>(d2) The same with the other hand aimed at an Apple past the pointed reach: one "Too far".</summary>
    IEnumerator GlowRefusedFar(bool left)
    {
        yield return GlowStage(left, touch: true);
        if (!stepOk)
            yield break;
        var a = GlowApple(GlowSpot(0f, 1.3f, 0.3f));
        var b = GlowApple(GlowSpot(0.9f, 1.2f, -0.2f));
        var far = GlowApple(GlowSpot(-1f, 4.1f, 0f));
        if (a == null || b == null || far == null)
            yield break;
        GlowAim(left, CentreOf(b));
        GlowAim(!left, CentreOf(far));
        yield return GlowLook(CentreOf(a));
        if (!HeadOn(a) || !AimOn(left, b))
            yield break;
        yield return GlowHold(1f, () => ArmedItem(!left) == far);
        if (ArmedItem(!left) != far)
        {
            Fail(
                "setup: the far Apple never armed: " + PointPickup.Probe(!left, far, VRRig.Instance)
            );
            yield break;
        }
        yield return GlowRefused(!left, DenyReason.OutOfReach, a, b, far);
    }

    IEnumerator GlowRefused(bool hand, DenyReason reason, params Item[] stay) =>
        GlowRefusedPress(GlowGrip(hand, 1f), hand, reason, stay);

    IEnumerator GlowRefusedPress(IEnumerator press, bool hand, DenyReason reason, Item[] stay)
    {
        Affordance.ResetGate();
        int before = Affordance.Count;
        float mark = CueMark();
        yield return press;
        // Not seen: the head stays on its Apple.
        yield return ExpectCue(hand, reason, mark, 1f, seen: false);
        yield return GlowHold(0.4f);
        int cues = Affordance.Count - before;
        if (stepOk && cues != 1)
            Fail($"{cues} refusals for one press, {reason} among them");
        foreach (var item in stay)
            if (stepOk && Gone(item))
                Fail("the refused grip took an Apple");
        if (!stepOk)
            failNote += "; " + PhysicalInteraction.LastGripNote;
    }

    /// <summary>(e) Both hands on one item: the head's Apple is dark, since no grip takes it, and glows again once the
    /// hands are free.</summary>
    IEnumerator GlowHandsBusy(bool left)
    {
        yield return GlowStage(left, touch: true);
        if (!stepOk)
            yield break;
        var a = GlowApple(GlowSpot(0.5f, 1.2f, 0.2f));
        if (a == null)
            yield break;
        LookAtPoint(GlowSpot(-0.6f, 1f, -1.3f), exact: true);
        Item pick = null;
        // Not the RopeSpool: its own rope hangs 0.3 m before the eyes and stops the head's pick.
        foreach (var fragment in TwoHandItems)
            if (pick == null && fragment != "RopeSpool")
                pick = FindItem(SandboxActions.Items, fragment);
        yield return GiveAndHold(pick, left, judgeSlip: false);
        if (!stepOk)
            yield break;
        glowAims[0] = glowAims[1] = null;
        var held = HeldItem();
        ushort id = held.itemID;
        yield return GripTo(left, 1f, 0.1f);
        yield return MoveTo(
            !left,
            () => held != null ? held.Center() : VRRig.Instance.Hand(left).position,
            0.5f
        );
        yield return GripTo(!left, 1f, 0.1f);
        yield return Until(() => LocalHold.TwoHand, 2f, "setup: the second hand did not join");
        if (!stepOk)
            yield break;
        yield return GlowLook(CentreOf(a));
        if (!HeadOn(a))
            yield break;
        yield return GlowWatch(
            "both hands on " + pick.name,
            0.5f,
            () => LocalHold.TwoHand ? GlowFault(a, null, false, a) : "the join ended"
        );
        if (!stepOk)
            yield break;
        SnapshotItems();
        yield return GripTo(!left, 0f, 0.1f);
        yield return GripTo(left, 0f, 0.1f);
        yield return DropHeld();
        yield return WaitFor(() => NewItem(id) != null, 1f);
        if (NewItem(id) is { } dropped)
            DespawnOne(dropped.gameObject);
        HandBesideHead(true);
        HandBesideHead(false);
        glowAims[0] = Sky(true, left);
        glowAims[1] = Sky(false, left);
        yield return GlowHold(
            2f,
            () =>
                HeldItem() == null
                && PhysicalInteraction.HandAction(true) == GripPressAction.None
                && PhysicalInteraction.HandAction(false) == GripPressAction.None
        );
        yield return GlowHovers(a);
        if (stepOk)
            yield return GlowWatch("the hands free again", 0.5f, () => GlowFault(a, a, false));
    }

    IEnumerator GlowHovers(IInteractible want)
    {
        bool On() => ReferenceEquals(Interaction.instance.currentHovered, want);
        yield return GlowHold(3f, On);
        if (!On())
            Fail(
                $"setup: {Label(want)} never became the hover, {Label(Interaction.instance.currentHovered)} is"
            );
    }

    /// <summary>(f) One hand hangs on a rope and holds interact down: the free hand's grip takes nothing, so nothing glows
    /// for it, on its aim or under the look. With the feet down, and off the rope, it all does.</summary>
    IEnumerator GlowWhileHanging(bool left)
    {
        yield return GlowStage(left, touch: true);
        if (!stepOk)
            yield break;
        yield return HangRope();
        if (testRope == null)
            yield break;
        glowAims[left ? 1 : 0] = null;
        // Overhead, so the hold lifts the body off its feet.
        HeadFrame(out var head, out var forward, out var right);
        yield return MoveTrack(!left, head + forward * 0.3f + Vector3.up * 0.3f, 0.3f);
        yield return GrabRope(!left);
        if (!stepOk)
            yield break;
        var c = Character.localCharacter;
        yield return GlowHold(1f);
        yield return GlowHold(4f, () => c.data.avarageVelocity.sqrMagnitude < 0.01f);
        HeadFrame(out head, out forward, out right);
        var side = left ? -right : right;
        yield return MoveTrack(
            left,
            head + side * 0.35f + forward * 0.25f - Vector3.up * 0.1f,
            0.2f
        );
        if (!c.data.isRopeClimbing || GripIntent.OnFeet(c.data.isGrounded, c.data.sinceGrounded))
        {
            Fail(
                F(
                    $"setup: not hanging, on the rope {c.data.isRopeClimbing}, grounded {c.data.isGrounded} ({c.data.sinceGrounded:0.00} s)"
                )
            );
            yield break;
        }
        glowEye = EyeNow();
        var aimed = GlowApple(GlowSpot(1.1f, 0.8f, -0.2f));
        // Away from the rope, which hangs a hand's breadth before the eyes and stops the head's pick.
        var away = Flat(glowEye - NearestRopeSegment(glowEye, out _).position);
        var seen = GlowApple(glowEye + (away + glowSide * -0.5f).normalized * 1.2f);
        if (aimed == null || seen == null)
            yield break;
        GlowAim(left, CentreOf(aimed));
        yield return GlowHold(0.4f);
        if (!AimOn(left, aimed))
            yield break;
        yield return GlowLook(CentreOf(seen));
        if (!HeadOn(seen))
            yield break;
        yield return GlowWatch(
            "hanging by the other hand",
            0.5f,
            () =>
                PhysicalInteraction.GripPreview(left) is { } p
                    ? $"the free hand previews {Label(p)}"
                    : GlowFault(seen, null, false, aimed, seen)
        );
        if (stepOk)
        {
            yield return GlowGrip(left, 1f);
            yield return GlowHold(0.5f);
            if (Gone(aimed) || Gone(seen))
                Fail(
                    "the free grip took an Apple off the rope: " + PhysicalInteraction.LastGripNote
                );
            yield return GlowGrip(left, 0f);
        }
        yield return LetGoAll(c);
        if (!stepOk)
            yield break;
        yield return GlowPart("f, the feet down", left, GlowFeetDown(left));
        // The rope too: it hangs in the aim of the hand below.
        Despawn();
        yield return GlowStage(left, touch: true);
        if (!stepOk)
            yield break;
        var after = GlowApple(GlowSpot(0.9f, 1.2f, -0.2f));
        if (after == null)
            yield break;
        GlowAim(left, CentreOf(after));
        yield return GlowHold(0.5f);
        yield return GlowWatch("standing again", 0.5f, () => GlowFault(after, after, false));
        if (stepOk)
            yield return GlowTake(left, after);
    }

    /// <summary>(f) The other hand on the rope with the feet on the ground: an Apple that glows for the free hand's aim is
    /// taken there too.</summary>
    IEnumerator GlowFeetDown(bool left)
    {
        yield return GlowStage(left, touch: true, turn: false);
        if (!stepOk)
            yield break;
        // A fresh, nearer one, ending at about the hips: 0.7 m ahead, its low part is mostly past the hand's reach.
        Despawn();
        yield return HangRope(segments: 11f, ahead: 0.4f);
        if (testRope == null)
            yield break;
        var c = Character.localCharacter;
        glowAims[left ? 1 : 0] = null;
        // Low on the rope, where taking it lifts the body off nothing.
        HeadFrame(out var head, out var forward, out _);
        yield return MoveTrack(!left, head + forward * 0.3f + Vector3.down * 0.8f, 0.3f);
        yield return GrabRope(!left);
        if (!stepOk)
        {
            // The rope swings: some runs give no low hold in reach. The grab itself is judged overhead, above.
            SetupSkip("no low hold on the rope: " + failNote);
            stepOk = true;
            yield break;
        }
        yield return GlowHold(1f);
        yield return GlowHold(4f, () => c.data.avarageVelocity.sqrMagnitude < 0.01f);
        if (!c.data.isGrounded)
        {
            SetupSkip("a low hold on the rope lifted the body off the ground");
            yield return LetGoAll(c);
            yield break;
        }
        // Clear of the rope: within the grab radius of it the free grip takes the rope (ClimbHands.Claimer).
        HeadFrame(out head, out forward, out var right);
        yield return MoveTrack(
            left,
            head + (left ? -right : right) * 0.45f + forward * 0.1f - Vector3.up * 0.1f,
            0.2f
        );
        glowEye = EyeNow();
        var apple = GlowApple(GlowSpot(1.1f, 0.8f, -0.2f));
        if (apple == null)
            yield break;
        GlowAim(left, CentreOf(apple));
        yield return GlowHold(0.5f);
        bool glowed = ReferenceEquals(PhysicalInteraction.GripPreview(left), apple);
        yield return GlowGrip(left, 1f);
        yield return GlowHold(1.5f, () => Gone(apple));
        if (Gone(apple) != glowed)
            Fail(
                $"the Apple glowed {glowed}, taken {Gone(apple)}, still on the rope {c.data.isRopeClimbing}; {PhysicalInteraction.LastGripNote}"
            );
        yield return GlowGrip(left, 0f);
        yield return LetGoAll(c);
        yield return DropHeld();
        EmptyHotbar(c);
    }

    /// <summary>(g) A rope past the hand's reach, an Apple under the look beside it: with the index straight the hand's
    /// grip takes the rope, so the Apple is dark, also while the other fist is closed; with the finger on the trigger it
    /// takes the Apple, which glows (#281).</summary>
    IEnumerator GlowFarRope(bool left)
    {
        if (!InteractConfig.Instance.PhysicalGrab)
        {
            SetupSkip("Interaction.PhysicalGrab off: the gaze grab is the rope grab");
            yield break;
        }
        yield return GlowStage(left, touch: false);
        if (!stepOk)
            yield break;
        yield return HangRope(ahead: 1.5f);
        if (testRope == null)
            yield break;
        var stand = Feet(Character.localCharacter);
        yield return GlowPart(
            "g, index straight",
            left,
            GlowRopeTaken(left, stand, otherFist: false)
        );
        yield return GlowPart(
            "g, the other fist closed",
            left,
            GlowRopeTaken(left, stand, otherFist: true)
        );
        foreach (bool squeeze in new[] { false, true })
            yield return GlowPart(
                squeeze ? "g, a half-closed squeeze" : "g, a half-closed fist",
                left,
                GlowRopeRefused(left, stand, squeeze)
            );
        yield return GlowRopeLeft(left, stand);
    }

    /// <summary>The index straight at the far rope, but the middle finger never closes far enough to point: the fist
    /// takes nothing and says "Too far" once, also when it opens again at once.</summary>
    IEnumerator GlowRopeRefused(bool left, Vector3 stand, bool squeeze)
    {
        yield return GlowRopeStage(left, touch: false, stand);
        if (!stepOk)
            yield break;
        Script(left).SkeletalCurls = CurlsHalfPoint;
        yield return GlowHold(0.2f);
        if (PhysicalInteraction.GripPreview(left) is not RopeSegment)
        {
            Fail("setup: the hand does not preview the rope");
            yield break;
        }
        yield return GlowRefusedPress(
            squeeze ? GlowSqueeze(left) : GlowGrip(left, 1f),
            left,
            DenyReason.OutOfReach,
            new[] { glowRopeApple }
        );
        if (stepOk && Character.localCharacter.data.isRopeClimbing)
            Fail("the refused fist took the rope");
        DespawnOne(glowRopeApple != null ? glowRopeApple.gameObject : null);
    }

    /// <summary>Index straight, the middle finger short of <see cref="GripIntent.IsPointing"/>.</summary>
    static readonly float[] CurlsHalfPoint = { 0.75f, 0f, 0.4f, 0.9f, 0.9f };

    /// <summary>Closed and open again well inside <c>GripIntent.PointWait</c>.</summary>
    IEnumerator GlowSqueeze(bool hand)
    {
        yield return GlowGrip(hand, 1f);
        yield return GlowGrip(hand, 0f);
    }

    /// <summary>Back off the line to where the rope was hung, the rope still there, one hand on a segment of it and the
    /// look on a fresh Apple beside it (<see cref="glowRopeApple"/>).</summary>
    IEnumerator GlowRopeStage(bool left, bool touch, Vector3 stand)
    {
        glowRopeApple = null;
        var c = Character.localCharacter;
        Script(true).Grip = Script(false).Grip = 0f;
        if (c.data.isRopeClimbing)
        {
            yield return Wait(0.2f);
            c.refs.climbing.StopAnyClimbing();
        }
        if (FlatDistance(Feet(c), stand) > 0.2f)
            yield return WarpTo(stand);
        yield return GlowStage(left, touch, turn: false);
        if (!stepOk)
            yield break;
        var segment = AimRopeSegment(glowAhead);
        if (segment == null)
        {
            Fail("setup: no climbable rope segment in the game's reach");
            yield break;
        }
        glowAims[left ? 0 : 1] = () =>
            segment != null ? segment.position : glowEye + glowAhead * 2f;
        var toRope = Flat(segment.position - glowEye);
        // Turned to the other hand's side, clear of the aiming hand's line.
        var beside = Quaternion.AngleAxis(left ? 35f : -35f, Vector3.up) * toRope;
        glowRopeApple = GlowApple(glowEye + beside * 1.3f + Vector3.up * 0.1f);
        if (glowRopeApple == null)
            yield break;
        yield return GlowLook(CentreOf(glowRopeApple));
        HeadOn(glowRopeApple);
    }

    Item glowRopeApple;

    IEnumerator GlowRopeTaken(bool left, Vector3 stand, bool otherFist)
    {
        yield return GlowRopeStage(left, touch: false, stand);
        if (!stepOk)
            yield break;
        var apple = glowRopeApple;
        var c = Character.localCharacter;
        if (otherFist)
            yield return GlowGrip(!left, 1f);
        yield return GlowWatch(
            "the index straight at a far rope",
            0.5f,
            () =>
                PhysicalInteraction.GripPreview(left) is RopeSegment s && s.rope == testRope
                    ? GlowFault(null, null, true, apple)
                    : "the hand does not preview the rope"
        );
        if (!stepOk)
            yield break;
        yield return GlowGrip(left, 1f);
        yield return GlowHold(2f, () => c.data.isRopeClimbing);
        if (!c.data.isRopeClimbing || Gone(apple))
            Fail(
                $"the pointed grip: climbing the rope {c.data.isRopeClimbing}, Apple gone {Gone(apple)}; {PhysicalInteraction.LastGripNote}"
            );
        DespawnOne(apple != null ? apple.gameObject : null);
    }

    IEnumerator GlowRopeLeft(bool left, Vector3 stand)
    {
        yield return GlowRopeStage(left, touch: true, stand);
        if (!stepOk)
            yield break;
        var apple = glowRopeApple;
        yield return GlowWatch(
            "the finger on the trigger at a far rope",
            0.5f,
            () => GlowFault(apple, apple, false)
        );
        if (!stepOk)
            yield break;
        yield return GlowTake(left, apple);
        if (stepOk && Character.localCharacter.data.isRopeClimbing)
            Fail("the grip took the rope too");
    }

    /// <summary>(h) An arrow in the player's own body is what the game answers for an empty aim (Interaction.cs:180-189,
    /// :269-272): no hand's target, so the head's Apple glows and is taken, and the arrow stays in.</summary>
    IEnumerator GlowOwnArrow(bool left, bool touch)
    {
        yield return GlowStage(left, touch);
        if (!stepOk)
            yield break;
        var a = GlowApple(GlowSpot(0f, 1.3f, -0.1f));
        if (a == null)
            yield break;
        yield return GlowLook(CentreOf(a));
        var c = Character.localCharacter;
        var arrow = StickArrow(c, out var why);
        if (arrow == null)
        {
            SetupSkip("arrow part: " + why);
            yield break;
        }
        try
        {
            yield return GlowHold(0.2f);
            yield return GlowWatch(
                "an arrow in the body",
                0.5f,
                () =>
                    ReferenceEquals(PhysicalInteraction.GripPreview(true), arrow)
                    || ReferenceEquals(PhysicalInteraction.GripPreview(false), arrow)
                        ? "a hand aimed at the sky previews the arrow"
                        : GlowFault(a, a, false)
            );
            if (stepOk)
                yield return GlowTake(left, a);
            if (stepOk && !arrow.stuckIn)
                Fail("the grip pulled the arrow");
        }
        finally
        {
            if (arrow != null && arrow.stuckIn)
                c.refs.afflictions.RemoveThorn(arrow, removedByPlayer: false);
        }
    }

    /// <summary>The one arrow stuck in the local body at a spot the game answers for both hands' present aims, over 0.3 m
    /// from both hands, outside their pinch. Null with the reason when none fits. The caller takes it out.</summary>
    static ThornOnMe StickArrow(Character c, out string why)
    {
        var rig = VRRig.Instance;
        var a = c.refs.afflictions;
        foreach (var thorn in a.physicalThorns)
            if (thorn != null && thorn.stuckIn && thorn.isArrow)
                a.RemoveThorn(thorn, removedByPlayer: false);
        int free = 0,
            near = 0,
            refused = 0;
        for (int i = 0; i < a.physicalThorns.Count; i++)
        {
            var arrow = a.physicalThorns[i];
            if (arrow == null || arrow.stuckIn || !arrow.isArrow)
                continue;
            free++;
            var at = arrow.transform.position;
            if (
                Vector3.Distance(at, rig.Hand(true).position) < 0.3f
                || Vector3.Distance(at, rig.Hand(false).position) < 0.3f
            )
            {
                near++;
                continue;
            }
            a.AddThorn(1, (ushort)i);
            if (!arrow.stuckIn)
                refused++;
            else if (
                ReferenceEquals(PickAlongAim(rig, true), arrow)
                && ReferenceEquals(PickAlongAim(rig, false), arrow)
            )
            {
                why = null;
                return arrow;
            }
            else
                a.RemoveThorn(arrow, removedByPlayer: false);
        }
        why =
            $"none of {free} free arrow spots is the game's answer for both aims ({near} at a hand, {refused} refused; {BodyState(c)})";
        return null;
    }

    /// <summary>The game's raw pick from the hand's present aim.</summary>
    static IInteractible PickAlongAim(VRRig rig, bool left)
    {
        var interaction = Interaction.instance;
        var aim = rig.Aim(left);
        float reach = interaction.distance - Vector3.Distance(EyeNow(), aim.position);
        var swap = CameraSwap.Begin(aim.position, aim.rotation);
        try
        {
            interaction.DoInteractableRaycasts(out var picked, reach);
            return picked;
        }
        finally
        {
            CameraSwap.Restore(null, swap);
        }
    }

    /// <summary>(i) A hand held as for a thumbs-up promises what its fist takes once the pose's wait is over: its own
    /// aim's Apple, not the head's. The hand stands as in vr.446; all reads and the press lie inside the 2.5 s the pose
    /// lasts from the thumb's touch (<c>EmoteGestures.ThumbLiftWindow</c>).</summary>
    IEnumerator GlowPosed(bool left)
    {
        if (!Emotes.EmotesFeature.Gestures.Value)
        {
            SetupSkip("posed part: Emotes.GestureEmotes off");
            yield break;
        }
        yield return GlowStage(left, touch: false);
        if (!stepOk)
            yield break;
        HeadFrame(out var head, out var forward, out var right);
        var side = left ? -right : right;
        SetHand(left, head + forward * 0.4f + side * 0.1f + Vector3.down * 0.2f);
        Script(left).ThumbrestTouch = false;
        var a = GlowApple(GlowSpot(-0.5f, 1.2f, 0.2f));
        var b = GlowApple(GlowSpot(0.5f, 1.5f, -0.2f));
        if (a == null || b == null)
            yield break;
        yield return GlowLook(CentreOf(a));
        var level = CentreOf(b);
        bool posed = false;
        foreach (float up in new[] { 0f, 0.15f, -0.15f })
        {
            GlowPlace(b, level + Vector3.up * up);
            GlowAim(left, CentreOf(b));
            Script(left).StickTouch = true;
            yield return GlowHold(0.2f);
            Script(left).StickTouch = false;
            yield return GlowHold(0.1f);
            posed = Emotes.GestureEmotes.ThumbPosed(left);
            if (posed)
                break;
        }
        if (!posed)
        {
            var hand = VRRig.Instance.Hand(left).position;
            Fail(
                F(
                    $"setup: the hand never read as posed, {Vector3.Dot(hand - EyeNow(), glowAhead):0.000} m ahead of the eyes, {EyeNow().y - hand.y:0.000} m under them"
                )
            );
            yield break;
        }
        if (!HeadOn(a) || !AimOn(left, b))
            yield break;
        yield return GlowWatch(
            "in the thumbs-up pose",
            0.5f,
            () =>
                !Emotes.GestureEmotes.ThumbPosed(left) ? "setup: the pose ended"
                : ReferenceEquals(PhysicalInteraction.GripPreview(left), b)
                    ? GlowFault(b, b, false, a)
                : "the hand does not preview its Apple"
        );
        if (stepOk)
            yield return GlowTake(left, b, a);
    }

    /// <summary>(j) Each hand on its own Apple: both glow, whichever the hover is on, and the tested grip takes its own.
    /// On the build before the fix both finger poses fail: with the finger off, both glow and are taken (#270), but
    /// neither aimed Apple is the hover.</summary>
    IEnumerator GlowEachOwn(bool left, bool touch)
    {
        yield return GlowStage(left, touch);
        if (!stepOk)
            yield break;
        var own = GlowApple(GlowSpot(0.9f, 1.2f, -0.2f));
        var others = GlowApple(GlowSpot(-0.9f, 1.2f, -0.2f));
        if (own == null || others == null)
            yield break;
        bool dominant = VRInput.LeftHanded;
        var first = dominant == left ? others : own;
        var second = dominant == left ? own : others;
        GlowAim(!dominant, CentreOf(first));
        yield return GlowLook(GlowSpot(0f, 1.2f, -1.2f));
        if (!AimOn(!dominant, first))
            yield break;
        yield return GlowWatch(
            "one hand aimed",
            0.3f,
            () => GlowFault(first, first, false, second)
        );
        if (!stepOk)
            yield break;
        GlowAim(dominant, CentreOf(second));
        yield return GlowHovers(second);
        if (!stepOk || !AimOn(dominant, second))
            yield break;
        yield return GlowWatch(
            "each hand on its own",
            0.5f,
            () => GlowFault(second, first, false) ?? GlowFault(second, second, false)
        );
        if (stepOk)
            yield return GlowTake(left, own, others);
    }

    // ---------------------------------------------------------------- feeding by look

    /// <summary>
    /// dummy.look-feed: the game feeds whoever its hover is on (Interaction.cs:91, Item.cs:1039-1050), and that stays the
    /// head's look (#429). Part 1: the free hand's aim on the friend, the look elsewhere: no feed starts, with or without
    /// that hand's trigger. Part 2: the look on the friend, the free hand on an Apple: the Apple glows for the hand, and
    /// its trigger, held through the cast, feeds the friend and leaves the Apple.
    /// </summary>
    IEnumerator LookFeed()
    {
        yield return FreeHands();
        if (!stepOk)
            yield break;
        yield return FetchFood(i => IsFood(i) && i.canUseOnFriend);
        if (!stepOk || stepSkip != null)
            yield break;
        var item = HeldItem();
        cpItemId = item.itemID;
        bool left = LocalHold.ItemInLeftHand;
        bool free = !left;
        yield return CarryFoodBack(left);
        yield return WalkTo(HostCenter, 1.2f, true);
        if (!stepOk)
            yield break;
        var host = Host();
        yield return MpToHostFront(host);
        if (!stepOk || stepSkip != null)
            yield break;
        yield return CarryFoodBack(left);
        // From nearer than 1.2 m the game's wide pick meets the friend 80 degrees off the look.
        yield return FeedStep(1.3f);
        if (stepSkip != null)
            yield break;
        try
        {
            Script(free).ThumbrestTouch = true;
            HandBesideHead(free);
            yield return HandAimStartsNoFeed(host, item, free);
            if (stepOk && stepSkip == null)
                yield return LookFeeds(host, item, free);
        }
        finally
        {
            glowAims[0] = glowAims[1] = null;
            Script(free).ThumbrestTouch = false;
            Script(free).Trigger = 0f;
            Script(free).Grip = 0f;
            // The Apple FistLeavesFeed pocketed.
            EmptyHotbar(Character.localCharacter);
        }
    }

    IEnumerator HandAimStartsNoFeed(Character host, Item item, bool free)
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var friend = host.refs.interactible;
        glowAims[free ? 0 : 1] = () => HostPart(host, BodypartType.Torso);
        // Level past the friend's side, clear of the game's 0.5 m wide pick (Interaction.cs:9, :241), which met them on
        // every look down beside them, and still facing them enough for its feed angle (CharacterInteractible.cs:151-171).
        string seen = "";
        bool ready = false;
        foreach (float yaw in new[] { 70f, -70f, 80f, -80f })
        {
            var toward =
                Quaternion.AngleAxis(yaw, Vector3.up) * Flat(host.Center - rig.Head.position);
            LookAtPoint(EyeNow() + toward * 2f, exact: true);
            yield return GlowHold(0.7f);
            var aim = rig.Aim(free);
            float reach = Interaction.instance.distance - Vector3.Distance(EyeNow(), aim.position);
            bool aimed =
                HandAim.FirstHit(c, aim.position, aim.forward, reach, out var hit)
                && hit.collider.GetComponentInParent<CharacterInteractible>() == friend;
            bool feedable = friend.IsInteractible(c);
            var looked = HeadSees();
            ready = aimed && feedable && !ReferenceEquals(looked, friend);
            seen += F(
                $"{yaw:0} deg: aim on the friend {aimed}, feedable {feedable}, the head sees {Label(looked)}; "
            );
            if (ready)
                break;
        }
        if (!ready)
        {
            SetupSkip("no look off a friend the free hand aims at: " + seen);
            yield break;
        }
        int view = host.photonView.ViewID;
        int feeds = FeedsFor(view);
        string Fault() =>
            HeldItem() != item ? "the food left the hand"
            : PhysicalInteraction.GripPreview(free) is { } p ? $"the free hand previews {Label(p)}"
            : ItemGestures.BestCharacter(Interaction.instance) != null
                ? "the aimed friend is the game's feed target"
            : FeedsFor(view) > feeds ? "a feed started"
            : null;
        yield return GlowWatch("the free hand aimed at the friend", 0.5f, Fault);
        if (!stepOk)
            yield break;
        Script(free).TriggerTouch = true;
        Script(free).Trigger = 1f;
        yield return GlowWatch("with its trigger held", 0.5f, Fault);
        Script(free).Trigger = 0f;
        yield return GlowHold(2f, () => item == null || !item.isUsingSecondary);
        if (stepOk && (item == null || item.isUsingSecondary))
            Fail("the use on nobody never ended");
    }

    IEnumerator LookFeeds(Character host, Item item, bool free)
    {
        var c = Character.localCharacter;
        var friend = host.refs.interactible;
        Vector3 Chest() => HostPart(host, BodypartType.Torso);
        GlowFrame(free);
        var apple = GlowApple(GlowSpot(0.9f, 0.8f, -0.2f));
        if (apple == null)
            yield break;
        GlowAim(free, CentreOf(apple));
        yield return GlowLook(Chest());
        if (!AimOn(free, apple))
            yield break;
        bool OnFriend() =>
            ReferenceEquals(ItemGestures.BestCharacter(Interaction.instance), friend);
        yield return GlowWatch(
            "looking at the friend, the free hand on an Apple",
            0.5f,
            () =>
                !OnFriend() ? "the friend is not the feed target"
                : ReferenceEquals(PhysicalInteraction.GripPreview(free), apple)
                    ? GlowFault(null, apple, true)
                : "the free hand does not preview its Apple"
        );
        if (!stepOk)
            yield break;
        yield return FistLeavesFeed(friend, free, apple);
        if (!stepOk)
            yield break;
        // The first one is in a pocket.
        apple = GlowApple(GlowSpot(0.9f, 0.8f, -0.2f));
        if (apple == null)
            yield break;
        yield return GlowHold(0.3f);
        float before = c.data.lastConsumedItem;
        bool Fed() => c.data.lastConsumedItem != before;
        bool cast = false;
        Script(free).TriggerTouch = true;
        Script(free).Trigger = 1f;
        for (
            float until = Now + GameTiming.Budget(GameTiming.FeedSeconds(item), 1f);
            Now < until && !Fed() && stepOk;

        )
        {
            LookAtPoint(Chest(), exact: true);
            GlowPose();
            yield return null;
            if (Fed())
                break;
            bool casting = item != null && item.isUsingSecondary;
            if (cast && !casting)
                Fail("the feed was cancelled");
            else if (!OnFriend())
                Fail("the feed target left the friend");
            cast |= casting;
        }
        Script(free).Trigger = 0f;
        if (stepOk && !Fed())
            Fail($"not fed, the cast started {cast}");
        else if (stepOk && Gone(apple))
            Fail("the trigger or the feed took the Apple");
        else if (stepOk)
            Note("the look fed the friend while the free hand's Apple glowed");
        yield return WaitFor(() => HeldItem() != item, 2f);
    }

    /// <summary>The free fist pockets its Apple through the game's interact (<c>Interaction.GrabToPickUp</c> off, so no
    /// hand grab) and stays closed with a second one on its aim: the friend looked at stays the feed target.</summary>
    IEnumerator FistLeavesFeed(CharacterInteractible friend, bool free, Item apple)
    {
        if (!Plugin.Settings.TryGetEntry<bool>("Interaction", "GrabToPickUp", out var grab))
        {
            Fail("setup: no Interaction.GrabToPickUp setting");
            yield break;
        }
        bool was = grab.Value;
        OnRestore(() => grab.Value = was);
        grab.Value = false;
        var at = CentreOf(apple);
        yield return GlowHold(0.2f);
        yield return GlowGrip(free, 1f);
        yield return GlowHold(2f, () => Gone(apple));
        if (!Gone(apple))
            Fail("the free fist did not pocket its Apple: " + PhysicalInteraction.LastGripNote);
        var second = stepOk ? GlowApple(at) : null;
        if (second != null)
        {
            yield return GlowHold(0.2f);
            yield return GlowWatch(
                "the fist still closed, a second Apple on its aim",
                0.5f,
                () =>
                    Gone(second) ? "the closed fist took the second Apple"
                    : !ReferenceEquals(ItemGestures.BestCharacter(Interaction.instance), friend)
                        ? "the friend is not the feed target"
                    : null
            );
            DespawnOne(second.gameObject);
        }
        yield return GlowGrip(free, 0f);
        grab.Value = was;
        yield return GlowHold(0.3f);
    }
}
