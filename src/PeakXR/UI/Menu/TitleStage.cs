using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.UI.Common;
using PeakXR.UI.Keyboard;
using PeakXR.UI.World;
using PeakXR.VR;
using PeakXR.XR;
using UnityEngine;

namespace PeakXR.UI.Menu;

/// <summary>
/// Title scene: stands the player where the title camera looks out over the beach and floats the
/// main menu in front of them. The pose comes from the title scene's <see cref="MainCamera"/> at load,
/// before anything moves it; the research doc's (31.70, 4.63, -405.84), yaw -46.4 is only a sanity check.
/// The panel is world-locked at the eyes measured once the headset tracks, and comes along once the player has stepped
/// away from there (<c>UI.MenuFollow</c>): one big screen
/// (<see cref="ScreenWidth"/> times its distance wide) with the game's own intro, or, with <c>UI.TitleReach</c> set
/// nearer than the screen, <see cref="TitleMenuDepth"/> brings its button groups to hand.
/// </summary>
internal sealed class TitleStage : ICanvasPlacement
{
    private static readonly Vector3 ResearchPosition = new(31.70f, 4.63f, -405.84f);
    private const float MenuTilt = 8f;

    /// <summary>Screen width per metre of distance: 1.1 spans about 58 degrees, a big screen that still fits the view
    /// without turning the head (was 0.85, about 46 degrees, "too small").</summary>
    private const float ScreenWidth = 1.1f;

    private readonly UIMenuSettings cfg;
    private bool active;
    private bool originFixed;
    private Vector3 feet;
    private float yaw;
    private Vector3 originPosition;
    private Quaternion originRotation = Quaternion.identity;
    private VRRig overridden;
    private Vector3 eye;
    private readonly TitleMenuDepth depth = new();

    /// <summary>The screen's heading under <c>UI.MenuFollow</c> LazyFollow: it turns about the eye point once you
    /// look past its edge (it spans about 29 degrees each side), back toward the stage when you look there.</summary>
    private readonly LazyFollow follow = new();

    /// <summary>The eye point under LazyFollow: past a lean (the run's lean limit is 0.35 m) and stopped there, the
    /// screen and its buttons glide to where the player stands now. The beach stays still.</summary>
    private readonly EyeFollow eyeFollow = new() { DeadZone = 0.4f, Dwell = 0.4f };

    public TitleStage(UIMenuSettings cfg)
    {
        this.cfg = cfg;
        VRSession.Stopped += depth.Restore;
        // A restarted session may track from a new origin (device-relative fallback, a restarted runtime): re-stand
        // the player over the stage from the new head pose, as a recenter does.
        VRSession.Started += Unlatch;
        Instance = this;
    }

    /// <summary>The installed stage, for the self-test.</summary>
    public static TitleStage Instance { get; private set; }

    public bool Interactive => true;

    /// <summary>The eye point the title is laid out for: over <see cref="feet"/> at the player's own eye height on
    /// arrival and after a recenter, then where they have stepped to.</summary>
    public Vector3 Eye => eye;

    /// <summary>The spot on the beach the player is stood on (self-test).</summary>
    internal Vector3 Feet => feet;

    public TitleMenuDepth Depth => depth;

    public bool Active => active;

    /// <summary>Call on every scene load; arms the stage only when the title menu is present.</summary>
    public void OnSceneLoaded()
    {
        active = false;
        originFixed = false;
        depth.Restore();
        Release();
        if (
            !cfg.TitleOnBeach.Value
            || Object.FindAnyObjectByType<MainMenu>() == null
            || MainCamera.instance == null
        )
            return;

        var cam = MainCamera.instance.transform;
        var view = cam.position;
        yaw = cam.eulerAngles.y;
        var ground = Physics.Raycast(
            view + Vector3.up * 0.2f,
            Vector3.down,
            out var hit,
            30f,
            ~0,
            QueryTriggerInteraction.Ignore
        )
            ? hit.point.y
            : float.NegativeInfinity;
        var height = view.y - ground;
        feet = height is > 0.5f and < 3f
            ? new Vector3(view.x, ground, view.z)
            : view - Vector3.up * HeightCalibration.DefaultStandingEyeHeight;
        eye = feet + Vector3.up * HeightCalibration.DefaultStandingEyeHeight;
        active = true;
        follow.Snap(yaw);

        var offDoc = Vector3.Distance(view, ResearchPosition);
        Plugin.Log.LogInfo(
            $"[ui.menu] title stage at {feet} yaw {yaw:0.0} (camera {view}, {offDoc:0.0} m from the researched pose)"
        );
    }

