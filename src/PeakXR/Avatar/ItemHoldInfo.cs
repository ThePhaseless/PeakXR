using System.Collections.Generic;
using System.Diagnostics;
using PeakXR.Core;
using PeakXR.UI.Passport;
using UnityEngine;
using MainKey = (
    int,
    (int, int, int),
    PeakXR.Core.LeftPlane,
    (int, int, int),
    (int, int, int),
    bool
);
using NVector3 = System.Numerics.Vector3;

namespace PeakXR.Avatar;

/// <summary>
/// Hold profile (handedness, grip preset), shape and grip points of a held item. The profile comes from
/// <see cref="ItemHoldTable"/>: known names first, else traits read from the item's components and size, so new
/// items from future game versions still get a sensible profile. Profiles and shapes are cached per item id; the grip
/// fit (close-in shifts, left hold, second-grip line) per item id and drawn scale; grip transforms and the forearm
/// guards' results per instance, so each driver keeps its own.
/// </summary>
internal sealed class ItemHoldInfo
{
    public HoldProfile Profile;
    public bool Edible;

    /// <summary>A launcher that fires along its own +Z barrel (the shooters HandAim.TryBarrel aims): two hands lay
    /// it along the two-hand axis while the support hand is ahead (<see cref="AimMath.LauncherAim"/>).</summary>
    public bool Aimed;

    /// <summary>Its use goes along its own +Z, as HandAim.TryBarrel casts it: an <see cref="Aimed"/> launcher's barrel
    /// or a piton's blade. The hold turns that axis onto the hand's aim (<c>Interaction.AimHoldAlignment</c>).</summary>
    public bool Barrel;

    /// <summary>The side a person turns to their eyes to look at the item (a face, a dial, a cover), in the item's
    /// frame (Core <see cref="ItemFront"/>, docs/research/item-fronts.csv); false for an item whose use fixes how it
    /// is held, one with no such side, or one the table does not know.</summary>
    public bool HasFront;
    public Vector3 Front;

    /// <summary>A pack (any <see cref="Backpack"/>): it hangs from the fist by its top (Core <see cref="PackStrap"/>,
    /// <see cref="PackTop"/>), in either hand, the left the plain mirror; it has no second grip and no front turn, and
    /// <see cref="Front"/> only aims it outward.</summary>
    internal bool Strap;

    private Vector3 strapTop;

    /// <summary>A pack's collider corners in its item frame (<see cref="PackFeet"/>); null for any other item.</summary>
    internal Vector3[] StrapFeet;

    /// <summary>The drawn meshes' bounds in the item's own frame (the grips' preview hands are inactive by then,
    /// HandVisual.cs:9). Zero size when the item draws nothing.</summary>
    public Vector3 BoundsMin;
    public Vector3 BoundsMax;

    /// <summary>Item children named <c>Hand_R</c>/<c>Hand_L</c>: where vanilla puts the hands
    /// (<c>CharacterItems.GetItemPosRight</c>, CharacterItems.cs:879). The game's own grips, for the game baselines;
    /// the hold uses the effective ones (<see cref="GripLocal"/>, <see cref="SecondGripLocal"/>). The transforms are
    /// never moved: vanilla peers read them (CharacterItems.cs:859-907).</summary>
    public Transform GripRight;
    public Transform GripLeft;

    /// <summary>
    /// World position of the secondary hand's grip on the bound item: the effective <c>Hand_L</c> for a right-primary
    /// hold, where the left hold puts it for a left-primary one (<see cref="HoldLocal"/>), where it is drawn
    /// (<see cref="HeldItemScale.ToVisual"/>). False without a second grip (<see cref="HasSecondGrip"/>).
    /// </summary>
    public bool SecondGrip(bool primaryLeft, out Vector3 world)
    {
        world = default;
        if (!HasSecondGrip || !SecondOffered(primaryLeft))
            return false;
        // A book's free hand takes its own live edge, as authored: its edges never mirror (plan assumption 9a).
        var local = IsBook
            ? BookPoint(BookHold.Edge, !primaryLeft)
            : HoldLocal(SecondGripLocal, primaryLeft, primaryGrip: false);
        world = HeldItemScale.ToVisual(item, item.transform.TransformPoint(local));
        return true;
    }

    /// <summary>The second point resolves for the free hand of the <paramref name="primaryLeft"/> hold
    /// (<see cref="GripHands.Resolve"/>): a point that is <see cref="GripTake.None"/> for it is not offered, so it
    /// shows no ring and takes no snap. A book's free hand has its own edge, unless the book is
    /// <see cref="BookPosedAway"/>.</summary>
    private bool SecondOffered(bool primaryLeft) =>
        IsBook ? !BookPosedAway : GripHands.Resolve(SecondSide, !primaryLeft) != GripTake.None;

    /// <summary>The local holder's open Guidebook: vanilla (Guidebook.cs:176-182) or HandBook.PoseGuidebook moves
    /// <c>bookTransform</c> off its rest, while the book points stay in the item frame through the rest matrix
    /// (<see cref="BookGripEntry.BookRestInItem"/>). A second grip there would sit in empty air, so none is offered and
    /// the press is refused (<see cref="JoinRefusedAt"/>). Books only: a single-page guidebook keeps its plain second
    /// grip.</summary>
    internal bool BookPosedAway =>
        IsBook
        && item is Guidebook { isOpen: true } g
        && g.holderCharacter != null
        && g.holderCharacter.IsLocal;

    /// <summary>
    /// World ends of the segment the secondary hand may close on (<see cref="SecondLineHold"/>), where the item is
    /// drawn (<see cref="HeldItemScale.ToVisual"/>). Both ends are the same point on an item with a single grip. False
    /// without a second grip.
    /// </summary>
    public bool SecondLineWorld(bool primaryLeft, out Vector3 a, out Vector3 b)
    {
        if (!SecondLineHold(primaryLeft, out a, out b))
            return false;
        a = HeldItemScale.ToVisual(item, item.transform.TransformPoint(a));
        b = HeldItemScale.ToVisual(item, item.transform.TransformPoint(b));
        return true;
    }

    /// <summary>
    /// Where a secondary hand at <paramref name="world"/> (as drawn) closes on the bound item, as drawn: the world
    /// form of <see cref="SecondSpotHold"/>. False without a second grip.
    /// </summary>
    internal bool SecondSpotWorld(bool primaryLeft, Vector3 world, out Vector3 spot)
    {
        spot = default;
        if (item == null)
            return false;
        var t = item.transform;
        var local = t.InverseTransformPoint(HeldItemScale.FromVisual(item, world));
        if (!SecondSpotHold(primaryLeft, local, out var s))
            return false;
        spot = HeldItemScale.ToVisual(item, t.TransformPoint(s));
        return true;
    }

    /// <summary>The main fist at <paramref name="choice"/> along <see cref="Fit.MainU"/> from the second hand's stick
    /// <paramref name="hull"/> fist.</summary>
    private float MainT(in Fit f, in StickHull hull, bool primaryLeft, sbyte choice)
    {
        var main =
            HoldLocal(f.MainFist, primaryLeft, primaryGrip: true)
            + (choice == 0 ? 0f : ChosenAlong(primaryLeft, choice)) * f.MainU;
        return Vector3.Dot(main - hull.Fist, f.MainU);
    }

    /// <summary>Self-test vr.596: whether the second hand's stick of the <paramref name="primaryLeft"/> hold has room
    /// below and above the main fist at the current choice, as <see cref="SecondSpotHold"/> reads it (Core
    /// <see cref="GripAlong.SecondOnStick"/>). False without a stick.</summary>
    internal bool StickRoom(bool primaryLeft, out bool below, out bool above)
    {
        below = above = false;
        if (item == null || !hasAlong)
            return false;
        ref readonly var f = ref Left();
        var hull = primaryLeft ? f.HullL : f.HullR;
        if (!hull.Ok)
            return false;
        float mainT = MainT(in f, in hull, primaryLeft, Choice);
        const float clear = TwoHandPose.LineMainClear;
        below = hull.Lo <= Mathf.Min(hull.Hi, mainT - clear);
        above = Mathf.Max(hull.Lo, mainT + clear) <= hull.Hi;
        return true;
    }

    /// <summary>
    /// Where a secondary hand whose bone is at <paramref name="hand"/> (this hold's item frame, game size) closes, as
    /// a second-hand bone position at game size: on a stick whose main grip was chosen off the default, and on a
    /// parasol's whole shaft, the point of the stick at least <see cref="TwoHandPose.LineMainClear"/> from the main
    /// fist on the hand's side (Core <see cref="GripAlong.SecondOnStick"/>; the other side when the hand's has no
    /// room); else the nearest point of <see cref="SecondLineHold"/>. No reach rule: callers keep their own. False
    /// without a second grip.
    /// </summary>
    internal bool SecondSpotHold(bool primaryLeft, Vector3 hand, out Vector3 spot)
    {
        spot = default;
        if (IsBook)
        {
            // The nearer offered point: the free hand's own edge, or the tray while the main point leaves it free.
            if (!HasSecondGrip || !SecondOffered(primaryLeft))
                return false;
            spot = BookPoint(BookSecondHold(hand, primaryLeft), !primaryLeft);
            return true;
        }
        if (!SecondLineHold(primaryLeft, out var a, out var b))
            return false;
        spot = TwoHandPose.NearestOnLine(hand.N(), a.N(), b.N()).U();
        if (!hasAlong)
            return true;
        sbyte choice = Choice;
        // The left hold takes the stick along u at the default grip too where its mirror turns u (a tilted named
        // plane, FireWood): else the spot would swing at the first hand change (A5).
        if (
            choice == 0
            && !alongEntry.SecondAbove
            && !(primaryLeft && Left().LeftLineOff > LeftLineOffMax)
        )
            return true;
        ref readonly var f = ref Left();
        var hull = primaryLeft ? f.HullL : f.HullR;
        if (!hull.Ok)
            return true;
        var u = f.MainU;
        float handT = Vector3.Dot(hand - hull.Bone, u);
        float mainT = MainT(in f, in hull, primaryLeft, choice);
        float t = GripAlong.SecondOnStick(
            handT,
            hull.Lo,
            hull.Hi,
            mainT,
            TwoHandPose.LineMainClear
        );
        if (float.IsNaN(t))
            t = GripAlong.SecondOnStick(
                handT >= mainT ? mainT - 0.001f : mainT,
                hull.Lo,
                hull.Hi,
                mainT,
                TwoHandPose.LineMainClear
            );
        // No room either side of the main fist: the walked line's point stands.
        if (!float.IsNaN(t))
            spot = hull.Bone + t * u;
        return true;
    }

    /// <summary>
    /// #452: how far to draw the free hand's bone at <paramref name="bone"/>, turned <paramref name="boneRot"/> (both in
    /// this hold's item frame as drawn about <paramref name="pivot"/> at <paramref name="s"/>), so its fist rests
    /// <see cref="TwoHandPose.FistClear"/> off the drawn surface: Core <see cref="TwoHandPose.FistOut"/> over the
    /// fist's way off the surface, the wrist's, and back along the hand. Every join the hold takes, snapped or on the
    /// body, asks it. Zero, with <paramref name="how"/> saying why, on a book (its free hand holds the edge), without
    /// a rig, while the drawn shrink is applied, with nothing measured, a fist already clear or no way that clears.
    /// <paramref name="gap"/> is the fist's gap as it closed and <paramref name="seated"/> after the shift; NaN when
    /// not measured.
    /// </summary>
    internal Vector3 SecondFistOut(
        HandRig freeRig,
        Vector3 bone,
        Quaternion boneRot,
        Vector3 pivot,
        float s,
        out float gap,
        out float seated,
        out string how
    )
    {
        gap = seated = float.NaN;
        if (item == null || freeRig == null)
        {
            how = "not measured: no item or hand rig";
            return Vector3.zero;
        }
        if (IsBook)
        {
            how = "a book: its free hand holds the edge";
            return Vector3.zero;
        }
        // A guard only: the join runs in physics ticks, when the item is at game size.
        if (HeldItemScale.Scaled(item))
        {
            how = "not measured: the item is drawn shrunk right now";
            return Vector3.zero;
        }
        var fist = bone + Fist(freeRig, Vector3.zero, boneRot);
        gap = DrawnGap(fist, pivot, s, out var fistNear);
        _ = DrawnGap(bone, pivot, s, out var boneNear);
        // Allocated here: a join runs once, not per frame.
        var ways = new[] { (fist - fistNear).N(), (bone - boneNear).N(), (bone - fist).N() };
        var shift = TwoHandPose
            .FistOut(fist.N(), ways, p => DrawnGap(p.U(), pivot, s), out int way)
            .U();
        seated = DrawnGap(fist + shift, pivot, s);
        how = way switch
        {
            0 => "out the fist's way off the surface",
            1 => "out the wrist's way off the surface",
            2 => "back along the hand",
            _ when float.IsNaN(gap) || float.IsInfinity(gap) => "not measured: no surface",
            _ when gap >= TwoHandPose.FistClear => "clear as it closed",
            _ => System.FormattableString.Invariant(
                $"no way clears within {TwoHandPose.OutMaxRun:0.00} m"
            ),
        };
        return shift;
    }

    /// <summary>
    /// The segment the secondary hand may close on in this hold's item frame (game size, second-hand bone positions):
    /// a launcher's fore-grip line for this holding hand (<see cref="ForeGrip"/>), else the walked
    /// <see cref="SecondLine"/> mapped through <see cref="HoldLocal"/>. False without a second grip.
    /// </summary>
    internal bool SecondLineHold(bool primaryLeft, out Vector3 a, out Vector3 b) =>
        SecondLineHold(primaryLeft, out a, out b, out _);

    /// <inheritdoc cref="SecondLineHold(bool, out Vector3, out Vector3)"/>
    /// <param name="fore">The segment is the fore-grip line (self-test vr.504).</param>
    internal bool SecondLineHold(bool primaryLeft, out Vector3 a, out Vector3 b, out bool fore)
    {
        fore = false;
        a = b = default;
        if (!SecondOffered(primaryLeft) || !SecondLine(out a, out b))
            return false;
        if (IsBook)
        {
            // The free hand's own edge as a single point, never mirrored: the open spine sits at x = -0.2, off the
            // books' x = 0 left-hold plane.
            a = b = BookPoint(BookHold.Edge, !primaryLeft);
            return true;
        }
        if (hasFore && ForeEnds(primaryLeft, out var fa, out var fb))
        {
            a = fa;
            b = fb;
            fore = true;
            return true;
        }
        a = HoldLocal(a, primaryLeft, primaryGrip: false);
        b = HoldLocal(b, primaryLeft, primaryGrip: false);
        return true;
    }

    /// <summary>The fore-grip line of the <paramref name="primaryLeft"/> hold, clipped by
    /// <see cref="ForeGrip.Range"/> to the span ahead of where that hand's fist is drawn on the item: moved back by
    /// its barrel slide (<see cref="BarrelSlide"/>) and, on the local player's shrunk item, mapped to game size about
    /// the pivot. False while unmeasured or when no span is left.</summary>
    private bool ForeEnds(bool primaryLeft, out Vector3 a, out Vector3 b)
    {
        a = b = default;
        ref readonly var f = ref Left();
        var line = primaryLeft ? f.ForeL : f.ForeR;
        if (!line.Ok)
            return false;
        // The drawn item is s times its size about the pivot and the hand is not: the fist and the slide, measured on
        // the drawn pose, sit 1/s as far along the game-size item.
        float s = HeldItemScale.Factor(item);
        if (
            !ForeGrip.Range(
                line.PivotZ + (line.FistZ - line.PivotZ) / s,
                BarrelSlide(primaryLeft) / s,
                foreEntry.AheadNear,
                foreEntry.AheadFar,
                foreEntry.MuzzleZ,
                BoundsMin.z,
                BoundsMax.z,
                out float lo,
                out float hi
            )
        )
            return false;
        // Unclamped: a range reaching behind ZA (a large slide) carries the line on straight, never shortens it.
        float span = line.ZB - line.ZA;
        a = Vector3.LerpUnclamped(line.A, line.B, (lo - line.ZA) / span);
        b = Vector3.LerpUnclamped(line.A, line.B, (hi - line.ZA) / span);
        return true;
    }

    /// <summary>How far the <paramref name="left"/> hand's hold slides the bound item forward (<see cref="SlideBarrel"/>):
    /// this instance's guard, else what the driver published for the local player's item, else none.</summary>
    private float BarrelSlide(bool left)
    {
        ref var slot = ref Slot(left);
        if (slot.Keyed && slot.Id == item.itemID && slot.HasSlide)
            return slot.Slide;
        if (localSlideItem != item)
            return 0f;
        return left ? localSlideLeft : localSlideRight;
    }

    // The barrel slide the local player's driver applies per hand (PublishLocalSlide): PhysicalInteraction's and the
    // self-tests' instances never slide the item themselves.
    private static Item localSlideItem;
    private static float localSlideLeft;
    private static float localSlideRight;

    /// <summary>The local player's driver hands on the barrel slide it applied to <paramref name="item"/> in the
    /// <paramref name="left"/> hand this frame (0 when none), so every instance's fore-grip line follows the drawn
    /// item.</summary>
    internal static void PublishLocalSlide(Item item, bool left, float slide)
    {
        if (localSlideItem != item)
        {
            localSlideItem = item;
            localSlideLeft = localSlideRight = 0f;
        }
        if (left)
            localSlideLeft = slide;
        else
            localSlideRight = slide;
    }

    /// <summary>The item offers a second grip, its <c>Hand_L</c> or the one <see cref="GripMove"/> gives it: vanilla
    /// never joins a left hand to a <c>rightHandOnly</c> item (CharacterItems.cs:641-651), and the dagger's
    /// <c>Hand_L</c> sits 0.5 m off it. Never a pack, which hangs from its strap (<see cref="Strap"/>). Reads no fit:
    /// the fit itself asks it.</summary>
    internal bool HasSecondGrip =>
        item != null
        && !item.rightHandOnly
        && !Strap
        && (
            book != null
            || GripLeft != null
            || (hasMove && moveEntry.Second != SecondGripKind.Game && GripRight != null)
        );

    /// <summary>The second grip in the item frame for a right-primary hold at game size: <c>Hand_L</c>, or the grip
    /// <see cref="SecondKind"/> names, plus its close-in shift; else the effective primary grip. Right-primary frame;
    /// for a book (the live left edge), hand-aware callers use <see cref="BookPoint"/>/<see cref="BookRotFor"/>.</summary>
    internal Vector3 SecondGripLocal
    {
        get
        {
            if (!HasSecondGrip)
                return GripLocal;
            if (IsBook)
                return BookPoint(BookHold.Edge, forLeft: true);
            SecondBase(SecondKind, out var pos, out _);
            return pos + LeftGripShift;
        }
    }

    /// <summary>The second grip's rotation in the item frame, right-primary frame like <see cref="SecondGripLocal"/>:
    /// <c>Hand_L</c>'s, or the mirrored <c>Hand_R</c> pose's (<see cref="SecondKind"/>); else the holding grip's.
    /// Right-primary frame; for a book, hand-aware callers use <see cref="BookPoint"/>/<see cref="BookRotFor"/>.</summary>
    internal Quaternion SecondGripRotLocal
    {
        get
        {
            if (!HasSecondGrip)
                return GripRotLocal;
            if (IsBook)
                return BookRotFor(BookHold.Edge, forLeft: true);
            SecondBase(SecondKind, out _, out var rot);
            return rot;
        }
    }

