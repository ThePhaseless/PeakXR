using System.Linq;

namespace PeakXR.Core.Tests;

public class FriendJudgeTests
{
    static readonly FriendObservation Fed = new()
    {
        FeedStarted = true,
        FedReached = true,
        Consumed = true,
        HungerBefore = 0.5f,
        HungerAfter = 0.3f,
        FeederHandEmpty = true,
    };

    static bool? Judge(string id, FriendObservation o) => FriendJudge.Judge(id, o, out _);

    [Theory]
    [InlineData("feed")]
    [InlineData("feed-held-ahead")]
    [InlineData("feed-bag-aside")]
    [InlineData("look-feed")]
    [InlineData("feed-aim")]
    [InlineData("feed-idle")]
    [InlineData("feed-lying")]
    public void FeedSteps_PassOnlyWhenTheFriendAteAndTheHandEmptied(string id)
    {
        Assert.True(Judge(id, Fed));
        Assert.False(Judge(id, default));
        Assert.False(Judge(id, Fed with { FeederHandEmpty = false }));
    }

    [Fact]
    public void Feed_FailsWhenNoFeedReachedTheFriend()
    {
        Assert.False(FriendJudge.Judge("feed", Fed with { FeedStarted = false }, out var note));
        Assert.Contains("no feed reached the friend", note, StringComparison.Ordinal);
    }

    [Fact]
    public void Feed_FailsWhenTheCastStartedButNeverFinished()
    {
        Assert.False(FriendJudge.Judge("feed", Fed with { FedReached = false }, out var note));
        Assert.Contains("never finished", note, StringComparison.Ordinal);
    }

    [Fact]
    public void Feed_FailsWhenNothingWasConsumedAndHungerStayed()
    {
        var o = Fed with { Consumed = false, HungerAfter = 0.5f };
        Assert.False(FriendJudge.Judge("feed", o, out var note));
        Assert.Contains("hunger did not fall", note, StringComparison.Ordinal);
    }

    [Fact]
    public void Feed_FailsWhenTheFoodStayedInTheFeedersHandAfterTheFriendConsumedIt()
    {
        Assert.False(FriendJudge.Judge("feed", Fed with { FeederHandEmpty = false }, out var note));
        Assert.Contains("stayed in A's hand", note, StringComparison.Ordinal);
    }

    [Fact]
    public void Feed_MultiUseFood_PassesWithTheHandStillFull()
    {
        // One use spent: hunger fell, the food was not consumed, so it stays in A's hand.
        var o = Fed with
        {
            Consumed = false,
            FeederHandEmpty = false,
        };
        Assert.True(FriendJudge.Judge("feed", o, out var note));
        Assert.Contains("not consumed", note, StringComparison.Ordinal);
    }

    [Fact]
    public void Feed_ConsumedWithoutHungerFall_Passes() =>
        Assert.True(Judge("feed", Fed with { HungerAfter = 0.5f }));

    [Theory]
    [InlineData("feed-fetch-front")]
    [InlineData("feed-side")]
    [InlineData("feed-refuse")]
    [InlineData("feed-aim-miss")]
    public void NoFeedSteps_PassOnlyWithoutAFeed(string id)
    {
        Assert.True(Judge(id, default));
        Assert.False(Judge(id, default(FriendObservation) with { FeedStarted = true }));
        // A cast started and cancelled before it fed fails too (mp-check.sh fails on SendFeedDataRPC alone).
        Assert.False(
            Judge(id, default(FriendObservation) with { FeedStarted = true, FedReached = false })
        );
    }

    static readonly FriendObservation Healed = new()
    {
        FeedStarted = true,
        FedReached = true,
        InjuryBefore = 0.3f,
        InjuryAfter = 0f,
    };

