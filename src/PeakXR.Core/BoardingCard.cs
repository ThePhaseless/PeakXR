using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// The boarding pass held as a card in the free hand and pushed onto the check-in kiosk's card pad to board (#275):
/// where the slot is, when the card touches it, and which hand takes the card. Unity convention, metres.
/// </summary>
public static class BoardingCard
{
    /// <summary>The slot in kiosk mesh space: the recessed pad 9 mm under the counter top, in front of the lower
    /// screen (level3 <c>AirportGateKiosk</c>, mesh <c>kiosk</c>, read offline).</summary>
    public static readonly Vector3 SlotLocal = new(0.10f, 0f, 0.025f);

    /// <summary>The slot's outward axis in mesh space: mesh +Z, world up under the kiosk's scene rotation.</summary>
    public static readonly Vector3 SlotOutLocal = new(0f, 0f, 1f);

    /// <summary>The measured kiosk mesh bounds: <see cref="SlotLocal"/> holds only for this model.</summary>
    public static readonly Vector3 MeshMin = new(-0.263f, -0.272f, -0.759f);

    /// <inheritdoc cref="MeshMin"/>
    public static readonly Vector3 MeshMax = new(0.258f, 0.272f, 0.932f);

    /// <summary>How far, per axis, the live mesh bounds may differ from the measured ones, metres.</summary>
    public const float MeshTolerance = 0.02f;

    /// <summary>The card touches the slot when its nearest point is this close, real metres.</summary>
    public const float Radius = 0.10f;

    /// <summary>The insert arms once the card's nearest point is this far from the slot, real metres: the opening hand
    /// starts on the kiosk face, so the card must leave before it can go in.</summary>
    public const float ArmDistance = 0.25f;

    /// <summary>The card centre must lie within this angle of the slot's outward axis, degrees: from above or
    /// front-above, never from under the counter or through the kiosk.</summary>
    public const float ConeDegrees = 70f;

    /// <summary>The slot's coaching ring shows while the card's nearest point is this close, real metres: the game's
    /// interact range (2 m from the camera, Interaction.cs:7) plus an arm's reach, so a pass opened from afar still
    /// shows where the card goes.</summary>
    public const float MarkDistance = 3f;

    /// <summary>Default card width, metres: the narrowest at which the pass's body text meets
    /// <see cref="ReadableText.MinMenuDegrees"/> at arm's length (user decision on #275).</summary>
    public const float DefaultWidth = 0.34f;

    /// <summary>How far past the card's edge the hand bone sits, world units: the scout's wrist and forearm are drawn as
    /// a tube 0.2 across (Character MainMesh, its Elbow_R part), and it runs from the wrist back toward the eye, in
    /// front of the card. At the books' <see cref="BookPose.OpenEdgeGap"/> it hid the end of the card with START on it
    /// (#360).</summary>
    public const float EdgeGap = 0.10f;

    /// <summary>How far below the card's centre the hand holds its edge, a share of the half height
    /// (<see cref="BookPose.ComputeHeld"/>'s edge drop): 1, its bottom corner, so the card stands wholly above the hand.
    /// The drawn wrist's cuff hangs under the hand, and where the forearm swung in under the card (the body turned toward
    /// the card hand) it hid the lower end of the held edge at the books' 0.5: 1 to 7 of 525 samples at world scale
    /// 1.10, all under the hand's height (#360).</summary>
    public const float EdgeDrop = 1f;

    /// <summary>The pass rect's size in canvas units (<c>Canvas_BoardingPass</c>, child <c>BoardingPass</c>).</summary>
    public const float PassUnitsWide = 1300f;

    /// <inheritdoc cref="PassUnitsWide"/>
    public const float PassUnitsHigh = 500f;

    /// <summary>The pass's description font size in canvas units, its smallest text.</summary>
    public const float BodyEmUnits = 32f;

