using BepInEx.Configuration;
using PeakXR.Framework;
using Photon.Pun;
using UnityEngine;

namespace PeakXR.Net;

/// <summary>
/// Multiplayer pose sync between PeakXR clients. Peers find each other through the <c>PeakXR</c>
/// Photon player property; VR players stream head, hands and fingers to them, and every modded client (VR or flat)
/// drives remote characters through <see cref="Avatar.AvatarPoseDriver"/>. Peers with the ride bit get the pose as a
/// trailing item of the VR player's own character serialization (zero extra Photon messages); older builds get
/// <c>RaiseEvent</c> 151. Vanilla clients ignore the property and are never targeted by the event; while a ride peer
/// is in the room they receive the trailing item too, and PUN never hands it to game code. What vanilla does see
/// (head direction via <c>lookValues</c>) is owned by <c>player.look</c>.
/// Two read-only PUN postfixes carry the ride (<see cref="PoseRide"/>); when they cannot be applied the feature stays
/// Active with the reason "pose ride off" and every peer gets event 151. The rest goes through public Photon callbacks
/// and public game members
/// (Character.AllCharacters Character.cs:133, Character.localCharacter :123, data.lookValues
/// CharacterData.cs:78, refs.hip Character.cs:44 + Bodypart.Rig Bodypart.cs:72, and the ragdoll
/// state fields passedOut/fullyPassedOut :18-20, fallSeconds :230, isCarried :265, dead :335).
/// Two patches draw a peer's pack in its hand while the game shows it worn (<see cref="PackPeerView"/>).
/// With <see cref="SendEyeGaze"/> the pose also carries the eye gaze to peers that apply it (<c>avatar.eyes</c>, #303).
/// </summary>
public sealed class NetPoseFeature : Feature
{
    public override string Id => "net.pose";

    /// <summary>Flat players still receive and show VR peers' poses.</summary>
    public override bool VROnly => false;

    internal static ConfigEntry<bool> SendPose;
    internal static ConfigEntry<bool> SendEyeGaze;
    internal static ConfigEntry<bool> ShowRemotePoses;
    internal static ConfigEntry<int> SendRate;
    internal static ConfigEntry<int> InterpolationDelayMs;

    protected internal override void Install()
    {
        SendPose = Plugin.Settings.Bind(
            "Multiplayer",
            "SendPose",
            true,
            new ConfigDescription(
                "Send your tracked head, hands and fingers to other PeakXR players while in VR. Vanilla players' games ignore it."
            )
        );
        // On by default, a setting to turn it off: the owner's decision on #303.
        SendEyeGaze = Plugin.Settings.Bind(
            "Multiplayer",
            "SendEyeGaze",
            true,
            new ConfigDescription(
                "Send where your eyes look to other PeakXR players in your lobby while in VR on an eye-tracked headset, so your scout's eyes follow your gaze. Only a coarse eye direction relative to your head is sent. Off: your scout uses the game's own eye look for everyone, you included."
            )
        );
        ShowRemotePoses = Plugin.Settings.Bind(
            "Multiplayer",
            "ShowRemotePoses",
            true,
            new ConfigDescription(
                "Show the tracked heads, hands and fingers of other PeakXR VR players."
            )
        );
        SendRate = Plugin.Settings.Bind(
            "Multiplayer",
            "PoseSendRate",
            25,
            new ConfigDescription(
                "Most pose packets per second sent to players on older PeakXR builds. Newer builds get the pose inside the game's own character update (30-40 a second) at no extra Photon messages.",
                new AcceptableValueRange<int>(20, 30)
            )
        );
        InterpolationDelayMs = Plugin.Settings.Bind(
            "Multiplayer",
            "PoseInterpolationDelayMs",
            100,
            new ConfigDescription(
                "How far behind real time remote hands are shown, in milliseconds. Higher is smoother on bad connections.",
                new AcceptableValueRange<int>(50, 250)
            )
        );

        var host = new GameObject("PeakXR.NetPose") { hideFlags = HideFlags.HideAndDontSave };
        Object.DontDestroyOnLoad(host);
        host.AddComponent<NetPoseSync>();
        Patch(typeof(PackPeerView.Show));
        Patch(typeof(PackPeerView.KeepHidden));
        // Fail-soft: without the ride this client neither advertises the ride bit nor rides, and peers send it event 151.
        try
        {
            PoseRide.CurrentItem = GameMember.Field<PhotonStream, int>("currentItem");
            Patch(typeof(PoseRide.Write));
            Patch(typeof(PoseRide.Read));
            PoseRide.Ready = true;
        }
        catch (System.Exception e)
        {
            FailureReason =
                "pose ride off, event 151 to every peer: " + e.GetBaseException().Message;
            Plugin.Log.LogWarning("[net.pose] " + FailureReason);
        }
    }
}
