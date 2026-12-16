using System.IO;
using System.Linq;

namespace PeakXR.Core.Tests;

public class MpStepsTests
{
    private static string[] Chosen(string spec)
    {
        Assert.True(StepFilter.TryParse(spec, out var filter, out _));
        return MpSteps.Chosen(filter);
    }

    [Fact]
    public void OneStep_BringsOnlyTheWayThere() =>
        Assert.Equal(
            new[]
            {
                "join",
                "eyes-airport",
                "board",
                "eyes-beach",
                "regroup",
                "climb",
                "save-untouched",
            },
            Chosen("climb")
        );

    [Fact]
    public void ALinkOfTheItemChain_BringsTheLinksBeforeIt()
    {
        var chosen = Chosen("throw");
        Assert.Equal(
            new[] { "grab", "drop", "pickup", "throw" },
            chosen.Where(id => id is "grab" or "drop" or "pickup" or "throw").ToArray()
        );
        Assert.DoesNotContain("throw", Chosen("pickup"));
    }

    [Fact]
    public void APrefix_ChoosesEveryStepItStarts() =>
        Assert.Equal(
            7,
            Chosen("feed*").Count(id => id.StartsWith("feed", StringComparison.Ordinal))
        );

    [Theory]
    [InlineData("dummy.feed", "feed")]
    [InlineData("dummy.vr.420-reach-out-ledge", "vr.420-reach-out-ledge")]
    [InlineData("feed", "feed")]
    [InlineData("vr.586-cannibal-hold", "vr.586-cannibal-hold")]
    public void MpId_StripsOnlyTheDummyPrefix(string id, string mpId) =>
        Assert.Equal(mpId, MpSteps.MpId(id));

    [Fact]
    public void MpId_KeepsThePrefixAnywhereButTheStart() =>
        Assert.Equal("feed.dummy.x", MpSteps.MpId("feed.dummy.x"));

    [Fact]
    public void TheCheckerExpectsTheSameSteps()
    {
        // One list in the script, one in tools/mp-check.sh: a step in only one of them is never judged, or always missing.
        var dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "tools", "mp-check.sh")))
            dir = Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        var script = File.ReadAllText(Path.Combine(dir, "tools", "mp-check.sh"));
        int from = script.IndexOf("else [\"join\"", StringComparison.Ordinal);
        Assert.True(from >= 0);
        int end = script.IndexOf(']', from);
        var expected = script[(from + 6)..end].Split(',').Select(s => s.Trim().Trim('"')).ToArray();
        Assert.Equal(expected, MpSteps.All);
    }
}
