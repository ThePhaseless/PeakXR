using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// Where a hand or a laser takes a friend's worn pack: the pack as it is drawn, the box of its meshes in its own frame,
/// not the pack's pivot. The game puts that pivot (<c>BackpackPos</c>) at the pack's lower rear edge, about 0.43 m
/// from its middle, so a hand on the middle of the pack a player sees was out of a pick measured to it (#411).
/// </summary>
public static class WornPackPick
{
    /// <summary>How far (m) past the drawn pack's surface a hand still takes it: the reach a hand has to a friend's
    /// body (Social.HandReach), the pack being part of what the friend looks like.</summary>
    public static float Margin(float reach) => reach;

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
    /// and behind its wearer's centre along their level look, as a hand in front reaches their chest.</summary>
    public static bool Picks(
        float gap,
        float margin,
        Vector3 point,
        Vector3 wearerCentre,
        Vector3 wearerLook
    ) => gap < margin && Vector3.Dot(point - wearerCentre, wearerLook) < 0f;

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