    /// <summary>Where the free hand takes the bound item: the game's <c>Hand_L</c>, or a <see cref="GripMove"/>
    /// second grip. A moved main grip's second grip waits for its fit and goes back to <c>Hand_L</c> when the guard
    /// drops the move.</summary>
    internal SecondGripKind SecondKind
    {
        get
        {
            if (item == null || !hasMove)
                return SecondGripKind.Game;
            if (!moveEntry.Moves)
                return moveEntry.Second;
            return Left().Moved ? moveEntry.Second : SecondGripKind.Game;
        }
    }

    /// <summary>The second grip of <paramref name="kind"/> as the game authors grips (item frame, game size, no
    /// close-in shift): <c>Hand_R</c> mirrored for the free hand (GripMove.MirroredHandR, GripMove.OppositeRim), else
    /// <c>Hand_L</c>. Reads only the item's transforms and bounds, never the fit.</summary>
    private void SecondBase(SecondGripKind kind, out Vector3 pos, out Quaternion rot)
    {
        var inv = Quaternion.Inverse(item.transform.rotation);
        var grip = GripLeft != null ? GripLeft : GripRight;
        pos = grip.localPosition;
        rot = inv * grip.rotation;
        if (kind == SecondGripKind.Game || GripRight == null)
            return;
        var p = GripRight.localPosition.N();
        var r = (inv * GripRight.rotation).N();
        if (kind == SecondGripKind.MirroredHandR)
            GripMove.MirroredHandR(ref p, ref r);
        else if (
            BoundsMax == BoundsMin
            || !GripMove.OppositeRim(
                p,
                r,
                ((BoundsMin + BoundsMax) * 0.5f).N(),
                ThinAxis(BoundsMax - BoundsMin),
                out p,
                out r
            )
        )
            return;
        pos = p.U();
        rot = r.U();
    }

    /// <summary>The unit axis of the shortest side of <paramref name="size"/>: a disc's thin axis.</summary>
    private static NVector3 ThinAxis(Vector3 size) =>
        size.x <= size.y && size.x <= size.z ? NVector3.UnitX
        : size.y <= size.z ? NVector3.UnitY
        : NVector3.UnitZ;

    /// <summary>
    /// The segment of the item frame (right-primary hold, game size) the second hand may close on: the walked
    /// second-grip line on a stick or pole, else both ends at <see cref="SecondGripLocal"/>. False without a second
    /// grip.
    /// </summary>
    internal bool SecondLine(out Vector3 a, out Vector3 b)
    {
        a = b = default;
        if (!HasSecondGrip)
            return false;
        if (IsBook)
        {
            // The free hand's edge in the right-primary frame: the left edge, one point.
            a = b = BookPoint(BookHold.Edge, forLeft: true);
            return true;
        }
        ref readonly var f = ref Left();
        if (f.HasLine)
        {
            a = f.LineA;
            b = f.LineB;
        }
        else
            a = b = SecondGripLocal;
        return true;
    }

    /// <summary>
    /// A grip point of the item as the game authored it for a right-primary hold (<c>Hand_R</c> for the holding hand,
    /// <c>Hand_L</c> for the second) where this hold has it: reflected across the item's left-hold plane and shifted
    /// back onto the item for a left-primary hold (<see cref="LeftHold"/>).
    /// </summary>
    public Vector3 HoldLocal(Vector3 gameLocal, bool primaryLeft, bool primaryGrip) =>
        primaryGrip
            ? HoldLocal(gameLocal, MainSide, primaryLeft, primaryGrip: true)
            : HoldLocal(gameLocal, SecondSide, !primaryLeft, primaryGrip: false);

    /// <summary>
    /// A grip point of <paramref name="side"/>, authored in the right-primary frame, where the
    /// <paramref name="takerLeft"/> hand takes it (<see cref="GripHands.Resolve"/>): unchanged as authored, reflected
    /// across the item's left-hold plane plus <c>Shift</c> (<paramref name="primaryGrip"/>) or <c>SecondShift</c> when
    /// mirrored. A point that resolves <see cref="GripTake.None"/> comes back unchanged: callers gate on it first.
    /// </summary>
    public Vector3 HoldLocal(Vector3 point, in GripSide side, bool takerLeft, bool primaryGrip)
    {
        if (item == null)
            return point;
        // The strap carry (GripHands.Strap: either hand, as authored) is no reflection across the left-hold plane: the
        // holding hand takes its own strap point, which for the left is the plain mirror across x = 0, once
        // (PackStrap.StrapOf).
        if (Strap)
            return PackStrap.StrapOf(primaryGrip ? takerLeft : !takerLeft, point.N()).U();
        if (GripHands.Resolve(side, takerLeft) != GripTake.Mirrored)
            return point;
        ref readonly var left = ref Left();
        return LeftHold.Reflect(point.N(), left.Mirror).U()
            + (primaryGrip ? left.Shift : left.SecondShift);
    }

    /// <summary>The main point's hand option: a pack's <see cref="GripHands.Strap"/> (#257), the move's, the chosen grip
    /// along a stick's, else <see cref="GripHands.Main"/>. Never consulted for a book, whose callers take the book
    /// branch first.</summary>
    internal GripSide MainSide =>
        Strap ? GripHands.Strap
        : hasMove ? moveEntry.Side
        : hasAlong ? alongEntry.Side
        : GripHands.Main;

    /// <summary>The second point's hand option: the fore line's, else the second kind's. The kind the entry names, not
    /// <see cref="SecondKind"/>, so a side never reads the fit; every kind's side is <see cref="GripHands.Second"/>
    /// today.</summary>
    internal GripSide SecondSide =>
        hasFore
            ? foreEntry.Side
            : GripHands.SecondSide(hasMove ? moveEntry.Second : SecondGripKind.Game);

    /// <summary>How far this hold's fist (the holding hand's with <paramref name="primaryGrip"/>, else the second
    /// hand's: the controller origin with that hand's bone on the effective grip) is from the item's drawn surface
    /// (the table; colliders when the item has no matching entry), metres; NaN without that grip, anything to measure
    /// or the fit. Self-test vr.244.</summary>
    internal float HoldGap(bool primaryLeft, bool primaryGrip)
    {
        if (IsBook)
            return BookHoldGap(primaryLeft, primaryGrip);
        var rig = HandRig.Built(!primaryGrip);
        if (item == null || rig == null || (primaryGrip ? GripRight == null : !HasSecondGrip))
            return float.NaN;
        if (!FitReady || HeldItemScale.Scaled(item))
            return float.NaN;
        var fist = primaryGrip
            ? Fist(rig, GripLocal, GripRotLocal)
            : Fist(rig, SecondGripLocal, SecondGripRotLocal);
        float gap = Gap(HoldLocal(fist, primaryLeft, primaryGrip), out _);
        return float.IsInfinity(gap) ? float.NaN : gap;
    }

    /// <summary><see cref="HoldGap"/> on a book: the taker's own fist on its point as authored (the chosen hold for the
    /// main hand, the free hand's own edge for the second), with no mirror.</summary>
    private float BookHoldGap(bool primaryLeft, bool primaryGrip)
    {
        bool taker = primaryGrip ? primaryLeft : !primaryLeft;
        var rig = HandRig.Built(taker);
        if (rig == null || !FitReady || HeldItemScale.Scaled(item))
            return float.NaN;
        var h = primaryGrip ? ChoiceHold : BookHold.Edge;
        float gap = Gap(Fist(rig, BookPoint(h, taker), BookRotFor(h, taker)), out _);
        return float.IsInfinity(gap) ? float.NaN : gap;
    }

    /// <summary>The bound item's grip fit is measured (or needs none) for its current drawn scale; until then the
    /// hold uses the game grips and the plain mirror.</summary>
    internal bool FitReady => item != null && Left().Ready;

    /// <summary>The bound item's fit is in but its main line is still being walked (<see cref="MainWalk"/>): a choice
    /// read now would be the default grip's.</summary>
    internal bool MainLinePending => item != null && Left().MainPending;

    /// <summary>Every left-hold plane put the left forearm deeper than the guard limit at the default drawn size, where
    /// the plane is chosen, so the gap rules' choice stands (self-test vr.504).</summary>
    internal bool LeftPlanesOut => item != null && Left().PlanesOut;

    /// <summary>The left hold's forearm depth on its plane as the fit's straight forearm reads it (self-test vr.504,
    /// beside the drawn arm's); NaN unmeasured.</summary>
    internal float LeftPlaneDepth => item != null && Left().Ready ? Left().PlaneDepth : float.NaN;

    /// <summary>The close-in shift of <c>Hand_R</c> in the item frame (<see cref="GripFit"/>); zero for most
    /// items.</summary>
    internal Vector3 RightShift => item != null ? Left().RightShift : Vector3.zero;

    /// <summary>The close-in shift of the second grip in the item frame; zero for most items.</summary>
    internal Vector3 LeftGripShift => item != null ? Left().LeftGripShift : Vector3.zero;

    /// <summary>The bound item's main grip moved by <see cref="GripMove"/> (self-test vr.504): its fist target, the
    /// turn off the game's rotation in degrees, and whether the guard dropped the move. False without a move, while
    /// unmeasured, or dropped.</summary>
    internal bool MovedGrip(out Vector3 target, out float turn, out bool dropped)
    {
        target = default;
        turn = 0f;
        dropped = false;
        if (item == null || !hasMove || !moveEntry.Moves)
            return false;
        ref readonly var f = ref Left();
        target = moveEntry.Fist.U();
        turn = f.MoveTurn;
        dropped = f.MoveDropped;
        return f.Moved;
    }

    /// <summary>Past this many degrees that the left hold's mirror turns u, the left default spot follows u
    /// (<see cref="SecondSpotHold"/>).</summary>
    private const float LeftLineOffMax = 5f;

    /// <summary>Self-test vr.504: whether the bound item's move drops at game size, as a peer draws the item
    /// (measured fresh, not cached). False when the item has none or cannot be fitted now.</summary>
    internal bool DropsAtGameSize(out bool move)
    {
        move = false;
        if (item == null || !hasMove || !moveEntry.Moves || !CanFit())
            return false;
        // The move is settled before the main line: a walk this starts fills the shared lines and patches no fit.
        move = MeasureFit(1f).MoveDropped;
        startedWalk = null;
        return true;
    }

    /// <summary>
    /// Self-test vr.504: whether the bound item's left plane is independent of the size it is first fitted at. With
    /// the plane forgotten, fits at the drawn size then game size, and again game size then the drawn size, must all
    /// take one plane; <paramref name="note"/> gives the four. False when it cannot be fitted now.
    /// </summary>
    internal bool PlaneOrderHolds(out bool same, out string note)
    {
        same = true;
        note = null;
        if (item == null || GripRight == null || !CanFit())
            return false;
        float drawn = HeldItemScale.Factor(item);
        planeCache.Forget(item.itemID);
        var a = MeasureFit(drawn).Plane;
        var b = MeasureFit(1f).Plane;
        planeCache.Forget(item.itemID);
        var c = MeasureFit(1f).Plane;
        var d = MeasureFit(drawn).Plane;
        startedWalk = null;
        same = a == b && b == c && c == d;
        note = System.FormattableString.Invariant(
            $"x{drawn:0.00} then x1 {a}/{b}, x1 then x{drawn:0.00} {c}/{d}"
        );
        return true;
    }

    /// <summary>The bound item's front and back differ, so its left hold keeps the side facing the player (self-test
    /// notes).</summary>
    internal bool LeftHasFront => item != null && Left().Front;

    /// <summary>What the bound item's named left plane breaks (its far end, the forearm limit), or null (vr.504).</summary>
    internal string LeftNamedProblem => item != null ? Left().NamedProblem : null;

    /// <summary>The left hold's plane shows the player the same side of the item as the right hold, within a right
    /// angle (<see cref="MirrorPlane.KeepsFront"/>): false for the half turn and a plane leaning like it.</summary>
    internal bool LeftKeepsFront => item == null || Left().Mirror.KeepsFront;

    /// <summary>The plane the bound item's left hold mirrors across (self-test notes).</summary>
    internal LeftPlane LeftPlaneUsed => item != null ? Left().Plane : LeftPlane.Origin;

    /// <summary>The bound item's far end means nothing in the left hold: it has no long axis, or the hold turns it round
    /// across a plane the item is even about, where that end looks the same as the other (self-test vr.244 skips its
    /// far-end check then).</summary>
    internal bool LeftTurnsEnd
    {
        get
        {
            if (item == null || GripRight == null)
                return false;
            if (!Left().LongAxis)
                return true;
            ref readonly var left = ref Left();
            var grip = (IsBook ? HoldPivot(false) : GripLocal).N();
            return LeftHold.TurnsEnd(left.Mirror, grip, FarEndLocal(grip.U()).N());
        }
    }

    /// <summary>The bound item's end away from <paramref name="from"/> (item frame): on the drawn surface's spheres
    /// (Core <see cref="DrawnSurface.FarEnd"/>), a full entry's or a far-end-only one's (#263: the parasols' and the
    /// checkpoint flag's box face lies about 0.2 m off the tip), the drawn box's end when the table cannot be read.</summary>
    internal Vector3 FarEndLocal(Vector3 from)
    {
        surface ??= new ItemSurface();
        return surface.Ready(item) || surface.FarEndReady(item)
            ? surface.FarEnd(BoundsMin, BoundsMax, from)
            : HeldItemShape.FarEnd(BoundsMin.N(), BoundsMax.N(), from.N()).U();
    }

    /// <summary>Self-tests vr.504 and vr.244: a world point's gap to the bound item's drawn surface, as the hold
    /// reads it (<see cref="Gap(Vector3, out Vector3)"/>), with the nearest point in world and whether the table
    /// answered (false: the colliders).</summary>
    internal float SurfaceGapWorld(Vector3 world, out Vector3 nearestWorld, out bool onTable)
    {
        var t = item.transform;
        float gap = Gap(t.InverseTransformPoint(world), out var closest, out onTable);
        nearestWorld = t.TransformPoint(closest);
        return gap;
    }

    /// <summary>Why the bound item's drawn-surface entry does not match the game, or null (vr.504 fails on it).</summary>
    internal string SurfaceMismatch => item != null ? ItemSurface.MismatchFor(item) : null;

    /// <summary>What the bound item's hold readings measure (<see cref="ItemSurface.SourceFor"/>).</summary>
    internal string SurfaceSource => item != null ? ItemSurface.SourceFor(item) : null;

    /// <summary>Why the last reading of a table item fell back on the colliders, or null.</summary>
    internal string SurfaceFallback => surface?.LastFallback;

    /// <summary>The holding hand's grip in the item frame for this hold, the chosen one (<see cref="Choice"/>): the
    /// pivot the item is drawn smaller about.</summary>
    public Vector3 HoldPivot(bool primaryLeft)
    {
        if (IsBook)
            return BookPoint(ChoiceHold, primaryLeft);
        var side = MainSide;
        var pivot =
            GripHands.Resolve(side, primaryLeft) == GripTake.None
                ? NoMainPoint(primaryLeft)
                : HoldLocal(GripLocal, side, primaryLeft, primaryGrip: true);
        sbyte choice = Choice;
        if (choice == 0)
            return pivot;
        return pivot + ChosenAlong(primaryLeft, choice) * Left().MainU;
    }

    /// <summary>
    /// The holding fist (the controller origin with the hand bone on <see cref="GripLocal"/>) in the item frame: an item
    /// drawn smaller about it keeps whatever is at the fist in the fist (#286, the Passport's edge). The left fist is the
    /// exact reflection of the right one, since the left rig is the right one mirrored in bone x
    /// (<see cref="GripMove.MirrorAcross"/>). A book, or no right rig or grip, takes <see cref="HoldPivot"/>; when the
    /// guard drops the move or the fit is not in (one rig built) it is the game fist or the grip, and vr.504 then fails
    /// loudly through its move-dropped and through-the-palm clauses.
    /// </summary>
    internal Vector3 FistPivot(bool primaryLeft)
    {
        var rig = HandRig.Built(false);
        if (IsBook || rig == null || GripRight == null)
            return HoldPivot(primaryLeft);
        return HoldLocal(Fist(rig, GripLocal, GripRotLocal), primaryLeft, primaryGrip: true);
    }

    /// <summary>No main point resolves for the <paramref name="primaryLeft"/> hand (plan assumption 2; no table entry
    /// does this): it keeps the reflected game grip, logged once per item.</summary>
    private Vector3 NoMainPoint(bool primaryLeft)
    {
        if (noMainLogged.Add(item.itemID * 2 + (primaryLeft ? 1 : 0)))
            Plugin.Log.LogInfo(
                $"[avatar] grip side {item.name}: no point for {(primaryLeft ? "left" : "right")}"
            );
        return HoldLocal(GripLocal, GripHands.Main, primaryLeft, primaryGrip: true);
    }

    private static readonly HashSet<int> noMainLogged = new();

    /// <summary>The bound item has book grips (Core <see cref="BookGrip"/>: the Book of Bones and the double-page
    /// Guidebook): an outer edge per hand and the tray, live from the cover bones, in place of the game's corner
    /// grips. Every book caller takes its book branch before <see cref="MainSide"/>/<see cref="SecondSide"/>.</summary>
    internal bool IsBook => item != null && book != null;

    /// <summary>The bound book's covers are opening or closing (<see cref="BookAnchors.Moving"/>).</summary>
    internal bool BookMoving => IsBook && anchors.Moving;

    /// <summary>The book hold the main hand's choice names.</summary>
    private BookHold ChoiceHold => Choice == 1 ? BookHold.Tray : BookHold.Edge;

    /// <summary>
    /// Where the <paramref name="forLeft"/> hand bone sits on the bound book's <paramref name="hold"/>: its own live
    /// edge (for the left hand the right edge's mirror, Core <see cref="BookGrip.LeftOf"/>) or the tray
    /// (<see cref="BookAnchors"/>), plus the fist seated on the drawn book (Core
    /// <see cref="BookGripEntry.HandOffset"/> at <see cref="HeldItemScale.Factor"/>). Item frame, game size, as
    /// authored for that hand: no book point mirrors. Zero when the item is no book.
    /// </summary>
    internal Vector3 BookPoint(BookHold hold, bool forLeft)
    {
        if (!IsBook)
            return Vector3.zero;
        anchors.Points(out var r, out var l, out var t, out _);
        var anchor =
            hold == BookHold.Tray ? t
            : forLeft ? l
            : r;
        return anchor + book.HandOffset(hold, forLeft, HeldItemScale.Factor(item)).U();
    }

    /// <summary>The bound book's live centre between its two outer edges (item frame, game size), which the two hands'
    /// points (the right edge and its mirror) mark only within BookOfBones' 0.0065 m centre offset; zero when the item
    /// is no book.</summary>
    internal Vector3 BookCentre
    {
        get
        {
            if (!IsBook)
                return Vector3.zero;
            anchors.Points(out _, out _, out _, out var c);
            return c;
        }
    }

