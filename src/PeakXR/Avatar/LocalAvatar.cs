using PeakXR.Core;
using PeakXR.Rig;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Avatar;

/// <summary>
/// Builds the local VR player's <see cref="AvatarPose"/> from <see cref="VRRig"/> and <see cref="VRInput"/> every
/// frame and feeds the character's <see cref="AvatarPoseDriver"/>. Runs late so the rig has its pose for this
/// frame; the driver applies it on the next physics tick like any other character's pose.
/// While the view is detached from the body (third person, spectate, cutscene) the controllers are near the view,
/// metres from the body, so the head and hands hold their last tracked place on the body instead (for the local IK
/// and for peers alike).
/// </summary>
[DefaultExecutionOrder(1000)]
internal sealed class LocalAvatar : MonoBehaviour
{
    private Character character;
    private AvatarPoseDriver driver;
    private readonly FingerCurlSmoother leftSmoother = new();
    private readonly FingerCurlSmoother rightSmoother = new();
    private readonly ItemHoldInfo hold = new();
    private string lastBodyMode;
    private bool lastActive;

    /// <summary>The W/Character shader's first-person ghost (HideTheBody.cs:31).</summary>
    private static readonly int BodyGhostId = Shader.PropertyToID("_VertexGhost");
    private readonly System.Collections.Generic.List<Material> materials = new();
    private bool loggedReghost;
    private string ghostedName;

    /// <summary>Last fully tracked head and hands in the body frame (physical hip, look yaw), held while the view is
    /// detached.</summary>
    private BodyPoint heldHead;
    private BodyPoint heldLeft;
    private BodyPoint heldRight;

    /// <summary>Debug.Mode only: the neck pivot fitted from the tracked head while the body stands (H1 decides the
    /// neck default from these logs; nothing applies a fit).</summary>
    private readonly NeckFit neckFit = new();
    private float neckWindowEnd = float.NegativeInfinity;
    private float nextNeckSample;

    private const float NeckSampleSeconds = 1f / 30f;
    private const float NeckWindowSeconds = 20f;

    /// <summary>A yaw swing past this within <see cref="GlanceSeconds"/> is a glance; it is logged once its swing
    /// stops growing for <see cref="GlancePeakSeconds"/>.</summary>
    private const float GlanceDegrees = 30f;
    private const float GlanceSeconds = 1f;
    private const float GlancePeakSeconds = 0.2f;

    /// <summary>The last second of neck samples (30 Hz), newest at <see cref="glanceHead"/> - 1.</summary>
    private readonly NeckSample[] glanceRing = new NeckSample[32];
    private int glanceHead;
    private int glanceCount;
    private bool glancing;
    private NeckSample glanceFrom;
    private NeckSample glancePeak;
    private float glanceSwing;

    private struct NeckSample
    {
        public float Time;
        public float Yaw;

        /// <summary>The neck point's level position in tracking space (x, z).</summary>
        public Vector2 Neck;
    }

    private struct BodyPoint
    {
        public bool Valid;
        public Vector3 Position;
        public Quaternion Rotation;

        public BodyPoint(bool valid, Vector3 p, Quaternion r, Vector3 root, Quaternion inv)
        {
            Valid = valid;
            Position = inv * (p - root);
            Rotation = inv * r;
        }

        public bool ToWorld(Vector3 root, Quaternion yaw, out Vector3 p, out Quaternion r)
        {
            p = root + yaw * Position;
            r = yaw * Rotation;
            return Valid;
        }
    }

    /// <summary>Raw finger curls from a controller's analog and touch inputs (no grip presets).</summary>
    public static FingerCurls ControllerCurls(bool left)
    {
        ref var h = ref VRInput.Hand(left);
        // The Touch thumbrest counts: a thumb resting there read as lifted, so every plain grip with the index off the
        // trigger read as a thumb-up point.
        bool thumb =
            h.PrimaryTouch
            || h.SecondaryTouch
            || h.StickTouch
            || h.ThumbrestTouch
            || h.Primary
            || h.Secondary;
        // Without a trigger touch sensor the index counts as resting on the trigger: a pointed grip inferred from
        // "not touched" made every grip a point on a Vive wand.
        return FingerCurlMapper.Map(
            h.Trigger,
            h.TriggerTouch || h.NoTriggerTouch,
            h.Grip,
            thumb,
            h.SkeletalCurls
        );
    }

