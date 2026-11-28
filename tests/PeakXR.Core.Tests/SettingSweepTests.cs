using System.Collections.Generic;

namespace PeakXR.Core.Tests;

public class SettingSweepTests
{
    private enum Three
    {
        A,
        B,
        C,
    }

    [Fact]
    public void OffDefaultOfBoolIsTheOpposite()
    {
        Assert.False((bool)SettingSweep.OffDefault(typeof(bool), true, null, null, null, out _));
        Assert.True((bool)SettingSweep.OffDefault(typeof(bool), false, null, null, null, out _));
    }

    [Fact]
    public void OffDefaultOfEnumIsTheNextValueWrappingRound()
    {
        Assert.Equal(
            Three.B,
            SettingSweep.OffDefault(typeof(Three), Three.A, null, null, null, out _)
        );
        Assert.Equal(
            Three.A,
            SettingSweep.OffDefault(typeof(Three), Three.C, null, null, null, out _)
        );
    }

    [Fact]
    public void OffDefaultOfListIsTheNextItemWrappingRound()
    {
        object[] list = ["Off", "Low", "High"];
        Assert.Equal(
            "Low",
            SettingSweep.OffDefault(typeof(string), "Off", list, null, null, out _)
        );
        Assert.Equal(
            "Off",
            SettingSweep.OffDefault(typeof(string), "High", list, null, null, out _)
        );
    }

    [Fact]
    public void OffDefaultOfListMatchesByInvariantString()
    {
        object[] list = [0.5f, 1f, 2f];
        Assert.Equal(2f, SettingSweep.OffDefault(typeof(float), 1.0f, list, null, null, out _));
        Assert.Equal(
            1,
            SettingSweep.OffDefault(typeof(int), 2L, new object[] { 1, 2 }, null, null, out _)
        );
    }

    [Fact]
    public void OffDefaultOfRangeIsTheFartherBoundAndTheMinimumOnATie()
    {
        Assert.Equal(4f, SettingSweep.OffDefault(typeof(float), 1f, null, 0f, 4f, out _));
        Assert.Equal(0f, SettingSweep.OffDefault(typeof(float), 3f, null, 0f, 4f, out _));
        Assert.Equal(0f, SettingSweep.OffDefault(typeof(float), 2f, null, 0f, 4f, out _));
        Assert.Equal(10, SettingSweep.OffDefault(typeof(int), 2, null, 1, 10, out _));
    }

    [Fact]
    public void FreeValueHasNoOffValueAndSaysWhy()
    {
        Assert.Null(SettingSweep.OffDefault(typeof(string), "x", null, null, null, out var why));
        Assert.Equal("free value: no acceptable values or range", why);
        Assert.Null(SettingSweep.OffDefault(typeof(float), 1f, null, null, null, out _));
    }

    [Fact]
    public void OffDefaultIsNeverTheDefault()
    {
        Assert.Null(SettingSweep.OffDefault(typeof(float), 1f, null, 1f, 1f, out var why));
        Assert.NotNull(why);
        Assert.Null(
            SettingSweep.OffDefault(typeof(string), "a", new object[] { "a" }, null, null, out _)
        );
    }

    [Fact]
    public void FlipToReturnsTheDefaultWhenTheValueIsAlreadyOff()
    {
        Assert.Equal(1f, SettingSweep.FlipTo(4f, 4f, 1f));
        Assert.Equal(4f, SettingSweep.FlipTo(2f, 4f, 1f));
        Assert.Equal(Three.A, SettingSweep.FlipTo("B", Three.B, Three.A));
    }

