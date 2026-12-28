using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.UI.Spatial;
using PeakXR.VR;
using TMPro;
using UnityEngine;

namespace PeakXR.UI.Affordances;

/// <summary>What the self-test sees of a drawn plate.</summary>
internal struct HintView
{
    public string Text;

    /// <summary>The first line as drawn, which starts with a capital.</summary>
    public string Title;

    /// <summary><see cref="HintPlate.KeysInked"/>.</summary>
    public bool KeysInked;

    /// <summary>The spot it was asked for, and where the plate stands.</summary>
    public Vector3 Anchor,
        Centre;
    public float Alpha;

    /// <summary>0 to 1, or -1 for a plate with how rows.</summary>
    public float Bar;
    public bool Refused;

    /// <summary>It stands at the view's edge because its place is out of sight.</summary>
    public bool AtEdge;

    /// <summary>Em heights, degrees; <see cref="HowDegrees"/> is 0 without rows.</summary>
    public float TitleDegrees,
        HowDegrees;

    /// <summary>The plate without its pointer, degrees.</summary>
    public Vector2 Degrees;
    public HintMargins Margins;
    public int Seed;

    /// <summary>How often its outline was built.</summary>
    public int Builds;
}

/// <summary>
/// Every hint with words: one plate per <see cref="HintSlot"/>, over the thing it is about, navy, or dark red for a
/// refusal. A feature calls <see cref="Show"/> each frame its hint holds; this places the plates clear of their target and
/// the held item (<see cref="SpatialMath.TargetLabel"/>), lets <see cref="HintOrder"/> hide the ones that would overlap,
/// dims those whose target stands behind rock (<see cref="PromptOcclusion"/>) and fades them. They draw over the world, so
/// a hand or an item never covers one. Driven by <see cref="AffordanceRuntime"/>. Allocates only for a new text.
/// </summary>
internal static class HintPlates
{
    /// <summary>Radius to pass for a bare spot with nothing around it to clear.</summary>
    public const float SpotRadius = 0.05f;

    private const float FadeSeconds = 0.15f;

    /// <summary>No plate comes nearer to the eye than this, a comfortable focus distance.</summary>
    private const float MinDistance = 0.45f;
    private const int Count = (int)HintSlot.Held + 1;

    private sealed class Slot
    {
        public HintPlate Plate;

        // As asked for.
        public string Text;
        public Vector3 Anchor;
        public float Radius,
            Bar,
            Alpha;
        public bool Pointer,
            KeepInView;
        public int Frame = -10;

        /// <summary>When this text came up here.</summary>
        public float Since;

        /// <summary>How far it is faded in: toward 1 while it is chosen, else toward 0.</summary>
        public float Fade;
        public bool AtEdge;

        // Rock between the eye and the anchor.
        public float Dim = 1f,
            NextCheck;
        public bool Blocked;
    }

    private static readonly Slot[] Slots = NewSlots();
    private static readonly HintBox[] Boxes = new HintBox[Count];
    private static readonly List<Renderer> Renderers = new();
    private static int steppedFrame = -1;
    private static GUIManager fontFrom;
    private static TMP_FontAsset font;
    private static Item heldItem;
    private static float heldRadius;

    /// <summary>
    /// Asks for a plate this frame; a slot nobody asks for fades out.
    /// </summary>
    /// <param name="text">Title, then how rows (<see cref="HintLine"/>). Pass the same instance while it reads the same:
    /// a new one is laid out again. Empty shows nothing.</param>
    /// <param name="anchor">What the hint is about; the plate stands over it and points at it.</param>
    /// <param name="radius">Its size in metres, which the plate keeps clear of (<see cref="Radius"/>).</param>
    /// <param name="bar">0 to 1 draws the progress bar in place of the rows.</param>
    /// <param name="pointer">False for a hint about nothing in the world: the plate stands on the anchor itself.</param>
    /// <param name="keepInView">While its place is out of sight, it stands at the view's edge.</param>
    public static void Show(
        HintSlot slot,
        string text,
        Vector3 anchor,
        float radius,
        float bar = -1f,
        float alpha = 1f,
        bool pointer = true,
        bool keepInView = false
    )
    {
        if (string.IsNullOrEmpty(text))
            return;
        var s = Slots[(int)slot];
        bool fresh = s.Frame < Time.frameCount - 1;
        if (fresh)
            s.NextCheck = 0f;
        if (fresh || !ReferenceEquals(s.Text, text))
            s.Since = Time.unscaledTime;
        s.Text = text;
        s.Anchor = anchor;
        s.Radius = radius;
        s.Bar = bar;
        s.Alpha = alpha;
        s.Pointer = pointer;
        s.KeepInView = keepInView;
        s.Frame = Time.frameCount;
    }

