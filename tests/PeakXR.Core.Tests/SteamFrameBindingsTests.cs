using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace PeakXR.Core.Tests;

/// <summary>
/// #225: every binding of <c>SteamFrameControllerProfile.cs</c> against the path list on Valve's Steam Frame input page
/// (partner.steamgames.com/doc/steamhardware/steamframe/input, read 2026-12-13), with its type. No rig offers that
/// profile, and OpenXR refuses a profile's whole suggestion for one path it does not know: the controllers would do
/// nothing. The profile needs Unity's OpenXR package, so its source is read as text.
/// </summary>
public class SteamFrameBindingsTests
{
    static readonly string[] BothHands =
    [
        "Binary /input/system/touch",
        "Binary /input/system/click",
        "Binary /input/bumper/touch",
        "Binary /input/bumper/click",
        "Binary /input/squeeze/touch",
        "Binary /input/squeeze/click",
        "Axis1D /input/squeeze/value",
        "Binary /input/trigger/touch",
        "Binary /input/trigger/click",
        "Axis1D /input/trigger/value",
        "Binary /input/thumbstick/touch",
        "Binary /input/thumbstick/click",
        "Axis1D /input/thumbstick/x",
        "Axis1D /input/thumbstick/y",
        "Axis2D /input/thumbstick",
        "Pose /input/grip/pose",
        "Pose /input/aim/pose",
        // Not on Valve's list: XR_EXT_palm_pose adds it to every hand controller profile (#423).
        "Pose /input/palm_ext/pose",
        "Vibrate /output/haptic",
    ];

    static IEnumerable<string> Buttons(params string[] names) =>
        names.SelectMany(n => new[] { $"Binary /input/{n}/touch", $"Binary /input/{n}/click" });

    static readonly HashSet<string> Left =
    [
        .. BothHands,
        .. Buttons("dpad_up", "dpad_left", "dpad_down", "dpad_right", "view"),
    ];

    static readonly HashSet<string> Right = [.. BothHands, .. Buttons("a", "b", "x", "y", "menu")];