    /// <summary>The <paramref name="forLeft"/> hand's rotation on the bound book's <paramref name="hold"/>, item
    /// frame, as drawn: the right-frame grip (Core <see cref="BookGripEntry.BoneRotation"/> from <c>Hand_R</c>, through
    /// the right rig's controller grip; with no rig built yet, the game's rotation, as items keep before
    /// <c>MeasureFit</c>) for the
    /// right hand, its <see cref="GripMove.MirroredHandR"/> for the left, which the driver's left mirror gives (both
    /// books' width axis lies on the x = 0 left-hold plane's normal, book-grips.md).</summary>
    internal Quaternion BookRotFor(BookHold hold, bool forLeft)
    {
        if (!IsBook)
            return Quaternion.identity;
        var grip = GripRight != null ? GripRight : GripLeft;
        var game =
            grip != null
                ? Quaternion.Inverse(item.transform.rotation) * grip.rotation
                : Quaternion.identity;
        // Through the controller grip, as MovedRotation turns a moved grip: the right rig's bone sits lr off it, and the
        // left takes the right's mirror below.
        var rig = HandRig.Built(false);
        var r = game.N();
        if (rig != null)
        {
            rig.ControllerToBone(out _, out var lr);
            r = book.BoneRotation(hold, game.N(), lr.N());
        }
        if (forLeft)
        {
            var p = NVector3.Zero;
            GripMove.MirroredHandR(ref p, ref r);
        }
        return r.U();
    }

    /// <summary>The tray is offered to the free hand of the <paramref name="primaryLeft"/> hold: it resolves for that
    /// hand and the main hand's point is not exclusive (plan assumption 6).</summary>
    private bool TrayOffered(bool primaryLeft) =>
        GripHands.Resolve(BookGrip.Tray, !primaryLeft) != GripTake.None
        && !BookGrip.Side(ChoiceHold, rightEdge: !primaryLeft).Exclusive;

    /// <summary>The offered book point the free hand of the <paramref name="primaryLeft"/> hold takes from
    /// <paramref name="handLocal"/> (item frame, game size): its own edge, or the tray when offered and nearer.</summary>
    internal BookHold BookSecondHold(Vector3 handLocal, bool primaryLeft)
    {
        bool free = !primaryLeft;
        return BookGrip.Choose(
            handLocal.N(),
            TrayOffered(primaryLeft),
            BookPoint(BookHold.Edge, free).N(),
            BookPoint(BookHold.Tray, free).N()
        );
    }

    /// <summary>
    /// Whether the free hand's press at <paramref name="handLocal"/> (its bone, item frame, game size) is refused on
    /// the bound book held in the <paramref name="primaryLeft"/> hand, and <paramref name="why"/> (Core
    /// <see cref="BookGrip.JoinRefusal"/>): the taken tray, the other hand's edge or a <see cref="BookPosedAway"/> book is
    /// <see cref="DenyReason.Occupied"/>, no offered point in reach <see cref="DenyReason.OutOfReach"/>. A book has no
    /// body join. The drawn reach and clear are divided by the drawn scale, as PhysicalInteraction.NearItem divides
    /// its radius, and the ring and PhysicalInteraction.AtSecondGrip measure a book from the same hand bone, so a
    /// hand the ring shows in reach is in reach here. False for any other item.
    /// </summary>
    internal bool JoinRefusedAt(Vector3 handLocal, bool primaryLeft, out DenyReason why)
    {
        why = DenyReason.None;
        if (!IsBook)
            return false;
        if (BookPosedAway)
        {
            // The open book is read at the hand: it takes no second hand until it closes.
            why = DenyReason.Occupied;
            return true;
        }
        float f = HeldItemScale.Factor(item);
        bool free = !primaryLeft;
        var hand = handLocal.N();
        float gap = NVector3.Distance(hand, BookPoint(BookHold.Edge, free).N());
        if (TrayOffered(primaryLeft))
            gap = Mathf.Min(gap, NVector3.Distance(hand, BookPoint(BookHold.Tray, free).N()));
        why = BookGrip.JoinRefusal(
            hand,
            HoldPivot(primaryLeft).N(),
            ChoiceHold,
            BookPoint(BookHold.Edge, primaryLeft).N(),
            gap,
            TwoHandPose.SecondGripReach / f,
            TwoHandPose.LineMainClear / f
        );
        return why != DenyReason.None;
    }

    /// <summary>
    /// The item's middle for the <paramref name="primaryLeft"/> hold, item frame, game size: the bounds' middle, or
    /// for a book the fully open spread's centre rigid to the hand (<see cref="HoldPivot"/> plus Core
    /// <see cref="BookGripEntry.OpenOffset"/>; plan assumption 9). The hand's rotation on a book is constant, so the
    /// point does not move while the book opens. Closed, it lies where the open spread's centre will be, half a page
    /// beside the closed book: accepted, so the read point never drifts.
    /// </summary>
    internal Vector3 Middle(bool primaryLeft) =>
        IsBook
            ? HoldPivot(primaryLeft)
                + book.OpenOffset(ChoiceHold, primaryLeft, HeldItemScale.Factor(item)).U()
            : (BoundsMin + BoundsMax) * 0.5f;

    /// <summary>The open Guidebook's half width and half height in metres at <c>bookTransform</c>'s world scale (its
    /// lossy scale times the book-frame half size). The table's size holds whatever the bones do, so static anchors
    /// keep it. False for any other item.</summary>
    internal bool BookHalfSize(out Vector2 half)
    {
        half = default;
        if (!IsBook || item is not Guidebook)
            return false;
        var frame = anchors.BookFrame != null ? anchors.BookFrame : item.transform;
        var s = frame.lossyScale;
        half = new Vector2(book.HalfSize.X * s.x, book.HalfSize.Y * s.y);
        return true;
    }

    /// <summary>The Guidebook's live open centre in <c>bookTransform</c>'s own local frame (no rest matrix), for
    /// HandBook to place <c>bookTransform</c> by. False for any other item, or while its anchors are static.</summary>
    internal bool BookCentreInBook(out Vector3 centre)
    {
        centre = default;
        return IsBook && item is Guidebook && anchors.CentreInBook(out centre);
    }

    /// <summary>The right-frame grip whose <see cref="HoldLocal"/> is the chosen <see cref="HoldPivot"/>: what the
    /// driver's hold, which mirrors the right hold for the left hand, puts on the hand bone.</summary>
    public Vector3 GripLocalFor(bool primaryLeft) =>
        GameLocal(HoldPivot(primaryLeft), primaryLeft, primaryGrip: true);

    /// <summary>The inverse of <see cref="HoldLocal"/>: the right-primary point that this hold draws at
    /// <paramref name="holdLocal"/>.</summary>
    public Vector3 GameLocal(Vector3 holdLocal, bool primaryLeft, bool primaryGrip)
    {
        if (!primaryLeft || item == null)
            return holdLocal;
        // The strap hold's plain mirror (HoldLocal) is its own inverse too.
        if (Strap)
            return PackStrap.StrapOf(true, holdLocal.N()).U();
        ref readonly var left = ref Left();
        // The reflection is its own inverse.
        return LeftHold
            .Reflect((holdLocal - (primaryGrip ? left.Shift : left.SecondShift)).N(), left.Mirror)
            .U();
    }

    /// <summary>The driver's pose carries the chosen grip (<see cref="AvatarPose.GripChoice"/>): this instance draws
    /// that player's hold. Called on every pose; a new bound item forgets it.</summary>
    internal void SetPoseChoice(sbyte choice)
    {
        poseChoice = choice;
        poseChoiceSet = true;
    }

    /// <summary>
    /// The main grip chosen on the bound item: centimetres along its main line from the default grip
    /// (<see cref="GripAlong"/>), 0 for the default grip. From the pose when the driver
    /// set one (<see cref="SetPoseChoice"/>), else <see cref="LocalHold.GripChoice"/> on the local player's held item,
    /// else 0; kept within the item's line (it may come from the network) and 0 until the fit is in. On a book 0 is the
    /// edge and 1 the tray (<see cref="BookHold"/>), with no fit wait.
    /// </summary>
    internal sbyte Choice
    {
        get
        {
            if (item == null)
                return 0;
            // A book: 0 the edge, 1 the tray (BookHold); anything else from the network is the edge.
            if (book != null)
                return RawChoice() == 1 ? (sbyte)1 : (sbyte)0;
            if (!hasAlong)
                return 0;
            sbyte raw = RawChoice();
            if (raw == 0)
                return 0;
            ref readonly var f = ref Left();
            if (!f.HasMain)
                return 0;
            return (sbyte)
                Mathf.Clamp(
                    raw,
                    GripAlong.ToWire(Mathf.Min(f.MainLoR, f.MainLoL)),
                    GripAlong.ToWire(Mathf.Max(f.MainHiR, f.MainHiL))
                );
        }
    }

    private sbyte RawChoice() =>
        poseChoiceSet ? poseChoice
        : LocalItem() ? LocalHold.GripChoice
        : (sbyte)0;

    /// <summary>The bound item is the local player's held item.</summary>
    private bool LocalItem()
    {
        var c = Character.localCharacter;
        return c != null && c.data.currentItem == item;
    }

    /// <summary>Metres along <see cref="Fit.MainU"/> of the grip <paramref name="choice"/> names, within the
    /// <paramref name="primaryLeft"/> hand's line.</summary>
    private float ChosenAlong(bool primaryLeft, sbyte choice)
    {
        ref readonly var f = ref Left();
        return Mathf.Clamp(
            GripAlong.FromWire(choice),
            primaryLeft ? f.MainLoL : f.MainLoR,
            primaryLeft ? f.MainHiL : f.MainHiR
        );
    }

    /// <summary>
    /// The choice a holding hand whose bone is at <paramref name="point"/> (item frame, game size) makes in the
    /// <paramref name="primaryLeft"/> hold, measured from the default grip whatever the current choice: centimetres
    /// along the main line within that hand's range; 0 otherwise and until the fit is in.
    /// </summary>
    internal sbyte ChoiceAt(Vector3 point, bool primaryLeft)
    {
        // A book: the nearer of the points that resolve for the hand (its own edge, the tray); a pointed pickup more
        // than BookGrip.PickupOff from the tray keeps the edge.
        if (IsBook)
            return
                BookGrip.Choose(
                    point.N(),
                    GripHands.Resolve(BookGrip.Tray, primaryLeft) != GripTake.None,
                    BookPoint(BookHold.Edge, primaryLeft).N(),
                    BookPoint(BookHold.Tray, primaryLeft).N(),
                    BookGrip.PickupOff
                ) == BookHold.Tray
                ? (sbyte)1
                : (sbyte)0;
        if (!FitReady || !hasAlong)
            return 0;
        ref readonly var f = ref Left();
        var grip = HoldLocal(GripLocal, primaryLeft, primaryGrip: true);
        if (!f.HasMain)
            return 0;
        return GripAlong.ToWire(
            GripAlong.Along(
                point.N(),
                grip.N(),
                f.MainU.N(),
                primaryLeft ? f.MainLoL : f.MainLoR,
                primaryLeft ? f.MainHiL : f.MainHiR
            )
        );
    }

    /// <summary>The bound item's main line for the <paramref name="primaryLeft"/> hold (self-tests): its item-frame
    /// direction, the same in both hands, and how far the main grip may go along it from the default, metres. False
    /// without one.</summary>
    internal bool MainLine(bool primaryLeft, out Vector3 u, out float lo, out float hi)
    {
        u = default;
        lo = hi = 0f;
        if (item == null || !hasAlong)
            return false;
        ref readonly var f = ref Left();
        if (!f.HasMain)
            return false;
        u = f.MainU;
        lo = primaryLeft ? f.MainLoL : f.MainLoR;
        hi = primaryLeft ? f.MainHiL : f.MainHiR;
        return true;
    }

    /// <summary>The bound item's default main fist in the <paramref name="primaryLeft"/> hold, item frame at game
    /// size (self-tests aim a controller there). False without a main line.</summary>
    internal bool MainFist(bool primaryLeft, out Vector3 fist)
    {
        fist = default;
        if (item == null || !hasAlong)
            return false;
        ref readonly var f = ref Left();
        if (!f.HasMain)
            return false;
        fist = HoldLocal(f.MainFist, primaryLeft, primaryGrip: true);
        return true;
    }

    /// <summary>The item-frame pose that follows the plain mirror of the right hold for a left-primary hold
    /// (<see cref="LeftHold.Correction"/>).</summary>
    public void LeftCorrection(out Vector3 pos, out Quaternion rot)
    {
        ref readonly var left = ref Left();
        LeftHold.Correction(left.Mirror, left.Shift.N(), out var p, out var r);
        pos = p.U();
        rot = r.U();
    }

    /// <summary>The grip the holding hand takes (the effective <c>Hand_R</c>: the game's plus its close-in shift or
    /// its <see cref="GripMove"/>, else <c>Hand_L</c>; a pack's top, <see cref="PackTop"/>; mirrored for the left
    /// hand), in the item frame: the pivot the item is drawn smaller about.</summary>
    public Vector3 GripLocal =>
        Strap ? strapTop
        : GripRight != null ? GripRight.localPosition + RightShift
        : GripLeft != null ? GripLeft.localPosition + LeftGripShift
        : Vector3.zero;

    /// <summary>The game's own holding grip in the item frame (<c>Hand_R</c>, else <c>Hand_L</c>; no shift, no move):
    /// the item's far ends are its own, not the hold's (<see cref="HeldItemPoints.Tip"/>).</summary>
    public Vector3 GameGripLocal =>
        GripRight != null ? GripRight.localPosition
        : GripLeft != null ? GripLeft.localPosition
        : Vector3.zero;

    /// <summary>The holding grip's rotation in the item frame, right-primary frame, as CharacterItems.GetItemRotRight
    /// reads it (CharacterItems.cs:879-894), or the moved grip's (<see cref="GripMove"/>); identity without a grip.
    /// Close-in shifts and main-line choices never turn it.</summary>
    internal Quaternion GripRotLocal
    {
        get
        {
            var grip = GripRight != null ? GripRight : GripLeft;
            if (item == null || grip == null)
                return Quaternion.identity;
            if (IsBook)
                return BookRotFor(ChoiceHold, forLeft: false);
            if (GripRight != null)
            {
                ref readonly var f = ref Left();
                if (f.Moved)
                    return f.RotR;
            }
            return Quaternion.Inverse(item.transform.rotation) * grip.rotation;
        }
    }

    /// <summary>The item's thinnest side, metres: what the fingers close round.</summary>
    public float Thickness
    {
        get
        {
            var s = BoundsMax - BoundsMin;
            return Mathf.Min(s.x, Mathf.Min(s.y, s.z));
        }
    }

    private struct Entry
    {
        public bool HasFore;
        public ForeGripEntry Fore;
        public HoldProfile Profile;
        public bool Edible;
        public bool Aimed;
        public bool Barrel;
        public bool HasFront;
        public Vector3 Front;
        public bool Strap;
        public Vector3 Top;
        public Vector3[] Feet;
        public Vector3 Min;
        public Vector3 Max;
        public bool HasMove;
        public GripMoveEntry Move;
        public bool HasAlong;
        public GripAlongEntry Along;
        public BookGripEntry Book;
    }

    /// <summary>The grips of an item id at one drawn scale, measured once its colliders are on.</summary>
    private struct Fit
    {
        public bool Ready;

        /// <summary>Close-in shifts of <c>Hand_R</c> and the second grip (<see cref="GripFit"/>), item frame; for a
        /// moved main grip (<see cref="GripMove"/>) the right one is the move.</summary>
        public Vector3 RightShift;
        public Vector3 LeftGripShift;

        /// <summary>The main grip is moved (<see cref="GripMove"/>): <see cref="RotR"/> is its rotation, turned
        /// <see cref="MoveTurn"/> degrees off the game's.</summary>
        public bool Moved;
        public Quaternion RotR;
        public float MoveTurn;

        /// <summary>The move put a drawn forearm past the guard limit, so the game's grip stands.</summary>
        public bool MoveDropped;

        /// <summary>The second-grip line (right-primary item frame, game size), when the walk found one.</summary>
        public bool HasLine;
        public Vector3 LineA;
        public Vector3 LineB;

        /// <summary>A launcher's fore-grip lines (<see cref="ForeGrip"/>), one per holding hand.</summary>
        public ForeLine ForeR;
        public ForeLine ForeL;

        /// <summary>The main line (<see cref="GripAlong"/>): the item-frame direction <see cref="MainU"/>, the same in
        /// both hands, and per hand how far along it from the default grip the main fist stays on the item with its
        /// drawn forearm within the guard limit. <see cref="MainFist"/> is the default main fist (right-primary frame).</summary>
        public bool HasMain;
        public Vector3 MainU;
        public float MainLoR;
        public float MainHiR;
        public float MainLoL;
        public float MainHiL;
        public Vector3 MainFist;

        /// <summary>The main line is still being walked (<see cref="MainWalk"/>): until it is in, the fit keeps the
        /// default grip and no hull.</summary>
        public bool MainPending;

        /// <summary>Where the second hand may take the stick on either side of the main fist, per holding hand.</summary>
        public StickHull HullR;
        public StickHull HullL;

        /// <summary>Degrees the left hold's mirror turns <see cref="MainU"/> (its reflected walked line leaves u).</summary>
        public float LeftLineOff;

        /// <summary>Every left-hold plane was deeper than the guard limit at the default drawn size, where the plane is chosen
        /// (<see cref="LeftPlaneCache"/>).</summary>
        public bool PlanesOut;

        /// <summary>The kept plane's left forearm depth as the fit's straight forearm reads it, metres.</summary>
        public float PlaneDepth;

        public LeftPlane Plane;
        public Vector3 Centre;

        /// <summary>The plane of a <see cref="LeftPlane.Named"/> fit (Core <see cref="ItemMirror"/>).</summary>
        public MirrorPlane Named;

        /// <summary>What a named plane breaks that the rule's planes keep (its far end, the forearm limit), or null.</summary>
        public string NamedProblem;

        /// <summary>The plane the left hold mirrors across: the axis plane, or the named one.</summary>
        public readonly MirrorPlane Mirror =>
            Plane == LeftPlane.Named ? Named : MirrorPlane.Of(Plane, Centre.N());
        public Vector3 Shift;
        public Vector3 SecondShift;

        /// <summary>The item has a far end (<see cref="LeftHold.HasLongAxis"/>).</summary>
        public bool LongAxis;

        /// <summary>The item's front and back differ (<see cref="LeftHold.HasFront"/>).</summary>
        public bool Front;
    }

    /// <summary>A launcher's fore-grip line for one holding hand, in that hold's item frame at game size: the support
    /// hand's bone at the seed z <see cref="ZA"/> (just ahead of the stock) and <see cref="ZB"/> (the muzzle cap),
    /// between which most <see cref="ForeGrip.Range"/> spans fall, and the main fist and pivot z the range is measured
    /// from.</summary>
    private struct ForeLine
    {
        public bool Ok;
        public Vector3 A;
        public Vector3 B;
        public float ZA;
        public float ZB;
        public float FistZ;
        public float PivotZ;
    }

