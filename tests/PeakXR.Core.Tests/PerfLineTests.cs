using System.Text;

namespace PeakXR.Core.Tests;

public class PerfLineTests
{
    [Theory]
    [InlineData(12.345f, 1, "12.3")]
    [InlineData(9.96f, 1, "10.0")]
    [InlineData(0.04f, 1, "0.0")]
    [InlineData(0.05f, 2, "0.05")]
    [InlineData(1234f, 0, "1234")]
    [InlineData(0f, 0, "0")]
    [InlineData(-1f, 1, "n/a")] // not reported
    [InlineData(float.NaN, 1, "n/a")]
    [InlineData(float.PositiveInfinity, 1, "n/a")]
    public void AppendsFixedPointWithoutFormatting(float value, int decimals, string expected)
    {
        var sb = new StringBuilder("x ");
        PerfLine.Append(sb, value, decimals);
        Assert.Equal("x " + expected, sb.ToString());
    }

    [Theory]
    [InlineData(11.0f, 9f, 8f, 11.11f, false, FrameBound.OnRate)]
    [InlineData(18.2f, 16.8f, 9f, 11.11f, false, FrameBound.MainThread)] // the 55 fps report if the main thread is the cost
    [InlineData(18.2f, 6f, 17f, 11.11f, false, FrameBound.Gpu)]
    [InlineData(18.2f, 12f, 15f, 11.11f, false, FrameBound.Gpu)] // both over: the larger names it
    [InlineData(18.2f, 15f, 12f, 11.11f, false, FrameBound.MainThread)]
    [InlineData(18.2f, 6f, 7f, 11.11f, false, FrameBound.Waiting)] // nothing saturated: render thread, compositor or present
    [InlineData(18.2f, 6f, -1f, 11.11f, false, FrameBound.Waiting)] // no GPU time: still not the main thread
    [InlineData(18.2f, 6f, 7f, 0f, false, FrameBound.Unknown)] // no headset rate
    [InlineData(20.00f, 19.71f, 13.07f, 13.89f, true, FrameBound.Gpu)] // b26 n1 line, Direct3D11 under Proton (#306): GPU over 0.9 x budget names it (#6)
    [InlineData(20.00f, 19.71f, 13.07f, 13.89f, false, FrameBound.MainThread)] // without the wait in busy (Vulkan) the same numbers keep the main-thread verdict
    [InlineData(16.66f, 16.41f, 11.02f, 8.33f, true, FrameBound.Gpu)] // Steam Frame session, Direct3D12 under SteamVR at 120 Hz (#6)
    [InlineData(15.97f, 14.87f, 5.94f, 8.33f, true, FrameBound.WaitInBusy)] // same session, GPU within its share: main work and the wait can't be told apart
    [InlineData(16.66f, 16.41f, -1f, 8.33f, true, FrameBound.WaitInBusy)] // no GPU time reported
    [InlineData(13.5f, 13.4f, 6f, 13.89f, true, FrameBound.OnRate)] // on rate needs no busy split
    [InlineData(18.2f, 6f, 7f, 0f, true, FrameBound.Unknown)]
    public void NamesWhereTheFrameGoes(
        float frame,
        float main,
        float gpu,
        float budget,
        bool waitInBusy,
        FrameBound bound
    ) => Assert.Equal(bound, PerfLine.Judge(frame, main, gpu, budget, waitInBusy));

    [Fact]
    public void NamesTheWaitInBusyVerdictAsNotJudgedOnDirect3D() =>
        Assert.Equal(
            "not judged on Direct3D (the runtime's frame wait counts in main busy)",
            PerfLine.Name(FrameBound.WaitInBusy)
        );

    [Fact]
    public void FourArgumentJudgeKeepsTodaysVerdict() =>
        Assert.Equal(FrameBound.MainThread, PerfLine.Judge(20.00f, 19.71f, 13.07f, 13.89f));

    [Theory]
    [InlineData(0f)]
    [InlineData(0.05f)] // below Unity's Quaternion.Angle floor
    [InlineData(0.1f)]
    [InlineData(1f)]
    [InlineData(90f)]
    [InlineData(179f)]
    [InlineData(179.9f)] // asin is ill conditioned here
    public void TurnDegreesIsExactForQAndMinusQ(float deg)
    {
        var q = Quaternion.CreateFromAxisAngle(
            Vector3.Normalize(new Vector3(0.3f, 1f, -0.2f)),
            deg * MathF.PI / 180f
        );
        Assert.Equal(deg, PerfLine.TurnDegrees(q), 1e-3f);
        Assert.Equal(deg, PerfLine.TurnDegrees(-q), 1e-3f);
    }
}
