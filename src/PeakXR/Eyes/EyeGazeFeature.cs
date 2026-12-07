namespace PeakXR.Eyes;

/// <summary>
/// <c>avatar.eyes</c>: a scout's pupils follow its player's tracked eyes (#303). Remote PeakXR VR players' gaze comes
/// over <c>net.pose</c>; the local VR player's own scout reads it from the headset, so the mirror shows what peers see.
/// Its own feature so a game update that renames a <c>PlayerEyeLook</c> member fails only this one: <c>net.pose</c>
/// then keeps working and stops announcing the gaze bit. Flat players see VR peers' eyes too. Patch target
/// <c>PlayerEyeLook.Update</c> (PlayerEyeLook.cs:60) and its fields lookSmoothing :19, eyeRenderers :23,
/// lookAngleMax :27, XMax :40, YMax :43, localCharacter :45, eyePos :47 (<see cref="EyeLookPatch"/>).
/// </summary>
public sealed class EyeGazeFeature : Framework.Feature
{
    public override string Id => "avatar.eyes";

    /// <summary>Flat players apply VR peers' gaze too.</summary>
    public override bool VROnly => false;

    protected internal override void Install() => Patch(typeof(EyeLookPatch));
}
