using PeakXR.XRInput;
using UnityEngine;
using UnityEngine.XR;

namespace PeakXR.Rig;

/// <summary>
/// The rig's late HMD read (again in <c>Application.onBeforeRender</c> for the lowest latency), on top of the pose
/// <see cref="VR.VRInput"/> sampled at the frame's start. It reads the sampler's own head device
/// (<see cref="XRInputSampler.HeadDevice"/>), so both agree on which device is the head.
/// </summary>
internal sealed class TrackedDevices
{
    /// <summary>HMD centre-eye pose in tracking space.</summary>
#pragma warning disable CA1822 // Stateless since it reads the sampler's device; RigDriver still holds an instance.
    public bool TryGetHead(out Vector3 position, out Quaternion rotation)
    {
        var head = XRInputSampler.HeadDevice;
        rotation = Quaternion.identity;
        if (!head.isValid)
        {
            position = default;
            return false;
        }
        return (
                head.TryGetFeatureValue(CommonUsages.centerEyePosition, out position)
                || head.TryGetFeatureValue(CommonUsages.devicePosition, out position)
            )
            && (
                head.TryGetFeatureValue(CommonUsages.centerEyeRotation, out rotation)
                || head.TryGetFeatureValue(CommonUsages.deviceRotation, out rotation)
            );
    }
#pragma warning restore CA1822
}