    /// <summary>The stick the second hand may close on for one holding hand, in that hold's item frame at game size:
    /// the second hand's bone and fist at the default second grip, and how far along <see cref="Fit.MainU"/> from
    /// there the fist stays on the item.</summary>
    private struct StickHull
    {
        public bool Ok;
        public Vector3 Bone;
        public Vector3 Fist;
        public float Lo;
        public float Hi;
    }

    /// <summary>How far off the drawn surface a fore-grip fist may sit, metres; nearer when the main fist sits nearer.</summary>
    private const float ForeSeatGap = 0.03f;

    private static readonly Fit Unmeasured;

    private static readonly Dictionary<ushort, Entry> byId = new();

    /// <summary>Fits keyed by item id, drawn scale and grip pose (<see cref="FitKey"/>): the local player's own item is
    /// drawn at <c>Interaction.HeldItemScale</c>, a peer's view of it at game size, and an item's own animation can move
    /// its <c>Hand_R</c>.</summary>
    private static readonly Dictionary<(int, int, int, int), Fit> fits = new();

    /// <summary>Self-test vr.504: fits measured, their total and longest time, milliseconds. A fit runs on the frame an
    /// item is first held at a grip pose, so it must stay short (#254).</summary>
    internal static int FitCount;
    internal static float FitMilliseconds;
    internal static float FitMillisecondsMax;

    /// <summary>Self-test vr.504: the item whose fit took <see cref="FitMillisecondsMax"/>.</summary>
    internal static string FitLongest;

    /// <summary>How far, in cells, the grip moves from the last key's cell before the key changes.</summary>
    private const float FitGripHold = 1.5f;
    private static readonly HashSet<int> slideLogged = new();
    private static readonly List<MeshFilter> filters = new();
    private static readonly List<SkinnedMeshRenderer> skins = new();

    private Item item;

    /// <summary>The bound item's drawn surface, made on the first <see cref="Gap(Vector3, out Vector3)"/>; a walk's
    /// copy makes its own (<see cref="MeasureFit(float, bool)"/>).</summary>
    private ItemSurface surface;
    private bool hasMove;
    private GripMoveEntry moveEntry;
    private bool hasFore;
    private ForeGripEntry foreEntry;
    private bool hasAlong;
    private GripAlongEntry alongEntry;
    private BookGripEntry book;
    private readonly BookAnchors anchors = new();
    private sbyte poseChoice;
    private bool poseChoiceSet;

    private static readonly NVector3[] probes = new NVector3[LeftHold.ProbeCount];
    private static readonly float[] probeGaps = new float[LeftHold.ProbeCount];
    private static readonly float[] reflectedGaps = new float[LeftHold.ProbeCount];
    private static readonly NVector3[] armRight = new NVector3[HoldGuard.ForearmSamples];
    private static readonly NVector3[] armScratch = new NVector3[HoldGuard.ForearmSamples];
    private static readonly NVector3[] armControl = new NVector3[HoldGuard.ForearmSamples];

    // shortcut: a peer's game-size view of an item clamps a received grip choice (Choice, ChosenAlong) to its game-size
    // guarded range, which can be narrower than the holder's at HeldItemScale; upgrade only if a two-player check shows
    // a visible mismatch.
    private (int, int, int, int) FitKey(out float s)
    {
        s = HeldItemScale.Factor(item);
        int idScale = item.itemID * 64 + Mathf.Clamp(Mathf.RoundToInt(s / 0.05f), 1, 63);
        // The grip's pose in 2 cm cells: the ritual dagger's idle clip holds Hand_R 0.05 m off the prefab's pose (#254).
        var grip = GripRight != null ? GripRight.localPosition : Vector3.zero;
        int id = item.GetInstanceID();
        if (keyStates.Count > 512)
            keyStates.Clear();
        keyStates.TryGetValue(id, out var st);
        if (st.Frame != Time.frameCount)
        {
            st.Still =
                (grip - st.Grip).sqrMagnitude < FitGripStill * FitGripStill ? st.Still + 1 : 0;
            st.Grip = grip;
            st.Frame = Time.frameCount;
        }
        var g = grip / FitGripStep;
        // The item instance keeps its key (every holder of it reads one fit) while it is in use (a stab in progress),
        // while its grip is still moving (a clip blending in), and while the grip stays within FitGripHold cells.
        bool keep =
            st.Key.Item1 == idScale
            && (
                item.isUsingPrimary
                || item.isUsingSecondary
                || item.castProgress > 0f
                || st.Still < FitStillFrames
                || (
                    Mathf.Abs(g.x - st.Key.Item2) <= FitGripHold
                    && Mathf.Abs(g.y - st.Key.Item3) <= FitGripHold
                    && Mathf.Abs(g.z - st.Key.Item4) <= FitGripHold
                )
            );
        if (!keep)
            st.Key = (idScale, Mathf.RoundToInt(g.x), Mathf.RoundToInt(g.y), Mathf.RoundToInt(g.z));
        keyStates[id] = st;
        return st.Key;
    }

    /// <summary>Self-test vr.504: forgets every fit, so the sweep measures and times each item's fit itself.</summary>
    internal static void ForgetFits()
    {
        fits.Clear();
        keyStates.Clear();
        mainLines.Clear();
        walks.Clear();
        firstFitLogged.Clear();
        planeCache.Clear();
        faulted.Clear();
        OverBudgetItems.Clear();
    }

    /// <summary>Self-test vr.504: the items (prefab names) whose fit, or a frame of whose main-line walking, took
    /// longer than <see cref="HoldSweep.FitBudgetMs"/>, each once (bounded by the item kinds), for
    /// <see cref="Retime"/>.</summary>
    internal static readonly List<(string Name, float FirstMs)> OverBudgetItems = new();

    private static void NoteOverBudget(string name, float ms)
    {
        name = name.Replace("(Clone)", "").Trim();
        foreach (var (known, _) in OverBudgetItems)
        {
            if (known == name)
                return;
        }
        OverBudgetItems.Add((name, ms));
    }

    /// <summary>
    /// Self-test vr.504: times the bound item's fit afresh with its main line, as on its first hold: every pending
    /// walk is finished first, then the item's fits, shared lines and walks are forgotten, the fit is measured and its
    /// walk run to the end in slices of <see cref="MainSliceMs"/> at once. The longer of the fit and the longest
    /// slice, milliseconds; NaN when the item cannot be fitted now.
    /// </summary>
    internal float Retime()
    {
        if (item == null || !CanFit())
            return float.NaN;
        DrainWalks();
        int id = item.itemID;
        // This copy's own drawn size only: a held instance drawn smaller keeps its fit.
        int gameSize =
            id * 64 + Mathf.Clamp(Mathf.RoundToInt(HeldItemScale.Factor(item) / 0.05f), 1, 63);
        var stale = new List<(int, int, int, int)>();
        foreach (var key in fits.Keys)
        {
            if (key.Item1 == gameSize)
                stale.Add(key);
        }
        foreach (var key in stale)
            fits.Remove(key);
        var lines = new List<MainKey>();
        foreach (var key in mainLines.Keys)
        {
            if (key.Item1 == id)
                lines.Add(key);
        }
        foreach (var key in lines)
            mainLines.Remove(key);
        planeCache.Forget(id);
        // A walk of this item that could not be carried would be joined: dropped, its fits measure again.
        for (int i = walks.Count - 1; i >= 0; i--)
        {
            if (walks[i].Key.Item1 == id)
                Drop(i, "re-timed by vr.504");
        }
        keyStates.Remove(item.GetInstanceID());
        long t0 = Stopwatch.GetTimestamp();
        _ = Left();
        float worst = (Stopwatch.GetTimestamp() - t0) * 1000f / Stopwatch.Frequency;
        return Mathf.Max(worst, DrainWalks());
    }

    /// <summary>Self-test: runs every pending walk to its end now, one <see cref="MainSliceMs"/> slice after another,
    /// without judging them; the longest slice, milliseconds.</summary>
    private static float DrainWalks()
    {
        float longest = 0f;
        for (int n = 0; walks.Count > 0 && n < 100000; n++)
        {
            int before = walks.Count;
            sliceFrame = Time.frameCount;
            sliceTicks = 0;
            sliceJudged = true;
            Pump();
            longest = Mathf.Max(longest, sliceTicks * 1000f / Stopwatch.Frequency);
            // Only walks no instance can carry now are left.
            if (walks.Count == before && sliceTicks == 0)
                break;
        }
        return longest;
    }

    /// <summary>How far past a named line's segment a walk step may land, metres (float error on the step).</summary>
    private const float NamedSlack = 1e-4f;

    /// <summary>How finely the shared main lines tell grips, mirrors and shifts apart, metres.</summary>
    private const float MainCellStep = 0.01f;

    /// <summary>Main lines walked at game size, shared by every drawn size of the same grip, mirror and shifts.</summary>
    private static readonly Dictionary<MainKey, SharedLine> mainLines = new();

    /// <summary>Self-test vr.504: also decide each new plane as a game-size fit would and log where it differs.</summary>
    internal static bool LogDrawnPlanes;

    /// <summary>Left planes chosen at the default drawn size, kept for every size (Core <see cref="LeftPlaneCache"/>).</summary>
    private static readonly LeftPlaneCache planeCache = new();

    /// <summary>
    /// A main line still being walked (#221: FireWood's 0.72 m walk on its mesh collider took 11.7 ms in one frame):
    /// <see cref="Pump"/> runs its probes over the frames after the fit, at most about <see cref="MainSliceMs"/> a
    /// frame across every walk, on a copy of the info bound to the item it started on (a driver's info rebinds), with
    /// its own copy of the right forearm. Once done it joins <see cref="mainLines"/> and is patched into every fit
    /// that waits on it.
    /// </summary>
    private sealed class MainWalk
    {
        public MainKey Key;
        public string Name;
        public ItemHoldInfo Walker;
        public IEnumerator<int> Steps;
        public Fit Result;
        public readonly List<((int, int, int, int) Key, float Scale)> Waiters = new();

        /// <summary>Every instance whose fit waits on the walk: the key promises the same geometry, so any of them
        /// that is measurable may carry it on.</summary>
        public readonly List<Item> Items = new();

        /// <summary>Realtime seconds the walk has waited since its last slice, each pump adding at most
        /// <see cref="MainStallStep"/>: past <see cref="MainStallSeconds"/> it is dropped.</summary>
        public float Stalled;
        public int Frames;
        public int LastFrame = -1;
        public long Ticks;

        // #266: where the walk's time went, for Finish's line.
        public int Ordinal,
            StepCount,
            LongestAt;
        public long FirstStart,
            FirstStep,
            LongestStep,
            GapAt;
    }

    /// <summary>The walking budget of one frame, milliseconds; the probe that crosses it ends the frame's slice.</summary>
    private const float MainSliceMs = 1f;

    /// <summary>Realtime seconds a walk may go without a slice (no instance of its item measurable) before it is
    /// dropped and its fits measured again.</summary>
    private const float MainStallSeconds = 10f;

    /// <summary>The most one pump adds to a waiting walk's <see cref="MainWalk.Stalled"/>, seconds: frames with no
    /// pump (nobody holding a fit) and a long hitch never count.</summary>
    private const float MainStallStep = 0.1f;

    private static float lastPump;

    /// <summary>Main lines whose walk threw, logged once each: their no-line result stands.</summary>
    private static readonly HashSet<MainKey> faulted = new();

    private static readonly long SliceTicks = (long)(MainSliceMs * 0.001 * Stopwatch.Frequency);
    private static readonly List<MainWalk> walks = new();

    // #266: session counters and items already logged, for the first-fit and walk lines.
    private static int walkOrdinal,
        fitOrdinal;
    private static readonly HashSet<int> firstFitLogged = new();
    private static int sliceFrame = -1;
    private static long sliceTicks;
    private static bool sliceJudged;

    /// <summary>The walk the last <see cref="MeasureFit(float)"/> started or joined, for <see cref="Left"/> to add its
    /// fit to; null when the fit's line was already in.</summary>
    // A field, not a local: MeasureFit returns the fit itself and recurses for a dropped move.
#pragma warning disable S1450
    private MainWalk startedWalk;
#pragma warning restore S1450

    private static void NewSlice()
    {
        int frame = Time.frameCount;
        if (frame == sliceFrame)
            return;
        sliceFrame = frame;
        sliceTicks = 0;
        sliceJudged = false;
    }

    /// <summary>
    /// Advances the pending main-line walks within this frame's <see cref="MainSliceMs"/>, oldest first. A walk whose
    /// item is drawn smaller, shrunk, has no solid collider or is gone passes to another waiting instance that can be
    /// measured, else waits; after <see cref="MainStallSeconds"/> without a slice or when every waiting instance is
    /// gone it is dropped with the fits waiting on it, so the next hold measures and walks again. A walk that throws
    /// ends with no line, shared, so it is not walked again.
    /// </summary>
    private static void Pump()
    {
        NewSlice();
        float now = Time.realtimeSinceStartup;
        float waited = Mathf.Clamp(now - lastPump, 0f, MainStallStep);
        lastPump = now;
        int i = 0;
        while (i < walks.Count && sliceTicks < SliceTicks)
        {
            var w = walks[i];
            if (!Carried(w, out bool alive))
            {
                if (!alive)
                    Drop(i, "every instance of its item is gone mid-walk");
                else if ((w.Stalled += waited) > MainStallSeconds)
                    Drop(i, $"no instance of its item measurable for {MainStallSeconds:0} s");
                else
                    i++;
                continue;
            }
            if (w.LastFrame != sliceFrame)
            {
                w.LastFrame = sliceFrame;
                w.Frames++;
            }
            w.Stalled = 0f;
            long t0 = Stopwatch.GetTimestamp();
            bool more;
            try
            {
                do
                {
                    long s0 = Stopwatch.GetTimestamp();
                    if (w.StepCount == 0)
                        w.FirstStart = s0;
                    more = w.Steps.MoveNext();
                    long step = Stopwatch.GetTimestamp() - s0;
                    if (++w.StepCount == 1)
                        w.FirstStep = step;
                    if (step > w.LongestStep)
                        (w.LongestStep, w.LongestAt) = (step, w.StepCount);
                } while (more && sliceTicks + (Stopwatch.GetTimestamp() - t0) < SliceTicks);
            }
            catch (System.Exception e)
            {
                if (faulted.Count > 256)
                    faulted.Clear();
                if (faulted.Add(w.Key))
                    Plugin.Log.LogWarning(
                        $"[avatar] main line {w.Name}: a walk step threw, so it has no line: {e}"
                    );
                // Dropping the fits would measure and throw again every frame: no line, shared, ends it.
                w.Result = default;
                more = false;
            }
            long spent = Stopwatch.GetTimestamp() - t0;
            sliceTicks += spent;
            w.Ticks += spent;
            if (!more)
            {
                walks.RemoveAt(i);
                Finish(w);
            }
            float ms = sliceTicks * 1000f / Stopwatch.Frequency;
            if (!sliceJudged && ms > HoldSweep.FitBudgetMs)
            {
                sliceJudged = true;
                NoteOverBudget(w.Name, ms);
            }
        }
    }

    /// <summary>Adds the bound instance to the walk its fit <paramref name="key"/> waits on (a new instance of the same
    /// item after an equip swap reads the cached fit), so the walk can pass to it.</summary>
    private void JoinWalk((int, int, int, int) key)
    {
        foreach (var w in walks)
        {
            foreach (var (waiting, _) in w.Waiters)
            {
                if (waiting != key)
                    continue;
                if (!w.Items.Contains(item))
                    w.Items.Add(item);
                return;
            }
        }
    }

    /// <summary>The walk's item can be measured now, handing the walk to another waiting instance when its own is
    /// gone or cannot; <paramref name="alive"/> is false once every waiting instance is gone.</summary>
    private static bool Carried(MainWalk w, out bool alive)
    {
        alive = w.Walker.item != null;
        if (alive && Walkable(w.Walker.item))
            return true;
        foreach (var other in w.Items)
        {
            if (other == null)
                continue;
            alive = true;
            if (Walkable(other))
            {
                // The iterator reads Walker.item on every probe.
                w.Walker.item = other;
                return true;
            }
        }
        return false;

        static bool Walkable(Item item) =>
            !HeldPassport.Shrunk(item) && !HeldItemScale.Scaled(item) && Solids(item);
    }

    /// <summary>The item has a solid collider (<see cref="Measurable"/> without its own instance).</summary>
    private static bool Solids(Item item)
    {
        if (item.colliders == null)
            return false;
        foreach (var col in item.colliders)
        {
            if (Solid(col))
                return true;
        }
        return false;
    }

    /// <summary>Drops walk <paramref name="i"/> and the fits still waiting on it, so they are measured again; never
    /// shares its partial result.</summary>
    private static void Drop(int i, string why)
    {
        var w = walks[i];
        walks.RemoveAt(i);
        foreach (var (key, _) in w.Waiters)
        {
            if (fits.TryGetValue(key, out var f) && f.MainPending)
                fits.Remove(key);
        }
        Plugin.Log.LogInfo(
            $"[avatar] main line {w.Name}: walk dropped, {why}; the next hold walks it again"
        );
    }

    /// <summary>Shares a finished walk and patches it into the fits waiting on it (each read, patched, written back).</summary>
    private static void Finish(MainWalk w)
    {
        var line = SharedLine.Of(in w.Result);
        if (mainLines.Count > 256)
            mainLines.Clear();
        mainLines[w.Key] = line;
        int patched = 0;
        foreach (var (key, scale) in w.Waiters)
        {
            if (!fits.TryGetValue(key, out var f) || !f.MainPending)
                continue;
            line.Apply(ref f);
            f.MainPending = false;
            w.Walker.LineTurn(ref f, scale);
            fits[key] = f;
            patched++;
        }
        string toGap =
            w.FirstStart != 0 && w.GapAt >= w.FirstStart
                ? System.FormattableString.Invariant($"{Ms(w.GapAt - w.FirstStart):0.00} ms")
                : "-";
        Plugin.Log.LogInfo(
            System.FormattableString.Invariant(
                $"[avatar] main line {w.Name}: walked over {w.Frames} frame(s), {w.Ticks * 1000.0 / Stopwatch.Frequency:0.00} ms, {patched} fit(s) patched; walk #{w.Ordinal} this session, {w.StepCount} step(s), first {Ms(w.FirstStep):0.00} ms ({toGap} to its first gap), longest {Ms(w.LongestStep):0.00} ms (step {w.LongestAt})"
            )
        );

        static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
    }

    /// <summary>What <see cref="MainSteps"/> writes into a fit.</summary>
    private readonly struct SharedLine
    {
        private readonly bool hasMain;
        private readonly Vector3 u;
        private readonly Vector3 fist;
        private readonly float loR,
            hiR,
            loL,
            hiL;
        private readonly StickHull hullR,
            hullL;

        private SharedLine(in Fit f)
        {
            hasMain = f.HasMain;
            u = f.MainU;
            fist = f.MainFist;
            (loR, hiR, loL, hiL) = (f.MainLoR, f.MainHiR, f.MainLoL, f.MainHiL);
            (hullR, hullL) = (f.HullR, f.HullL);
        }

        public static SharedLine Of(in Fit f) => new(in f);

        public void Apply(ref Fit f)
        {
            f.HasMain = hasMain;
            f.MainU = u;
            f.MainFist = fist;
            (f.MainLoR, f.MainHiR, f.MainLoL, f.MainHiL) = (loR, hiR, loL, hiL);
            (f.HullR, f.HullL) = (hullR, hullL);
        }
    }

