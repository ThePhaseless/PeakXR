namespace PeakXR.Core.Tests;

public sealed class ProfileSnapshotTests
{
    static ProfileSnapshot Of(params (string Name, int? Value)[] entries)
    {
        var s = new ProfileSnapshot();
        foreach (var (name, value) in entries)
            s.Add(name, value);
        return s;
    }

    [Fact]
    public void SameProfileHasNoChange()
    {
        var before = Of(("achievement PeakBadge", 0), ("stat MaxAscent", 3));
        var after = Of(("achievement PeakBadge", 0), ("stat MaxAscent", 3));
        Assert.Null(ProfileSnapshot.Changes(before, after));
        Assert.Equal(
            "profile unchanged: 2 of 2 achievements and stats compared",
            ProfileSnapshot.Note(before, after)
        );
    }

    [Fact]
    public void EachChangeIsNamedWithBothValues()
    {
        var before = Of(
            ("achievement PeakBadge", 0),
            ("stat MaxAscent", 3),
            ("stat TimesPeaked", 1)
        );
        var after = Of(
            ("achievement PeakBadge", 1),
            ("stat MaxAscent", 4),
            ("stat TimesPeaked", 1)
        );
        Assert.Equal(
            "achievement PeakBadge 0 -> 1, stat MaxAscent 3 -> 4",
            ProfileSnapshot.Changes(before, after)
        );
    }

    [Fact]
    public void ADropCountsAsAChange() =>
        Assert.Equal(
            "stat MaxAscent 3 -> 0",
            ProfileSnapshot.Changes(Of(("stat MaxAscent", 3)), Of(("stat MaxAscent", 0)))
        );

    [Fact]
    public void AValueReadOnOneSideOnlyIsNamedNotCompared()
    {
        var before = Of(("stat MaxAscent", 3), ("stat BestTime", null), ("stat TimesPeaked", 1));
        var after = Of(("stat MaxAscent", 3), ("stat BestTime", 90), ("stat TimesPeaked", null));
        Assert.Null(ProfileSnapshot.Changes(before, after));
        Assert.Equal(
            "profile unchanged: 1 of 3 achievements and stats compared, unreadable: stat BestTime, stat TimesPeaked",
            ProfileSnapshot.Note(before, after)
        );
    }

    [Fact]
    public void AnUnreadableProfileIsAPartialPass()
    {
        var read = Of(("stat MaxAscent", 3));
        foreach (
            var (before, after) in new[]
            {
                (null, read),
                (read, null),
                (read, Of(("stat MaxAscent", null))),
            }
        )
        {
            Assert.Null(ProfileSnapshot.Changes(before, after));
            Assert.True(SelfTestReport.IsPartial(ProfileSnapshot.Note(before, after)));
        }
        Assert.False(SelfTestReport.IsPartial(ProfileSnapshot.Note(read, read)));
    }
}