    [Fact]
    public void Heal_NeedsACastThatTookTheInjuryOrTheItem()
    {
        // The bandage may keep a use, so A's hand need not empty.
        Assert.True(Judge("heal", Healed));
        Assert.True(Judge("heal", Healed with { Consumed = true, InjuryAfter = 0.3f }));
        Assert.False(Judge("heal", Healed with { FeedStarted = false }));
        Assert.False(Judge("heal", Healed with { FedReached = false }));
        Assert.False(FriendJudge.Judge("heal", Healed with { InjuryAfter = 0.3f }, out var note));
        Assert.Contains("injury did not fall", note, StringComparison.Ordinal);
    }

    [Fact]
    public void DaggerDwell_NeedsNoFeedAndTheFriendAlive()
    {
        Assert.True(Judge("feed-dagger-dwell", default));
        Assert.False(
            Judge("feed-dagger-dwell", default(FriendObservation) with { FeedStarted = true })
        );
        Assert.False(Judge("feed-dagger-dwell", default(FriendObservation) with { Dead = true }));
    }

    [Theory]
    [InlineData("vr.321b-mp-drop-on-friend")]
    [InlineData("reach-deny")]
    public void NoFallSteps_FailWhenTheFriendFell(string id)
    {
        Assert.True(Judge(id, default));
        Assert.False(Judge(id, default(FriendObservation) with { Fell = true }));
    }