    /// <summary>Per item instance: the key its fit is read under and how long its grip has held still.</summary>
    private struct KeyState
    {
        public (int, int, int, int) Key;
        public Vector3 Grip;
        public int Still;
        public int Frame;
    }

    private static readonly Dictionary<int, KeyState> keyStates = new();

    /// <summary>A grip that moves less than this in a frame is still, metres.</summary>
    private const float FitGripStill = 0.002f;

    /// <summary>Frames the grip must hold still before the key moves to its new cell: a clip blending in is fitted at
    /// its rest, not on the way.</summary>
    private const int FitStillFrames = 3;

    /// <summary>How finely the fit cache tells grip poses apart, metres.</summary>
    private const float FitGripStep = 0.02f;

    /// <summary>The bound item's fit at its current drawn scale: measured on the first call that may (Item.SetState
    /// makes the colliders solid while held, Item.cs:779; never on a scaled or shrunk copy), then cached; the game
    /// grips and the plain mirror until then.</summary>
    // shortcut: the fit uses the wrist offsets of the moment it is measured, so a later Avatar wrist tweak reaches only
    // items measured after it; add the offsets to the key if testers tweak wrists mid-session.
    private ref readonly Fit Left()
    {
        // Every hold and drawn item reads its fit each frame: the walks advance here.
        if (walks.Count > 0)
            Pump();
        var key = FitKey(out float s);
        if (fits.TryGetValue(key, out fit))
        {
            if (fit.MainPending)
                JoinWalk(key);
            return ref fit;
        }
        if (!CanFit())
            return ref Unmeasured;
        startedWalk = null;
        long t0 = Stopwatch.GetTimestamp();
        fit = MeasureFit(s);
        float ms = (Stopwatch.GetTimestamp() - t0) * 1000f / Stopwatch.Frequency;
        // The fit's cost comes out of this frame's walking budget.
        NewSlice();
        sliceTicks += Stopwatch.GetTimestamp() - t0;
        FitCount++;
        if (ms > FitMillisecondsMax)
            FitLongest = item.name;
        if (ms > HoldSweep.FitBudgetMs)
            NoteOverBudget(item.name, ms);
        FitMillisecondsMax = Mathf.Max(FitMillisecondsMax, ms);
        FitMilliseconds += ms;
        fits[key] = fit;
        fitOrdinal++;
        if (firstFitLogged.Add(item.itemID))
            Plugin.Log.LogInfo(
                System.FormattableString.Invariant(
                    $"[avatar] first fit {item.name} x{s:0.00}: {ms:0.00} ms, fit #{fitOrdinal} this session, frame {Time.frameCount}, hold work this frame {sliceTicks * 1000.0 / Stopwatch.Frequency:0.00} ms, surface {ItemSurface.SourceFor(item)}, kind {FitKind()}"
                )
            );
        if (startedWalk != null)
        {
            startedWalk.Waiters.Add((key, s));
            if (!startedWalk.Items.Contains(item))
                startedWalk.Items.Add(item);
            startedWalk = null;
        }
        Plugin.Log.LogDebug(
            $"[avatar] left hold {item.name} x{s:0.00}: mirror {fit.Plane}, shift {fit.Shift.magnitude:0.000} m, second {fit.SecondShift.magnitude:0.000} m; grip shift R {fit.RightShift.magnitude:0.000} m L {fit.LeftGripShift.magnitude:0.000} m; line {Vector3.Distance(fit.LineA, fit.LineB):0.000} m"
        );
        return ref fit;
    }

    /// <summary>#266: which fit path this info takes, for the first-fit line.</summary>
    private string FitKind()
    {
        if (hasMove)
            return "grip move";
        if (hasFore)
            return "fore grip";
        if (hasAlong)
            return "along";
        return book != null ? "book" : "plain";
    }

    // A field, not a local: the method above returns it by ref.
#pragma warning disable S1450
    private Fit fit;
#pragma warning restore S1450

    /// <summary>Both rigs exist and the item stands at game size with a solid collider on.</summary>
    private bool CanFit() =>
        HandRig.Built(false) != null
        && HandRig.Built(true) != null
        && !HeldPassport.Shrunk(item)
        && Measurable();

    /// <summary>The item's colliders are at game size (<see cref="HeldItemScale.Scaled"/>) and one is solid.</summary>
    private bool Measurable() => !HeldItemScale.Scaled(item) && Solids(item);

    /// <summary>A collider the self-test judge measures against (SelfTestRunner.ItemSolidGap): on, active, not a
    /// trigger.</summary>
    private static bool Solid(Collider col) =>
        col != null && col.enabled && !col.isTrigger && col.gameObject.activeInHierarchy;

    /// <summary>
    /// Fits the hold to the item's drawn surface (<see cref="Gap(Vector3, out Vector3)"/>: the sphere table fitted
    /// offline from the game's meshes, #261; colliders when the item has no matching entry or a frame cannot read it),
    /// at game size, from local values only (the accessors read this fit):
    /// 0. on the items <see cref="GripMove"/> names, the main fist moved onto the part a person takes, turned onto its
    ///    axis, and the second grip taken from the mirrored <c>Hand_R</c>; the move is dropped when it puts a drawn
    ///    forearm past the game hold's guard limit (logged once);
    /// 1. on the few items whose game grip is clearly wrong (<see cref="GripFit"/>), each grip moved toward the item;
    /// 2. the left hold on those effective grips, fitted to the real fists: the plane by <see cref="LeftHold.Choose"/>
    ///    with each plane's left forearm depth at the drawn factor held to the guard's limit, then the shifts that
    ///    put the left fist and the second hand's fist back as near the item as in the right hold;
    /// 3. a second-grip line on a stick or pole: <c>Hand_L</c> slid along it while the fist stays on the item; on a
    ///    launcher <see cref="ForeGrip"/> names, a fore-grip line per holding hand ahead of its main fist.
    /// </summary>
    private Fit MeasureFit(float s) =>
        MeasureFit(s, hasMove && moveEntry.Moves && GripRight != null);

    private Fit MeasureFit(float s, bool useMove)
    {
        var result = new Fit { Ready = true, PlaneDepth = float.NaN };
        // A plane decided while some reading fell back on the colliders is not kept (below).
        int fallbacksAtStart = surface?.Fallbacks ?? 0;
        if (GripRight == null)
            return result;
        var rightRig = HandRig.Built(false);
        var leftRig = HandRig.Built(true);
        var itemInv = Quaternion.Inverse(item.transform.rotation);
        var gameR = GripRight.localPosition;
        // The game's rotation stays the guard's baseline (GameDepth, the limit); every fist and forearm below takes
        // the hold's own.
        var gameRotR = itemInv * GripRight.rotation;
        var rotR = gameRotR;
        if (useMove)
            rotR = MovedRotation(rightRig, gameR, gameRotR, s, log: true);
        result.RotR = rotR;
        bool second = HasSecondGrip;
        var kind =
            !hasMove ? SecondGripKind.Game
            : useMove || !moveEntry.Moves ? moveEntry.Second
            : SecondGripKind.Game;
        var gameL = gameR;
        var rotL = rotR;
        if (second)
            SecondBase(kind, out gameL, out rotL);

        bool closeIn = GripFit.CloseIn(item.name);
        if (useMove)
        {
            result.RightShift = MoveShift(rightRig, gameR, rotR);
            result.Moved = true;
            result.MoveTurn = Quaternion.Angle(gameRotR, rotR);
        }
        else if (closeIn)
            result.RightShift = CloseIn(
                rightRig,
                gameR,
                rotR,
                s,
                GripFit.ForearmCap(GameDepth(rightRig, gameR, gameRotR, s))
            );
        // No forearm cap on the second grip: held to its own game depth it gave back most of the move
        // (ClimbingChalk's second fist 0.036 -> 0.109 m off, ScoutsHonor's 0.022 -> 0.075, vr.504), and the
        // left-primary hold never uses this grip (it mirrors Hand_R).
        if (closeIn && second)
            result.LeftGripShift = CloseIn(leftRig, gameL, rotL, s, float.NaN);
        var gripR = gameR + result.RightShift;
        var gripL = gameL + result.LeftGripShift;

        var size = BoundsMax - BoundsMin;
        float longest = Mathf.Max(size.x, Mathf.Max(size.y, size.z));
        var centre = ((BoundsMin + BoundsMax) * 0.5f).N();
        var fistR = Fist(rightRig, gripR, rotR);
        float rightGap = Gap(fistR, out _);
        // The right fist's gap as drawn, which a left hold moved off the forearm must keep (LeftHold.Clear).
        float rightDrawn = DrawnGap(fistR, gripR, s);

        LeftHold.Probes(BoundsMin.N(), BoundsMax.N(), probes);
        for (int i = 0; i < probes.Length; i++)
            probeGaps[i] = Gap(probes[i].U(), out _);
        // The far end along the longest side, away from the grip: a plane that turns it round is out (vr.244: the
        // colliders read the checkpoint flag nearly as even across x as across z, and the x plane put its pole's far
        // end behind the fist).
        // Only an item with a long axis has a far end to keep: a ball or a plush as wide as it is tall has none (vr.244:
        // the CactusBall's "far end" swung round across x and nothing a player sees changed).
        var grip = gripR.N();
        // The items whose rule picks the wrong plane, by name (Core ItemMirror, #254; re-measured on the drawn-surface
        // table, every one stays, #261); a plane measured on the drawn mesh gives way to the rule once the item's mesh
        // no longer matches the table.
        bool listed =
            ItemMirror.TryGet(item.name, out var namedPlane)
            && !(ItemMirror.FromMesh(item.name) && SurfaceMismatch != null);
        var end = FarEndLocal(gripR).N();
        result.LongAxis = LeftHold.HasLongAxis(size.N());
        float asymZ = Asym(LeftPlane.CentreZ);
        // An item whose front and back differ keeps the side the right hold shows the player: no half turn (vr.244:
        // BingBong showed the back of its head in the left hand). The front table knows the ones whose front is only
        // in the texture (docs/research/item-fronts.csv).
        result.Front = LeftHold.HasFront(asymZ) || HasFront;

        // Each plane's left forearm, drawn: the right one (its bone on the effective Hand_R) reflected and shifted as
        // the left hold moves the item (LeftHold.Correction), shrunk about that plane's pivot. The limit is the one the
        // right hand's own front turn keeps, from the game's right hold at the same size.
        var armDir = (rotR * rightRig.ForearmInBone).N();
        float limit = HoldGuard.Limit(GameDepth(rightRig, gameR, gameRotR, s));
        bool decided = false;
        var poseCell = (0, 0, 0);
        LeftPlane? gameAlone = null;
        if (!listed)
        {
            // The plane is chosen once at the default drawn size (Core LeftPlaneCache.DecideScale) and kept at every
            // size, so the holder and every peer mirror the item alike whatever their own setting; the shift and the
            // forearm limit stay this size's own.
            const float at = LeftPlaneCache.DecideScale;
            poseCell = GripAlong.Cell(gameR.N(), MainCellStep);
            decided = !planeCache.TryGet(
                item.itemID,
                poseCell,
                useMove,
                out result.Plane,
                out result.PlanesOut
            );
            if (decided)
            {
                float asymO = Asym(LeftPlane.Origin);
                float asymX = Asym(LeftPlane.CentreX);
                // The grip as fitted at the decision size: a move tilted against that size's forearm limit, a
                // close-in shift fitted at that size.
                bool here = Mathf.Approximately(s, at);
                var gripD = gripR;
                var rotD = rotR;
                if (!here && useMove)
                {
                    rotD = MovedRotation(rightRig, gameR, gameRotR, at, log: false);
                    gripD = gameR + MoveShift(rightRig, gameR, rotD);
                }
                else if (!here && closeIn)
                    gripD =
                        gameR
                        + CloseIn(
                            rightRig,
                            gameR,
                            rotR,
                            at,
                            GripFit.ForearmCap(GameDepth(rightRig, gameR, gameRotR, at))
                        );
                result.Plane = Decide(
                    gripD,
                    Fist(rightRig, gripD, rotD),
                    (rotD * rightRig.ForearmInBone).N(),
                    at,
                    asymO,
                    asymX,
                    out result.PlanesOut
                );
                // Self-test vr.504 only: the plane a game-size decision (a peer's own) would take, the items the
                // shared plane changes there.
                if (s == 1f && LogDrawnPlanes)
                    gameAlone = Decide(gripR, fistR, armDir, 1f, asymO, asymX, out _);
            }
        }
        HoldGuard.ForearmPoints(grip, armDir, armRight);
        if (listed)
        {
            (result.Plane, result.Named, result.PlanesOut) = (LeftPlane.Named, namedPlane, false);
            result.Shift = ShiftAcross(fistR, rightGap, namedPlane);
            result.PlaneDepth = DepthAcross(namedPlane, result.Shift);
        }
        result.Centre = centre.U();
        if (!listed)
        {
            result.Shift = ShiftFor(fistR, rightGap, result.Plane);
            result.PlaneDepth = PlaneDepth(result.Plane, result.Shift);
        }
        // A mirror that puts the item into the left forearm past the limit (the knights on their mirrored plane, #254),
        // or deeper than the right forearm by more than LeftHold.ForearmMatch (Bandages' uneven surface, #254): the
        // hold moves off the forearm, the plane kept, as far as the fist may go (Core LeftHold.Clear).
        // A NaN depth (nothing to measure) compares false and refuses nothing.
        float depthR = DepthAt(armRight, gripR, s);
        float clearTo = LeftHold.ClearLimit(limit, depthR);
        if (result.PlaneDepth > clearTo)
        {
            var mirror = result.Mirror;
            var armMid = mirror.Reflect(armRight[HoldGuard.ForearmSamples / 2]) + result.Shift.N();
            var off = armMid - centre;
            if (off.LengthSquared() > 1e-8f)
            {
                var cleared = LeftHold.Clear(
                    result.Shift.N(),
                    NVector3.Normalize(off),
                    v => DepthAcross(mirror, v.U()),
                    v =>
                        DrawnGap(
                            mirror.Reflect(fistR.N()).U() + v.U(),
                            mirror.Reflect(grip).U() + v.U(),
                            s
                        ),
                    rightDrawn,
                    clearTo,
                    out bool met
                );
                Plugin.Log.LogInfo(
                    System.FormattableString.Invariant(
                        $"[avatar] left hold {item.name} x{s:0.00}: {result.Plane} reaches {result.PlaneDepth:0.000} m into the forearm, past {clearTo:0.000} (guard {limit:0.000}, right hold {depthR:0.000}); {(met ? $"moved {(cleared - result.Shift.N()).Length():0.000} m off it" : $"no move up to {LeftHold.ClearMax:0.00} m keeps the fist on the item")}"
                    )
                );
                if (met)
                    (result.Shift, result.PlaneDepth) = (
                        cleared.U(),
                        DepthAcross(mirror, cleared.U())
                    );
            }
        }
        // A named plane skips the rules the rule's planes pass (Choose's far end and depth): check them, so a game update
        // that moves an item's grip or mesh off its listed plane shows (vr.504 fails on it, #254).
        if (listed)
        {
            bool turns = result.LongAxis && LeftHold.TurnsEnd(namedPlane, grip, end);
            bool deep = result.PlaneDepth > limit;
            if (turns || deep)
            {
                result.NamedProblem = System.FormattableString.Invariant(
                    $"{(turns ? "turns its far end round" : "")}{(turns && deep ? ", " : "")}{(deep ? $"reaches {result.PlaneDepth:0.000} m into the forearm (limit {limit:0.000})" : "")}"
                );
                Plugin.Log.LogInfo(
                    $"[avatar] left hold {item.name} x{s:0.00}: its named plane {result.NamedProblem}"
                );
            }
        }
        // After Clear: a left mirror it moved off the forearm keeps the move (A9 judges the hold as drawn).
        if (useMove && (depthR > limit || result.PlaneDepth > limit))
        {
            Plugin.Log.LogInfo(
                $"[avatar] grip move {item.name} dropped: forearm x{s:0.00} R {depthR:0.000} L {result.PlaneDepth:0.000} m against the limit {limit:0.000}; the game's grip stays"
            );
            var game = MeasureFit(s, false);
            game.MoveDropped = true;
            return game;
        }
        // Kept once the move stands: a dropped move's own fit decides the game grip's plane.
        // Only a plane read wholly on the item's own source: one decided while a live part with no spheres sent some
        // reading to the colliders is decided again at the next fit.
        if (decided && (surface?.Fallbacks ?? 0) == fallbacksAtStart)
        {
            planeCache.Remember(item.itemID, poseCell, useMove, result.Plane, result.PlanesOut);
            Plugin.Log.LogInfo(
                System.FormattableString.Invariant(
                    $"[avatar] left plane {item.name}: {result.Plane}, chosen at the default drawn size x{LeftPlaneCache.DecideScale:0.00}{(gameAlone is { } g && g != result.Plane ? $"; game size alone would take {g}" : "")}"
                )
            );
        }
        else if (decided)
            Plugin.Log.LogDebug(
                $"[avatar] left plane {item.name}: {result.Plane} not kept, colliders this fit ({surface.LastFallback})"
            );
        var fistL = second ? Fist(leftRig, gripL, rotL) : fistR;
        if (second)
            result.SecondShift = ShiftAcross(fistL, Gap(fistL, out _), result.Mirror);
        bool takesSecond =
            second && ItemHoldTable.AcceptsSecondHand(Profile.Handedness, !item.rightHandOnly);
        if (hasAlong)
        {
            // The main line is walked once at game size and shared by every drawn size; a new one is walked over the
            // next frames (MainWalk) while this fit keeps the default grip. At game size the forearm reads deeper than
            // drawn, so a drawn hold gets a range no wider than its own walk would give.
            var mainKey = (
                item.itemID,
                GripAlong.Cell(gripR.N(), MainCellStep),
                result.Plane,
                GripAlong.Cell(result.Shift.N(), MainCellStep),
                GripAlong.Cell(result.SecondShift.N(), MainCellStep),
                takesSecond
            );
            if (mainLines.TryGetValue(mainKey, out var line))
                line.Apply(ref result);
            else
            {
                result.MainPending = true;
                startedWalk = walks.Find(w => w.Key == mainKey);
                if (startedWalk == null)
                {
                    float limit1 =
                        s == 1f ? limit : HoldGuard.Limit(GameDepth(rightRig, gameR, gameRotR, 1f));
                    var walk = new MainWalk
                    {
                        Ordinal = ++walkOrdinal,
                        Key = mainKey,
                        Name = item.name,
                        Walker = (ItemHoldInfo)MemberwiseClone(),
                        Result = result,
                    };
                    // Its own placed spheres: the copy's probes run over later frames, beside this info's.
                    walk.Walker.surface = null;
                    walk.Steps = walk.Walker.MainSteps(
                        walk,
                        size,
                        gripR,
                        gripL,
                        fistR,
                        fistL,
                        takesSecond,
                        limit1,
                        1f,
                        (NVector3[])armRight.Clone()
                    );
                    walks.Add(walk);
                    startedWalk = walk;
                }
            }
        }

        if (second && ItemHoldTable.AcceptsSecondHand(Profile.Handedness, !item.rightHandOnly))
        {
            if (!Aimed)
                WalkLine(ref result, size, gripR, gripL, fistR, fistL);
            else if (hasFore)
            {
                // The left hold's fist and pivot as HoldLocal maps them (it reads this fit, not yet stored); the
                // support hand's bone-from-fist offset is a direction, reflected without the shift.
                var bone = gripL - fistL;
                var origin = LeftHold.Reflect(NVector3.Zero, result.Mirror).U();
                result.ForeR = ForeLineAt(fistR, gripR, bone);
                result.ForeL = ForeLineAt(
                    LeftHold.Reflect(fistR.N(), result.Mirror).U() + result.Shift,
                    LeftHold.Reflect(gripR.N(), result.Mirror).U() + result.Shift,
                    LeftHold.Reflect(bone.N(), result.Mirror).U() - origin
                );
            }
        }
        LineTurn(ref result, s);
        return result;

        float Asym(LeftPlane plane) => AsymOf(MirrorPlane.Of(plane, centre));

        // The plane LeftHold.Choose takes for the right grip gR (fist fR, forearm along dir) drawn sc times smaller.
        // Leaves armRight on gR's forearm.
        LeftPlane Decide(
            Vector3 gR,
            Vector3 fR,
            NVector3 dir,
            float sc,
            float asymO,
            float asymX,
            out bool planesOut
        )
        {
            var g = gR.N();
            HoldGuard.ForearmPoints(g, dir, armRight);
            float lim = HoldGuard.Limit(GameDepth(rightRig, gameR, gameRotR, sc));
            float gapR = Gap(fR, out _);
            float depthO = DepthOn(LeftPlane.Origin, ShiftFor(fR, gapR, LeftPlane.Origin), g, sc);
            float depthX = DepthOn(LeftPlane.CentreX, ShiftFor(fR, gapR, LeftPlane.CentreX), g, sc);
            float depthZ = DepthOn(LeftPlane.CentreZ, ShiftFor(fR, gapR, LeftPlane.CentreZ), g, sc);
            var far = HeldItemShape.FarEnd(BoundsMin.N(), BoundsMax.N(), g);
            var plane = LeftHold.Choose(
                DrawnGap(fR, gR, sc),
                DrawnGap(
                    LeftHold.Reflect(fR.N(), LeftPlane.Origin, centre).U(),
                    LeftHold.Reflect(g, LeftPlane.Origin, centre).U(),
                    sc
                ),
                asymO,
                asymX,
                asymZ,
                // A barrel or a blade along +Z (a launcher, the piton) never takes the half turn: it would point back.
                Barrel || result.Front,
                result.LongAxis && LeftHold.TurnsEnd(LeftPlane.Origin, centre, g, far),
                result.LongAxis && LeftHold.TurnsEnd(LeftPlane.CentreX, centre, g, far),
                result.LongAxis && LeftHold.TurnsEnd(LeftPlane.CentreZ, centre, g, far),
                lim,
                depthO,
                depthX,
                depthZ,
                out planesOut
            );
            // A plane shallower than the kept one was barred by the gap rules (a far end turned round, a front, a barrel).
            if (planesOut && sc == LeftPlaneCache.DecideScale)
                Plugin.Log.LogInfo(
                    $"[avatar] left hold {item.name} x{sc:0.00}: every allowed plane deeper than the limit {lim:0.000} (Origin {depthO:0.000}, CentreX {depthX:0.000}, CentreZ {depthZ:0.000}); kept {plane}, the least deep allowed"
                );
            return plane;
        }

        float DepthOn(LeftPlane plane, Vector3 shift, NVector3 g, float sc)
        {
            var mirror = MirrorPlane.Of(plane, centre);
            var sh = shift.N();
            for (int i = 0; i < armRight.Length; i++)
                armScratch[i] = mirror.Reflect(armRight[i]) + sh;
            return DepthAt(armScratch, mirror.Reflect(g).U() + shift, sc);
        }

        float AsymOf(MirrorPlane plane)
        {
            for (int i = 0; i < probes.Length; i++)
                reflectedGaps[i] = Gap(plane.Reflect(probes[i]).U(), out _);
            return LeftHold.Asymmetry(probeGaps, reflectedGaps, longest);
        }

        Vector3 ShiftFor(Vector3 rightFist, float gap, LeftPlane plane) =>
            ShiftAcross(rightFist, gap, MirrorPlane.Of(plane, centre));

        Vector3 ShiftAcross(Vector3 rightFist, float gap, MirrorPlane plane)
        {
            var leftFist = plane.Reflect(rightFist.N()).U();
            Gap(leftFist, out var closest);
            return LeftHold.Shift(gap, leftFist.N(), closest.N()).U();
        }

        float PlaneDepth(LeftPlane plane, Vector3 shift) =>
            DepthAcross(MirrorPlane.Of(plane, centre), shift);

        float DepthAcross(MirrorPlane plane, Vector3 shift)
        {
            var sh = shift.N();
            for (int i = 0; i < armRight.Length; i++)
                armScratch[i] = plane.Reflect(armRight[i]) + sh;
            return DepthAt(armScratch, plane.Reflect(grip).U() + shift, s);
        }
    }