    static string Source()
    {
        const string file = "src/PeakXR/XR/SteamFrameControllerProfile.cs";
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, file)))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine(dir.FullName, file));
    }

    /// <summary>Each action's usage with its bindings as <c>L|R type path</c>.</summary>
    static List<(string Usage, string Hand, string Binding)> Bindings()
    {
        var found = new List<(string, string, string)>();
        var actions = Regex.Matches(
            Source(),
            """Action\(\s*"\w+",\s*ActionType\.(\w+),\s*"(\w+)",((?:\s*(?:Both|Bind)\([^)]*\),?)+)\s*\)"""
        );
        foreach (Match a in actions)
        foreach (
            Match b in Regex.Matches(
                a.Groups[3].Value,
                """(?:Both\(\s*"([^"]+)"\s*\))|(?:Bind\(\s*"([^"]+)",\s*([LR])\s*\))"""
            )
        )
        {
            string path = b.Groups[1].Success ? b.Groups[1].Value : b.Groups[2].Value;
            foreach (string hand in b.Groups[3].Success ? new[] { b.Groups[3].Value } : ["L", "R"])
                found.Add((a.Groups[2].Value, hand, $"{a.Groups[1].Value} {path}"));
        }
        return found;
    }

    /// <summary>The paths <paramref name="usage"/> is bound to on one hand.</summary>
    static string[] Paths(
        List<(string Usage, string Hand, string Binding)> bindings,
        string usage,
        string hand
    ) =>
        [
            .. bindings
                .Where(b => b.Usage == usage && b.Hand == hand)
                .Select(b => b.Binding.Split(' ')[1]),
        ];

    [Fact]
    public void EveryBinding_IsAPathTheControllerHas_WithItsType()
    {
        var bindings = Bindings();
        // Every binding in the file was read: the regex skipped none.
        Assert.Equal(
            Regex.Count(Source(), """(?:Both|Bind)\(\s*"/"""),
            bindings.Select(b => (b.Usage, b.Binding)).Distinct().Count()
        );
        foreach (var (usage, hand, binding) in bindings)
            Assert.True(
                (hand == "L" ? Left : Right).Contains(binding),
                $"{usage} on {hand}: the controller has no {binding}"
            );
    }

    [Fact]
    public void EachHand_HasEveryInputTheGameReads_AndTheButtonsSitWhereSteamVRPutsTouchs()
    {
        var bindings = Bindings();
        string[] On(string usage, string hand) => Paths(bindings, usage, hand);
        foreach (string hand in new[] { "L", "R" })
        foreach (
            string usage in new[]
            {
                "Trigger",
                "Grip",
                "Primary2DAxis",
                "Primary2DAxisClick",
                "PrimaryButton",
                "SecondaryButton",
                "MenuButton",
                "MenuTouch",
                "Device",
                "Pointer",
                "Palm",
                "Haptic",
            }
        )
            Assert.True(On(usage, hand).Length > 0, $"{hand} has no {usage}");
        Assert.Equal(["/input/a/click"], On("PrimaryButton", "R"));
        Assert.Equal(["/input/dpad_down/click"], On("PrimaryButton", "L"));
        Assert.Equal(["/input/menu/click"], On("MenuButton", "R"));
        Assert.Equal(["/input/view/click"], On("MenuButton", "L"));
        Assert.Equal(["/input/menu/touch"], On("MenuTouch", "R"));
        Assert.Equal(["/input/view/touch"], On("MenuTouch", "L"));
        Assert.Equal(
            ["/input/b/click", "/input/x/click", "/input/y/click"],
            On("SecondaryButton", "R")
        );
        Assert.Equal(
            ["/input/dpad_up/click", "/input/dpad_left/click", "/input/dpad_right/click"],
            On("SecondaryButton", "L")
        );
    }

    /// <summary>#467: the drawn controller shows each button behind Secondary on its own, by its place, so a rebind of
    /// Secondary must move these with it.</summary>
    [Theory]
    [InlineData("L", "dpad_right", "dpad_left", "dpad_up")]
    [InlineData("R", "b", "x", "y")]
    public void TheButtonsBehindSecondary_AreAlsoToldApart(
        string hand,
        string east,
        string west,
        string north
    )
    {
        var bindings = Bindings();
        foreach (var (suffix, kind) in new[] { ("Button", "click"), ("Touch", "touch") })
        {
            string[] On(string control) => Paths(bindings, control + suffix, hand);
            Assert.Equal([$"/input/{east}/{kind}"], On("East"));
            Assert.Equal([$"/input/{west}/{kind}"], On("West"));
            Assert.Equal([$"/input/{north}/{kind}"], On("North"));
            Assert.Equal([$"/input/bumper/{kind}"], On("Bumper"));
            Assert.Equal(
                On("Secondary").Order(StringComparer.Ordinal),
                On("East").Concat(On("West")).Concat(On("North")).Order(StringComparer.Ordinal)
            );
        }
    }

    /// <summary>#423: Unity takes the controller's <c>IsTracked</c> from its first pose action, which must stay the grip.
    /// </summary>
    [Fact]
    public void TheGripPose_ComesBeforeThePalm()
    {
        var usages = Bindings().ConvertAll(b => b.Usage);
        int grip = usages.IndexOf("Device");
        int palm = usages.IndexOf("Palm");
        Assert.True(grip >= 0 && grip < palm, $"grip at {grip}, palm at {palm}");
    }

    /// <summary>#423: a runtime that refuses the palm path refuses every other binding with it, so the palm is bound
    /// only with its extension on and after the runtime accepted the path.</summary>
    [Fact]
    public void ThePalm_IsBoundOnlyWhenTheRuntimeAcceptsIt()
    {
        string source = Source();
        Assert.Matches(
            """palm\s*=\s*[^;]*IsExtensionEnabled\(PalmExtension\)\s*&&\s*PalmAccepted\(""",
            source
        );
        Assert.Contains("PalmPoseProbe.Accepts(", source, StringComparison.Ordinal);
        Assert.Matches("""\.\.\s*palm\s*\?\s*[^:]*Action\(\s*"palm",""", source);
        var path = Regex.Match(source, """const string PalmPath = "([^"]+)";""");
        Assert.True(path.Success, "PalmPath constant not found");
        Assert.All(
            Bindings().Where(b => b.Usage == "Palm"),
            b => Assert.Equal($"Pose {path.Groups[1].Value}", b.Binding)
        );
    }

    /// <summary>#448: the button names shown for a Frame match the paths the profile binds, so a remap cannot leave
    /// them stale.</summary>
    [Fact]
    public void ButtonNames_MatchTheBoundPaths()
    {
        var name = Regex.Match(Source(), """const string DeviceName = "([^"]+)";""");
        Assert.True(name.Success, "DeviceName constant not found");
        string device = name.Groups[1].Value;
        Assert.True(ControllerProfiles.IsSteamFrame(device), device);

        var bindings = Bindings();
        bool Bound(string usage, string hand, string path) =>
            bindings.Any(b =>
                b.Usage == usage && b.Hand == hand && b.Binding.Split(' ')[1] == path
            );

        Assert.Equal("D-PAD DN", ControllerLabels.Glyph(VRControl.Primary, true, device));
        Assert.True(Bound("PrimaryButton", "L", "/input/dpad_down/click"));
        Assert.Equal("D-PAD UP", ControllerLabels.Glyph(VRControl.Secondary, true, device));
        Assert.True(Bound("SecondaryButton", "L", "/input/dpad_up/click"));
        Assert.Equal("A", ControllerLabels.Glyph(VRControl.Primary, false, device));
        Assert.True(Bound("PrimaryButton", "R", "/input/a/click"));
        Assert.Equal("B/X/Y", ControllerLabels.Glyph(VRControl.Secondary, false, device));
        foreach (string face in new[] { "b", "x", "y" })
            Assert.True(Bound("SecondaryButton", "R", $"/input/{face}/click"), face);
    }
}
