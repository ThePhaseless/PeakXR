using System.Collections.Generic;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.UI.Affordances;
using PeakXR.UI.Common;
using PeakXR.VR;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using Zorro.Core;
using Zorro.Settings;

namespace PeakXR.UI.Spatial;

/// <summary>
/// U1: the interact prompt at the thing it is about. <c>GUIManager.RefreshInteractablePrompt</c> (A/GUIManager.cs:1071)
/// fills <c>interactName</c> and <c>interactPromptPrimary/Secondary/Hold</c> (A/GUIManager.cs:84-92) for
/// <c>Interaction.currentHovered</c> (A/Interaction.cs:15); those groups move into a box posed just above the
/// silhouette of <c>IInteractible.Center()</c> (A/IInteractible.cs:13) as you see it, at the depth of its front
/// (<see cref="SpatialMath.TargetLabel"/>), so the text never crosses the object or a hand reaching into it; level,
/// facing you, at a constant angular size, its small action prompts scaled up and their monitor backings hidden. Prompts
/// that have no target sit above the acting hand instead: the piton prompt while climbing (SETPITON,
/// A/GUIManager.cs:1106-1110), the lunge prompt (<c>interactPromptLunge</c>, :94, set at :397) and the web
/// struggle prompt (<c>strugglePrompt</c>, :100, shown from A/CharacterAfflictions.cs:803). The hold ring of a held
/// interaction (ui.hand) goes just below the label through <see cref="TryRing"/>.
/// D10 (cue audit): in VR the game's own prompt text shows, as on a flat screen; a hand prompt that appears gives its
/// hand a contact tick (lunge and struggle also a notice). The item or object name shows only with
/// <c>UI.TargetNames</c> (or an item in colour-blind mode, <c>UI.ColorBlindNames</c>); without it a plain pickup shows
/// no PICKUP text either, only the game's glow on what the hand would grab (<see cref="GripGlow"/>). A target that
/// takes a held interaction gets a hold ring beside its prompt (<see cref="PromptGlyph"/>).
/// P2-6: the label draws over smoke and particles, but when rock (<c>HelperFunctions.terrainMapMask</c>,
/// A/HelperFunctions.cs:27) stands between the eye and it, short of the target's own surface
/// (<see cref="PromptOcclusion"/>), it and its hold ring ease to 30% alpha, checked a few times a second.
/// </summary>
internal sealed class TargetPrompt
{
    private const float Spacing = 6f;
    private const float RingDegrees = 3.5f;
    private const int Parts = 6;

    /// <summary>Nearest the no-target prompt above a hand sits to the eye, metres (the refusal labels' floor).</summary>
    private const float MinHandDistance = 0.45f;

    /// <summary>Smallest text, in HUD pixels: <see cref="ReadableText.PromptDegrees"/> (the target name's ~2 degrees)
    /// at the floor <see cref="SpatialRuntime.MinDegreesPerPixel"/>. The game's action prompts are sized for a monitor
    /// and its lowercase font read as specks at the 1.3 degree floor.</summary>
    private static readonly float MinFontPixels = ReadableText.Pixels(
        ReadableText.PromptDegrees,
        SpatialRuntime.MinDegreesPerPixel
    );

    /// <summary>Frames to keep measuring after a target change: the game writes the new name a frame later.</summary>
    private const int RestackFrames = 3;

    /// <summary>Angular size of the hold ring: a touch above the text line it sits beside.</summary>
    private const float GlyphDegrees = 1.8f;

    /// <summary>Points of the hold ring's fill (<see cref="PromptGlyph.HoldFill"/>).</summary>
    private const int HoldPoints = 17;

    private static readonly Color GlyphColor = new(1f, 1f, 1f, 0.9f);
    private static readonly Color GlyphRim = new(0.06f, 0.05f, 0.05f, 0.6f);

    private static readonly List<Renderer> renderers = new();
    private static readonly List<TMP_Text> texts = new();
    private static TargetPrompt current;

    private readonly SpatialBox box = new("PeakXR_TargetPrompt");
    private readonly GameObject[] parts = new GameObject[Parts];
    private readonly bool[] shown = new bool[Parts];
    private IInteractible target;
    private Item heldItem;
    private float radius = 0.1f,
        heldRadius,
        height;
    private bool anyShown,
        warned;
    private int resolvedFrame = -1,
        restack;
    private float dim = 1f,
        glyphTint = 1f,
        nextOcclusionCheck;
    private bool occluded;