    /// <summary>How far the left hold's mirror turns the main line's u, so the reflected walked line leaves the stick
    /// the hull follows: the reflection's own share, whatever the right line's angle to u. Run once the line is in.</summary>
    private void LineTurn(ref Fit result, float s)
    {
        if (!hasAlong || !result.HasMain)
            return;
        var mirror = result.Mirror;
        var turned = (mirror.Reflect(result.MainU.N()) - mirror.Reflect(NVector3.Zero)).U();
        float off = Vector3.Angle(turned, result.MainU);
        result.LeftLineOff = Mathf.Min(off, 180f - off);
        var text = System.FormattableString.Invariant(
            $"[avatar] stick line {item.name} x{s:0.00}: the left mirror ({result.Plane}) turns u {result.LeftLineOff:0.0} deg{(result.LeftLineOff > LeftLineOffMax ? "; the left default spot follows u" : "")}"
        );
        Plugin.Log.LogInfo(text);
    }

    /// <summary>The moved main grip's bone rotation (item frame) for the item drawn <paramref name="s"/> times
    /// smaller: the move's turn, tilted off the forearm when it lays a level forearm on the item's body
    /// (Core <see cref="GripMove.ClearForearm"/>), logged when tilted or not cleared.</summary>
    private Quaternion MovedRotation(
        HandRig rightRig,
        Vector3 gameR,
        Quaternion gameRotR,
        float s,
        bool log
    )
    {
        // The move turns the controller's tube (GripFrame), not the hand bone's axes: the bone sits lr off it.
        rightRig.ControllerToBone(out _, out var lr);
        var tube = moveEntry.Rotation((gameRotR * Quaternion.Inverse(lr)).N());
        // Tilted off the forearm's way when the nominal turn lays a level forearm on the item's body (#221): the
        // guard (A9) below stays the judge.
        float limitR = HoldGuard.Limit(GameDepth(rightRig, gameR, gameRotR, s));
        float least = float.PositiveInfinity;
        // The key axis (opening, balloon, head, bail on the thumb side) stays within MoveKeepDegrees, so a tilt
        // never shows a wrong pose: past it the move drops.
        tube = GripMove.ClearForearm(
            tube,
            q =>
            {
                float d = MovedDepth(rightRig, gameR, q.U() * lr, s, limitR);
                least = Mathf.Min(least, d);
                return d;
            },
            limitR,
            GripFrame.ThumbSide,
            GripMove.MoveKeepDegrees,
            out float tilt,
            out bool cleared
        );
        if (log && (tilt > 0f || !cleared))
            Plugin.Log.LogInfo(
                System.FormattableString.Invariant(
                    $"[avatar] grip move {item.name} x{s:0.00}: {(cleared ? $"tilted {tilt:0} deg off the forearm" : $"no tilt up to {GripMove.TiltMaxDegrees:0} deg with its key axis within {GripMove.MoveKeepDegrees:0} clears the forearm")} (limit {limitR:0.000}, least depth tried {least:0.000}{(cleared ? "" : "; " + MoveDiag(rightRig, gameR, tube.U() * lr, s))})"
                )
            );
        return tube.U() * lr;
    }

    /// <summary>
    /// A launcher's fore-grip line for the hold whose main fist is at <paramref name="fist"/> (and grip at
    /// <paramref name="pivot"/>): the support fist at that fist's x and y, seated onto the drawn surface to the main
    /// fist's gap (at most <see cref="ForeSeatGap"/>) at both seed ends, from just ahead of the stock to the muzzle cap,
    /// then carried to the support bone by <paramref name="bone"/>. None with nothing to measure.
    /// </summary>
    private ForeLine ForeLineAt(Vector3 fist, Vector3 pivot, Vector3 bone)
    {
        float gap = Gap(fist, out _);
        float za = BoundsMin.z + foreEntry.AheadNear;
        float zb = float.IsNaN(foreEntry.MuzzleZ)
            ? BoundsMax.z
            : Mathf.Min(foreEntry.MuzzleZ - ForeGrip.MuzzleClear, BoundsMax.z);
        if (float.IsInfinity(gap) || zb - za < TwoHandPose.LineMinLength)
            return default;
        float keep = Mathf.Clamp(gap, 0f, ForeSeatGap);
        return new ForeLine
        {
            Ok = true,
            A = Seat(za) + bone,
            B = Seat(zb) + bone,
            ZA = za,
            ZB = zb,
            FistZ = fist.z,
            PivotZ = pivot.z,
        };

        Vector3 Seat(float z)
        {
            var p = new Vector3(fist.x, fist.y, z);
            float g = Gap(p, out var closest);
            return !float.IsInfinity(g) && g > keep ? closest + (p - closest) * (keep / g) : p;
        }
    }

    /// <summary>
    /// The second-grip line (Core <see cref="TwoHandPose.LineExtent"/>): <c>Hand_L</c> slid along the stick's long
    /// axis, or on a two-hand pole along the line through both grips, while the left fist stays as near the item as
    /// the game grip's and on its own side of the main fist. The longer walk wins when it reaches
    /// <see cref="TwoHandPose.LineMinLength"/>.
    /// </summary>
    private void WalkLine(
        ref Fit result,
        Vector3 size,
        Vector3 gripR,
        Vector3 gripL,
        Vector3 fistR,
        Vector3 fistL
    )
    {
        float gap0 = Gap(fistL, out _);
        // No measurable collider (only concave meshes): every step would read as on the item.
        if (float.IsInfinity(gap0))
            return;
        float bestLength = 0f,
            bestLo = 0f,
            bestHi = 0f;
        var bestDir = Vector3.zero;
        var stick = HoldSweep.StickAxis(size.N()).U();
        if (stick != Vector3.zero)
            Walk(stick);
        var span = gripL - gripR;
        if (Profile.Grip == GripPreset.TwoHandPole && span.magnitude >= TwoHandPose.MinSpacing)
            Walk(span.normalized);
        if (bestLength < TwoHandPose.LineMinLength)
            return;
        result.HasLine = true;
        result.LineA = gripL + bestLo * bestDir;
        result.LineB = gripL + bestHi * bestDir;

        void Walk(Vector3 u)
        {
            float along0 = Vector3.Dot(fistL - fistR, u);
            // The fist moves with the bone: the rotation stays the second grip's.
            TwoHandPose.LineExtent(
                t =>
                {
                    var f = fistL + t * u;
                    return TwoHandPose.LineFistOk(Gap(f, out _), gap0)
                        && TwoHandPose.LineClearOfMain(Vector3.Dot(f - fistR, u), along0);
                },
                out float lo,
                out float hi
            );
            if (hi - lo > bestLength)
            {
                bestLength = hi - lo;
                bestLo = lo;
                bestHi = hi;
                bestDir = u;
            }
        }
    }

    /// <summary>
    /// The main line of a stick the main fist may slide along (Core <see cref="GripAlong"/>, docs/design.md "Hands and
    /// items"): a first pass along the entry's seed while the right fist stays on the item, re-aimed along the stick
    /// between its seated ends (<see cref="GripAlong.ReAim"/>), signed toward the far end so a wire centimetre means
    /// the same in either hand and on every peer. A second pass per hand finds how far the fist slides with it on the
    /// item and its drawn forearm within <paramref name="limit"/>; the left hand's fist and forearm are the right
    /// one's as this fit's left hold maps them, slid along the same item direction. A named line
    /// (<see cref="GripAlongEntry.Named"/>) skips the seeding and the fist's gap: its segment
    /// (<see cref="GripAlong.NamedRange"/>) bounds the slide. Also the second hand's stick on both sides of the main
    /// fist, walked per hand. One step per probe (Core <see cref="TwoHandPose.LineExtentSteps"/>), so
    /// <see cref="Pump"/> can spread it over frames; writes <paramref name="w"/>'s result and reads only locals,
    /// the right forearm <paramref name="arm"/> and this copy's item and entry.
    /// </summary>
    private IEnumerator<int> MainSteps(
        MainWalk w,
        Vector3 size,
        Vector3 gripR,
        Vector3 gripL,
        Vector3 fistR,
        Vector3 fistL,
        bool hull,
        float limit,
        float s,
        NVector3[] arm
    )
    {
        var run = new TwoHandPose.LineRun();
        float gap0 = Gap(fistR, out _);
        w.GapAt = Stopwatch.GetTimestamp();
        bool named = alongEntry.Named;
        float lo1 = 0f,
            hi1 = 0f;
        Vector3 u;
        if (named)
            u = alongEntry.U.U();
        else
        {
            if (float.IsInfinity(gap0))
            {
                Plugin.Log.LogInfo(
                    $"[avatar] main line {item.name}: none, no collider to seat the fist on"
                );
                yield break;
            }
            var toward = HeldItemShape.FarEnd(BoundsMin.N(), BoundsMax.N(), gripR.N()).U() - gripR;
            var span = gripL - gripR;
            var seed = alongEntry.Seed switch
            {
                LineSeed.BoxDiagonal => GripAlong.BoxDiagonal(size.N(), toward.N()).U(),
                LineSeed.Span => span.magnitude >= TwoHandPose.MinSpacing
                    ? span.normalized
                    : Vector3.zero,
                _ => HoldSweep.StickAxis(size.N()).U(),
            };
            if (seed != Vector3.zero)
            {
                var seat = Seat(seed);
                while (seat.MoveNext())
                    yield return 0;
                (lo1, hi1) = (run.Lo, run.Hi);
            }
            // The table's seed can miss the stick (the box diagonal of a bent skewer, a long box axis off a tilted
            // parasol shaft, a log with no long axis: #221): seated shorter than a line, the grip-to-far-end direction
            // and the box's own axes are tried, and the longest seat wins.
            if (hi1 - lo1 < TwoHandPose.LineMinLength)
            {
                // The fist's seat to the drawn surface nearest the far end first: on a straight stick that is the stick.
                Gap(fistR, out var seatAt);
                Gap(gripR + toward, out var tip);
                var along = tip - seatAt;
                foreach (
                    var dir in new[]
                    {
                        along.sqrMagnitude > 1e-6f ? along.normalized : Vector3.zero,
                        toward.normalized,
                        HoldSweep.StickAxis(size.N()).U(),
                        GripAlong.BoxDiagonal(size.N(), toward.N()).U(),
                    }
                )
                {
                    if (dir == Vector3.zero)
                        continue;
                    var seat = Seat(dir);
                    while (seat.MoveNext())
                        yield return 0;
                    if (run.Hi - run.Lo > hi1 - lo1)
                        (seed, lo1, hi1) = (dir, run.Lo, run.Hi);
                    // The first long enough wins: each seat pass reads the drawn surface.
                    if (hi1 - lo1 >= TwoHandPose.LineMinLength)
                        break;
                }
            }
            if (seed == Vector3.zero)
            {
                Plugin.Log.LogInfo(
                    $"[avatar] main line {item.name}: none, no seed ({alongEntry.Seed}; grips {span.magnitude:0.000} m apart)"
                );
                yield break;
            }
            Gap(fistR + lo1 * seed, out var seatLo);
            Gap(fistR + hi1 * seed, out var seatHi);
            u = GripAlong.ReAim(seatLo.N(), seatHi.N()).U();
            if (u == Vector3.zero)
                u = seed;
            if (Vector3.Dot(u, toward) < 0f)
                u = -u;
        }

        var plane = w.Result.Mirror;
        var shift = w.Result.Shift;
        var second = w.Result.SecondShift;
        var sh = shift.N();
        string shortRuns = "";
        var extent = Extent(fistR, gripR, false);
        while (extent.MoveNext())
            yield return 0;
        Trim(false, out float loR, out float hiR);
        extent = Extent(
            LeftHold.Reflect(fistR.N(), plane).U() + shift,
            LeftHold.Reflect(gripR.N(), plane).U() + shift,
            true
        );
        while (extent.MoveNext())
            yield return 0;
        Trim(true, out float loL, out float hiL);
        w.Result.HasMain = loR < 0f || hiR > 0f || loL < 0f || hiL > 0f;
        // Why a stick has no main line (vr.596, #221): the fist's seat pass, then each hand's guarded range.
        var how = named
            ? "named line"
            : System.FormattableString.Invariant(
                $"seed {alongEntry.Seed}, fist gap {gap0:0.000} m, seated {lo1:0.000} to {hi1:0.000} m"
            );
        Plugin.Log.LogInfo(
            System.FormattableString.Invariant(
                $"[avatar] main line {item.name} x{s:0.00}: {how}, R {loR:0.000} to {hiR:0.000} m, L {loL:0.000} to {hiL:0.000} m{shortRuns}{(w.Result.HasMain ? "" : " (none: shorter than the minimum or past the forearm limit)")}"
            )
        );
        w.Result.MainU = u;
        w.Result.MainFist = fistR;
        (w.Result.MainLoR, w.Result.MainHiR) = (loR, hiR);
        (w.Result.MainLoL, w.Result.MainHiL) = (loL, hiL);
        if (!hull)
            yield break;
        for (int h = 0; h < 2; h++)
        {
            var fist = h == 0 ? fistL : LeftHold.Reflect(fistL.N(), plane).U() + second;
            var bone = h == 0 ? gripL : LeftHold.Reflect(gripL.N(), plane).U() + second;
            float lo = 0f,
                hi = 0f;
            // A parasol's second hand also takes the shaft above the handle (SecondAbove): walked on the drawn surface.
            if (named && !alongEntry.SecondAbove)
                GripAlong.NamedRange(alongEntry, fist.N(), out lo, out hi);
            else
            {
                float g0 = Gap(fist, out _);
                if (!float.IsInfinity(g0))
                {
                    var walk = TwoHandPose.LineExtentSteps(
                        t => TwoHandPose.LineFistOk(Gap(fist + t * u, out _), g0),
                        run
                    );
                    while (walk.MoveNext())
                        yield return 0;
                    (lo, hi) = (run.Lo, run.Hi);
                    // Below the handle's lower ring the walk reads the hook's hull: the named handle bounds that end.
                    // Never past where the fist left the hull.
                    if (named && alongEntry.SecondAbove)
                    {
                        GripAlong.NamedRange(alongEntry, fist.N(), out float namedLo, out _);
                        lo = Mathf.Max(lo, namedLo);
                    }
                }
            }
            var stick =
                hi - lo < TwoHandPose.LineMinLength
                    ? default
                    : new StickHull
                    {
                        Ok = true,
                        Bone = bone,
                        Fist = fist,
                        Lo = lo,
                        Hi = hi,
                    };
            if (h == 0)
                w.Result.HullR = stick;
            else
                w.Result.HullL = stick;
        }

        IEnumerator<int> Seat(Vector3 dir) =>
            TwoHandPose.LineExtentSteps(
                t => TwoHandPose.LineFistOk(Gap(fistR + t * dir, out _), gap0),
                run
            );

        IEnumerator<int> Extent(Vector3 fist, Vector3 pivot, bool mirrored)
        {
            float g0 = Gap(fist, out _);
            // Never tighter than the default grip's own depth: that hold is kept whatever the line does, and a convex
            // hull can read it just past the limit (the held Glizzy's left default grip, #221), which refused every point.
            float lineLimit = GripAlong.LineLimit(limit, ArmDepth(0f));
            float segLo = 0f,
                segHi = 0f;
            if (named)
                GripAlong.NamedRange(alongEntry, fist.N(), out segLo, out segHi);
            return TwoHandPose.LineExtentSteps(
                t =>
                {
                    // A named line's segment stands in for the fist's gap, which follows the convex hulls.
                    if (
                        named
                            ? t < segLo - NamedSlack || t > segHi + NamedSlack
                            : !TwoHandPose.LineFistOk(Gap(fist + t * u, out _), g0)
                    )
                        return false;
                    // Negated: a NaN depth (nothing to measure) refuses nothing.
                    return !(ArmDepth(t) > lineLimit);
                },
                run
            );

            float ArmDepth(float t)
            {
                var off = (t * u).N();
                for (int i = 0; i < arm.Length; i++)
                    armScratch[i] =
                        (mirrored ? LeftHold.Reflect(arm[i], plane) + sh : arm[i]) + off;
                return DepthAt(armScratch, pivot + t * u, s);
            }
        }

        // Too short to slide along: the default grip only, its run logged (vr.596's note points here).
        void Trim(bool mirrored, out float lo, out float hi)
        {
            (lo, hi) = (run.Lo, run.Hi);
            if (hi - lo >= TwoHandPose.LineMinLength)
                return;
            if (hi > lo)
                shortRuns += System.FormattableString.Invariant(
                    $", {(mirrored ? "L" : "R")} ran only {lo:0.000} to {hi:0.000} m"
                );
            lo = hi = 0f;
        }
    }

