using System.Collections.Generic;

namespace PeakXR.Core.Tests;

public class XRStartFailureTests
{
    [Theory]
    // Unity log lines from a real Windows run with the headset not connected (#152).
    [InlineData("[XR] xrCreateInstance: XR_ERROR_RUNTIME_FAILURE", "XR_ERROR_RUNTIME_FAILURE")]
    [InlineData(
        "[XR] [OpenVR] [ERROR] VR_Init initError: VRInitError_Driver_WirelessHmdNotConnected",
        "VRInitError_Driver_WirelessHmdNotConnected"
    )]
    // Valve's loader logs the enum name without the prefix (OpenVRLoader.Initialize).
    [InlineData(
        "<b>[OpenVR]</b> Could not initialize OpenVR. Error code: Driver_WirelessHmdNotConnected",
        "VRInitError_Driver_WirelessHmdNotConnected"
    )]
    [InlineData("Loading OpenXR loader library at path: x.dll", null)]
    [InlineData(null, null)]
    public void ErrorCode_ReadsTheRuntimesResult(string line, string code) =>
        Assert.Equal(code, XRStartFailure.ErrorCode(line));

    static KeyValuePair<string, string> F(string runtime, string reason) => new(runtime, reason);

    [Fact]
    public void Notice_HeadsetNotConnected_SaysSoAndNamesEachError()
    {
        var text = XRStartFailure.Notice([
            F("OpenXR", "XR_ERROR_RUNTIME_FAILURE"),
            F("OpenVR", "VRInitError_Driver_WirelessHmdNotConnected"),
        ]);
        Assert.Contains("headset isn't connected", text, StringComparison.Ordinal);
        Assert.Contains("OpenXR: XR_ERROR_RUNTIME_FAILURE", text, StringComparison.Ordinal);
        Assert.Contains(
            "OpenVR: VRInitError_Driver_WirelessHmdNotConnected",
            text,
            StringComparison.Ordinal
        );
        Assert.Contains("restart the game", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Notice_NoRuntimeInstalled_PointsAtTheRuntime()
    {
        var text = XRStartFailure.Notice([F("OpenVR", "VRInitError_Init_InstallationNotFound")]);
        Assert.Contains("no VR runtime", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Notice_UnknownError_StaysGenericAndStillNamesIt()
    {
        var text = XRStartFailure.Notice([F("OpenXR", "XR_ERROR_VALIDATION_FAILURE")]);
        Assert.Contains("VR runtime couldn't start", text, StringComparison.Ordinal);
        Assert.Contains("XR_ERROR_VALIDATION_FAILURE", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Notice_FitsTheTitleModal()
    {
        // As long as the crash-loop guard's notice, which the game's modal shows whole.
        var text = XRStartFailure.Notice([
            F("OpenXR", "XR_ERROR_RUNTIME_FAILURE"),
            F("OpenVR", "VRInitError_Driver_WirelessHmdNotConnected"),
        ]);
        Assert.InRange(text.Length, 1, 320);
    }
}