    /// <summary>The hold ring: a thin track on its dark rim, and a bold fill over it.</summary>
    private sealed class HoldView
    {
        public Transform Root;
        public LineRenderer Fill,
            Track,
            Rim;
    }

    /// <summary>The primary prompt (PICKUP), hidden in VR for a plain pickup whose name is hidden.</summary>
    private readonly List<CanvasRenderer> primaryTexts = new();

    /// <summary>The target's name (<c>interactName</c>), hidden in VR unless <c>UI.TargetNames</c>.</summary>
    private readonly List<CanvasRenderer> nameTexts = new();
    private readonly GripGlow glow = new();

    /// <summary>Box-local right end of the primary prompt's text, where the hold ring goes.</summary>
    private Vector2 primaryEnd;
    private HoldView hold;
    private bool holdOn;
    private readonly System.Numerics.Vector2[] holdPoints = new System.Numerics.Vector2[HoldPoints];
    private float holdProgress,
        holdDrawn = -1f;
    private GameObject glyphRoot;
    private bool nameHidden,
        lungeShown,
        pitonShown,
        struggleShown;

    /// <summary>For the self-test: the target's name is hidden now (VR, <c>UI.TargetNames</c> off).</summary>
    public static bool NameHidden => current != null && current.nameHidden;

    /// <summary>For the self-test: the label's alpha now (<see cref="PromptOcclusion.DimAlpha"/> behind rock).</summary>
    public static float Dim => current != null ? current.dim : 1f;

    /// <summary>For the self-test: the last occlusion check's terrain hit (-1: none), eye-to-prompt distance and
    /// target radius, so a failed vr.242 says which side of <see cref="PromptOcclusion.Blocked"/> it fell on.</summary>
    public static float LastHit { get; private set; } = -1f;

    public static float LastDistance { get; private set; }

    public static float LastRadius { get; private set; }

    /// <summary>For the self-test: a glyph for <paramref name="verb"/> is drawn now; only <see cref="PromptVerb.Hold"/>
    /// ever is.</summary>
    public static bool Drawn(PromptVerb verb) => DrawnRoot(verb) != null;

    /// <summary>For the self-test: the posed root of the glyph drawn now for <paramref name="verb"/> (its strokes
    /// are its children, in units of its scale, facing the eye along its forward), or null.</summary>
    public static Transform DrawnRoot(PromptVerb verb)
    {
        var prompt = current;
        if (prompt == null || verb != PromptVerb.Hold || prompt.glyphRoot == null)
            return null;
        var v = prompt.hold;
        return v.Track.enabled || v.Rim.enabled ? v.Root : null;
    }

    /// <summary>For the self-test: how full the drawn hold ring is (0..1), or -1 when none is drawn.</summary>
    public static float HoldFillShown =>
        current != null && Drawn(PromptVerb.Hold) ? current.holdDrawn : -1f;

    /// <summary>
    /// Where ui.hand puts the progress ring of a held interaction: under the target's label. Computed on demand from
    /// this frame's hover, so the ring never trails a frame behind a target change.
    /// </summary>
    public static bool TryRing(VRRig rig, out Vector3 position, out float width)
    {
        position = default;
        width = 0f;
        if (!LabelFrame(rig, out var p, out var up, out var half))
            return false;
        width = SpatialMath.SpanMeters(Vector3.Distance(p, rig.Head.position), RingDegrees);
        // Down along the label's own face, which faces the eye: world down shrinks to nothing when you look down on
        // a target, and the ring then sat on the text (OPEN over a suitcase at your feet).
        position = p - up * (half + width * 0.7f);
        return true;
    }

    /// <summary>This frame's label centre, its up axis (square to the eye's line) and half its height in metres:
    /// <see cref="TryRing"/> hangs the ring under it, and the self-test checks the ring clears it.</summary>
    public static bool LabelFrame(
        VRRig rig,
        out Vector3 center,
        out Vector3 up,
        out float halfHeight
    )
    {
        center = up = default;
        halfHeight = 0f;
        var prompt = current;
        if (prompt == null || !prompt.box.Holding || rig == null || rig.Head == null)
            return false;
        prompt.Resolve();
        if (prompt.target == null || !prompt.TargetPose(rig, out center, out var mpp, out _))
            return false;
        up = SpatialRuntime.FaceEye(center, rig.Head.position, rig.Head.up) * Vector3.up;
        halfHeight = prompt.height * 0.5f * mpp;
        return true;
    }