    /// <summary>The <see cref="GripMove"/> of <c>Hand_R</c> (at <paramref name="gameGrip"/>) as a shift: the bone grip
    /// at <paramref name="rot"/> that puts <paramref name="rig"/>'s fist on the move's target, seated to
    /// <see cref="GripFit.CloseInGap"/> off the drawn surface when it sits farther out.</summary>
    private Vector3 MoveShift(HandRig rig, Vector3 gameGrip, Quaternion rot)
    {
        var fist = moveEntry.Fist.U();
        float gap = Gap(fist, out var closest);
        if (!float.IsInfinity(gap) && gap > GripFit.CloseInGap)
            fist = closest + (fist - closest) * (GripFit.CloseInGap / gap);
        // Fist(rig, 0, rot) is the bone-to-fist offset at this rotation.
        return fist - Fist(rig, Vector3.zero, rot) - gameGrip;
    }

    /// <summary>Diagnostics for a move the tilt does not clear (#221): the target's gap to the drawn surface, which
    /// forearm sample (0 elbow end, 8 wrist end) reaches deepest and how deep, at rotation <paramref name="rot"/>.</summary>
    private string MoveDiag(HandRig rig, Vector3 gameGrip, Quaternion rot, float s)
    {
        var grip = gameGrip + MoveShift(rig, gameGrip, rot);
        HoldGuard.ForearmPoints(grip.N(), (rot * rig.ForearmInBone).N(), armScratch);
        int deepest = -1;
        float least = float.PositiveInfinity;
        for (int i = 0; i < armScratch.Length; i++)
        {
            float g = DrawnGap(armScratch[i].U(), grip, s);
            if (g < least)
                (least, deepest) = (g, i);
        }
        return System.FormattableString.Invariant(
            $"target gap {Gap(moveEntry.Fist.U(), out _):0.000} m, bone gap {Gap(grip, out _):0.000} m, deepest sample {deepest} at {HoldGuard.ForearmRadius - least:0.000} m"
        );
    }

    /// <summary>The deeper of both forearms' drawn depths with the moved fist on its target at bone rotation
    /// <paramref name="rot"/> (<see cref="MoveShift"/>), as the move guard measures it; the right alone once it is
    /// past <paramref name="limit"/>.</summary>
    private float MovedDepth(HandRig rig, Vector3 gameGrip, Quaternion rot, float s, float limit)
    {
        var grip = gameGrip + MoveShift(rig, gameGrip, rot);
        HoldGuard.ForearmPoints(grip.N(), (rot * rig.ForearmInBone).N(), armScratch);
        float right = DepthAt(armScratch, grip, s);
        // Past the limit already: the left forearm cannot bring it back, and each depth reads the drawn surface.
        if (right > limit)
            return right;
        // The left hold's forearm too, mirrored across the moved items' left plane, Origin (its plane and shift are
        // fitted later; the guard judges those): A9 drops the move on either hand.
        for (int i = 0; i < armScratch.Length; i++)
            armScratch[i] = LeftHold.Reflect(armScratch[i], LeftPlane.Origin, NVector3.Zero);
        float left = DepthAt(
            armScratch,
            LeftHold.Reflect(grip.N(), LeftPlane.Origin, NVector3.Zero).U(),
            s
        );
        return float.IsNaN(right) ? left
            : float.IsNaN(left) ? right
            : Mathf.Max(right, left);
    }

    /// <summary>The close-in move of one grip (<see cref="GripFit.CloseInShift"/>): along the direction from the fist to
    /// the nearest point of the drawn surface, as far as the wrist keeps its clearance and that hand's forearm, drawn at <paramref name="s"/>,
    /// is no deeper than <paramref name="cap"/> (<see cref="GripFit.ForearmCap"/>; NaN for no cap).</summary>
    private Vector3 CloseIn(HandRig rig, Vector3 grip, Quaternion rot, float s, float cap)
    {
        var fist = Fist(rig, grip, rot);
        float fistGap = Gap(fist, out var closest);
        var dir = closest - fist;
        if (float.IsInfinity(fistGap) || dir.sqrMagnitude < 1e-10f)
            return Vector3.zero;
        dir.Normalize();
        float wristMin = Mathf.Min(Gap(grip, out _), GripFit.WristClear);
        var towardElbow = (rot * rig.ForearmInBone).N();
        float move = GripFit.CloseInShift(
            fistGap,
            m =>
            {
                var g = grip + m * dir;
                if (!(Gap(g, out _) >= wristMin))
                    return false;
                HoldGuard.ForearmPoints(g.N(), towardElbow, armScratch);
                // Negated: a NaN cap or depth (nothing to measure) refuses nothing.
                return !(DepthAt(armScratch, g, s) > cap);
            }
        );
        return move * dir;
    }

    /// <summary>The forearm depth of the game's own hold drawn at <paramref name="s"/>: <paramref name="rig"/>'s bone
    /// on its game grip (<paramref name="grip"/>, <paramref name="rot"/>), shrunk about it; for the right hand
    /// vr.504's baseline.</summary>
    private float GameDepth(HandRig rig, Vector3 grip, Quaternion rot, float s)
    {
        HoldGuard.ForearmPoints(grip.N(), (rot * rig.ForearmInBone).N(), armScratch);
        return DepthAt(armScratch, grip, s);
    }

    /// <summary>The game's right hold's drawn forearm depth (<see cref="GameDepth"/>) on the bound item; NaN without
    /// <c>Hand_R</c> or a rig.</summary>
    private float GameDrawnDepth(float s) =>
        GripRight != null && HandRig.Built(false) != null
            ? GameDepth(
                HandRig.Built(false),
                GripRight.localPosition,
                Quaternion.Inverse(item.transform.rotation) * GripRight.rotation,
                s
            )
            : float.NaN;

    /// <summary>The controller origin (the fist) in the item frame with <paramref name="rig"/>'s hand bone on a grip
    /// at <paramref name="grip"/>, <paramref name="rot"/>, as ItemInController puts it before any turn.</summary>
    private static Vector3 Fist(HandRig rig, Vector3 grip, Quaternion rot)
    {
        rig.ControllerToBone(out var lp, out var lr);
        return grip + rot * (Quaternion.Inverse(lr) * -lp);
    }

    /// <summary>How deep the forearm <paramref name="points"/> (item frame, game size) reach into the item drawn
    /// <paramref name="s"/> times smaller about <paramref name="pivot"/>: the forearm radius less the least drawn gap;
    /// NaN with nothing to measure.</summary>
    private float DepthAt(NVector3[] points, Vector3 pivot, float s)
    {
        float least = float.PositiveInfinity;
        for (int i = 0; i < points.Length; i++)
            least = Mathf.Min(least, DrawnGap(points[i].U(), pivot, s));
        return float.IsInfinity(least) ? float.NaN : HoldGuard.ForearmRadius - least;
    }

    /// <summary>An item-frame point (game size) off the item drawn <paramref name="s"/> times smaller about
    /// <paramref name="pivot"/>: the item shrinks and the hand does not, so the point maps out from the pivot and the
    /// gap scales back (as vr.504's DrawnGap), and the nearest surface point, as drawn.</summary>
    private float DrawnGap(Vector3 local, Vector3 pivot, float s) =>
        DrawnGap(local, pivot, s, out _);

    private float DrawnGap(Vector3 local, Vector3 pivot, float s, out Vector3 nearest)
    {
        float gap = Gap(pivot + (local - pivot) / s, out var c) * s;
        nearest = pivot + (c - pivot) * s;
        return gap;
    }

    /// <summary>
    /// How deep a forearm reaches into the item posed at <paramref name="itemPos"/>, <paramref name="itemRot"/> in
    /// the controller frame and drawn <paramref name="s"/> times smaller about <paramref name="pivot"/>: the forearm
    /// <paramref name="ctrlPoints"/> are in the controller frame (Core <see cref="HoldGuard.ForearmPoints"/>). NaN with
    /// nothing to measure.
    /// </summary>
    internal float DrawnDepth(
        Vector3 itemPos,
        Quaternion itemRot,
        NVector3[] ctrlPoints,
        Vector3 pivot,
        float s
    )
    {
        var inv = Quaternion.Inverse(itemRot);
        float least = float.PositiveInfinity;
        for (int i = 0; i < ctrlPoints.Length; i++)
            least = Mathf.Min(least, DrawnGap(inv * (ctrlPoints[i].U() - itemPos), pivot, s));
        return float.IsInfinity(least) ? float.NaN : HoldGuard.ForearmRadius - least;
    }

    /// <summary>One hand's forearm guard results (Core <see cref="HoldGuard"/>) with the inputs they were measured
    /// for; recomputed when the item, its drawn scale, the passport shrink, the chosen grip or the wrist offsets
    /// change.</summary>
    private struct GuardSlot
    {
        public bool Keyed;
        public ushort Id;
        public int Scale;
        public bool Shrunk;
        public sbyte Choice;
        public Vector3 Lp;
        public Quaternion Lr;

        /// <summary>A book's <see cref="HoldPivot"/> when measured; zero for other items.</summary>
        public Vector3 Pivot;
        public float Limit;
        public bool HasShare;

        /// <summary>The share the turn shows: the first one measured, kept (Core <see cref="ShareHold"/>).</summary>
#pragma warning disable S3459 // A mutable struct: LimitFrontTurn sets it in place (Shown.Set).
        public ShareHold Shown;
#pragma warning restore S3459
        public float ShareDepth;
        public bool HasSlide;
        public Vector3 Aim;
        public float Slide;
        public float SlideDepth;

        /// <summary>The share of the drawn arm's bend this hold takes (Core <see cref="HoldGuard.BendShare"/>).</summary>
        public float Bend;
    }

    private GuardSlot rightGuard;
    private GuardSlot leftGuard;

    private ref GuardSlot Slot(bool left) => ref left ? ref leftGuard : ref rightGuard;

    /// <summary>The held item left the hand (a drop, a stow, another item): the slots match on the item type, and a
    /// book keeps its share for the whole hold, so a book of the same type picked up next would show this hold's share.
    /// Both hands measure afresh.</summary>
    internal void ForgetGuards() => leftGuard = rightGuard = default;

    /// <summary>The guards may measure: the fit is in and the item stands at game size with a solid collider.</summary>
    private bool GuardMeasurable() => Measurable() && Left().Ready;

    /// <summary>True when <paramref name="slot"/> was measured for these inputs; otherwise starts it afresh for them
    /// and returns false. A book keeps its slot for the hold once it has a share (Core <see cref="ShareHold"/>).</summary>
    private bool Keep(ref GuardSlot slot, bool left, float s, Vector3 lp, Quaternion lr)
    {
        int scale = Mathf.RoundToInt(s * 100f);
        bool shrunk = HeldPassport.Shrunk(item);
        bool isBook = IsBook;
        var pivot = isBook ? HoldPivot(left) : Vector3.zero;
        // The guards measure about the chosen grip (HoldPivot).
        sbyte choice = Choice;
        bool sameKey =
            slot.Keyed
            && slot.Id == item.itemID
            && slot.Scale == scale
            && slot.Shrunk == shrunk
            && slot.Choice == choice;
        bool changed =
            (lp - slot.Lp).sqrMagnitude > 1e-6f
            || Quaternion.Angle(lr, slot.Lr) > 0.5f
            || ArmReach.AnchorMoved(slot.Pivot.N(), pivot.N());
        // A book's pivot rides its covers, but its share stays the one measured at the hold's start through every open
        // and close (#221 round 6): the weld is angular-locked to the hand, so a share changed mid-hold left the fist
        // off its seat. A new key (another grip, drawn size) is a new hold and measures afresh.
        if (slot.Shown.KeepsSlot(sameKey, changed, isBook))
            return true;
        slot = new GuardSlot
        {
            Keyed = true,
            Id = item.itemID,
            Scale = scale,
            Shrunk = shrunk,
            Choice = choice,
            Lp = lp,
            Lr = lr,
            Pivot = pivot,
            Limit = HoldGuard.Limit(GameDrawnDepth(s)),
        };
        return false;
    }

    /// <summary>
    /// Keeps the largest share of the front turn (from <paramref name="pos0"/>, <paramref name="rot0"/> to the turned
    /// <paramref name="pos"/>, <paramref name="rot"/>, about the fist) whose drawn forearm depth stays within the
    /// guard limit (Core <see cref="HoldGuard.LargestShare"/>). Measured once per item, hand, scale and wrist offsets;
    /// while the item cannot be measured the last share of the same item stands within a hold (a drop forgets it:
    /// <see cref="ForgetGuards"/>), else the full turn. A book keeps its first share for the whole hold, open or closed (Core <see cref="ShareHold"/>, #221).
    /// </summary>
    internal void LimitFrontTurn(
        HandRig rig,
        float s,
        Vector3 pos0,
        Quaternion rot0,
        ref Vector3 pos,
        ref Quaternion rot
    )
    {
        if (item == null || rig == null)
            return;
        ref var slot = ref Slot(rig.IsLeft);
        if (GuardMeasurable())
        {
            rig.ControllerToBone(out var lp, out var lr);
            if (!Keep(ref slot, rig.IsLeft, s, lp, lr) || !slot.HasShare)
            {
                float share = MeasureShare(
                    rig,
                    s,
                    pos0,
                    rot0,
                    rot,
                    slot.Limit,
                    out slot.ShareDepth
                );
                slot.HasShare = true;
                slot.Shown.Set(share);
                HoldGuard.TurnPart(
                    pos0.N(),
                    rot0.N(),
                    rot.N(),
                    slot.Shown.Shown,
                    out var at,
                    out var turned
                );
                slot.Bend = MeasureBend(rig, s, at.U(), turned.U());
                // The slide was measured on the turned pose.
                slot.HasSlide = false;
            }
        }
        else if (!(slot.Keyed && slot.Id == item.itemID && slot.HasShare))
            return;
        float shown = slot.Shown.Shown;
        if (shown >= 1f)
            return;
        HoldGuard.TurnPart(pos0.N(), rot0.N(), rot.N(), shown, out var p, out var r);
        pos = p.U();
        rot = r.U();
    }

    private float MeasureShare(
        HandRig rig,
        float s,
        Vector3 pos0,
        Quaternion rot0,
        Quaternion rot1,
        float limit,
        out float depth
    )
    {
        rig.ControllerToBone(out var lp, out var lr);
        HoldGuard.ForearmPoints(lp.N(), (lr * rig.ForearmInBone).N(), armControl);
        var pivot = HoldPivot(rig.IsLeft);
        var p0 = pos0.N();
        var r0 = rot0.N();
        var r1 = rot1.N();
        float share = HoldGuard.LargestShare(DepthOf, limit);
        depth = DepthOf(share);
        return share;

        float DepthOf(float t)
        {
            HoldGuard.TurnPart(p0, r0, r1, t, out var p, out var r);
            return DrawnDepth(p.U(), r.U(), armControl, pivot, s);
        }
    }

    /// <summary>The share of the drawn arm's bend that leaves the item, posed like this in the controller frame, no
    /// deeper in the forearm (Core <see cref="HoldGuard.BendShare"/>).</summary>
    private float MeasureBend(HandRig rig, float s, Vector3 pos, Quaternion rot)
    {
        rig.ControllerToBone(out var lp, out var lr);
        var straight = (lr * rig.ForearmInBone).N();
        var pivot = HoldPivot(rig.IsLeft);
        return HoldGuard.BendShare(t =>
        {
            HoldGuard.ForearmPoints(
                lp.N(),
                HoldGuard.BentForearm(straight, rig.IsLeft, t),
                armControl
            );
            return DrawnDepth(pos, rot, armControl, pivot, s);
        });
    }

    /// <summary>How much of the bend a holding arm is drawn with the <paramref name="left"/> hand's hold takes: all of it
    /// for an item in the game's own hold, which no guard has measured.</summary>
    internal float BendShare(bool left)
    {
        ref var slot = ref Slot(left);
        return
            item != null && slot.Keyed && slot.Id == item.itemID && (slot.HasShare || slot.HasSlide)
            ? slot.Bend
            : 1f;
    }