    /// <summary>Sets <see cref="HeadNeck.Offset"/> (the stance, the belt and the crouch share it) from
    /// <c>Avatar.NeckBack</c> and <c>Avatar.NeckDrop</c> now and on every change.</summary>
    internal static void BindNeck(
        BepInEx.Configuration.ConfigEntry<float> back,
        BepInEx.Configuration.ConfigEntry<float> drop
    )
    {
        void Apply() => HeadNeck.Offset = new System.Numerics.Vector3(0f, -drop.Value, -back.Value);
        Apply();
        back.SettingChanged += (_, _) => Apply();
        drop.SettingChanged += (_, _) => Apply();
    }

    private void Awake()
    {
        character = GetComponent<Character>();
    }

    private void LateUpdate()
    {
        bool active = VRSession.Active && character == Character.localCharacter;
        RefreshBodyVisibility(active);
        var rig = VRRig.Instance;
        if (!active || rig == null || rig.Head == null)
            return;
        // Created on the first VR frame, not in Awake: when XR fails to start this component stays inert and the
        // character keeps vanilla IK and held items (the driver takes over CharacterItems.HoldItem).
        if (driver == null)
            driver = AvatarPoseDriver.For(character);
        FeedNeckFit();

        var pose = new AvatarPose
        {
            ItemInLeftHand = LocalHold.ItemInLeftHand,
            TwoHandHold = LocalHold.TwoHand,
        };
        if (VRInput.HeadTracked)
        {
            pose.HasHead = true;
            // The head as it stands over the body: without the view's follow lag, turn shift, crouch lift, the eyes'
            // swing on the neck (the head bone turns on its own neck) and the look-down step back, which are not the
            // player leaning (peers get the same lean). That leaves the calibrated eyes plus P and L (design 2.8:
            // the pivot's queued and provisional shift and what it applied that the drawn body has not shown,
            // RigDriver.PivotOwed) plus the clamped lean: the head sits on the body the pivot is moving, which the lean's
            // clamp leaves out (RigDriver.UpdateStance), so a snap between steps sends no chord as a bend.
            pose.HeadPosition = rig.Head.position - RigDriver.ViewOffset;
            // The lean aims the animated eyes, which sit apart from the physical eyes the view is calibrated on
            // (run 28: 0.12 m, a 7.5 degree back bend standing on the spot). Send the head's offset from the
            // calibrated eyes applied to the animated ones, so the calibrated spot is upright here and for peers.
            // Both ends on this frame's pose: the animated eye is from the last physics step, so it rides the hip and
            // turns with a snap since. This reaches only the avatar's pose: the view never reads it.
            if (
                RigDriver.LeanEye is { } calibrated
                && driver.UnleanedEye is { } eyeFromHip
                && character.refs.hip != null
            )
                pose.HeadPosition += BodyLean
                    .HeadBias(
                        eyeFromHip.N(),
                        character.refs.hip.Rig.transform.position.N(),
                        calibrated.N(),
                        Mathf.DeltaAngle(
                            driver.UnleanedYaw,
                            RigDriver.BodyHeading(character, driver.UnleanedYaw)
                        ),
                        driver.SwingRate
                    )
                    .U();
            pose.HeadRotation = rig.Head.rotation;
        }

        var item = character.data.currentItem;
        bool holding = hold.Bind(item);
        var grip = holding ? hold.Profile.Grip : GripPreset.Cylinder;
        // Fingers on the item stop at its drawn surface: the presets close on a handle, and on the game's big props
        // (an apple 0.42 m across) they sank into it.
        float radius = holding ? 0.5f * hold.Thickness * HeldItemScale.Factor(item) : 0f;
        float wrap = holding ? HandPose.WrapCurl(radius) : 1f;
        // The smaller drawn fingers stop sooner, on this client only (DrawnHands.Curls); peers get the pose's curls.
        float drawnWrap = holding ? HandScale.Wrap(radius, DrawnHands.Factor) : 1f;
        DrawnHands.WrapLeft = Role(holding, true) == HandRole.Free ? 1f : drawnWrap;
        DrawnHands.WrapRight = Role(holding, false) == HandRole.Free ? 1f : drawnWrap;
        float dt = Time.deltaTime;

        if (VRInput.Left.Tracked && rig.LeftHand != null)
        {
            pose.HasLeftHand = true;
            pose.LeftHandPosition = rig.LeftHand.position;
            pose.LeftHandRotation = rig.LeftHand.rotation;
            var target = HandPose.Fingers(ControllerCurls(true), Role(holding, true), grip, wrap);
            pose.LeftFingers = leftSmoother.Update(target, dt);
        }
        if (VRInput.Right.Tracked && rig.RightHand != null)
        {
            pose.HasRightHand = true;
            pose.RightHandPosition = rig.RightHand.position;
            pose.RightHandRotation = rig.RightHand.rotation;
            var target = HandPose.Fingers(ControllerCurls(false), Role(holding, false), grip, wrap);
            pose.RightFingers = rightSmoother.Update(target, dt);
        }
        // Each controller's aim pose against its grip: a held barrel lies along it, here and on modded peers (#26).
        var leftAim = rig.Aim(true);
        var rightAim = rig.Aim(false);
        if (rig.LeftHand != null && rig.RightHand != null && leftAim != null && rightAim != null)
        {
            pose.HasAim = true;
            pose.LeftAimInGrip =
                Quaternion.Inverse(rig.LeftHand.localRotation) * leftAim.localRotation;
            pose.RightAimInGrip =
                Quaternion.Inverse(rig.RightHand.localRotation) * rightAim.localRotation;
        }

        if (!holding)
            pose.ItemInLeftHand = pose.TwoHandHold = false;
        HoldHandsOnBody(ref pose);
        // On the body the pose is this frame's, built on the interpolated hip (the head bias above, the rig riding
        // ViewRoot); detached it is rebuilt on the physical hip, as the IK pass reads it.
        var hip = character.refs.hip;
        driver.SetPose(
            pose,
            RigDriver.ViewOnBody && hip != null && hip.Rig != null
                ? hip.Rig.transform.position
                : null
        );
    }