    public void Release()
    {
        SetTextAlpha(1f);
        dim = 1f;
        occluded = false;
        box.SetAlpha(1f);
        SetAlpha(nameTexts, 1f);
        glow.Release();
        primaryTexts.Clear();
        nameTexts.Clear();
        ClearGlyphs();
        box.Restore();
        target = null;
        if (current == this)
            current = null;
    }

    public void Forget()
    {
        glow.Release();
        primaryTexts.Clear();
        nameTexts.Clear();
        ClearGlyphs();
        box.Forget();
        target = null;
        if (current == this)
            current = null;
    }

    public void Tick(GUIManager gui, RectTransform hudRoot, VRRig rig)
    {
        if (!box.Holding)
        {
            Grab(gui, hudRoot);
            if (!box.Holding)
                return;
        }
        current = this;
        Resolve();

        bool changed = false;
        anyShown = false;
        for (int i = 0; i < Parts; i++)
        {
            bool on = parts[i] != null && parts[i].activeSelf;
            anyShown |= on;
            if (on != shown[i])
            {
                shown[i] = on;
                changed = true;
            }
        }
        if (changed || restack > 0)
        {
            height = box.Stack(Spacing);
            restack = changed ? RestackFrames : restack - 1;
            if (parts[1] != null && parts[1].transform is RectTransform rect)
            {
                var b = box.ContentBounds(rect);
                primaryEnd = new Vector2(b.xMax, b.center.y);
            }
        }

        box.SetVisible(target != null || anyShown);
        var cfg = SpatialFeature.Settings;
        nameHidden =
            VRSession.Active
            && !TargetNameRule.Show(
                cfg.TargetNames.Value,
                cfg.ColorBlindNames.Value,
                GameColorBlind(),
                target is Item
            );
        SetAlpha(nameTexts, nameHidden ? 0f : 1f);
        // Names off: a plain pickup is shown by its glow alone (GripGlow), not its PICKUP text. A ground pack is one
        // too with the VR backpack wheel on (Inventory.InventoryPatches.GroundPackPickup); else its OPEN text stays.
        SetTextAlpha(
            nameHidden && target is Item && (target is not Backpack || Inventory.PackHold.PanelOn)
                ? 0f
                : 1f
        );
        glow.Tick();
        PickCues(rig);
        Pose(rig);
        Occlusion(rig);
    }

    /// <summary>P2-6: one terrain ray from the eye to the label every <see cref="PromptOcclusion.CheckSeconds"/>
    /// (a new target at once); the label and its hold ring ease toward the result. Allocation-free.</summary>
    private void Occlusion(VRRig rig)
    {
        if (!VRSession.Active || target == null || box.Rect == null)
            occluded = false;
        else if (Time.unscaledTime >= nextOcclusionCheck)
        {
            nextOcclusionCheck = Time.unscaledTime + PromptOcclusion.CheckSeconds;
            var eye = rig.Head.position;
            var to = box.Rect.position - eye;
            float d = to.magnitude;
            float hit = -1f;
            if (
                d > 1e-3f
                && Physics.Raycast(
                    eye,
                    to / d,
                    out var h,
                    d,
                    HelperFunctions.terrainMapMask,
                    QueryTriggerInteraction.Ignore
                )
                && !(target is Component comp && h.collider.transform.IsChildOf(comp.transform))
            )
                hit = h.distance;
            occluded = PromptOcclusion.Blocked(hit, d, radius);
            LastHit = hit;
            LastDistance = d;
            LastRadius = radius;
        }
        dim = PromptOcclusion.Ease(dim, occluded, Time.unscaledDeltaTime);
        box.SetAlpha(dim);
    }

    public void Pose(VRRig rig)
    {
        PoseBox(rig);
        PoseHold(rig);
    }

    private void PoseBox(VRRig rig)
    {
        if (!box.Holding)
            return;
        var eye = rig.Head.position;
        if (target != null && TargetPose(rig, out var p, out var mpp, out _))
        {
            box.Pose(p, SpatialRuntime.FaceEye(p, eye, rig.Head.up), mpp);
            return;
        }
        if (!anyShown)
            return;
        // No target: above the hand that acts (the piton's setting hand, else the pointing hand, else the dominant one).
        var hand = rig.Hand(ActingLeft(pitonShown));
        if (hand == null)
            return;
        var at = hand.position + Vector3.up * 0.14f;
        at += (eye - at).normalized * 0.04f;
        // Never nearer than a comfortable focus, like the refusal labels: a hand raised to the face would cross the eyes.
        var fromEye = at - eye;
        if (fromEye.magnitude < MinHandDistance)
            at = eye + fromEye.normalized * MinHandDistance;
        box.Pose(
            at,
            SpatialRuntime.FaceEye(at, eye, rig.Head.up),
            SpatialMath.MetersPerPixel(Vector3.Distance(at, eye), SpatialRuntime.DegreesPerPixel)
        );
    }