    /// <summary>
    /// Slides a barrel item forward along its own +Z (the aim) by the least distance that brings the drawn forearm
    /// within the guard limit while the fist stays on the item (Core <see cref="HoldGuard.SmallestSlide"/>). Measured
    /// once per item, hand, scale, wrist offsets and aim (2 degrees); while the item cannot be measured the last slide
    /// of the same item stands within a hold (a drop forgets it: <see cref="ForgetGuards"/>), else none.
    /// </summary>
    internal void SlideBarrel(
        HandRig rig,
        float s,
        Vector3 aim,
        ref Vector3 pos,
        ref Quaternion rot
    )
    {
        if (item == null || rig == null)
            return;
        ref var slot = ref Slot(rig.IsLeft);
        if (GuardMeasurable())
        {
            rig.ControllerToBone(out var lp, out var lr);
            if (
                !Keep(ref slot, rig.IsLeft, s, lp, lr)
                || !slot.HasSlide
                || Vector3.Angle(aim, slot.Aim) > 2f
            )
            {
                slot.Slide = MeasureSlide(rig, s, pos, rot, slot.Limit, out slot.SlideDepth);
                slot.Aim = aim;
                slot.HasSlide = true;
                slot.Bend = MeasureBend(rig, s, pos + rot * new Vector3(0f, 0f, slot.Slide), rot);
            }
        }
        else if (!(slot.Keyed && slot.Id == item.itemID && slot.HasSlide))
            return;
        if (slot.Slide > 0f)
            pos += rot * new Vector3(0f, 0f, slot.Slide);
    }

    private float MeasureSlide(
        HandRig rig,
        float s,
        Vector3 pos,
        Quaternion rot,
        float limit,
        out float depth
    )
    {
        rig.ControllerToBone(out var lp, out var lr);
        HoldGuard.ForearmPoints(lp.N(), (lr * rig.ForearmInBone).N(), armControl);
        var pivot = HoldPivot(rig.IsLeft);
        var fist = Quaternion.Inverse(rot) * -pos;
        var forward = rot * Vector3.forward;
        // The fist slides back along the item as the item slides forward: it stays 0.04 m inside the near end.
        float dMax = Mathf.Max(0f, fist.z - BoundsMin.z - 0.04f);
        float slide = HoldGuard.SmallestSlide(DepthOf, GapOf, GapOf(0f), limit, dMax, out bool met);
        depth = DepthOf(slide);
        if (!met && slideLogged.Add(item.itemID * 2 + (rig.IsLeft ? 1 : 0)))
            Plugin.Log.LogInfo(
                $"[avatar] barrel slide {item.name} {(rig.IsLeft ? "left" : "right")}: no slide up to {dMax:0.000} m keeps the forearm within {limit:0.000} m; kept {slide:0.000} m at depth {depth:0.000}"
            );
        return slide;

        float DepthOf(float d) => DrawnDepth(pos + forward * d, rot, armControl, pivot, s);

        float GapOf(float d) => DrawnGap(fist - new Vector3(0f, 0f, d), pivot, s);
    }

    /// <summary>The <paramref name="left"/> hand's guard results on the bound item (self-test vr.504): the share of
    /// the front turn shown (<see cref="ShareHold"/>), the barrel slide and the model's
    /// forearm depth at the guarded pose. False when neither guard has measured this item; the share is NaN until
    /// the front-turn guard has measured one.</summary>
    internal bool Guard(bool left, out float share, out float slide, out float modelDepth)
    {
        ref var slot = ref Slot(left);
        bool any =
            item != null
            && slot.Keyed
            && slot.Id == item.itemID
            && (slot.HasShare || slot.HasSlide);
        share = any && slot.HasShare ? slot.Shown.Shown : float.NaN;
        slide = any && slot.HasSlide ? slot.Slide : 0f;
        modelDepth =
            !any ? float.NaN
            : slot.HasSlide ? slot.SlideDepth
            : slot.ShareDepth;
        return any;
    }

    /// <summary>Distance from an item-frame point to the item's drawn surface, metres, and the nearest point on it
    /// (the point itself inside): the drawn-surface table (<see cref="ItemSurface"/>, #261), falling back to the solid
    /// colliders (Collider.ClosestPoint) when the item has no matching entry or this frame cannot read it.</summary>
    private float Gap(Vector3 local, out Vector3 closest) => Gap(local, out closest, out _);

    private float Gap(Vector3 local, out Vector3 closest, out bool onTable)
    {
        surface ??= new ItemSurface();
        onTable = surface.Ready(item);
        return onTable ? surface.Gap(local, out closest) : ColliderGap(local, out closest);
    }

    /// <summary>Distance from an item-frame point to the item's solid colliders, and the nearest point on them
    /// (Collider.ClosestPoint: the point itself inside one).</summary>
    private float ColliderGap(Vector3 local, out Vector3 closest)
    {
        var t = item.transform;
        var world = t.TransformPoint(local);
        float best = float.PositiveInfinity;
        closest = local;
        foreach (var col in item.colliders)
        {
            // ClosestPoint takes no concave mesh; no item has one (docs/research/item-grab-shapes.md).
            if (!Solid(col) || col is MeshCollider { convex: false })
                continue;
            var q = col.ClosestPoint(world);
            float d = (q - world).sqrMagnitude;
            if (d < best)
            {
                best = d;
                closest = t.InverseTransformPoint(q);
            }
        }
        return Mathf.Sqrt(best);
    }

    /// <summary>Refreshes this cache entry for <paramref name="target"/>; cheap when the item is unchanged. A new item
    /// tries its grip fit at once (AttachToHoldingHand runs right after the game turns its colliders on,
    /// CharacterItems.cs:625-636).</summary>
    public bool Bind(Item target)
    {
        if (target == null)
        {
            item = null;
            Strap = false;
            poseChoiceSet = false;
            book = null;
            anchors.Bind(null, null);
            return false;
        }
        if (target == item)
            return true;

        item = target;
        poseChoice = 0;
        poseChoiceSet = false;
        GripRight = target.transform.Find("Hand_R");
        GripLeft = target.transform.Find("Hand_L");
        if (!byId.TryGetValue(target.itemID, out var entry))
        {
            bool any = LocalBounds(target, out entry.Min, out entry.Max);
            var traits = Traits(target, any, entry.Max - entry.Min, out entry.Edible);
            entry.Aimed = (traits & ItemTraits.Shooter) != 0;
            entry.Barrel = entry.Aimed || target.GetComponent<ClimbingSpikeComponent>() != null;
            entry.Strap = target is Backpack;
            entry.Top = target is Backpack pack ? PackTop(pack) : Vector3.zero;
            entry.Feet = target is Backpack worn ? PackFeet(worn) : null;
            // A pack's front only aims its strap hold outward (PackStrap): it never turns to the eyes.
            entry.HasFront = ItemFront.TryGet(target.name, out var front) && !entry.Strap;
            entry.HasMove = GripMove.TryGet(target.name, out entry.Move);
            entry.HasFore = ForeGrip.TryGet(target.name, out entry.Fore);
            entry.HasAlong = GripAlong.TryGet(target.name, out entry.Along);
            BookGrip.TryGet(target.name, out entry.Book);
            entry.Front = front.U();
            entry.Profile = ItemHoldTable.Classify(
                target.UIData?.itemName + " " + target.name,
                traits
            );
            byId[target.itemID] = entry;
            Plugin.Log.LogDebug(
                $"[avatar] hold profile {target.name}: {entry.Profile} ({traits}), size {entry.Max - entry.Min}, front {(entry.HasFront ? "" : "none ")}{entry.Front}"
            );
            if (target.rightHandOnly && GripLeft != null)
                Plugin.Log.LogInfo(
                    $"[avatar] grip {target.name}: rightHandOnly, Hand_L is not a grip"
                );
        }
        Profile = entry.Profile;
        Edible = entry.Edible;
        Aimed = entry.Aimed;
        Barrel = entry.Barrel;
        HasFront = entry.HasFront;
        Front = entry.Front;
        Strap = entry.Strap;
        strapTop = entry.Top;
        StrapFeet = entry.Feet;
        BoundsMin = entry.Min;
        BoundsMax = entry.Max;
        hasMove = entry.HasMove;
        moveEntry = entry.Move;
        hasFore = entry.HasFore;
        foreEntry = entry.Fore;
        hasAlong = entry.HasAlong;
        alongEntry = entry.Along;
        book = entry.Book;
        anchors.Bind(target, book);
        _ = FitReady;
        return true;
    }

    /// <summary>Bounds of the active meshes in the item's frame, every corner carried through its own transform: a
    /// mesh turned on its child (a bottle lying in the prefab) keeps its true extents.</summary>
    private static bool LocalBounds(Item item, out Vector3 min, out Vector3 max) =>
        LocalBounds(item.transform, item.gameObject, false, out min, out max);

    /// <summary><see cref="LocalBounds(Item, out Vector3, out Vector3)"/> of the meshes under <paramref name="part"/>,
    /// in <paramref name="itemRoot"/>'s frame, with or without the inactive ones.</summary>
    private static bool LocalBounds(
        Transform itemRoot,
        GameObject part,
        bool inactive,
        out Vector3 min,
        out Vector3 max
    )
    {
        min = Vector3.positiveInfinity;
        max = Vector3.negativeInfinity;
        var toItem = itemRoot.worldToLocalMatrix;
        part.GetComponentsInChildren(inactive, filters);
        foreach (var filter in filters)
        {
            if (filter.sharedMesh != null)
                Add(
                    toItem * filter.transform.localToWorldMatrix,
                    filter.sharedMesh.bounds,
                    ref min,
                    ref max
                );
        }
        part.GetComponentsInChildren(inactive, skins);
        foreach (var skin in skins)
        {
            // Skinned bounds are in the root bone's frame (the renderer's own without one).
            var frame = skin.rootBone != null ? skin.rootBone : skin.transform;
            Add(toItem * frame.localToWorldMatrix, skin.localBounds, ref min, ref max);
        }
        filters.Clear();
        skins.Clear();
        if (min.x <= max.x)
            return true;
        min = max = Vector3.zero;
        return false;
    }

    private static readonly Dictionary<string, Vector3> packTops = new(
        System.StringComparer.Ordinal
    );

    /// <summary>
    /// The top centre of a pack's drawn box in its item frame, where the strap hold hangs it from (Core
    /// <see cref="PackStrap"/>): the box of its <c>heldMesh</c> (Backpack.cs:18, inactive on the ground and on a
    /// prefab, so read with the inactive parts), else of the item's own meshes, else the ground box the data has
    /// (<see cref="ItemDrawnBox"/>). Cached by prefab name, so an instance and its prefab agree (the held pack and the
    /// stand-ins). Mesh bounds are readable without Read/Write. Its x is the pack's mirror plane, x = 0, not the box's
    /// middle: the left hand holds the plain mirror (<see cref="PackStrap.StrapOf"/>), which puts the fist on the
    /// strap point reflected, so a point off the plane lands the left fist twice its offset from the strap. The
    /// Fannypack is even about x = 0 but for its buckle (docs/research/item-left-holds.csv: mirror asymmetry 0.027 m,
    /// vertex centre x 0.007, plane Origin), and its box middle drew the left fist 0.046-0.051 m from the strap against
    /// 0.025 in the right (vr.594); the Backpack and Jetpack measure 0.000 there.
    /// </summary>
    internal static Vector3 PackTop(Backpack pack)
    {
        var key = ItemFront.Key(pack.name);
        if (packTops.TryGetValue(key, out var top))
            return top;
        var root = pack.transform;
        bool any =
            pack.heldMesh != null
                ? LocalBounds(root, pack.heldMesh, true, out var min, out var max)
                : LocalBounds(root, pack.gameObject, false, out min, out max);
        string from = pack.heldMesh != null ? "heldMesh" : "item meshes";
        if (!any && ItemDrawnBox.TryGet(key, out var lo, out var hi))
        {
            // That box keeps the root's scale; the item frame does not.
            var s = root.lossyScale;
            min = new Vector3(lo.X / s.x, lo.Y / s.y, lo.Z / s.z);
            max = new Vector3(hi.X / s.x, hi.Y / s.y, hi.Z / s.z);
            any = true;
            from = "drawn box data";
        }
        top = any ? new Vector3(0f, max.y, (min.z + max.z) * 0.5f) : Vector3.zero;
        packTops[key] = top;
        Plugin.Log.LogDebug(
            $"[avatar] pack strap {key}: top {top} from {(any ? from : "nothing, the origin")}"
        );
        return top;
    }

    private static readonly Dictionary<string, Vector3[]> packFeet = new(
        System.StringComparer.Ordinal
    );

    /// <summary>
    /// The corners of a pack's solid held colliders, each collider's own box, in the item frame: what the strap hold
    /// keeps out of the ground (Core <see cref="PackStrap.GroundLift"/>, #257). The colliders under its
    /// <c>heldMesh</c> (inactive on the ground and on a prefab, so read with the inactive ones), else all of the
    /// item's. Cached by prefab name, as <see cref="PackTop"/>, so the held pack and the stand-ins lift alike.
    /// </summary>
    internal static Vector3[] PackFeet(Backpack pack)
    {
        var key = ItemFront.Key(pack.name);
        if (packFeet.TryGetValue(key, out var feet))
            return feet;
        var corners = new List<Vector3>();
        var toItem = pack.transform.worldToLocalMatrix;
        if (pack.heldMesh != null)
            AddCorners(toItem, pack.heldMesh, corners);
        if (corners.Count == 0)
            AddCorners(toItem, pack.gameObject, corners);
        feet = corners.ToArray();
        packFeet[key] = feet;
        Plugin.Log.LogDebug(
            $"[avatar] pack strap {key}: {feet.Length / 8} held colliders kept out of the ground"
        );
        return feet;
    }

    private static readonly Dictionary<string, Vector3[]> packDropFeet = new(
        System.StringComparer.Ordinal
    );

    /// <summary>
    /// The corners of every solid collider a pack has, held and ground meshes both, each collider's own box, in the
    /// item frame: what a drop keeps out of the body and the ground (Core <see cref="PackSpawn"/>, #257). A dropped
    /// pack spawns in <c>ItemState.Ground</c>, but <c>Backpack.Update</c> (Backpack.cs:38-45) turns its
    /// <c>heldMesh</c> off only on its first frame, so the physics steps before that see both. Cached by prefab name.
    /// </summary>
    internal static Vector3[] PackDropFeet(Backpack pack)
    {
        var key = ItemFront.Key(pack.name);
        if (packDropFeet.TryGetValue(key, out var feet))
            return feet;
        var corners = new List<Vector3>();
        AddCorners(pack.transform.worldToLocalMatrix, pack.gameObject, corners);
        feet = corners.Count > 0 ? corners.ToArray() : PackFeet(pack);
        packDropFeet[key] = feet;
        Plugin.Log.LogDebug(
            $"[avatar] pack drop {key}: {corners.Count / 8} colliders kept out of the body and the ground"
        );
        return feet;
    }

    /// <summary>shortcut: mesh and box colliders only (every pack's are convex meshes), and a box reaches a little
    /// past a rounded hull, so a pack can hang a few cm over the ground; read the hull's own points if that shows.</summary>
    private static void AddCorners(Matrix4x4 toItem, GameObject part, List<Vector3> corners)
    {
        foreach (var col in part.GetComponentsInChildren<Collider>(true))
        {
            Bounds box;
            if (col.isTrigger)
                continue;
            if (col is MeshCollider mesh && mesh.sharedMesh != null)
                box = mesh.sharedMesh.bounds;
            else if (col is BoxCollider b)
                box = new Bounds(b.center, b.size);
            else
                continue;
            var m = toItem * col.transform.localToWorldMatrix;
            var c = box.center;
            var e = box.extents;
            for (int i = 0; i < 8; i++)
                corners.Add(
                    m.MultiplyPoint3x4(
                        new Vector3(
                            c.x + ((i & 1) == 0 ? -e.x : e.x),
                            c.y + ((i & 2) == 0 ? -e.y : e.y),
                            c.z + ((i & 4) == 0 ? -e.z : e.z)
                        )
                    )
                );
        }
    }

    /// <summary>The box round <paramref name="prefab"/>'s solid colliders in its item frame, from the prefab itself (a
    /// prefab has no physics bounds): where a belt slot's item sits once a pass-out spawns it upright at a point
    /// (#257). Read as <c>ItemGrabShape.ColliderBox</c> reads a live item's; once a drop, not per frame.</summary>
    internal static bool SpawnBox(Item prefab, out Bounds box)
    {
        box = default;
        if (prefab == null)
            return false;
        var min = new Vector3(
            float.PositiveInfinity,
            float.PositiveInfinity,
            float.PositiveInfinity
        );
        var max = -min;
        var toItem = prefab.transform.worldToLocalMatrix;
        foreach (var col in prefab.GetComponentsInChildren<Collider>(true))
        {
            Bounds local;
            switch (col)
            {
                case { isTrigger: true }:
                    continue;
                case BoxCollider bc:
                    local = new Bounds(bc.center, bc.size);
                    break;
                case SphereCollider sc:
                    local = new Bounds(sc.center, Vector3.one * (2f * sc.radius));
                    break;
                case CapsuleCollider cc:
                    var size = Vector3.one * (2f * cc.radius);
                    size[cc.direction] = Mathf.Max(cc.height, 2f * cc.radius);
                    local = new Bounds(cc.center, size);
                    break;
                case MeshCollider mc when mc.sharedMesh != null:
                    local = mc.sharedMesh.bounds;
                    break;
                default:
                    continue;
            }
            Add(toItem * col.transform.localToWorldMatrix, local, ref min, ref max);
        }
        if (min.x > max.x)
            return false;
        box = new Bounds((min + max) * 0.5f, max - min);
        return true;
    }

    private static void Add(Matrix4x4 m, Bounds b, ref Vector3 min, ref Vector3 max)
    {
        var c = b.center;
        var e = b.extents;
        for (int i = 0; i < 8; i++)
        {
            var corner = new Vector3(
                c.x + ((i & 1) == 0 ? -e.x : e.x),
                c.y + ((i & 2) == 0 ? -e.y : e.y),
                c.z + ((i & 4) == 0 ? -e.z : e.z)
            );
            var p = m.MultiplyPoint3x4(corner);
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
    }

    private static ItemTraits Traits(Item item, bool measured, Vector3 s, out bool edible)
    {
        var traits = ItemTraits.None;
        if (item.rightHandOnly)
            traits |= ItemTraits.RightHandOnly;
        edible =
            item.GetComponent<Action_Consume>() != null
            || item.GetComponent<Action_RestoreHunger>() != null;
        if (edible)
            traits |= ItemTraits.Food;
        // The launchers HandAim.TryBarrel fires along the item's +Z (RopeShooter.cs:15, Action_RaycastDart.cs:14,
        // Peak/Action_RaycastSpawnSomething.cs:8, RescueHook.cs:79, VineShooter).
        if (
            item.GetComponent<RopeShooter>() != null
            || item.GetComponent<VineShooter>() != null
            || item.GetComponent<Action_RaycastDart>() != null
            || item.GetComponent<RescueHook>() != null
            || item.GetComponent<global::Peak.Action_RaycastSpawnSomething>() != null
        )
            traits |= ItemTraits.Shooter;
        if (item is Backpack)
            traits |= ItemTraits.Backpack;

        if (measured)
        {
            float max = Mathf.Max(s.x, Mathf.Max(s.y, s.z));
            float min = Mathf.Min(s.x, Mathf.Min(s.y, s.z));
            if (max >= 0.9f)
                traits |= ItemTraits.Elongated;
            else if (max < 0.15f)
                traits |= ItemTraits.Small;
            if (min < 0.05f && min < 0.25f * max)
                traits |= ItemTraits.Flat;
        }
        return traits;
    }
}