    /// <summary>Debug.Mode: feeds <see cref="NeckFit"/> the tracked head at 30 Hz while the body stands with the stick
    /// idle, logs the fit at the end of every 20 s window and each glance's neck travel. Allocation-free between
    /// log lines.</summary>
    private void FeedNeckFit()
    {
        float now = Time.unscaledTime;
        if (!Diagnostics.DebugLog.Verbose)
        {
            // Drop what was gathered so turning Debug.Mode back on starts a fresh window and glance.
            neckWindowEnd = float.NegativeInfinity;
            neckFit.Reset();
            glanceCount = 0;
            glancing = false;
            return;
        }
        if (now >= neckWindowEnd)
        {
            if (neckFit.Count >= NeckFit.MinSamples)
                LogNeckFit();
            neckFit.Reset();
            neckWindowEnd = now + NeckWindowSeconds;
        }
        if (now < nextNeckSample)
            return;
        nextNeckSample = now + NeckSampleSeconds;
        var d = character.data;
        bool standing =
            VRInput.HeadTracked
            && Locomotion.LocomotionInput.StickIdle
            && d.isGrounded
            && d.fullyConscious
            && d.carrier == null
            && RigDriver.Upright(character);
        if (!standing)
        {
            glanceCount = 0;
            glancing = false;
            return;
        }
        var head = VRInput.HeadPosition.N();
        var rot = VRInput.HeadRotation.N();
        neckFit.Add(head, rot);
        var neck = HeadNeck.Point(head, rot, HeadNeck.Offset, 1f);
        var f = VRInput.HeadRotation * Vector3.forward;
        Glance(
            new NeckSample
            {
                Time = now,
                Yaw = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg,
                Neck = new Vector2(neck.X, neck.Z),
            }
        );
    }

    private void LogNeckFit()
    {
        bool valid = neckFit.TrySolve(out var offset, out _, out float residual);
        Plugin.Log.LogInfo(
            System.FormattableString.Invariant(
                $"[avatar.local] neck fit: back {-offset.Z:0.000} down {-offset.Y:0.000} residual {residual:0.0000} yaw {neckFit.YawSpan:0} pitch {neckFit.PitchSpan:0} n {neckFit.Count} {(valid ? "valid" : "not valid")}"
            )
        );
    }

    /// <summary>Finds a yaw swing past <see cref="GlanceDegrees"/> within the last second, follows it to its peak,
    /// and logs the swing and the neck point's level travel from its start to the peak.</summary>
    private void Glance(NeckSample s)
    {
        if (glancing)
        {
            float swing = Mathf.Abs(Mathf.DeltaAngle(glanceFrom.Yaw, s.Yaw));
            if (swing > glanceSwing)
            {
                glanceSwing = swing;
                glancePeak = s;
            }
            else if (s.Time - glancePeak.Time >= GlancePeakSeconds)
            {
                Plugin.Log.LogInfo(
                    System.FormattableString.Invariant(
                        $"[avatar.local] neck glance: yaw {glanceSwing:0} travel {Vector2.Distance(glanceFrom.Neck, glancePeak.Neck):0.000}"
                    )
                );
                glancing = false;
                glanceCount = 0;
            }
        }
        else
        {
            // The oldest sample in the last second that the head has swung past the glance threshold from.
            for (int i = glanceCount - 1; i >= 0; i--)
            {
                ref var past = ref glanceRing[
                    (glanceHead - 1 - i + glanceRing.Length) % glanceRing.Length
                ];
                float swing = Mathf.Abs(Mathf.DeltaAngle(past.Yaw, s.Yaw));
                if (s.Time - past.Time > GlanceSeconds || swing <= GlanceDegrees)
                    continue;
                glancing = true;
                glanceFrom = past;
                glancePeak = s;
                glanceSwing = swing;
                break;
            }
        }
        glanceRing[glanceHead] = s;
        glanceHead = (glanceHead + 1) % glanceRing.Length;
        glanceCount = Mathf.Min(glanceCount + 1, glanceRing.Length);
    }