    /// <summary>Places and shows the plates: late in the frame, and again right before rendering for the ones that follow
    /// a hand.</summary>
    public static void Pose(VRRig rig, Transform parent)
    {
        bool step = steppedFrame != Time.frameCount;
        steppedFrame = Time.frameCount;
        float dt = step ? Time.unscaledDeltaTime : 0f;
        if (step)
        {
            EnsureFont();
            Holding();
        }
        for (int i = 0; i < Count; i++)
        {
            var s = Slots[i];
            Boxes[i].Wanted = s.Frame >= Time.frameCount - 1 && s.Alpha > 0f;
            Boxes[i].Rank = HintOrder.Rank((HintSlot)i, s.Bar >= 0f);
            if (Boxes[i].Wanted || s.Fade > 0f)
                Place(rig, s, (HintSlot)i, parent, ref Boxes[i], step);
        }
        HintOrder.Choose(Boxes, Count);
        for (int i = 0; i < Count; i++)
        {
            var s = Slots[i];
            if (s.Plate == null)
                continue;
            s.Fade = Mathf.MoveTowards(s.Fade, Boxes[i].Shown ? 1f : 0f, dt / FadeSeconds);
            s.Plate.Alpha = s.Fade * s.Alpha * s.Dim;
        }
    }

    /// <summary>Hides them all at once: VR stopped, or ui.affordance is out.</summary>
    public static void Hide()
    {
        foreach (var s in Slots)
        {
            s.Frame = -10;
            s.Fade = 0f;
            s.Dim = 1f;
            if (s.Plate != null)
                s.Plate.Alpha = 0f;
        }
    }

    private static void Place(
        VRRig rig,
        Slot s,
        HintSlot slot,
        Transform parent,
        ref HintBox box,
        bool step
    )
    {
        s.Plate ??= new HintPlate(parent, slot, Refused(slot), font);
        s.Plate.Set(s.Text, s.Bar);
        var eye = rig.Head.position;
        var turn = Quaternion.Inverse(rig.Head.rotation);
        float perPixel = SpatialRuntime.DegreesPerPixel;
        var size = s.Plate.Size * perPixel;
        float pointer = HintLook.PointerHeight * perPixel;
        var at = s.Anchor;
        if (s.Pointer)
        {
            // Clear of the item in the hand too, unless the hint is about that item.
            bool avoid =
                heldItem != null
                && slot != HintSlot.Held
                && Vector3.Distance(heldItem.Center(), at) > heldRadius;
            at = SpatialMath
                .TargetLabel(
                    at.N(),
                    eye.N(),
                    s.Radius,
                    size.y / 2f + pointer,
                    avoid ? heldItem.Center().N() : default,
                    avoid ? heldRadius : 0f
                )
                .U();
        }
        var fromEye = at - eye;
        if (fromEye.magnitude < MinDistance)
            at =
                eye
                + (fromEye.sqrMagnitude > 1e-6f ? fromEye.normalized : rig.Head.forward)
                    * MinDistance;
        s.AtEdge = s.KeepInView && ToEdge(rig, eye, size, pointer, ref at);
        var seen = HintPlace.ViewDegrees((turn * (at - eye)).N());
        var side =
            !s.Pointer ? HintSide.None
            : !s.AtEdge ? HintSide.Bottom
            : HintPlace.Toward(seen, HintPlace.ViewDegrees((turn * (s.Anchor - eye)).N()));
        s.Plate.Pose(
            at,
            SpatialRuntime.FaceEye(at, eye, rig.Head.up),
            SpatialMath.MetersPerPixel(Vector3.Distance(at, eye), perPixel),
            side
        );
        box.Centre = seen;
        box.Half = new System.Numerics.Vector2(size.x, size.y) / 2f;
        if (step)
            Dim(s, slot, eye);
    }

    /// <summary>Moves a plate that would not lie wholly in the view back to the view's edge (<see cref="CueEdge"/>). It
    /// slides along with the head, so nothing jumps where it enters or leaves.</summary>
    private static bool ToEdge(VRRig rig, Vector3 eye, Vector2 size, float pointer, ref Vector3 at)
    {
        var forward = rig.Head.forward;
        float depth = Vector3.Distance(at, eye);
        CueEdge.Spot(eye.N(), forward.N(), at.N(), 0f, depth, out var way);
        var outward = way.U();
        float across =
            Mathf.Abs(Vector3.Dot(outward, rig.Head.right)) * size.x
            + Mathf.Abs(Vector3.Dot(outward, rig.Head.up)) * size.y
            + 2f * pointer;
        float cone = CueEdge.ConeHalf(rig.HeadCamera != null ? rig.HeadCamera.fieldOfView : 0f);
        float limit = CueEdge.EdgeDegrees(cone, across);
        if (Vector3.Angle(forward, at - eye) <= limit)
            return false;
        at = CueEdge.Spot(eye.N(), forward.N(), at.N(), limit, depth, out _).U();
        return true;
    }