    private static ColorblindSetting colorblind;

    /// <summary>The game's colour-blind setting, read live: <c>GUIManager.colorblindness</c> is only copied from it at
    /// the HUD's Start (A/GUIManager.cs:352-354), so a change in the settings menu would wait for the next scene.</summary>
    private static bool GameColorBlind()
    {
        if (colorblind == null)
        {
            var game = GameHandler.Instance;
            if (game == null || game.SettingsHandler == null)
                return false;
            colorblind = game.SettingsHandler.GetSetting<ColorblindSetting>();
        }
        return colorblind != null && colorblind.Value == OffOnMode.ON;
    }

    /// <summary>Follows this frame's hovered target; a new one gets measured.</summary>
    private void Resolve()
    {
        if (resolvedFrame == Time.frameCount)
            return;
        resolvedFrame = Time.frameCount;
        var c = Character.localCharacter;
        var held = c != null ? c.data.currentItem : null;
        if (held != heldItem)
        {
            heldItem = held;
            heldRadius = held != null ? Radius(held) : 0f;
        }
        var interaction = Interaction.instance;
        var hovered = interaction != null ? interaction.currentHovered : null;
        if (!hovered.UnityObjectExists())
            hovered = null;
        if (hovered == target)
            return;
        target = hovered;
        if (target == null)
            return;
        nextOcclusionCheck = 0f;
        radius = target is Component comp ? Radius(comp) : 0.1f;
        restack = RestackFrames;
    }

    private bool TargetPose(VRRig rig, out Vector3 position, out float mpp, out float distance)
    {
        position = default;
        mpp = distance = 0f;
        if (!target.UnityObjectExists())
            return false;
        var eye = rig.Head.position;
        // Clear the label's lower edge, or the ring under it while a held interaction runs (TryRing).
        var interaction = Interaction.instance;
        var below = height * 0.5f * SpatialRuntime.DegreesPerPixel;
        if (interaction != null && ReferenceEquals(interaction.currentHeldInteractible, target))
            below += RingDegrees * 1.2f;
        // Clear of the item in your hand too (food held over a fire), unless that item is the target.
        bool avoid = heldItem != null && !ReferenceEquals(heldItem, target);
        position = SpatialMath
            .TargetLabel(
                target.Center().ToNumerics(),
                eye.ToNumerics(),
                radius,
                below,
                avoid ? heldItem.Center().ToNumerics() : default,
                avoid ? heldRadius : 0f
            )
            .ToUnity();
        distance = Vector3.Distance(position, eye);
        mpp = SpatialMath.MetersPerPixel(distance, SpatialRuntime.DegreesPerPixel);
        return true;
    }

    /// <summary>The hand a prompt without a target belongs to. The piton prompt (SETPITON), shown only while
    /// Tools.HandPiton is off (AimPatches.PitonPrompt hides it otherwise), goes to the secondary-use hand. Any other prompt goes to the pointing hand, else the dominant
    /// one.</summary>
    private static bool ActingLeft(bool piton)
    {
        var c = Character.localCharacter;
        if (piton && c != null)
            return PhysicalInteraction.UseHandLeft(c, secondary: true);
        var aim = PhysicalInteraction.AimHand;
        return aim >= 0 ? aim == 0 : VRInput.LeftHanded;
    }

    /// <summary>The game's primary prompt text (GUIManager.cs:1075) through the renderer alpha, so the game's own
    /// writes still land and <see cref="Release"/> shows it again.</summary>
    private void SetTextAlpha(float alpha) => SetAlpha(primaryTexts, alpha);

    private static void SetAlpha(List<CanvasRenderer> list, float alpha)
    {
        foreach (var r in list)
        {
            if (r != null && r.GetAlpha() != alpha)
                r.SetAlpha(alpha);
        }
    }

