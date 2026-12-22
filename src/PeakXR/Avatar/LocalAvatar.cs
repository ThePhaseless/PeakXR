using PeakXR.Core;
using PeakXR.Rig;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Avatar;

/// <summary>
/// Builds the local VR player's <see cref="AvatarPose"/> from <see cref="VRRig"/> and <see cref="VRInput"/> every
/// frame and feeds the character's <see cref="AvatarPoseDriver"/>. It builds in <see cref="RigDriver.ViewPlaced"/>,
/// so it reads this frame's rig and stance whatever Unity does with <c>DefaultExecutionOrder</c> on runtime-loaded
/// types (#169 F13); the driver applies the pose on the next physics ticks like any other character's pose.
/// Those ticks run after the next frame's controller sample, so after each sample the pose's hands move to it
/// (<see cref="RefreshHands"/>), still framed by the build's origin, hip, look and warp lead: the arm IK, the held
/// item, the two-hand grip and the net pose follow the newest sample, a frame sooner (#308).
/// While the view is detached from the body (third person, spectate, cutscene) the controllers are near the view,
/// metres from the body, so the head and hands hold their last tracked place on the body instead (for the local IK
/// and for peers alike).
/// </summary>
internal sealed class LocalAvatar : MonoBehaviour
{
    private static readonly System.Action BuildAction = BuildLocal;
    private static readonly System.Action RefreshAction = RefreshHands;
    private static bool hooked;
    private static bool hookedSample;
    private static Character builtFor;
    private static int loggedBuildErrors;
    private static LocalAvatar builder;

    private Character character;
    private AvatarPoseDriver driver;
    private readonly FingerCurlSmoother leftSmoother = new();
    private readonly FingerCurlSmoother rightSmoother = new();
    private readonly ItemHoldInfo hold = new();
    private string lastBodyMode;
    private bool lastActive;

    /// <summary>The warp lead the last build took out of the rig's hands (<see cref="BuildPose"/>), taken out of the
    /// refreshed hands too.</summary>
    private Vector3 builtLead;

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

    /// <summary>Debug.Mode only: the neck pivot fitted from the tracked head while the body stands (a measured neck fit
    /// decides the neck default from these logs, #169; nothing applies a fit).</summary>
    private readonly NeckFit neckFit = new();
    private float neckWindowEnd = float.NegativeInfinity;
    private float nextNeckSample;

    /// <summary>The re-ghost check walks every body and costume material: 4 Hz is enough to catch the game's
    /// HideTheBody.SetShowing.</summary>
    private const float GhostPollSeconds = 0.25f;
    private float nextGhostPoll;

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

    /// <summary>Subscribes the pose build to <see cref="RigDriver.ViewPlaced"/> once and for good, so every later
    /// reader of the event (the self-test's stance sampler) runs after it and sees this frame's pose.</summary>
    internal static void HookViewPlaced()
    {
        if (hooked)
            return;
        hooked = true;
        RigDriver.ViewPlaced += BuildAction;
    }

    /// <summary>Subscribes <see cref="RefreshHands"/> to the sampler once. Not in <see cref="HookViewPlaced"/>, which
    /// the self-test's stance sampler also calls.</summary>
    private static void HookSample()
    {
        if (hookedSample)
            return;
        hookedSample = true;
        XRInput.XRInputSampler.HookAfterSample<AvatarFeature>(RefreshAction);
    }

    /// <summary>The local character's active builder, or null; the lookup is cached per character, and retried
    /// while it finds none (Character.Start adds the builder after the character is already the local one).</summary>
    private static LocalAvatar LocalBuilder()
    {
        var c = Character.localCharacter;
        if (c != builtFor || builder == null)
        {
            builtFor = c;
            builder = c != null ? c.GetComponent<LocalAvatar>() : null;
        }
        return builder != null && builder.isActiveAndEnabled ? builder : null;
    }

    /// <summary>Builds the pose of the local character's builder.</summary>
    private static void BuildLocal()
    {
        var b = LocalBuilder();
        if (b == null)
            return;
        try
        {
            b.BuildPose();
        }
        catch (System.Exception e)
        {
            // It runs inside RigDriver.LateUpdate: never let a build fault skip later ViewPlaced readers; log a few.
            if (loggedBuildErrors++ < 5)
                Plugin.Log.LogError($"[avatar.pose] {e}");
        }
    }

    private void Awake()
    {
        character = GetComponent<Character>();
        HookViewPlaced();
        HookSample();
    }

    /// <summary>After each controller sample (EarlyUpdate, before the frame's physics ticks): the built pose's hands
    /// move to the newest sample through the rig origin the pose was built in, net of the build's warp lead. Only on
    /// the body: detached, the pose holds the hands on the body (<see cref="HoldHandsOnBody"/>).</summary>
    private static void RefreshHands()
    {
        if (!VRSession.Active || !RigDriver.ViewOnBody)
            return;
        var b = LocalBuilder();
        if (b != null)
            b.MoveHandsToSample();
    }

