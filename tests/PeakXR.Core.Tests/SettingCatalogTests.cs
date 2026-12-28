using System.Linq;

namespace PeakXR.Core.Tests;

public class SettingCatalogTests
{
    const int MaxLabel = 22;

    static readonly string[] Specials =
    [
        SettingCatalog.GuidePage,
        SettingCatalog.SetupPage,
        SettingCatalog.CompatPage,
    ];

    static string LabelOf(SettingPlacement p) => p.Label ?? SettingsRows.Prettify(p.Key);

    static bool IsLeaf(string id) => SettingCatalog.Children(id).Count == 0;

    [Fact]
    public void MainPage_HasTheSevenCategoriesInOrder()
    {
        string[] expected =
        [
            SettingCatalog.ComfortPage,
            SettingCatalog.ControlsPage,
            SettingCatalog.GraphicsPage,
            SettingCatalog.InterfacePage,
            SettingCatalog.ItemsPage,
            SettingCatalog.BodyPage,
            SettingCatalog.HelpPage,
        ];
        var children = SettingCatalog.Children(SettingCatalog.MainPage);
        Assert.Equal(expected, children.Select(p => p.Id));
        Assert.Null(SettingCatalog.Page(SettingCatalog.MainPage).Parent);
    }

    [Fact]
    public void EveryCategory_AndNoOtherPage_HasAnIcon()
    {
        string[] expected =
        [
            "Shield",
            "Reticle_Grasp",
            "BiometricIcon",
            "custom",
            "IC_Weight",
            "ScoutHiker",
            "QuestionMark",
        ];
        Assert.Equal(
            expected,
            SettingCatalog.Children(SettingCatalog.MainPage).Select(p => p.Icon)
        );
        Assert.All(
            SettingCatalog.Pages.Where(p => p.Parent != SettingCatalog.MainPage),
            p => Assert.Null(p.Icon)
        );
    }