    /// <summary>Whether the live kiosk mesh bounds match the measured model within <see cref="MeshTolerance"/>.</summary>
    public static bool MeshMatches(Vector3 min, Vector3 max)
    {
        var d = Vector3.Max(Vector3.Abs(min - MeshMin), Vector3.Abs(max - MeshMax));
        return d.X <= MeshTolerance && d.Y <= MeshTolerance && d.Z <= MeshTolerance;
    }

    /// <summary>The point of the card (centre <paramref name="centre"/>, half size <paramref name="half"/> along its
    /// +X right and +Y up) nearest to <paramref name="point"/>.</summary>
    public static Vector3 NearestOnCard(
        Vector3 point,
        Vector3 centre,
        Quaternion rotation,
        Vector2 half
    )
    {
        var local = UnityQuat.Rotate(UnityQuat.Inverse(rotation), point - centre);
        var clamped = new Vector3(
            Math.Clamp(local.X, -half.X, half.X),
            Math.Clamp(local.Y, -half.Y, half.Y),
            0f
        );
        return centre + UnityQuat.Rotate(rotation, clamped);
    }

    /// <summary>Whether the card centre lies within <see cref="ConeDegrees"/> of the slot's outward axis; a centre on
    /// the slot counts.</summary>
    public static bool FromFront(Vector3 centre, Vector3 slot, Vector3 outward)
    {
        var to = centre - slot;
        float len = to.Length() * outward.Length();
        return len < 1e-6f
            || Vector3.Dot(to, outward) >= len * MathF.Cos(ConeDegrees * UnityQuat.Deg2Rad);
    }

    /// <summary>
    /// Which hand takes the card, 0 left, 1 right, -1 none (the pass then docks at the kiosk). The preferred hand is the
    /// opener, else <paramref name="last"/> (the previous card's hand), else <paramref name="offHand"/>; when it is busy,
    /// the other. A fixed laser hand (<paramref name="laserFixed"/> 0 or 1; -1 for last-used) counts as busy, so the
    /// laser always stays on a hand that can aim at the card.
    /// </summary>
    public static int PickHand(
        int opener,
        int last,
        int offHand,
        int laserFixed,
        bool leftBusy,
        bool rightBusy
    )
    {
        int preferred =
            opener is 0 or 1 ? opener
            : last is 0 or 1 ? last
            : offHand == 0 ? 0
            : 1;
        bool Busy(int hand) => hand == laserFixed || (hand == 0 ? leftBusy : rightBusy);
        if (!Busy(preferred))
            return preferred;
        return Busy(1 - preferred) ? -1 : 1 - preferred;
    }

    /// <summary>Half size of a card <paramref name="width"/> metres wide with the pass rect's aspect.</summary>
    public static Vector2 HalfSize(float width, float unitsWide, float unitsHigh) =>
        new(width * 0.5f, unitsWide > 0f ? width * 0.5f * unitsHigh / unitsWide : 0f);
}

/// <summary>
/// One insert per push of the card into the slot: disarmed at open, armed once the card is past the arm distance,
/// fires on the next touch from the front, then disarmed until it leaves again. So a card resting in the slot never
/// repeats the start (one RPC, one refusal per attempt). After a start (<see cref="Spend"/>), disarmed until the next
/// open.
/// </summary>
public sealed class CardInsert
{
    public bool Armed { get; private set; }

    /// <summary>A start spent this open of the pass: the pad's coaching ring stays off, so it never invites an
    /// insert the latch would ignore.</summary>
    public bool Spent { get; private set; }

    public void Reset()
    {
        Armed = false;
        Spent = false;
    }

    /// <summary>The insert started the run: no more inserts until <see cref="Reset"/> (the pass opens again). A
    /// refusal never calls it, so the card can retry.</summary>
    public void Spend()
    {
        Spent = true;
        Armed = false;
    }

    /// <summary>True on the frame the card enters the slot while armed.</summary>
    public bool Update(float nearestDistance, bool fromFront, float radius, float armDistance)
    {
        if (Spent)
            return false;
        if (nearestDistance > armDistance)
        {
            Armed = true;
            return false;
        }
        if (!Armed || !fromFront || nearestDistance > radius)
            return false;
        Armed = false;
        return true;
    }
}
