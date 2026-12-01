namespace PeakXR.Core.Tests;

/// <summary>
/// The bone a book's weld follows (#221, round 5): the one-hand pose's bone, or while both hands hold the book the
/// two-hand hold's main grip, which the solve and the main arm also hold. A switch between them eases on the item's
/// own release curve, so neither the join nor the release moves the weld in one write.
/// </summary>
public class WeldFollowTests
{
    const float Dt = 1f / 90f;

    // The one-hand bone and the two-hand main grip 0.033 m apart: the left hand's largest measured share ease.
    static readonly Vector3 OneHand = new(0.1f, 0.2f, 0.3f);
    static readonly Vector3 TwoHand = OneHand + new Vector3(0.033f, 0f, 0f);

    static WeldFollow Welded(bool joined, Vector3 bone, float now)
    {
        var follow = default(WeldFollow);
        follow.Start(bone, joined, now);
        return follow;
    }

    [Fact]
    public void OneHand_FollowsTheOneHandBone()
    {
        var follow = Welded(false, OneHand, 0f);
        Assert.Equal(OneHand, follow.Step(false, OneHand, TwoHand, Dt));
        var moved = OneHand + new Vector3(0f, 0.01f, 0f);
        TestUtil.Near(moved, follow.Step(false, moved, TwoHand, 1f));
    }

    [Fact]
    public void AOneHandWeld_FollowsAMovingBoneAtOnce()
    {
        // A weld made mid-open (the weld gate's re-weld): its bone is the live one, so nothing trails the pivot.
        var follow = Welded(false, OneHand, 0f);
        var moved = OneHand + new Vector3(0.03f, 0f, 0f);
        TestUtil.Near(moved, follow.Step(false, moved, TwoHand, Dt));
        Assert.False(follow.Easing(Dt));
    }

    [Fact]
    public void Join_StepsNothingOnItsTick_ThenHoldsTheTwoHandGrip()
    {
        var follow = Welded(false, OneHand, 0f);
        follow.Step(false, OneHand, TwoHand, 1f);
        // Joined at t = 2: that tick stays where the weld was.
        TestUtil.Near(OneHand, follow.Step(true, OneHand, TwoHand, 2f));
        var last = OneHand;
        for (float t = 2f + Dt; t < 2.5f; t += Dt)
        {
            var now = follow.Step(true, OneHand, TwoHand, t);
            Assert.True(
                Vector3.Distance(now, last) <= EaseStep(),
                $"{Vector3.Distance(now, last)} at {t}"
            );
            last = now;
        }
        TestUtil.Near(TwoHand, last);
    }

    [Fact]
    public void WhileJoined_TheShareEaseOfTheOneHandBoneMovesNothing()
    {
        // The finding: the covers settle, the share eases and carries the one-hand bone 0.033 m; the two-hand grip
        // (pivot-follow) stays, so the weld must stay with it.
        var follow = Welded(true, TwoHand, 0f);
        for (float t = 0f; t < 0.3f; t += Dt)
            follow.Step(true, OneHand, TwoHand, t);
        for (float t = 0.3f; t < 1f; t += Dt)
        {
            var carried = OneHand + new Vector3(0f, 0f, 0.033f * MathF.Min(1f, (t - 0.3f) / 0.3f));
            TestUtil.Near(TwoHand, follow.Step(true, carried, TwoHand, t));
        }
    }

    [Fact]
    public void WhileJoined_TheTwoHandGripMoves_TheWeldMovesWithIt()
    {
        var follow = Welded(true, TwoHand, 0f);
        var pivotMoved = TwoHand + new Vector3(0.02f, -0.01f, 0f);
        TestUtil.Near(pivotMoved, follow.Step(true, OneHand, pivotMoved, 1f));
    }

    [Fact]
    public void Release_StepsNothingOnItsTick_ThenEasesOntoTheOneHandBoneOnTheItemsCurve()
    {
        var follow = Welded(true, TwoHand, 0f);
        follow.Step(true, OneHand, TwoHand, 1f);
        TestUtil.Near(TwoHand, follow.Step(false, OneHand, TwoHand, 2f));
        var last = TwoHand;
        for (float t = 2f + Dt; t < 2.5f; t += Dt)
        {
            var now = follow.Step(false, OneHand, TwoHand, t);
            // The item's release ease (AvatarPoseDriver.TwoHand: handoffAt, HoldHands.Ease over EaseSeconds).
            TestUtil.Near(
                Vector3.Lerp(TwoHand, OneHand, HoldHands.Ease(t - 2f, HoldHands.EaseSeconds)),
                now
            );
            Assert.True(
                Vector3.Distance(now, last) <= EaseStep(),
                $"{Vector3.Distance(now, last)} at {t}"
            );
            last = now;
        }
        TestUtil.Near(OneHand, last);
    }

    [Fact]
    public void AWeldMadeWhileJoined_StartsOnItsOwnBone()
    {
        // A join during a hand change's ease, or a re-weld while both hands hold: the weld's first target is the
        // anchor it was made with, then it eases onto the two-hand grip.
        var weldBone = OneHand + new Vector3(0f, 0.02f, 0f);
        var follow = Welded(true, weldBone, 5f);
        TestUtil.Near(weldBone, follow.Step(true, OneHand, TwoHand, 5f));
        Assert.True(follow.Easing(5f + Dt));
        TestUtil.Near(TwoHand, follow.Step(true, OneHand, TwoHand, 5.3f));
        Assert.False(follow.Easing(5.3f));
    }

    [Fact]
    public void ARejoinMidRelease_ContinuesFromWhereTheEaseStood()
    {
        var follow = Welded(true, TwoHand, 0f);
        follow.Step(true, OneHand, TwoHand, 1f);
        follow.Step(false, OneHand, TwoHand, 2f);
        var mid = follow.Step(false, OneHand, TwoHand, 2.1f);
        Assert.True(Vector3.Distance(mid, TwoHand) > 0.001f);
        TestUtil.Near(mid, follow.Step(true, OneHand, TwoHand, 2.1f + Dt));
    }

    /// <summary>The fastest a 0.033 m switch may move the weld in one 90 Hz tick: smoothstep's peak rate.</summary>
    static float EaseStep() =>
        1.5f * Vector3.Distance(OneHand, TwoHand) * Dt / HoldHands.EaseSeconds + 1e-5f;
}