    [Fact]
    public void Pages_AreAConsistentTree()
    {
        var ids = SettingCatalog.Pages.Select(p => p.Id).ToList();
        Assert.Equal(ids.Count, ids.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(SettingCatalog.MainPage, ids[0]);
        foreach (var page in SettingCatalog.Pages)
        {
            Assert.Same(page, SettingCatalog.Page(page.Id));
            Assert.StartsWith("PEAKXR_PAGE_", page.Id, StringComparison.Ordinal);
            if (page.Id == SettingCatalog.MainPage)
                continue;
            Assert.NotNull(SettingCatalog.Page(page.Parent));
            Assert.Contains(page, SettingCatalog.Children(page.Parent));
        }
    }

    [Fact]
    public void Page_UnknownId_IsNull()
    {
        Assert.Null(SettingCatalog.Page("PEAKXR_PAGE_NOPE"));
        Assert.Null(SettingCatalog.Page(null));
        Assert.Empty(SettingCatalog.Children("PEAKXR_PAGE_NOPE"));
    }

    [Fact]
    public void SpecialLeaves_SitUnderHelp_WithNoRows()
    {
        foreach (var id in Specials)
        {
            Assert.Equal(SettingCatalog.HelpPage, SettingCatalog.Page(id).Parent);
            Assert.True(IsLeaf(id));
            Assert.DoesNotContain(SettingCatalog.Rows, r => r.Page == id);
        }
        Assert.Equal("PEAKXR_PAGE_HELP_GUIDE", SettingCatalog.GuidePage);
        Assert.Equal("PEAKXR_PAGE_HELP_COMPAT", SettingCatalog.CompatPage);
        Assert.Equal("PEAKXR_PAGE_SETUP", SettingCatalog.SetupPage);
    }

    [Fact]
    public void TheGuidePage_IsAboutTheTrainingIsland()
    {
        var page = SettingCatalog.Page(SettingCatalog.GuidePage);
        Assert.Equal("Training", page.Title);
        Assert.Equal(
            "Learn the VR moves on a small island, one short lesson at a time.",
            page.Hint
        );
    }

    [Fact]
    public void EveryPageTitle_IsSet() =>
        Assert.All(SettingCatalog.Pages, p => Assert.False(string.IsNullOrWhiteSpace(p.Title)));

    [Fact]
    public void CategoryTitles_FitTheSectionList() =>
        Assert.All(
            SettingCatalog.Children(SettingCatalog.MainPage),
            c => Assert.True(c.Title.Length <= 13, $"'{c.Title}' is {c.Title.Length} long")
        );

    [Fact]
    public void NoSectionOfTheMod_IsNamedLikeOneOfTheGame()
    {
        string[] game = ["General", "Controls", "Accessibility", "Graphics", "Audio"];
        foreach (var category in SettingCatalog.Children(SettingCatalog.MainPage))
            Assert.DoesNotContain(category.Title, game);
    }

    [Theory]
    [InlineData(SettingCatalog.ComfortTurningPage, SettingCatalog.ComfortPage)]
    [InlineData(SettingCatalog.SetupPage, SettingCatalog.HelpPage)]
    [InlineData(SettingCatalog.ItemsPage, SettingCatalog.ItemsPage)]
    [InlineData(SettingCatalog.GraphicsPage, SettingCatalog.GraphicsPage)]
    [InlineData(SettingCatalog.MainPage, SettingCatalog.MainPage)]
    [InlineData("PEAKXR_PAGE_NOPE", "PEAKXR_PAGE_NOPE")]
    [InlineData(null, null)]
    public void CategoryOf_IsTheAncestorUnderTheMainPage(string id, string expected) =>
        Assert.Equal(expected, SettingCatalog.CategoryOf(id));

    [Fact]
    public void DefaultPage_IsTheFirstPageOfTheFirstCategory()
    {
        var first = SettingCatalog.Children(SettingCatalog.MainPage)[0];
        Assert.Equal(SettingCatalog.Children(first.Id)[0].Id, SettingCatalog.DefaultPage);
    }

    [Fact]
    public void OnlyPagesThatAskForSomething_HaveAHint_AndItIsOneShortSentence()
    {
        Assert.Equal(
            [
                SettingCatalog.ItemsBeltPage,
                SettingCatalog.GuidePage,
                SettingCatalog.SetupPage,
                SettingCatalog.HelpTroubleshootingPage,
            ],
            SettingCatalog.Pages.Where(p => p.Hint != null).Select(p => p.Id)
        );
        foreach (var page in SettingCatalog.Pages.Where(p => p.Hint != null))
        {
            string hint = page.Hint;
            Assert.True(hint.Length <= 110, $"{page.Id}: hint is {hint.Length} long");
            Assert.EndsWith(".", hint, StringComparison.Ordinal);
            Assert.True(
                hint.IndexOf(". ", StringComparison.Ordinal) < 0,
                $"{page.Id}: more than one sentence"
            );
            Assert.True(char.IsUpper(hint[0]), page.Id);
        }
    }

    [Fact]
    public void APage_HoldsChildPagesOrRows_NeverBoth()
    {
        foreach (var page in SettingCatalog.Pages)
            if (!IsLeaf(page.Id))
                Assert.DoesNotContain(SettingCatalog.Rows, r => r.Page == page.Id);
    }

    [Fact]
    public void ACategory_HasAtMostFiveChildren()
    {
        foreach (var category in SettingCatalog.Children(SettingCatalog.MainPage))
            Assert.True(SettingCatalog.Children(category.Id).Count <= 5, category.Id);
    }

    [Fact]
    public void Graphics_IsACategoryThatIsItselfALeaf()
    {
        Assert.True(IsLeaf(SettingCatalog.GraphicsPage));
        Assert.Contains(SettingCatalog.Rows, r => r.Page == SettingCatalog.GraphicsPage);
        Assert.Equal(
            SettingCatalog.MainPage,
            SettingCatalog.Page(SettingCatalog.GraphicsPage).Parent
        );
    }

    [Fact]
    public void EveryOrdinaryLeaf_HasOneToSevenMainRows()
    {
        // More under one small heading is a list to search, not to read.
        foreach (var page in SettingCatalog.Pages)
        {
            if (!IsLeaf(page.Id) || Array.IndexOf(Specials, page.Id) >= 0)
                continue;
            int main = SettingCatalog.Rows.Count(r =>
                r.Page == page.Id && r.Tier == SettingTier.Main
            );
            Assert.True(main is >= 1 and <= 7, $"{page.Id}: {main} main rows");
        }
    }

    [Fact]
    public void EveryRow_IsOnALeafThatExists_AndShows()
    {
        Assert.NotEmpty(SettingCatalog.Rows);
        foreach (var row in SettingCatalog.Rows)
        {
            Assert.NotNull(SettingCatalog.Page(row.Page));
            Assert.True(IsLeaf(row.Page), $"{row.Section}.{row.Key} on {row.Page}");
            Assert.NotEqual(SettingTier.Hidden, row.Tier);
            Assert.True(row.IsKnown);
            Assert.Same(row, SettingCatalog.Of(row.Section, row.Key));
        }
    }

    [Fact]
    public void Rows_AreTheWholeInventory()
    {
        // 256 rows, checked by script against the config the base build writes (plan A1), plus
        // Camera.CalibrateHeightOnStart from feat/height-calib and Inventory.SlotDistance (#462) and
        // Inventory.BackpackSlot (#464), less Social.ReachOutStretch (#451),
        // UI.FirstTimeRefusalLabels (a refusal always says why) and UI.Hand.ProgressRingSize (a hold's progress is a
        // plate's bar).
        Assert.Equal(256, SettingCatalog.Rows.Count);
    }

    [Fact]
    public void Rows_HaveNoDuplicateKey()
    {
        var ids = SettingCatalog.Rows.Select(r => r.Section + "." + r.Key).ToList();
        Assert.Equal(ids.Count, ids.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void Labels_FitOneRow_AndAreUniquePerPage()
    {
        foreach (var group in SettingCatalog.Rows.GroupBy(r => r.Page, StringComparer.Ordinal))
        {
            var labels = group.Select(LabelOf).ToList();
            foreach (var label in labels)
                Assert.True(
                    label.Length <= MaxLabel,
                    $"{group.Key}: '{label}' is {label.Length} long"
                );
            Assert.Equal(labels.Count, labels.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        }
    }

    [Theory]
    [InlineData(
        "Comfort",
        "Preset",
        "PEAKXR_PAGE_COMFORT_TURNING",
        SettingTier.Main,
        "Comfort preset"
    )]
    [InlineData("Comfort", "SnapTurnAngle", "PEAKXR_PAGE_COMFORT_TURNING", SettingTier.Main, null)]
    [InlineData(
        "Comfort",
        "MoveSmoothing",
        "PEAKXR_PAGE_COMFORT_TURNING",
        SettingTier.Advanced,
        null
    )]
    [InlineData(
        "Interaction",
        "TriggerEats",
        "PEAKXR_PAGE_COMFORT_SEATED",
        SettingTier.Advanced,
        "Eat with the trigger"
    )]
    [InlineData(
        "Interaction.Ping",
        "PingButton",
        "PEAKXR_PAGE_CONTROLS_BUTTONS",
        SettingTier.Main,
        "Extra ping button"
    )]
    [InlineData("Render", "MSAA", "PEAKXR_PAGE_GRAPHICS", SettingTier.Main, "MSAA")]
    [InlineData("UI.HUD", "HudMode", "PEAKXR_PAGE_INTERFACE_HUD", SettingTier.Main, "HUD position")]
    [InlineData("Social", "ShoveKick", "PEAKXR_PAGE_ITEMS_FRIENDS", SettingTier.Advanced, null)]
    [InlineData(
        "Voice",
        "PreferHeadsetMic",
        "PEAKXR_PAGE_BODY_PLAYERS",
        SettingTier.Main,
        "Use headset microphone"
    )]
    [InlineData(
        "Sandbox",
        "Enabled",
        "PEAKXR_PAGE_HELP_TROUBLESHOOTING",
        SettingTier.Advanced,
        "Creative mode"
    )]
    public void Of_KnownRows(
        string section,
        string key,
        string page,
        SettingTier tier,
        string label
    )
    {
        var p = SettingCatalog.Of(section, key);
        Assert.True(p.IsKnown);
        Assert.Equal(section, p.Section);
        Assert.Equal(key, p.Key);
        Assert.Equal(page, p.Page);
        Assert.Equal(tier, p.Tier);
        Assert.Equal(label, p.Label);
    }

    [Theory]
    [InlineData("Render", "LeanPrepass")]
    [InlineData("Render", "HiddenAreaMask")]
    [InlineData("Render", "SharedEyeEffects")]
    [InlineData("UI", "EvenPaper")]
    [InlineData("XR", "KeepPicture")]
    [InlineData("Debug", "PingProbe")]
    [InlineData("Avatar", "NeckDrop")]
    [InlineData("Emotes", "FullBodyEmotes")]
    public void Of_HiddenKeys_AreKnownAndHidden(string section, string key)
    {
        var p = SettingCatalog.Of(section, key);
        Assert.True(p.IsKnown);
        Assert.Equal(SettingTier.Hidden, p.Tier);
        Assert.NotNull(SettingCatalog.Page(p.Page));
        Assert.DoesNotContain(SettingCatalog.Rows, r => r.Section == section && r.Key == key);
    }

    [Theory]
    [InlineData("Comfort", "PEAKXR_PAGE_COMFORT_TURNING")]
    [InlineData("ComfortEvents", "PEAKXR_PAGE_COMFORT_TURNING")]
    [InlineData("Camera", "PEAKXR_PAGE_COMFORT_TURNING")]
    [InlineData("Input", "PEAKXR_PAGE_CONTROLS_HANDS")]
    [InlineData("Locomotion", "PEAKXR_PAGE_CONTROLS_HANDS")]
    [InlineData("Interaction.Ping", "PEAKXR_PAGE_ITEMS_GRAB")]
    [InlineData("Inventory", "PEAKXR_PAGE_ITEMS_GRAB")]
    [InlineData("Social", "PEAKXR_PAGE_ITEMS_GRAB")]
    [InlineData("UI.HUD", "PEAKXR_PAGE_INTERFACE_HUD")]
    [InlineData("Render", "PEAKXR_PAGE_GRAPHICS")]
    [InlineData("Avatar", "PEAKXR_PAGE_BODY_YOUR")]
    [InlineData("Multiplayer", "PEAKXR_PAGE_BODY_YOUR")]
    [InlineData("Voice", "PEAKXR_PAGE_BODY_YOUR")]
    [InlineData("Emotes", "PEAKXR_PAGE_BODY_YOUR")]
    [InlineData("Guide", "PEAKXR_PAGE_HELP_TROUBLESHOOTING")]
    [InlineData("XR", "PEAKXR_PAGE_HELP_TROUBLESHOOTING")]
    [InlineData("Comfortable", "PEAKXR_PAGE_HELP_TROUBLESHOOTING")] // the prefix is a whole section word
    [InlineData("SomeNewArea", "PEAKXR_PAGE_HELP_TROUBLESHOOTING")]
    public void Of_UnknownKey_FallsBackToAdvancedByThePrefix(string section, string page)
    {
        var p = SettingCatalog.Of(section, "NotARealKey");
        Assert.False(p.IsKnown);
        Assert.Equal(page, p.Page);
        Assert.Equal(SettingTier.Advanced, p.Tier);
        Assert.Null(p.Label);
        Assert.Null(p.Steps);
        Assert.True(IsLeaf(p.Page));
    }

    [Fact]
    public void Of_TheHeightCheck_ShowsBesideRecenter()
    {
        var p = SettingCatalog.Of("Camera", "CalibrateHeightOnStart");
        Assert.True(p.IsKnown);
        Assert.Equal("PEAKXR_PAGE_COMFORT_SEATED", p.Page);
        Assert.Equal(SettingTier.Main, p.Tier);
    }

    [Fact]
    public void Steps_MatchWhatBepInExAccepts()
    {
        // Render.MSAA is bound with AcceptableValueList<int>(1, 2, 4) (RenderFixesFeature.cs:100); BepInEx
        // replaces any other value, so a step outside the list would never stick.
        var msaa = SettingCatalog.Of("Render", "MSAA").Steps;
        Assert.Equal([1d, 2d, 4d], msaa.Select(s => s.Value));
        Assert.Equal(["Off", "2x", "4x"], msaa.Select(s => s.Label));

        var foveation = SettingCatalog.Of("Render", "Foveation").Steps;
        Assert.Equal([0d, 0.25d, 0.5d, 1d], foveation.Select(s => s.Value));
        Assert.Equal(["Off", "Low", "Medium", "High"], foveation.Select(s => s.Label));

        Assert.Null(SettingCatalog.Of("Render", "RenderScale").Steps);
    }

    [Theory]
    [InlineData(0.45, 2)]
    [InlineData(0.9, 3)]
    [InlineData(0, 0)]
    [InlineData(-1, 0)]
    [InlineData(5, 3)]
    [InlineData(0.3, 1)]
    [InlineData(0.005, 0)]
    [InlineData(0.01, 1)]
    [InlineData(0.1, 1)]
    [InlineData(0.125, 1)]
    public void NearestStep_PicksTheClosestValue(double value, int expected)
    {
        var foveation = SettingCatalog.Of("Render", "Foveation").Steps;
        Assert.Equal(expected, SettingCatalog.NearestStep(foveation, value));
    }

    [Fact]
    public void EverySetupKey_IsACatalogRow()
    {
        Assert.Equal(7, SettingCatalog.SetupKeys.Count);
        foreach (var (section, key) in SettingCatalog.SetupKeys)
            Assert.Contains(SettingCatalog.Rows, r => r.Section == section && r.Key == key);
    }

    [Fact]
    public void SetupBeltKeys_AreTheBeltPagesThreeSliders()
    {
        Assert.Equal(
            new[]
            {
                ("Inventory", "SlotRadius"),
                ("Inventory", "SlotHeight"),
                ("Inventory", "SlotDistance"),
            },
            SettingCatalog.SetupBeltKeys
        );
        foreach (var (section, key) in SettingCatalog.SetupBeltKeys)
        {
            var row = SettingCatalog.Of(section, key);
            Assert.Equal(SettingCatalog.ItemsBeltPage, row.Page);
            Assert.Equal(SettingTier.Main, row.Tier);
        }
    }
}
