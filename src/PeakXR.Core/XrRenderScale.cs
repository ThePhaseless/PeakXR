using System;

namespace PeakXR.Core;

/// <summary>
/// The eye texture scale URP hands the XR display for a given asset render scale. PeakXR writes the same value to the
/// display before the first headset frame, so the runtime creates its eye swapchains at their final size once (#316).
/// </summary>
public static class XrRenderScale
{
    /// <summary>
    /// URP renders a camera at full size when the asset's render scale is within 0.05 of 1 and passes that to
    /// <c>XRSystem.SetRenderScale</c> (shipped URP 17.3 <c>UniversalRenderPipeline.InitializeStackedCameraData</c>).
    /// A different pre-set would be replaced one frame later, and the swapchains recreated.
    /// </summary>
    public static float Display(float assetScale) =>
        MathF.Abs(1f - assetScale) < 0.05f ? 1f : assetScale;
}
