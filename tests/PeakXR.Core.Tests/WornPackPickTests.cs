namespace PeakXR.Core.Tests;

public class WornPackPickTests
{
    // A wearer standing at the origin, chest at 1 m, looking along +Z. The pack's pivot (the game's BackpackPos) sits
    // at its lower rear edge, behind and under the chest; its drawn box rises from there and reaches toward the back.
    private static readonly Vector3 Wearer = new(0f, 1f, 0f);
    private static readonly Vector3 Look = Vector3.UnitZ;
    private static readonly Vector3 Pivot = new(0f, 0.7f, -0.35f);
    private static readonly Vector3 Min = new(-0.25f, 0f, -0.3f);
    private static readonly Vector3 Max = new(0.25f, 0.85f, 0.05f);
    private const float Reach = 0.2f;

    private static float Gap(Vector3 hand, float scale = 1f) =>
        WornPackPick.Gap(hand, Pivot, Quaternion.Identity, new Vector3(scale), Min, Max);

    private static bool Picks(Vector3 hand) =>
        WornPackPick.Picks(Gap(hand), WornPackPick.Margin(Reach), hand, Wearer, Look);

    [Fact]
    public void AHandOnThePacksVisibleMiddle_PicksIt()
    {
        var middle = Pivot + ((Min + Max) * 0.5f);
        // The pick this replaces measured to the pivot, out to sqrt(1.6) reach: the middle lay past it (#411).
        Assert.True(Vector3.Distance(middle, Pivot) > MathF.Sqrt(1.6f) * Reach);
        Assert.Equal(0f, Gap(middle));
        Assert.True(Picks(middle));
    }

    [Fact]
    public void AHandOnTheFarSideOfTheChest_DoesNotPickThePack()
    {
        // The straps wrap over the shoulders to the chest, so the drawn box reaches past the wearer's front.
        var strapped = Max with
        {
            Z = 0.45f,
        };
        var chestFront = new Vector3(0f, 1.3f, 0.15f);
        float gap = WornPackPick.Gap(
            chestFront,
            Pivot,
            Quaternion.Identity,
            Vector3.One,
            Min,
            strapped
        );
        Assert.True(gap < WornPackPick.Margin(Reach));
        Assert.False(WornPackPick.Picks(gap, WornPackPick.Margin(Reach), chestFront, Wearer, Look));
    }

    [Fact]
    public void AHandJustOffThePacksSurface_PicksIt_AndOnePastTheMarginDoesNot()
    {
        float margin = WornPackPick.Margin(Reach);
        // Beside the pack, level with its middle, off its side face.
        var side = Pivot + new Vector3(Max.X, 0.4f, -0.1f);
        Assert.True(Picks(side + new Vector3(margin - 0.02f, 0f, 0f)));
        Assert.False(Picks(side + new Vector3(margin + 0.02f, 0f, 0f)));
    }

    [Fact]
    public void TheGap_IsInWorldMetres_UnderTheFramesScaleAndTurn()
    {
        // 0.1 local past the side face, at scale 1.1: 0.11 m.
        var hand = Pivot + new Vector3((Max.X + 0.1f) * 1.1f, 0.4f * 1.1f, -0.1f * 1.1f);
        Assert.Equal(0.11f, Gap(hand, 1.1f), 3);
        // Turned a quarter round Y, the box's +X side faces world -Z.
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2f);
        var turned = Pivot + Vector3.Transform(new Vector3(Max.X + 0.1f, 0.4f, -0.1f), turn);
        Assert.Equal(0.1f, WornPackPick.Gap(turned, Pivot, turn, Vector3.One, Min, Max), 3);
    }

    [Theory]
    // The hand on a bone nearer than the pack's middle, and the body's grip does something (put down a friend you
    // carry, pull up, bite): the body.
    [InlineData(true, 0.05f, 0.3f, true)]
    // Nearer the pack's middle than any bone: the pack.
    [InlineData(true, 0.3f, 0.1f, false)]
    // A friend whose body grip does nothing (awake, on their feet): the pack, however near the bone.
    [InlineData(false, 0.05f, 0.3f, false)]
    public void ABodyActionNearerThanThePacksMiddle_GoesFirst(
        bool bodyAnswers,
        float toBody,
        float toMiddle,
        bool bodyFirst
    ) => Assert.Equal(bodyFirst, WornPackPick.BodyFirst(bodyAnswers, toBody, toMiddle));

    [Theory]
    // The grip lifts, carries, pulls up or bites: the body answers.
    [InlineData(SocialKind.Carry, DenyReason.None, true)]
    [InlineData(SocialKind.Reach, DenyReason.None, true)]
    // A friend in trouble the grip cannot help yet says why (hands full, climbing, carried by another): the body
    // answers, as its cue tells the player what to do.
    [InlineData(SocialKind.None, DenyReason.HandsFull, true)]
    [InlineData(SocialKind.None, DenyReason.NotWhileClimbing, true)]
    [InlineData(SocialKind.None, DenyReason.Occupied, true)]
    // A friend who needs nothing, or a grip the game ignores: the pack.
    [InlineData(SocialKind.None, DenyReason.NotInTrouble, false)]
    [InlineData(SocialKind.None, DenyReason.None, false)]
    public void TheBodyAnswers_WhenItsGripActsOrSaysWhyAFriendInTroubleCannotBeHelped(
        SocialKind kind,
        DenyReason refusal,
        bool answers
    ) => Assert.Equal(answers, WornPackPick.BodyAnswers(kind, refusal));
}