    private void MoveHandsToSample()
    {
        if (driver == null || !driver.HasFreshPose || character != Character.localCharacter)
            return;
        if (RigDriver.TrackedHand(true, out var p, out var r))
            driver.MoveHand(true, p - builtLead, r);
        if (RigDriver.TrackedHand(false, out p, out r))
            driver.MoveHand(false, p - builtLead, r);
    }

    private void LateUpdate() =>
        RefreshBodyVisibility(VRSession.Active && character == Character.localCharacter);

    private void BuildPose()
    {
        var rig = VRRig.Instance;
        if (
            !VRSession.Active
            || character != Character.localCharacter
            || rig == null
            || rig.Head == null
        )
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
            GripChoice = LocalHold.GripChoice,
            PackHand = LocalHold.PackHand,
        };
        // While the body warps, the view rides the warp's target (Character.VirtualCenter, Character.cs:258-270, from
        // warping at :1918) until the game has moved the body (RigDriver.ViewCentre, #472; ViewRoot adds the same term),
        // so the rig's head and hands stand metres from the hip the pose is built on. Taken back out, the IK maps them
        // onto the body as the player holds them; left in, every physics step on this pose (five in a 100 ms frame, with
        // the ragdoll's colliders off from :1933) pulled the arms to the target and could leave one folded behind the
        // back (#297).
        var lead = RigDriver.ViewCentre(character) - character.Center;
        builtLead = lead;
        if (VRInput.HeadTracked)
        {
            pose.HasHead = true;
            // The head as it stands over the body: the step's unbent eye (BodyLean.StepEye, the animated eye
            // the lean bends from, on this frame's hip and turned with the heading since that step) plus what the lean
            // bends for (RigDriver.LeanOffset), at the head's height over the body's eyes (RigDriver.LeanRise). P stays
            // out: LeanOffset is already net of it, and adding RigDriver.PivotOwed bent the lean toward pieces not yet
            // landed (vr.315 level snap 90 with no debt: 17.4 degrees, and the
            // ragdoll crept after the last piece, I15 0.030 / 0.042 m at 90 / 180). The view's follow lag, the crouch
            // lift, the eyes' swing on the neck, the look-down step back and a walk's leftover are not the player
            // leaning, and peers get the same lean. This reaches only the avatar's pose: the view never reads it, and the
            // player's own bend takes the owed lean itself (AvatarPoseDriver.ApplyLean, #380).
            pose.HeadPosition =
                driver.UnleanedEye is { } eyeFromHip && character.refs.hip != null
                    ? BodyLean
                        .StepEye(
                            eyeFromHip.N(),
                            character.refs.hip.Rig.transform.position.N(),
                            Mathf.DeltaAngle(
                                driver.UnleanedYaw,
                                RigDriver.BodyHeading(character, driver.UnleanedYaw)
                            )
                        )
                        .U()
                        + RigDriver.LeanOffset
                        + Vector3.up * RigDriver.LeanRise
                    // No step has read the eyes yet (the lean is off until it does): the head where it is.
                    : rig.Head.position - lead;
            pose.HeadRotation = rig.Head.rotation;
            var ahead = Quaternion.Euler(0f, RigDriver.BodyHeading(character, 0f), 0f);
            driver.EyeOffHead = RigDriver.ViewOnBody
                ? BodyStance
                    .NeckDebt(
                        (rig.Head.position - lead).N(),
                        pose.HeadRotation.N(),
                        pose.HeadPosition.N(),
                        (ahead * Vector3.forward).N(),
                        HeadNeck.Offset,
                        rig.Scale
                    )
                    .U()
                : null;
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
            pose.LeftHandPosition = rig.LeftHand.position - lead;
            pose.LeftHandRotation = rig.LeftHand.rotation;
            var target = HandPose.Fingers(ControllerCurls(true), Role(holding, true), grip, wrap);
            pose.LeftFingers = leftSmoother.Update(target, dt);
        }
        if (VRInput.Right.Tracked && rig.RightHand != null)
        {
            pose.HasRightHand = true;
            pose.RightHandPosition = rig.RightHand.position - lead;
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
        {
            pose.ItemInLeftHand = pose.TwoHandHold = false;
            pose.GripChoice = 0;
        }
        HoldHandsOnBody(ref pose);
        // On the body the pose is this frame's, built on the interpolated hip (the step's eye above, the rig riding
        // ViewRoot); detached it is rebuilt on the physical hip, as the IK pass reads it. The look and heading it was
        // built on frame it on the wire, so a snap before NetPoseSync sends it turns nothing on peers.
        var hip = character.refs.hip;
        float look = character.data.lookValues.x;
        driver.SetPose(
            pose,
            RigDriver.ViewOnBody && hip != null && hip.Rig != null
                ? hip.Rig.transform.position
                : null,
            look,
            RigDriver.BodyHeading(character, look)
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
        Glance(
            new NeckSample
            {
                Time = now,
                Yaw = BodySlotLayout.HeadYawDeg(rot),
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
        bool reghosted = false;
        if (active && hide != null && Time.unscaledTime >= nextGhostPoll)
        {
            nextGhostPoll = Time.unscaledTime + GhostPollSeconds;
            reghosted = OutfitGhosted(hide, mode);
        }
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