    /// <summary>A hand prompt that just appeared ticks its hand; lunge and struggle also play the notice. The hold
    /// ring shows while the hovered target takes a held interaction.</summary>
    private void PickCues(VRRig rig)
    {
        var c = Character.localCharacter;
        bool vr = VRSession.Active && c != null;
        bool piton = vr && shown[2] && c.data.isClimbing && c.data.climbingSpikeCount > 0;
        bool lunge = vr && shown[4];
        bool struggle = vr && shown[5];

        bool acting = ActingLeft(piton);
        if (piton && !pitonShown)
            Affordance.Contact(acting);
        if (lunge && !lungeShown)
            Appeared(acting, rig);
        if (struggle && !struggleShown)
        {
            Appeared(true, rig);
            Affordance.Contact(false);
        }
        pitonShown = piton;
        lungeShown = lunge;
        struggleShown = struggle;
        holdOn = vr && shown[1] && HoldTarget(c, out holdProgress);
    }

    /// <summary>
    /// The hovered target takes a held interaction (<c>IInteractibleConstant.IsConstantlyInteractable</c>,
    /// IInteractibleConstant.cs:5; Interaction.cs:120-123 starts the hold), and how far the running hold is
    /// (<c>constantInteractableProgress</c>, Interaction.cs:57; it fills only for the held target, :130-136).
    /// </summary>
    private bool HoldTarget(Character c, out float progress)
    {
        progress = 0f;
        var interaction = Interaction.instance;
        if (target is not IInteractibleConstant constant || interaction == null)
            return false;
        bool held = ReferenceEquals(interaction.currentHeldInteractible, constant);
        if (held)
        {
            float p = interaction.constantInteractableProgress;
            // A zero hold time divides to infinity or NaN.
            progress = float.IsNaN(p) ? 0f : Mathf.Clamp01(p);
        }
        return held || constant.IsConstantlyInteractable(c);
    }

    private static void Appeared(bool left, VRRig rig)
    {
        Affordance.Contact(left);
        var hand = rig.Hand(left);
        if (hand != null)
            Affordance.Play(CueSound.Notice, hand.position, 0.6f);
    }

    private void PoseHold(VRRig rig)
    {
        if (!holdOn || rig == null || rig.Head == null || !box.Holding)
        {
            HideHold();
            return;
        }
        BuildHold();
        TintHold();
        var eye = rig.Head.position;
        // Just past the end of the primary prompt's text (OPEN), along the label's line.
        var end = box.Rect.TransformPoint(primaryEnd);
        float r =
            SpatialMath.SpanMeters(
                Vector3.Distance(end, eye),
                GlyphDegrees * SpatialRuntime.TextScale
            ) * 0.5f;
        var at = end + box.Rect.right * (r * 1.6f);
        var v = hold;
        if (holdProgress != holdDrawn)
        {
            int n = PromptGlyph.HoldFill(holdProgress, holdPoints);
            v.Fill.positionCount = n;
            for (int i = 0; i < n; i++)
                v.Fill.SetPosition(i, new Vector3(holdPoints[i].X, holdPoints[i].Y, 0f));
            holdDrawn = holdProgress;
        }
        v.Root.SetPositionAndRotation(at, SpatialRuntime.FaceEye(at, eye));
        v.Root.localScale = new Vector3(r, r, r);
        v.Fill.widthMultiplier = r * 0.16f;
        v.Track.widthMultiplier = r * 0.05f;
        v.Rim.widthMultiplier = r * 0.3f;
        Enable(v.Rim, true);
        Enable(v.Track, true);
        Enable(v.Fill, v.Fill.positionCount > 1);
    }

    /// <summary>The label's occlusion dim on the hold ring.</summary>
    private void TintHold()
    {
        if (glyphTint == dim)
            return;
        glyphTint = dim;
        var c = new Color(1f, 1f, 1f, dim);
        hold.Fill.startColor = hold.Fill.endColor = c;
        hold.Track.startColor = hold.Track.endColor = c;
        hold.Rim.startColor = hold.Rim.endColor = c;
    }

    private static void Enable(LineRenderer line, bool on)
    {
        if (line.enabled != on)
            line.enabled = on;
    }

    private static void Stroke(
        LineRenderer line,
        LineRenderer rim,
        System.Numerics.Vector2[] points
    )
    {
        line.positionCount = rim.positionCount = points.Length;
        for (int i = 0; i < points.Length; i++)
        {
            var p = new Vector3(points[i].X, points[i].Y, 0f);
            line.SetPosition(i, p);
            rim.SetPosition(i, p);
        }
    }