    [Theory]
    [InlineData("Migrations", "Anything")]
    [InlineData("Debug", "Mode")]
    [InlineData("Sandbox", "Enabled")]
    [InlineData("Render", "IncrementalGC")]
    [InlineData("UI", "SeenRefusals")]
    [InlineData("Guide", "PracticeOffered")]
    [InlineData("UI.HUD", "LayoutVersion")]
    [InlineData("Interaction", "DropButtonRoles")]
    public void StartingExclusionsHaveAReason(string section, string key)
    {
        var why = SettingSweep.Excluded(section, key);
        Assert.False(string.IsNullOrEmpty(why));
        Assert.DoesNotContain("skipped", why, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(why, SettingSweep.KeepTesterValue(section, key));
    }

    [Theory]
    [InlineData("Guide", "Enabled")]
    [InlineData("Render", "ShadowDistance")]
    [InlineData("UI.HUD", "WristHand")]
    [InlineData("Comfort", "Preset")]
    public void OtherKeysAreNotExcluded(string section, string key)
    {
        Assert.Null(SettingSweep.Excluded(section, key));
        Assert.Null(SettingSweep.KeepTesterValue(section, key));
    }

    [Theory]
    [InlineData("XR", "Runtime")]
    [InlineData("Render", "RenderScale")]
    [InlineData("Render", "MSAA")]
    [InlineData("Render", "Antialiasing")]
    [InlineData("Render", "DynamicResolution")]
    [InlineData("Render", "DynamicResolutionMin")]
    [InlineData("Render", "AdaptiveQuality")]
    [InlineData("Render", "AdaptiveQualityMin")]
    [InlineData("Render", "AdaptiveQualityTarget")]
    [InlineData("Render", "AdaptiveQualityBlinkSeconds")]
    [InlineData("Render", "GCBudgetMB")]
    [InlineData("Render", "Foveation")]
    [InlineData("Render", "FoveationEyeTracked")]
    [InlineData("Render", "FrameTimingLogSeconds")]
    [InlineData("Render", "PerfLogSeconds")]
    [InlineData("Camera", "DesktopMirror")]
    public void KeptTesterValuesAreSweptButNotPinned(string section, string key)
    {
        Assert.False(string.IsNullOrEmpty(SettingSweep.KeepTesterValue(section, key)));
        Assert.Null(SettingSweep.Excluded(section, key));
    }

    /// <summary>A two-key config where writing A sets B to "cascade", like a comfort key moving the preset.</summary>
    private sealed class Cascade
    {
        public readonly Dictionary<string, object> Values = new()
        {
            ["A"] = "a1",
            ["B"] = "b1",
            ["Stuck"] = "s1",
        };

        public object Read(string id) => Values[id];

        public void Write(string id, object v)
        {
            if (id == "Stuck")
                return;
            Values[id] = v;
            if (id == "A")
                Values["B"] = "cascade";
        }
    }

    [Fact]
    public void RestoreAllSettlesACascadeInTwoPasses()
    {
        var c = new Cascade();
        var still = new List<string>();
        var want = new List<KeyValuePair<string, object>> { new("B", "b0"), new("A", "a0") };

        int writes = SettingSweep.RestoreAll(want, c.Read, c.Write, 2, still);

        Assert.Equal(3, writes); // B, A, then B again after A's cascade
        Assert.Empty(still);
        Assert.Equal("a0", c.Values["A"]);
        Assert.Equal("b0", c.Values["B"]);
    }

    [Fact]
    public void RestoreAllStopsAfterAPassWithNoWrites()
    {
        var c = new Cascade();
        int reads = 0;
        var want = new List<KeyValuePair<string, object>> { new("A", "a1") };
        int writes = SettingSweep.RestoreAll(
            want,
            id =>
            {
                reads++;
                return c.Read(id);
            },
            c.Write,
            5,
            new List<string>()
        );
        Assert.Equal(0, writes);
        Assert.Equal(2, reads); // one pass, then the final check
    }

    [Fact]
    public void RestoreAllListsAnUnreachableKey()
    {
        var c = new Cascade();
        var still = new List<string>();
        var want = new List<KeyValuePair<string, object>> { new("Stuck", "s0"), new("A", "a0") };

        int writes = SettingSweep.RestoreAll(want, c.Read, c.Write, 2, still);

        Assert.Equal(["Stuck"], still);
        Assert.Equal(3, writes); // Stuck twice, A once
    }

    [Fact]
    public void CoverageCountsAndGroupsTheNeverReasons()
    {
        var cov = new SettingsCoverage();
        cov.Offer("Z.b", "not reached");
        cov.Offer("A.a", "not reached");
        cov.Offer("Debug.Mode", "excluded");
        cov.Offer("C.c", "not reached");
        cov.Changed("C.c", true);
        cov.Changed("Z.b", false);
        cov.Changed("New.k", false); // never offered: offered now as not reached

        Assert.Equal(1, cov.Covered);
        Assert.Equal(5, cov.Total);
        Assert.Equal(
            [
                new KeyValuePair<string, string>("A.a", "not reached"),
                new KeyValuePair<string, string>("Debug.Mode", "excluded"),
                new KeyValuePair<string, string>("New.k", "not reached"),
                new KeyValuePair<string, string>("Z.b", "not reached"),
            ],
            cov.Never
        );
        Assert.Equal(
            "settings off default this run: 1 of 5; never: excluded: Debug.Mode; not reached: A.a, New.k, Z.b",
            cov.Summary()
        );
    }

    [Fact]
    public void CoverageStaysCoveredOnceSetAndSaysNoneWhenAllWere()
    {
        var cov = new SettingsCoverage();
        cov.Offer("A.a", "not reached");
        cov.Changed("A.a", true);
        cov.Changed("A.a", false);
        cov.Changed("B.b", true);
        Assert.Equal(2, cov.Covered);
        Assert.Empty(cov.Never);
        Assert.Equal("settings off default this run: 2 of 2; never: none", cov.Summary());
    }
}
