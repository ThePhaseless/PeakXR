namespace PeakXR.Core.Tests;

public class XRStartFailureTests
{
    [Theory]
    // A Unity log line from a real Windows run with the headset not connected (#152).
    [InlineData("[XR] xrCreateInstance: XR_ERROR_RUNTIME_FAILURE", "XR_ERROR_RUNTIME_FAILURE")]
    [InlineData("Loading OpenXR loader library at path: x.dll", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void ErrorCode_ReadsTheRuntimesResult(string line, string code) =>
        Assert.Equal(code, XRStartFailure.ErrorCode(line));

    [Theory]
    [InlineData("XR_ERROR_FORM_FACTOR_UNAVAILABLE", "The headset isn't connected.")]
    [InlineData("XR_ERROR_RUNTIME_UNAVAILABLE", "PeakXR found no VR runtime.")]
    [InlineData("XR_ERROR_RUNTIME_FAILURE", "The VR runtime couldn't start.")]
    [InlineData("files missing", "The VR runtime couldn't start.")]
    public void Notice_SaysTheCauseAndNamesTheError(string error, string cause)
    {
        var text = XRStartFailure.Notice(error);
        Assert.Contains(cause, text, StringComparison.Ordinal);
        Assert.Contains("restart the game", text, StringComparison.Ordinal);
        Assert.EndsWith($"(OpenXR: {error})", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Notice_WithoutAnErrorSaysSo()
    {
        var text = XRStartFailure.Notice(null);
        Assert.Contains("The VR runtime couldn't start.", text, StringComparison.Ordinal);
        Assert.EndsWith("(OpenXR: no error reported)", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Notice_FitsTheTitleModal() =>
        // As long as the crash-loop guard's notice, which the game's modal shows whole.
        Assert.InRange(XRStartFailure.Notice("XR_ERROR_FORM_FACTOR_UNAVAILABLE").Length, 1, 320);
}