    private void HideHold()
    {
        // At quit Unity may destroy the glyph root first; its line renderers are gone then (#181).
        if (glyphRoot == null)
            return;
        Enable(hold.Fill, false);
        Enable(hold.Track, false);
        Enable(hold.Rim, false);
    }

    /// <summary>Lets go of the prompt state too, so the next hand prompt ticks again.</summary>
    private void ClearGlyphs()
    {
        lungeShown = pitonShown = struggleShown = holdOn = false;
        HideHold();
    }

    private void BuildHold()
    {
        if (glyphRoot != null)
            return;
        glyphRoot = new GameObject("PeakXR_PromptGlyphs");
        glyphTint = 1f;
        Object.DontDestroyOnLoad(glyphRoot);
        var root = new GameObject("Hold").transform;
        root.SetParent(glyphRoot.transform, false);
        // The rim earlier in the queue, so the white strokes draw over its dark edge.
        hold = new HoldView
        {
            Root = root,
            Rim = Line(root, GlyphRim, 3299),
            Track = Line(root, GlyphColor, 3300),
            Fill = Line(root, GlyphColor, 3300),
        };
        Stroke(hold.Track, hold.Rim, PromptGlyph.HoldRing);
    }

    private static LineRenderer Line(Transform parent, Color color, int queue)
    {
        var go = new GameObject("Stroke");
        go.transform.SetParent(parent, false);
        var line = go.AddComponent<LineRenderer>();
        line.useWorldSpace = false;
        line.positionCount = 0;
        line.numCapVertices = 2;
        line.shadowCastingMode = ShadowCastingMode.Off;
        line.receiveShadows = false;
        line.sharedMaterial = UIMaterials.Create(color, true, queue);
        line.sortingOrder = DrawOrder.HandUi;
        line.startColor = line.endColor = Color.white;
        line.enabled = false;
        return line;
    }

    private void Grab(GUIManager gui, RectTransform hudRoot)
    {
        primaryTexts.Clear();
        nameTexts.Clear();
        // Stack order, top to bottom.
        parts[0] = gui.interactName;
        parts[1] = gui.interactPromptPrimary;
        parts[2] = gui.interactPromptSecondary;
        parts[3] = gui.interactPromptHold;
        parts[4] = gui.interactPromptLunge;
        parts[5] = gui.strugglePrompt != null ? gui.strugglePrompt.gameObject : null;
        for (int i = 0; i < Parts; i++)
        {
            shown[i] = parts[i] != null && parts[i].activeSelf;
            if (parts[i] != null)
            {
                box.Move(hudRoot, parts[i].transform, Vector2.zero);
                SpatialBox.Enlarge(parts[i].transform, MinFontPixels);
                // Name and action prompts: the dark smudge behind the text is a monitor backing (and key art); the
                // hold progress shows as ui.hand's ring under the label.
                if (i <= 3)
                    box.HideBackings(parts[i].transform);
                // The name and the primary prompt hide for a plain pickup with names off.
                if (i <= 1)
                {
                    parts[i].GetComponentsInChildren(true, texts);
                    foreach (var t in texts)
                        (i == 1 ? primaryTexts : nameTexts).Add(t.canvasRenderer);
                    texts.Clear();
                }
            }
        }
        if (
            !warned
            && gui.interactPromptText != null
            && gui.interactPromptPrimary != null
            && !gui.interactPromptText.transform.IsChildOf(gui.interactPromptPrimary.transform)
        )
        {
            warned = true;
            Plugin.Log.LogWarning(
                "[ui.spatial] interactPromptText is not under interactPromptPrimary; the action text stays on the HUD"
            );
        }
        height = box.Stack(Spacing);
    }

    /// <summary>Rough size of a target or held item from its renderers, measured once per change: half its largest
    /// dimension. The box's half diagonal overstated a round item by up to 1.7 times, which lifted the label of an
    /// Apple 0.8 m away 32 degrees, out of view.</summary>
    private static float Radius(Component comp)
    {
        comp.GetComponentsInChildren(false, renderers);
        bool any = false;
        var bounds = default(Bounds);
        foreach (var r in renderers)
        {
            if (r is ParticleSystemRenderer || !r.enabled)
                continue;
            if (any)
                bounds.Encapsulate(r.bounds);
            else
                bounds = r.bounds;
            any = true;
        }
        renderers.Clear();
        var e = bounds.extents;
        return any ? Mathf.Max(e.x, Mathf.Max(e.y, e.z)) : 0.1f;
    }
}
