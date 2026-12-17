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

    // The pack's straps and sides reach out to about 0.46 m either side of the spine (rig log, #411).
    private static readonly Vector3 WideMin = new(-0.46f, 0f, -0.3f);
    private static readonly Vector3 WideMax = new(0.46f, 0.85f, 0.05f);

    private static float WideGap(Vector3 hand) =>
        WornPackPick.Gap(hand, Pivot, Quaternion.Identity, Vector3.One, WideMin, WideMax);

    [Fact]
    public void AHandBesideTheWearer_StaysOut_ThoughNearThePacksSide()
    {
        // Shoulder to shoulder, the hand at the wearer's side a little behind their centre.
        var beside = new Vector3(0.5f, 1.2f, -0.2f);
        Assert.True(WideGap(beside) < WornPackPick.Margin(Reach));
        Assert.False(
            WornPackPick.Picks(WideGap(beside), WornPackPick.Margin(Reach), beside, Wearer, Look)
        );
    }

    [Fact]
    public void ANeighboursOwnHipSlot_StaysOutOfTheWearersPack()
    {
        // A neighbour 0.6 m to the side and a step back reaches to their own near hip slot, 0.2 m out from their centre.
        var neighbourHip = new Vector3(0.42f, 0.9f, -0.15f);
        Assert.True(WideGap(neighbourHip) < WornPackPick.Margin(Reach));
        Assert.False(
            WornPackPick.Picks(
                WideGap(neighbourHip),
                WornPackPick.Margin(Reach),
                neighbourHip,
                Wearer,
                Look
            )
        );
    }

    [Fact]
    public void AHandBehindTheWearersSide_StillPicksThePacksSideFace()
    {
        // Behind and a little to the side: 40 degrees off straight behind, on the pack's side face.
        var side = new Vector3(0.46f, 1.2f, -0.55f);
        Assert.Equal(0f, WideGap(side));
        Assert.True(
            WornPackPick.Picks(WideGap(side), WornPackPick.Margin(Reach), side, Wearer, Look)
        );
    }

    [Fact]
    public void ARocketPack_TakesOnlyAHandOnIt()
    {
        float margin = WornPackPick.Margin(Reach, lights: true);
        var onIt = Pivot + new Vector3(0f, 0.4f, -0.3f - (margin * 0.5f));
        var near = Pivot + new Vector3(0f, 0.4f, -0.3f - 0.1f);
        Assert.True(WornPackPick.Picks(Gap(onIt), margin, onIt, Wearer, Look));
        Assert.False(WornPackPick.Picks(Gap(near), margin, near, Wearer, Look));
        // A pack that opens keeps the wide margin there.
        Assert.True(Picks(near));
    }

    [Theory]
    // Your own belt or shoulder slot under the hand: the slot, wherever a friend's pack is.
    [InlineData(true, false, 0f, true)]
    // An item or other grab target at the hand off the pack: the item (one lying by a seated friend's hip).
    [InlineData(false, true, 0.12f, true)]
    // The hand on the pack itself, an item in its pocket beside the hand: the pack.
    [InlineData(false, true, 0.02f, false)]
    // Nothing else at the hand: the pack.
    [InlineData(false, false, 0.12f, false)]
    public void ThePackYields_ToYourOwnSlotAndToAnItemAtTheHandOffIt(
        bool ownSlot,
        bool targetAtHand,
        float gap,
        bool yields
    ) => Assert.Equal(yields, WornPackPick.Yields(ownSlot, targetAtHand, gap));

    [Theory]
    [InlineData(WornPackKind.Backpack)]
    [InlineData(WornPackKind.Fannypack)]
    [InlineData(WornPackKind.Jetpack)]
    [InlineData(WornPackKind.Rocketpack)]
    public void EachPacksBody_SitsBehindTheBack_ShallowerThanItsStraps(WornPackKind kind)
    {
        WornPackPick.BodyBox(kind, out var min, out var max);
        var size = max - min;
        // A real box, its depth (visuals +Z, the wearer's facing) under 0.6 m: the straps that reach on to the chest,
        // to z 0.73-0.79, are left out (the rig's whole-mesh box was 1.02 m deep).
        Assert.True(size.X > 0.2f && size.Y > 0.2f && size.Z > 0.2f);
        Assert.True(max.Z < 0.46f);
        Assert.True(size.Z < 0.9f);
    }

    [Fact]
    public void TheBackpacksDrawnMiddle_IsPastThePivotsOldPick()
    {
        WornPackPick.BodyBox(WornPackKind.Backpack, out var min, out var max);
        var middle = (min + max) * 0.5f;
        // The pivot is the frame's origin, at the pack's lower rear edge.
        Assert.True(middle.Length() > MathF.Sqrt(1.6f) * Reach);
        Assert.Equal(
            0f,
            WornPackPick.Gap(middle, Vector3.Zero, Quaternion.Identity, Vector3.One, min, max)
        );
    }

    [Fact]
    public void TheCone_FollowsThePacksFacing_NotTheWearersLook()
    {
        // A climbing friend's body, and the pack on it, faces the wall (+Z) while they look 70 degrees aside
        // (Character.cs:1579-1582); the game's gate reads the pack's facing (BackpackOnBackVisuals.cs:99-104).
        float a = 70f * MathF.PI / 180f;
        var look = new Vector3(MathF.Sin(a), 0f, MathF.Cos(a));
        var middle = Pivot + ((Min + Max) * 0.5f);
        Assert.True(WornPackPick.BehindRoom(middle, Wearer, look) <= 0f);
        Assert.True(
            WornPackPick.Picks(Gap(middle), WornPackPick.Margin(Reach), middle, Wearer, Look)
        );
    }
}
