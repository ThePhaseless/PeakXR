namespace PeakXR.Core.Tests;

/// <summary>
/// <c>-peakxr-controller-profile</c> (#213): one interaction profile suggested to the runtime, so the rig's Index
/// connects as a Touch, Vive wand or simple controller through SteamVR's remap.
/// </summary>
public class ForcedControllerProfileTests
{
    static ForcedControllerProfile.Entry Parse(params string[] args) =>
        ForcedControllerProfile.Parse(args, out _);

    [Fact]
    public void NoFlag_GivesNoProfileAndNoError()
    {
        Assert.Null(ForcedControllerProfile.Parse(new[] { "-force-vulkan" }, out var error));
        Assert.Null(error);
    }

    [Theory]
    [InlineData(
        "index",
        "Valve Index Controller Profile",
        "Index Controller OpenXR",
        "knuckles",
        true
    )]
    [InlineData(
        "touch",
        "Oculus Touch Controller Profile",
        "Oculus Touch Controller OpenXR",
        "oculus_touch",
        true
    )]
    [InlineData(
        "vive",
        "HTC Vive Controller Profile",
        "HTC Vive Controller OpenXR",
        "vive_controller",
        false
    )]
    [InlineData(
        "simple",
        "Khronos Simple Controller Profile",
        "KHR Simple Controller OpenXR",
        null,
        false
    )]
    public void EachName_GivesItsEntry(
        string name,
        string feature,
        string device,
        string openVrType,
        bool indexFamily
    )
    {
        var e = ForcedControllerProfile.Parse(
            new[] { "-peakxr-selftest", ForcedControllerProfile.Flag, name, "-x" },
            out var error
        );
        Assert.Null(error);
        Assert.NotNull(e);
        Assert.Equal(name, e.Name);
        Assert.Equal(feature, e.OpenXRFeature);
        Assert.Equal(device, e.DeviceName);
        Assert.Equal(openVrType, e.OpenVRType);
        Assert.Equal(indexFamily, e.IndexFamily);
    }

    [Fact]
    public void Value_IsCaseInsensitive()
    {
        Assert.Equal("touch", Parse(ForcedControllerProfile.Flag, "TOUCH").Name);
    }

    [Fact]
    public void OpenVRTypes_HaveDefaultBindings()
    {
        foreach (var name in new[] { "index", "touch", "vive" })
            Assert.Contains(
                Parse(ForcedControllerProfile.Flag, name).OpenVRType,
                OpenVRActions.ControllerTypes
            );
    }

    [Fact]
    public void FlagLast_IsAnError()
    {
        Assert.Null(
            ForcedControllerProfile.Parse(new[] { ForcedControllerProfile.Flag }, out var error)
        );
        Assert.Equal(
            "-peakxr-controller-profile needs a value: index, touch, vive or simple",
            error
        );
    }

    [Fact]
    public void UnknownValue_IsAnError()
    {
        Assert.Null(
            ForcedControllerProfile.Parse(
                new[] { ForcedControllerProfile.Flag, "pico" },
                out var error
            )
        );
        Assert.Equal("unknown controller profile 'pico'; use index, touch, vive or simple", error);
    }
}
