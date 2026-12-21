using System.Collections;
using PeakXR.Core;
using PeakXR.Render;
using PeakXR.XR;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace PeakXR.Sandbox;

/// <summary>
/// <c>vr.530-foveation-state</c>: logs the foveation state. It cannot prove the visual: the virtual headset (ALVR)
/// offers no foveation extensions, and a log cannot show a blurred edge; the Steam Frame check in issue #225 does.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>
    /// vr.530: waits for <see cref="FoveationDriver"/> to apply and, with foveation on, to read the render passes;
    /// then checks that URP's foveation caps are cleared unless a level above 0 applies (so Unity's D3D12 MSAA refusal
    /// cannot fire), that the display level matches the setting and that a pass carries foveation info.
    /// </summary>
    IEnumerator FoveationStateCheck()
    {
        yield return WaitFor(
            () =>
                FoveationDriver.Applied
                && (
                    FoveationDriver.Reported
                    || FoveationDriver.Mode
                        is FoveationMode.Off
                            or FoveationMode.NeedsRestart
                            or FoveationMode.Unsupported
                ),
            5f
        );
        if (!FoveationDriver.Applied)
        {
            Fail("foveation driver never applied");
            yield break;
        }
        Note(FoveationDriver.Report());
        var expectedCaps =
            FoveationDriver.SetLevel > 0f
                ? SystemInfo.foveatedRenderingCaps
                : FoveatedRenderingCaps.None;
        if (XRSystem.foveatedRenderingCaps != expectedCaps)
        {
            Fail(
                F(
                    $"URP foveation caps {XRSystem.foveatedRenderingCaps}, expected {expectedCaps} for level {FoveationDriver.SetLevel:0.00}"
                )
            );
            yield break;
        }
        var mode = FoveationDriver.Mode;
        if (mode is FoveationMode.Off or FoveationMode.NeedsRestart or FoveationMode.Unsupported)
        {
            stepSkip = $"{mode}: {FoveationDriver.Why}";
            yield break;
        }
        var display = XRRuntimeInfo.Display;
        if (display == null)
        {
            stepSkip = "no XR display";
            yield break;
        }
        float level = display.foveatedRenderingLevel;
        if (Mathf.Abs(level - FoveationDriver.SetLevel) > 0.01f)
            Fail(
                F(
                    $"display level {level:0.00} differs from the set level {FoveationDriver.SetLevel:0.00}"
                )
            );
        else if (!FoveationDriver.Reported)
            Fail("the render passes were never read");
        else if (
            FoveationDriver.PassesWithInfo == 0
            && SystemInfo.foveatedRenderingCaps != FoveatedRenderingCaps.None
        )
            Fail("no render pass carries foveation info");
    }
}