    [Theory]
    [InlineData("reach")]
    [InlineData("vr.424-reach-out-far")]
    [InlineData("vr.420-reach-out-ledge")]
    [InlineData("vr.421-reach-out-cone")]
    [InlineData("vr.422-reach-out-idle")]
    [InlineData("vr.423-reach-out-hands-full")]
    [InlineData("vr.425-reach-out-grace-fist")]
    public void CatchSteps_FailWithoutTheWebOrGrabState(string id)
    {
        Assert.False(FriendJudge.Judge(id, default, out var note));
        Assert.Contains("state", note, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("reach")]
    [InlineData("vr.424-reach-out-far")]
    public void CatchSteps_FailWithOnlyTheWebRead(string id) =>
        Assert.False(Judge(id, new FriendObservation { Web = 0f }));

    [Theory]
    [InlineData("reach")]
    [InlineData("vr.424-reach-out-far")]
    public void CatchSteps_NeedTheWebFreedAndARecentGrab(string id)
    {
        var caught = new FriendObservation { Web = 0f, SinceGrab = 1f };
        Assert.True(Judge(id, caught));
        Assert.True(Judge(id, caught with { Web = 0.05f, SinceGrab = 5f }));
        Assert.False(Judge(id, caught with { Web = 0.06f }));
        // Web alone can read 0 on a friend nobody touched.
        Assert.False(Judge(id, caught with { SinceGrab = 5.1f }));
    }

    [Fact]
    public void CannibalHold_FailsWhenTheFriendDied()
    {
        Assert.True(Judge("vr.586-cannibal-hold", default));
        Assert.False(
            Judge("vr.586-cannibal-hold", default(FriendObservation) with { Dead = true })
        );
    }

    [Theory]
    [InlineData("vr.421-reach-out-cone")]
    [InlineData("vr.422-reach-out-idle")]
    [InlineData("vr.423-reach-out-hands-full")]
    [InlineData("vr.425-reach-out-grace-fist")]
    public void NoCatchSteps_NeedTheFriendStillWebbed(string id)
    {
        Assert.True(Judge(id, new FriendObservation { Web = 0.5f }));
        Assert.False(Judge(id, new FriendObservation { Web = 0.05f }));
    }

    [Fact]
    public void Ledge_NeedsARecentGrab()
    {
        Assert.True(Judge("vr.420-reach-out-ledge", new FriendObservation { SinceGrab = 2f }));
        Assert.False(Judge("vr.420-reach-out-ledge", new FriendObservation { SinceGrab = 6f }));
    }

    [Fact]
    public void RealArm_NeedsAGrabDuringTheStep_HoweverLongBeforeItsEnd()
    {
        // dummy.vr.451 holds the grip 3 s after its catch: rig run reach-451b read 5.66 s at the step's end.
        Assert.True(
            Judge(
                "vr.451-reach-out-real-arm",
                new FriendObservation { SinceGrab = 5.66f, GrabbedInStep = true }
            )
        );
        Assert.False(FriendJudge.Judge("vr.451-reach-out-real-arm", default, out var note));
        Assert.Contains("never grabbed", note, StringComparison.Ordinal);
    }

    [Fact]
    public void KickMode_NeedsTheFriendToFall()
    {
        Assert.True(Judge("kick-mode", new FriendObservation { Fell = true }));
        Assert.False(Judge("kick-mode", default));
    }

    [Fact]
    public void Carry_NeedsALongEnoughCarryWithoutWaking()
    {
        var carried = new FriendObservation { CarriedSeconds = 2f };
        Assert.True(Judge("carry", carried));
        Assert.True(Judge("carry", carried with { CarriedSeconds = 1.5f }));
        Assert.False(Judge("carry", carried with { CarriedSeconds = 1.4f }));
        Assert.False(Judge("carry", carried with { WokeWhileCarried = true }));
    }

    [Fact]
    public void Pack_NeedsTheFriendStillWearingIt()
    {
        Assert.True(Judge("pack", new FriendObservation { WearsPack = true }));
        Assert.False(Judge("pack", default));
    }

    [Fact]
    public void CarryPack_NeedsALiftWithoutWaking()
    {
        Assert.True(Judge("carry-pack", new FriendObservation { CarriedSeconds = 0.1f }));
        Assert.False(Judge("carry-pack", default));
        Assert.False(
            Judge(
                "carry-pack",
                new FriendObservation { CarriedSeconds = 2f, WokeWhileCarried = true }
            )
        );
    }

    [Fact]
    public void PalJump_NeedsTheFriendBoosted()
    {
        Assert.True(Judge("pal-jump", new FriendObservation { PalJumped = true }));
        Assert.False(Judge("pal-jump", default));
    }

    [Theory]
    [InlineData("walk-to-host")]
    [InlineData("reach-look")]
    [InlineData("not-a-step")]
    public void StepsWithoutAFriendClause_AreNotJudged(string id)
    {
        Assert.Null(FriendJudge.Judge(id, Fed, out var note));
        Assert.Null(note);
    }

    [Fact]
    public void EveryVerdict_ExplainsItself()
    {
        Assert.False(
            string.IsNullOrEmpty(
                FriendJudge.Judge("carry", default, out var fail) is false ? fail : null
            )
        );
        Assert.False(
            string.IsNullOrEmpty(FriendJudge.Judge("feed", Fed, out var pass) is true ? pass : null)
        );
    }

    /// <summary>The runner's dummy steps (<c>DummyStep("dummy.&lt;id&gt;", ...)</c>, listed in SelfTestIds.Known by
    /// KnownIds_MatchTheRunnerSource), less the setup check dummy.spawn, which has no two-client twin.</summary>
    static string[] DummyIds() =>
        SelfTestIds
            .Known.Where(id =>
                id.StartsWith(MpSteps.DummyPrefix, StringComparison.Ordinal) && id != "dummy.spawn"
            )
            .ToArray();

    [Fact]
    public void DummySteps_AreTheTwoClientStepsTheyMirror()
    {
        var ids = DummyIds()
            .Where(id => Array.IndexOf(MpSteps.DummyOnly, MpSteps.MpId(id)) < 0)
            .ToArray();
        Assert.Equal(26, ids.Length);
        foreach (var id in ids)
            Assert.Contains(MpSteps.MpId(id), MpSteps.All);
    }

    [Fact]
    public void DummySteps_HaveAFriendClause_ExceptTheTwoWithout()
    {
        foreach (var id in DummyIds())
        {
            var mpId = MpSteps.MpId(id);
            bool? verdict = FriendJudge.Judge(mpId, default, out _);
            if (mpId is "walk-to-host" or "reach-look")
                Assert.Null(verdict);
            else
                Assert.True(verdict != null, id + " has no friend-side clause");
        }
    }
}