    /// <summary>Places the rig origin so the player's head stands over <see cref="feet"/> facing the
    /// title camera's direction. Fixed once the headset is tracked, so walking around still works, until a recenter.
    /// Holds <see cref="VRRig.OriginOverride"/> while the stage is active so the camera feature keeps out.</summary>
    public void ApplyOrigin(VRRig rig)
    {
        if (!active || rig == null || rig.Origin == null)
        {
            Release();
            return;
        }
        if (overridden != rig)
        {
            Release();
            rig.OriginOverride = true;
            rig.Recentered += Unlatch;
            overridden = rig;
        }
        if (!originFixed)
        {
            var head = VRInput.HeadTracked ? VRInput.HeadPosition : Vector3.zero;
            var headYaw = VRInput.HeadTracked
                ? BodySlotLayout.HeadYawDeg(VRInput.HeadRotation.N())
                : 0f;
            originRotation = Quaternion.Euler(0f, yaw - headYaw, 0f);
            originFixed = VRInput.HeadTracked;
            float floor = HeightCalibration.LayoutFloor(
                XRRuntimeInfo.FloorTracking,
                originFixed ? head.y : float.NaN,
                XRBootstrapDriver.KnownWorn
            );
            originPosition = feet - originRotation * new Vector3(head.x, floor, head.z);
            // Latched with the origin: a panel that follows the head's height while crouching is head-locked.
            if (originFixed)
            {
                eye =
                    feet
                    + Vector3.up
                        * HeightCalibration.LayoutEye(
                            head.y - floor,
                            HeightCalibration.DefaultStandingEyeHeight
                        );
                follow.Snap(yaw);
            }
        }
        rig.Origin.SetPositionAndRotation(originPosition, originRotation);
    }

    /// <summary>A recenter re-stands the player over the stage from where the head is now.</summary>
    private void Unlatch() => originFixed = false;

    private void Release()
    {
        if (overridden != null)
        {
            overridden.OriginOverride = false;
            overridden.Recentered -= Unlatch;
        }
        overridden = null;
    }

    public PlacementResult Place(
        Canvas canvas,
        out Vector3 position,
        out Quaternion rotation,
        out float widthMeters
    )
    {
        position = default;
        rotation = Quaternion.identity;
        widthMeters = 0f;
        if (!active)
            return PlacementResult.Default;

        var screenYaw = Follow();
        var distance = cfg.TitleMenuDistance.Value;
        var reach = cfg.TitleReach.Value;
        depth.Tick(canvas, eye, reach, oneScreen: reach >= distance);
        rotation = Quaternion.Euler(0f, screenYaw, 0f);
        var offset = PanelMath.InFront(0f, distance, MenuTilt).ToUnity();
        position = eye + rotation * offset;
        rotation = Quaternion.LookRotation(rotation * offset, Vector3.up);
        widthMeters = distance * ScreenWidth;
        return PlacementResult.Placed;
    }

    /// <summary>The screen's heading: the stage's, or with <c>UI.MenuFollow</c> LazyFollow where it has glided to, its eye
    /// point (<see cref="Eye"/>) with it. The laser resting on the panel keeps the heading, as on every menu, but not the
    /// eye point: this screen fills the view, so a hand held forward would keep it behind for good.</summary>
    private float Follow()
    {
        var rig = VRRig.Instance;
        var head = rig != null ? rig.Head : null;
        var ui = UIWorldFeature.Settings;
        if (head == null || ui == null || ui.MenuFollow.Value != MenuFollowMode.LazyFollow)
        {
            follow.Snap(yaw);
            return yaw;
        }
        float halfSpan = Mathf.Atan(0.5f * ScreenWidth) * Mathf.Rad2Deg;
        follow.Threshold = LazyFollow.ThresholdFor(ui.MenuFollowAngle.Value, halfSpan);
        bool hold = LaserPointer.Pressing || VRKeyboard.IsOpen;
        eye = eyeFollow
            .Update(eye.ToNumerics(), head.position.ToNumerics(), hold, Time.unscaledDeltaTime)
            .ToUnity();
        follow.Update(
            PanelMath.YawOf(head.forward.ToNumerics(), head.up.ToNumerics()),
            0f,
            hold || LaserPointer.Engaged,
            Time.unscaledDeltaTime
        );
        return follow.Yaw;
    }
}
