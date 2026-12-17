using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// Where a hand or a laser takes a friend's worn pack: the pack's body as it is drawn, its box in its own frame (<see cref="BodyBox"/>),
/// not the pack's pivot. The game puts that pivot (<c>BackpackPos</c>) at the pack's lower rear edge, about 0.35 m
/// from its middle, so a hand on the middle of the pack a player sees was out of a pick measured to it (#411).
/// </summary>
public static class WornPackPick
{
    /// <summary>How far (m) past the drawn pack's surface a hand still takes it: the reach a hand has to a friend's
    /// body (Social.HandReach), the pack being part of what the friend looks like. A pack whose hold
    /// <paramref name="lights"/> it (a rocket pack, BackpackOnBackVisuals.cs:164-166) takes only a hand on it,
    /// <see cref="TouchMargin"/>: a grip meant for something beside it must not light it.</summary>
    public static float Margin(float reach, bool lights = false) => lights ? TouchMargin : reach;

    /// <summary>A hand on the drawn surface (m): the palm's half thickness and the tracking's wobble.</summary>
    public const float TouchMargin = 0.05f;

    /// <summary>
    /// The body of each worn pack in its own frame (the <c>OnBack_*</c> transform under the torso's <c>BackpackPos</c>,
    /// metres, +Z the wearer's facing, BackpackOnBackVisuals.cs:99-104): the box of its drawn vertices less the two or
    /// four strap shells that run on over the shoulders to the chest (to z 0.73-0.79). Read offline from the Character
    /// prefab in resources.assets: each worn pack is one mesh, straps included, and its vertices are not readable at
    /// runtime, so the mesh's own bounds would take the straps and, carried through its 11.5 degree tilt, a box 1.02 m
    /// deep (rig log, #411). The Fannypack is its pouch, without the belt.
    /// </summary>
    public static void BodyBox(WornPackKind kind, out Vector3 min, out Vector3 max)
    {
        switch (kind)
        {
            case WornPackKind.Fannypack:
                min = new Vector3(-0.284f, -0.048f, -0.018f);
                max = new Vector3(0.302f, 0.253f, 0.338f);
                return;
            case WornPackKind.Jetpack:
                min = new Vector3(-0.496f, -0.059f, -0.037f);
                max = new Vector3(0.496f, 0.799f, 0.435f);
                return;
            case WornPackKind.Rocketpack:
                min = new Vector3(-0.346f, -0.165f, -0.397f);
                max = new Vector3(0.374f, 0.935f, 0.439f);
                return;
            default:
                min = new Vector3(-0.460f, -0.152f, -0.097f);
                max = new Vector3(0.460f, 0.744f, 0.450f);
                return;
        }
    }

    /// <summary>World distance (m) from <paramref name="point"/> to the box <paramref name="min"/>..<paramref name="max"/>
    /// of a frame at <paramref name="origin"/>, turned by <paramref name="rotation"/> and scaled by
    /// <paramref name="scale"/>; 0 inside it.</summary>
    public static float Gap(
        Vector3 point,
        Vector3 origin,
        Quaternion rotation,
        Vector3 scale,
        Vector3 min,
        Vector3 max
    )
    {
        var local = Vector3.Transform(point - origin, Quaternion.Inverse(rotation)) / scale;
        var off = (local - Vector3.Clamp(local, min, max)) * scale;
        return off.Length();
    }

    /// <summary>The hand takes the pack: within <paramref name="margin"/> of its drawn box (<paramref name="gap"/>)
    /// and behind its wearer (<see cref="BehindRoom"/>) along the pack's own facing (<paramref name="packFacing"/>, its
    /// +Z), the axis the game's gate reads (BackpackOnBackVisuals.cs:99-104). The pack rides the torso, not the look: a
    /// climbing friend faces the wall whatever they look at (Character.cs:1579-1582), a VR friend's hips trail the head.</summary>
    public static bool Picks(
        float gap,
        float margin,
        Vector3 point,
        Vector3 wearerCentre,
        Vector3 packFacing
    ) => gap < margin && BehindRoom(point, wearerCentre, packFacing) > 0f;

    /// <summary>The cosine of the widest angle (60 degrees), on the level, between straight behind the wearer and a
    /// hand that takes their pack. The pack's box spans the straps at their sides, 0.46 m from the spine: a hand
    /// beside them is at a neighbour's own hip slot or an item there, not at the pack (#411).</summary>
    public const float BehindCos = 0.5f;

    /// <summary>How far (m, on the level) <paramref name="point"/> is inside the cone behind the wearer
    /// (<see cref="BehindCos"/>) from their centre against <paramref name="facing"/>, their pack's; 0 or less is
    /// outside, at their side or front.</summary>
    public static float BehindRoom(Vector3 point, Vector3 wearerCentre, Vector3 facing)
    {
        var off = point - wearerCentre;
        off.Y = 0f;
        var look = new Vector3(facing.X, 0f, facing.Z);
        float l = look.Length();
        if (l < 1e-6f)
            return 0f;
        return (-Vector3.Dot(off, look) / l) - (BehindCos * off.Length());
    }

    /// <summary>A friend's pack gives a grip up to what the player reaches for at their own body or beside it: their
    /// own belt or shoulder slot (<paramref name="ownSlot"/>) always, and a grab target at the hand
    /// (<paramref name="targetAtHand"/>) unless the hand is on the pack itself (<paramref name="gap"/> within
    /// <see cref="TouchMargin"/>), where the target is an item in its pocket. The pack's pick runs before the grab and
    /// the slots (interact.social claims first), and its box wraps the friend's whole back.</summary>
    public static bool Yields(bool ownSlot, bool targetAtHand, float gap) =>
        ownSlot || (targetAtHand && gap > TouchMargin);

    /// <summary>The body answers a grip (<see cref="SocialIntent.Body"/>): it acts, or it says why a friend in
    /// trouble cannot be helped yet (hands full, climbing, carried by another), a cue the pack's hold would hide. A
    /// friend who needs nothing (NotInTrouble) leaves the grip to the pack.</summary>
    public static bool BodyAnswers(SocialKind kind, DenyReason refusal) =>
        kind != SocialKind.None || refusal is not (DenyReason.None or DenyReason.NotInTrouble);

    /// <summary>A grip the wearer's body answers (<see cref="BodyAnswers"/>: put down a friend you carry, pull one
    /// up, bite, or a refusal that says why not) goes before their pack where the hand is nearer one of their bones
    /// (<paramref name="toBody"/>) than the pack's middle (<paramref name="toMiddle"/>): the pack's box wraps the back
    /// and shoulders, and taking every grip there would hide those answers.</summary>
    public static bool BodyFirst(bool bodyAnswers, float toBody, float toMiddle) =>
        bodyAnswers && toBody < toMiddle;
}

/// <summary>The packs a character wears on its back (the game's <c>BackpackSlot.BackpackType</c>, less None).</summary>
public enum WornPackKind
{
    Backpack,
    Fannypack,
    Jetpack,
    Rocketpack,
}