    /// <summary>One terrain ray to the anchor every <see cref="PromptOcclusion.CheckSeconds"/>, for the plates about a
    /// thing in the world.</summary>
    private static void Dim(Slot s, HintSlot slot, Vector3 eye)
    {
        if (
            !s.Pointer
            || slot
                is not (
                    HintSlot.Friend
                    or HintSlot.Target
                    or HintSlot.CoachLeft
                    or HintSlot.CoachRight
                )
        )
        {
            s.Dim = 1f;
            return;
        }
        if (Time.unscaledTime >= s.NextCheck)
        {
            s.NextCheck = Time.unscaledTime + PromptOcclusion.CheckSeconds;
            var to = s.Anchor - eye;
            float distance = to.magnitude;
            float hit =
                distance > 1e-3f
                && Physics.Raycast(
                    eye,
                    to / distance,
                    out var rock,
                    distance,
                    HelperFunctions.terrainMapMask,
                    QueryTriggerInteraction.Ignore
                )
                    ? rock.distance
                    : -1f;
            s.Blocked = PromptOcclusion.Blocked(hit, distance, s.Radius);
        }
        s.Dim = PromptOcclusion.Ease(s.Dim, s.Blocked, Time.unscaledDeltaTime);
    }

    private static void Holding()
    {
        var c = Character.localCharacter;
        var held = c != null ? c.data.currentItem : null;
        if (held == heldItem)
            return;
        heldItem = held;
        heldRadius = held != null ? Radius(held) : 0f;
    }

    /// <summary>The game's prompt font; TMP's own until there is a HUD to take it from (the title screen).</summary>
    private static void EnsureFont()
    {
        var gui = GUIManager.instance;
        if (gui == null || gui == fontFrom || gui.interactName == null)
            return;
        var source = gui.interactName.GetComponentInChildren<TMP_Text>(true);
        // No prompt font yet: try again next frame.
        if (source == null || source.font == null)
            return;
        fontFrom = gui;
        if (font == source.font)
            return;
        font = source.font;
        foreach (var s in Slots)
            s.Plate?.SetFont(font);
    }

    /// <summary>Rough size of a thing from its renderers: half its largest dimension. Measure it once per thing.</summary>
    public static float Radius(Component thing)
    {
        thing.GetComponentsInChildren(false, Renderers);
        bool any = false;
        var bounds = default(Bounds);
        foreach (var r in Renderers)
        {
            if (r is ParticleSystemRenderer || !r.enabled)
                continue;
            if (any)
                bounds.Encapsulate(r.bounds);
            else
                bounds = r.bounds;
            any = true;
        }
        Renderers.Clear();
        var e = bounds.extents;
        return any ? Mathf.Max(e.x, Mathf.Max(e.y, e.z)) : 0.1f;
    }

    private static bool Refused(HintSlot slot) =>
        slot is HintSlot.RefusalLeft or HintSlot.RefusalRight;

    private static Slot[] NewSlots()
    {
        var made = new Slot[Count];
        for (int i = 0; i < Count; i++)
            made[i] = new Slot();
        return made;
    }

    // ------------------------------------------------ what is drawn

    /// <summary>The slot's plate is drawn now: where, half its height in metres, and how opaque. Allocation-free.</summary>
    public static bool Drawn(
        HintSlot slot,
        out Vector3 centre,
        out float half,
        out float alpha,
        out bool atEdge
    )
    {
        var s = Slots[(int)slot];
        centre = default;
        half = 0f;
        atEdge = s.AtEdge;
        alpha = s.Plate != null ? s.Plate.Alpha : 0f;
        if (alpha <= 0.001f)
            return false;
        centre = s.Plate.Centre;
        half =
            SpatialMath.SpanMeters(
                Vector3.Distance(centre, VRRig.Instance.Head.position),
                s.Plate.Size.y * SpatialRuntime.DegreesPerPixel
            ) * 0.5f;
        return true;
    }

    /// <summary>The plate of those drawn now whose text came up last, or null, for the self-test.</summary>
    public static HintPlate Latest
    {
        get
        {
            Slot latest = null;
            foreach (var s in Slots)
                if (
                    s.Plate != null
                    && s.Plate.Alpha > 0.001f
                    && (latest == null || s.Since > latest.Since)
                )
                    latest = s;
            return latest?.Plate;
        }
    }

    /// <summary>All there is to see of the slot's plate, for the self-test; false while it is not drawn.</summary>
    public static bool TryView(HintSlot slot, out HintView view)
    {
        view = default;
        if (!Drawn(slot, out var centre, out _, out float alpha, out bool atEdge))
            return false;
        var s = Slots[(int)slot];
        view.Text = s.Plate.Text;
        view.Title = s.Plate.Title.text;
        view.KeysInked = s.Plate.KeysInked;
        view.Anchor = s.Anchor;
        view.Centre = centre;
        view.Alpha = alpha;
        view.Bar = s.Bar;
        view.Refused = Refused(slot);
        view.AtEdge = atEdge;
        view.Seed = s.Plate.Seed;
        view.Builds = s.Plate.Builds;
        s.Plate.Look(
            VRRig.Instance.Head.position,
            out view.TitleDegrees,
            out view.HowDegrees,
            out view.Degrees,
            out view.Margins
        );
        return true;
    }

    /// <summary>Keeps the slot's plate out of the eyes, its record as it is, for the self-test's pixel read.</summary>
    public static void KeepOut(HintSlot slot, bool hide)
    {
        if (Slots[(int)slot].Plate is { } plate)
            plate.Hidden = hide;
    }
}