    /// <summary>On the body: remember the head and hands in the body frame while the arms are fully tracked.
    /// Detached: put them back on the body where it is now.</summary>
    private void HoldHandsOnBody(ref AvatarPose pose)
    {
        var hip = character.refs.hip;
        if (hip == null || hip.Rig == null)
            return;
        var root = hip.Rig.position;
        var yaw = Quaternion.Euler(0f, character.data.lookValues.x, 0f);
        if (RigDriver.ViewOnBody)
        {
            if (driver.ArmWeight < 1f)
                return;
            var inv = Quaternion.Inverse(yaw);
            heldHead = new(pose.HasHead, pose.HeadPosition, pose.HeadRotation, root, inv);
            heldLeft = new(
                pose.HasLeftHand,
                pose.LeftHandPosition,
                pose.LeftHandRotation,
                root,
                inv
            );
            heldRight = new(
                pose.HasRightHand,
                pose.RightHandPosition,
                pose.RightHandRotation,
                root,
                inv
            );
            return;
        }
        pose.HasHead = heldHead.ToWorld(root, yaw, out pose.HeadPosition, out pose.HeadRotation);
        pose.HasLeftHand = heldLeft.ToWorld(
            root,
            yaw,
            out pose.LeftHandPosition,
            out pose.LeftHandRotation
        );
        pose.HasRightHand = heldRight.ToWorld(
            root,
            yaw,
            out pose.RightHandPosition,
            out pose.RightHandRotation
        );
    }

    private static HandRole Role(bool holding, bool left)
    {
        if (!holding)
            return HandRole.Free;
        if (LocalHold.ItemInLeftHand == left)
            return HandRole.Holding;
        return LocalHold.TwoHand ? HandRole.Support : HandRole.Free;
    }

    /// <summary>Re-run the game's body hiding when VR starts or the setting changes, so the
    /// <c>HideTheBody.Toggle</c> postfix applies the current mode. Also when the hidden body carries the game's
    /// first-person ghost again outside Vanilla mode: that ghost leaves only hands and feet (<see cref="BodyGhost"/>).</summary>
    private void RefreshBodyVisibility(bool active)
    {
        var mode = AvatarConfig.Instance.OwnBody;
        var hide = character.refs.hideTheBody;
        bool reghosted = active && hide != null && OutfitGhosted(hide, mode);
        if (active == lastActive && ReferenceEquals(mode, lastBodyMode) && !reghosted)
            return;
        if (reghosted && !loggedReghost)
        {
            loggedReghost = true;
            Plugin.Log.LogWarning(
                $"[avatar.local] own body ghosted again in mode {mode} ({ghostedName}); body hiding re-applied"
            );
        }
        lastActive = active;
        lastBodyMode = mode;
        if (hide != null)
            hide.Refresh();
    }

    /// <summary>Whether the hidden local body or its costumes still ghost (<c>_VertexGhost</c> above 0, set by
    /// HideTheBody.SetShowing, HideTheBody.cs:104-112) in a mode that shows them. Allocation-free.</summary>
    private bool OutfitGhosted(HideTheBody hide, string mode)
    {
        if (
            string.Equals(mode, AvatarConfig.ShowVanilla, System.StringComparison.Ordinal)
            || AvatarPatches.BodyShowing(hide)
        )
            return false;
        if (Ghosted(hide.body))
            return true;
        for (int i = 0; i < hide.costumes.Length; i++)
            if (Ghosted(hide.costumes[i]))
                return true;
        return false;
    }

    private bool Ghosted(Renderer r)
    {
        if (r == null)
            return false;
        r.GetSharedMaterials(materials);
        for (int i = 0; i < materials.Count; i++)
        {
            var m = materials[i];
            if (m != null && m.HasProperty(BodyGhostId) && m.GetFloat(BodyGhostId) > 0f)
            {
                if (!loggedReghost)
                    ghostedName = r.name + "/" + m.name;
                return true;
            }
        }
        return false;
    }
}
