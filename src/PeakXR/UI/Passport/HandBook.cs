using System;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.UI.Affordances;
using PeakXR.UI.Common;
using PeakXR.UI.World;
using PeakXR.VR;
using UnityEngine;
using UnityEngine.UI;

namespace PeakXR.UI.Passport;

/// <summary>
/// The book the local VR player is reading: the passport while its window is open, else an open
/// guidebook (or single guidebook page) in hand. Owns the hand-held reading pose and the page-flip
/// entry point, so the swipe gesture and controller bindings turn pages through the game's own calls.
/// </summary>
internal static class HandBook
{
    // Rough half extents of an open guidebook spread, metres, for a guidebook with no book grips (GuidebookHalf).
    private const float GuidebookHalfWidth = 0.25f;
    private const float GuidebookHalfHeight = 0.17f;

    private static Action<Guidebook> flipRight;
    private static Action<Guidebook> flipLeft;

    /// <summary>The passport canvas, set once ui.world places it through <see cref="PassportPlacement"/>.</summary>
    internal static Canvas PassportCanvas;

    /// <summary>The share of its set width the passport canvas was last placed at (Core
    /// <see cref="BookPose.OpenScale"/>): a hand held in draws a smaller page nearer.</summary>
    internal static float PassportScale = 1f;

    // The open guidebook drawn smaller at a near hand (BookPose.OpenScale): its bookTransform and that transform's own
    // scale before, eased back once the book is no longer posed at the hand. Vanilla never scales it and only moves it
    // home on close (A/Guidebook.cs:167-168), over the same BookPose.CloseSeconds; the ease's start (Time.time, -1
    // while posed) and the share it started from.
    private static Transform scaledBook;

    /// <summary>The open book drawn as a page (<see cref="DrawAsPage"/>), its parts and their own queues.</summary>
    private static Transform pageBook;
    private static readonly List<(Renderer, Material, int)> pageParts = new();
    private static readonly List<Renderer> pageDepth = new();

    /// <summary>The depth copies' own materials, freed apart from the copies: a destroyed book takes its copies with
    /// it, and nothing else frees what <c>new Material</c> made.</summary>
    private static readonly List<Material> pageDepthMaterials = new();

    /// <summary>Material instances <c>Renderer.materials</c> made for a book's renderers: they stay on a live
    /// renderer (and are reused at the next open), and are freed once their renderer is destroyed.</summary>
    private static readonly List<(Renderer, Material)> pageInstances = new();

    /// <summary>Self-test reads (vr.587, #396): the depth copies' materials and the material instances still held.</summary>
    internal static int PageDepthMaterialCount => pageDepthMaterials.Count;

    internal static int PageInstanceCount => pageInstances.Count;

    /// <summary>The last render queue URP draws with the opaques.</summary>
    private const int LastOpaque = 2500;

    /// <summary>The light modes URP colours a mesh with.</summary>
    private static readonly string[] ColourPasses =
    [
        "UniversalForward",
        "UniversalForwardOnly",
        "SRPDefaultUnlit",
    ];
    private static Vector3 scaledRest;
    private static float easeStart = -1f;
    private static float easeFrom = 1f;

    internal static void Init(Action<Guidebook> right, Action<Guidebook> left)
    {
        flipRight = right;
        flipLeft = left;
    }

    /// <summary>
    /// Turn a page of the open book: <paramref name="dir"/> &gt; 0 forward, &lt; 0 back. The passport turns
    /// its outfit pages (A/PassportManager.cs:316 PageNext, :326 PagePrev) and moves to the neighbouring
    /// tab past the last page (:160 OpenTab); the guidebook flips its spread (A/Guidebook.cs:197, :206).
    /// Returns false when no book is open or there is nothing to turn to.
    /// </summary>
    public static bool FlipPage(int dir)
    {
        if (dir == 0 || !VRSession.Active)
            return false;
        var passport = PassportManager.instance;
        if (passport != null && passport.isOpen)
            return FlipPassport(passport, dir);
        var guidebook = OpenGuidebook();
        if (guidebook == null)
            return false;
        var flip = dir > 0 ? flipRight : flipLeft;
        if (flip == null)
            return false;
        // The flip does nothing past the first or last spread (A/Guidebook.cs:199, :208).
        int before = guidebook.currentPageSet;
        flip(guidebook);
        return guidebook.currentPageSet != before;
    }

    internal static bool PassportOpen
    {
        get
        {
            var passport = PassportManager.instance;
            return passport != null && passport.isOpen;
        }
    }

    /// <summary>The local player's held guidebook while it is open (A/Guidebook.cs:58 <c>isOpen</c>).</summary>
    internal static Guidebook OpenGuidebook()
    {
        var c = Character.localCharacter;
        if (c == null || c.data == null)
            return null;
        return c.data.currentItem is Guidebook book && book.isOpen ? book : null;
    }

    /// <summary>Hand holding the book: the held item's hand, or the left hand when nothing is held.</summary>
    internal static bool BookInLeftHand()
    {
        var c = Character.localCharacter;
        var holding = c != null && c.data != null && c.data.currentItem != null;
        return !holding || LocalHold.ItemInLeftHand;
    }

    /// <summary>
    /// Reading pose at the book hand, facing the eyes (<see cref="BookPose.ComputeHeld"/>): the passport canvas and an
    /// open double-page guidebook by the hand's outer edge, the guidebook on the tray when its grip choice is 1
    /// (<see cref="LocalHold.GripChoice"/>); single pages keep <see cref="BookPose.Compute"/> above the hand. By the
    /// edge the page faces the eyes with the hand holding its rim from outside, drawn smaller for a hand held in so its
    /// centre stays <see cref="BookPose.OpenNearest"/> real metres from the eyes under any world scale
    /// (<see cref="VRRig.Scale"/>, #288; <see cref="BookPose.OpenScale"/>). The hand point
    /// is <see cref="HoldPoint"/>. The position is
    /// the spread's centre, not <c>bookTransform</c>'s origin (<see cref="GuidebookTarget"/>).
    /// </summary>
    internal static bool TryPose(
        VRRig rig,
        bool left,
        bool passport,
        out Vector3 position,
        out Quaternion rotation
    ) => TryPose(rig, left, passport, out position, out rotation, out _);

    /// <summary><see cref="TryPose(VRRig, bool, bool, out Vector3, out Quaternion)"/> with the share of its size the
    /// book or canvas is drawn at (<see cref="BookPose.OpenScale"/>).</summary>
    internal static bool TryPose(
        VRRig rig,
        bool left,
        bool passport,
        out Vector3 position,
        out Quaternion rotation,
        out float scale
    ) =>
        Pose(
            rig,
            left,
            passport ? null : OpenGuidebook(),
            passport,
            out position,
            out rotation,
            out scale
        );

    /// <summary>
    /// Where <paramref name="book"/>'s <c>bookTransform</c> goes so its live open centre (ItemHoldInfo.BookCentreInBook,
    /// <c>bookTransform</c>-local) lands on the <see cref="TryPose"/> centre: <c>centre - R * (lossyScale x
    /// centreLocal)</c> at the posed scale, rotation R. The pose itself for a single page, or while
    /// the book's anchors are static.
    /// </summary>
    internal static bool GuidebookTarget(
        VRRig rig,
        bool left,
        Guidebook book,
        out Vector3 position,
        out Quaternion rotation
    ) => GuidebookTarget(rig, left, book, out position, out rotation, out _);

    /// <summary><see cref="GuidebookTarget(VRRig, bool, Guidebook, out Vector3, out Quaternion)"/> with the share of
    /// its size <c>bookTransform</c> is drawn at there (<see cref="ApplyGuidebookScale"/>).</summary>
    internal static bool GuidebookTarget(
        VRRig rig,
        bool left,
        Guidebook book,
        out Vector3 position,
        out Quaternion rotation,
        out float scale
    )
    {
        if (!Pose(rig, left, book, false, out position, out rotation, out scale))
            return false;
        var info = book != null && book.bookTransform != null ? HeldItemPoints.Info(book) : null;
        if (info != null && info.BookCentreInBook(out var centre))
            position -=
                rotation
                * Vector3.Scale(
                    book.bookTransform.lossyScale * (scale / GuidebookScale(book)),
                    centre
                );
        return true;
    }

    /// <summary>The share of its own size <paramref name="book"/>'s <c>bookTransform</c> is drawn at now (1 when
    /// HandBook has not scaled it).</summary>
    internal static float GuidebookScale(Guidebook book) =>
        book != null
        && book.bookTransform != null
        && book.bookTransform == scaledBook
        && scaledRest.x > 1e-6f
            ? scaledBook.localScale.x / scaledRest.x
            : 1f;

    /// <summary>Draws <paramref name="guidebook"/> at <paramref name="scale"/> of its own size, keeping its own scale to
    /// put back (<see cref="RestoreGuidebookScale"/>).</summary>
    internal static void ApplyGuidebookScale(Guidebook guidebook, float scale)
    {
        var book = guidebook.bookTransform;
        if (book != scaledBook)
        {
            RestoreGuidebookScale();
            scaledBook = book;
            scaledRest = book.localScale;
            // The pages' canvas sits under the book and shrank with it, but not in the eye of the camera that draws it
            // into the page texture: from the first page turn the text came out as small as the book is drawn. On the
            // item it keeps its size; the camera places it, so only the parent's scale reaches it.
            guidebook.canvasScaler.transform.SetParent(guidebook.transform, false);
        }
        easeStart = -1f;
        SetScale(book, scaledRest * scale);
    }

    /// <summary>Grows the last scaled guidebook back to its own size over <see cref="BookPose.CloseSeconds"/>, a step
    /// each frame it is no longer posed at the hand (it closed or left the hand): the game carries it home over the same
    /// time, so it never jumps in size before the eyes.</summary>
    internal static void EaseGuidebookScaleHome()
    {
        if (scaledBook == null)
        {
            scaledBook = null;
            return;
        }
        if (easeStart < 0f)
        {
            easeStart = Time.time;
            easeFrom = scaledRest.x > 1e-6f ? scaledBook.localScale.x / scaledRest.x : 1f;
        }
        float elapsed = Time.time - easeStart;
        if (elapsed >= BookPose.CloseSeconds)
            RestoreGuidebookScale();
        else
            SetScale(scaledBook, scaledRest * BookPose.CloseScale(easeFrom, elapsed));
    }

    /// <summary>Puts the last scaled guidebook back at its own size at once: VR stopped, or the hand pose failed and the
    /// game's own reading pose takes it (A/Guidebook.cs:176-182).</summary>
    internal static void RestoreGuidebookScale()
    {
        if (scaledBook != null)
            SetScale(scaledBook, scaledRest);
        scaledBook = null;
        easeStart = -1f;
    }

    /// <summary>Draws <paramref name="book"/>'s meshes after the hand UI while it is open, as a canvas page in a hand is
    /// (<see cref="DrawOrder.HeldPage"/>), and puts the last one back; null for none. Opaque queues draw before every
    /// transparent whatever their order, so they move to the transparent one, where they still test and write depth. On
    /// the book's own material instances, which the game makes for its page textures (A/Guidebook.cs:113). A copy stays
    /// behind for the depth prepass, which draws opaque queues only: the fog and the outlines read that depth after
    /// everything else, and would treat the page as the mountain behind it.</summary>
    internal static void DrawAsPage(Transform book)
    {
        // ReferenceEquals: Unity's == calls a destroyed book null, which skipped the cleanup below.
        if (ReferenceEquals(book, pageBook))
            return;
        pageBook = book;
        foreach (var (renderer, material, queue) in pageParts)
        {
            if (renderer != null)
                renderer.sortingOrder = 0;
            if (material != null)
                material.renderQueue = queue;
        }
        pageParts.Clear();
        foreach (var copy in pageDepth)
        {
            if (copy != null)
                UnityEngine.Object.Destroy(copy.gameObject);
        }
        pageDepth.Clear();
        foreach (var material in pageDepthMaterials)
            UnityEngine.Object.Destroy(material);
        pageDepthMaterials.Clear();
        for (int i = pageInstances.Count - 1; i >= 0; i--)
        {
            if (pageInstances[i].Item1 != null)
                continue;
            UnityEngine.Object.Destroy(pageInstances[i].Item2);
            pageInstances.RemoveAt(i);
        }
        if (book == null)
            return;
        foreach (var renderer in book.GetComponentsInChildren<Renderer>(true))
        {
            bool solid = false;
            var shared = renderer.sharedMaterials;
            // Instances only where a queue moves: Renderer.materials copies every material not yet this renderer's own.
            var materials = HasOpaque(shared) ? renderer.materials : shared;
            for (int i = 0; i < materials.Length; i++)
            {
                if (!ReferenceEquals(materials[i], shared[i]))
                    pageInstances.Add((renderer, materials[i]));
            }
            foreach (var material in materials)
            {
                if (material == null)
                    continue;
                pageParts.Add((renderer, material, material.renderQueue));
                if (material.renderQueue > LastOpaque)
                    continue;
                // Under the book's own text meshes, which are transparent already.
                if (!solid)
                    pageDepth.Add(DepthCopy(renderer));
                solid = true;
                material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent - 1;
            }
            renderer.sortingOrder = DrawOrder.HeldPage(0);
        }
    }

    private static bool HasOpaque(Material[] materials)
    {
        foreach (var material in materials)
        {
            if (material != null && material.renderQueue <= LastOpaque)
                return true;
        }
        return false;
    }

    /// <summary><paramref name="of"/>'s mesh again, in the depth prepass alone: the passes that colour are off.</summary>
    private static Renderer DepthCopy(Renderer of)
    {
        var go = new GameObject("PeakXR.PageDepth") { layer = of.gameObject.layer };
        go.transform.SetParent(of.transform, false);
        Renderer copy;
        if (of is SkinnedMeshRenderer skin)
        {
            var same = go.AddComponent<SkinnedMeshRenderer>();
            same.sharedMesh = skin.sharedMesh;
            same.bones = skin.bones;
            same.rootBone = skin.rootBone;
            same.localBounds = skin.localBounds;
            copy = same;
        }
        else
        {
            if (of.TryGetComponent<MeshFilter>(out var mesh))
                go.AddComponent<MeshFilter>().sharedMesh = mesh.sharedMesh;
            copy = go.AddComponent<MeshRenderer>();
        }
        var materials = of.sharedMaterials;
        for (int i = 0; i < materials.Length; i++)
        {
            if (materials[i] == null)
                continue;
            materials[i] = new Material(materials[i]);
            pageDepthMaterials.Add(materials[i]);
            foreach (var pass in ColourPasses)
                materials[i].SetShaderPassEnabled(pass, false);
        }
        copy.sharedMaterials = materials;
        copy.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return copy;
    }

    // Written only on a change: LateUpdate and the before-render pose both set it each frame.
    private static void SetScale(Transform book, Vector3 want)
    {
        if (book.localScale != want)
            book.localScale = want;
    }

    /// <summary>Where the <paramref name="left"/> hand holds an open book or card (<see cref="BookPose.HoldPoint"/>): the
    /// hand bone (<see cref="HandRig.BoneFromController"/>) at its real distance from the controller; the controller
    /// without a built rig.</summary>
    internal static Vector3 HoldPoint(VRRig rig, bool left)
    {
        var hand = rig.Hand(left);
        var built = HandRig.Built(left);
        if (built == null)
            return hand.position;
        built.BoneFromController(hand.position, hand.rotation, out var bone, out _);
        return BookPose
            .HoldPoint(hand.position.ToNumerics(), bone.ToNumerics(), rig.Scale)
            .ToUnity();
    }

    private static bool Pose(
        VRRig rig,
        bool left,
        Guidebook book,
        bool passport,
        out Vector3 position,
        out Quaternion rotation,
        out float scale
    )
    {
        position = default;
        rotation = Quaternion.identity;
        scale = 1f;
        var hand = rig != null ? rig.Hand(left) : null;
        if (hand == null || rig.Head == null)
            return false;
        var bone = HoldPoint(rig, left);
        var cfg = PassportFeature.Settings;
        var head = rig.Head;
        // The full size: the rule picks the share it is drawn at.
        var half = passport ? PassportHalf() : GuidebookHalf(book) / GuidebookScale(book);
        System.Numerics.Vector3 pos;
        System.Numerics.Quaternion rot;
        // Only the two-page Guidebook has book grips (Core BookGrip); single pages and the scroll sit above the hand.
        var info = passport || book == null ? null : HeldItemPoints.Info(book);
        if (passport || (info != null && info.IsBook))
            BookPose.ComputeHeld(
                bone.ToNumerics(),
                head.position.ToNumerics(),
                head.forward.ToNumerics(),
                left,
                !passport && LocalHold.GripChoice == 1 ? BookHold.Tray : BookHold.Edge,
                new System.Numerics.Vector2(half.x, half.y),
                cfg.BookLift.Value,
                out pos,
                out rot,
                out scale,
                rig.Scale
            );
        else
            BookPose.Compute(
                bone.ToNumerics(),
                head.position.ToNumerics(),
                head.forward.ToNumerics(),
                left,
                cfg.BookLift.Value,
                cfg.BookSide.Value,
                out pos,
                out rot,
                half.y,
                rig.Scale
            );
        position = pos.ToUnity();
        rotation = new Quaternion(rot.X, rot.Y, rot.Z, rot.W);
        return true;
    }

    /// <summary>
    /// Where the passport canvas's pivot goes so its centre lands on <paramref name="centre"/>. PassportUI/Canvas keeps
    /// its pivot off centre (vr.129 logged a middle cell at canvas (646, 404) of 1280x720), so posing the pivot put
    /// the page's corner on the book pose: the page rose half its height and slid half its width away (vr.70, 0.38 m
    /// from the hand instead of 0.24 m).
    /// </summary>
    internal static Vector3 PivotFor(
        RectTransform canvas,
        Vector3 centre,
        Quaternion rotation,
        float widthMeters
    )
    {
        var rect = canvas.rect;
        return rect.width > 1f
            ? centre - rotation * (Vector3)(rect.center * (widthMeters / rect.width))
            : centre;
    }

    /// <summary>Half size of the open book as drawn, metres: the swipe zone.</summary>
    internal static Vector2 HalfExtents(bool passport) =>
        passport ? PassportHalf() * PassportScale : GuidebookHalf(OpenGuidebook());

    /// <summary>The passport canvas's half size at its set width, metres.</summary>
    private static Vector2 PassportHalf()
    {
        var halfWidth = 0.5f * PassportFeature.Settings.PassportWidth.Value;
        var aspect = 9f / 16f;
        if (PassportCanvas != null)
        {
            var size = ((RectTransform)PassportCanvas.transform).rect.size;
            if (size.x > 1f)
                aspect = size.y / size.x;
        }
        return new Vector2(halfWidth, halfWidth * aspect);
    }

    /// <summary>The open guidebook's half size (ItemHoldInfo.BookHalfSize, metres at <c>bookTransform</c>'s world
    /// scale), else the rough constants.</summary>
    private static Vector2 GuidebookHalf(Guidebook book)
    {
        var info = book != null ? HeldItemPoints.Info(book) : null;
        return info != null && info.BookHalfSize(out var half)
            ? half
            : new Vector2(GuidebookHalfWidth, GuidebookHalfHeight);
    }

    private static bool FlipPassport(PassportManager passport, int dir)
    {
        var tabs = passport.tabs;
        var tabCount = tabs != null ? tabs.Length : 0;
        var tab = -1;
        for (int i = 0; i < tabCount; i++)
        {
            if (tabs[i] != null && tabs[i].type == passport.activeType)
            {
                tab = i;
                break;
            }
        }
        // The arrows are shown exactly when a page exists that way (A/PassportManager.cs:219-220).
        var hasNext = passport.buttonNext != null && passport.buttonNext.activeSelf;
        var hasPrev = passport.buttonPrev != null && passport.buttonPrev.activeSelf;
        switch (PassportPaging.Decide(dir, hasNext, hasPrev, tab, tabCount, out var target))
        {
            case PassportFlip.NextPage:
                passport.PageNext();
                return true;
            case PassportFlip.PrevPage:
                passport.PagePrev();
                return true;
            case PassportFlip.Tab:
                if (tabs[target] == null)
                    return false;
                passport.OpenTab(tabs[target].type);
                return true;
            default:
                return false;
        }
    }
}

/// <summary>
/// Places the passport canvas (GAME/PassportManager/PassportUI/Canvas, A/PassportManager.cs:10) as a book
/// in the hand that holds the passport item, so it opens where the item is (IT-29) and moves with the
/// hand rather than the head. Interactive: the other hand's laser works its tabs and buttons.
/// </summary>
internal sealed class PassportPlacement : ICanvasPlacement
{
    private RectMask2D crop;

    public bool Interactive => true;

    public PassportPlacement() => VRSession.Stopped += Uncrop;

    public PlacementResult Place(
        Canvas canvas,
        out Vector3 position,
        out Quaternion rotation,
        out float widthMeters
    )
    {
        if (HandBook.PassportCanvas != canvas)
            MenuPoke.OwnPoke(canvas);
        HandBook.PassportCanvas = canvas;
        var cfg = PassportFeature.Settings;
        widthMeters = cfg.PassportWidth.Value;
        if (
            !cfg.PassportAtHand.Value
            || !VRSession.Active
            || !HandBook.TryPose(
                VRRig.Instance,
                HandBook.BookInLeftHand(),
                true,
                out position,
                out rotation,
                out float scale
            )
        )
        {
            Uncrop();
            HandBook.PassportScale = 1f;
            position = default;
            rotation = Quaternion.identity;
            return PlacementResult.Default;
        }
        HandBook.PassportScale = scale;
        widthMeters *= scale;
        position = HandBook.PivotFor(
            (RectTransform)canvas.transform,
            position,
            rotation,
            widthMeters
        );
        Crop(canvas);
        return PlacementResult.Placed;
    }

    /// <summary>
    /// The booklet is 1225 units tall on a 720-unit canvas (PassportUI/Canvas/Panel/BG (3)): on a monitor the screen
    /// edge crops its blank upper page, at the hand all of it showed. Crop to the canvas as the screen did. At rest
    /// (Panel y 25, from the Airport scene) the lower page spans y -203..265, tabs, options, close and portrait all
    /// inside -640..640 x -360..360; the PassportOpen slide-in (Panel y 824 to 25 over 0.25 s) is cropped as on a
    /// monitor.
    /// </summary>
    private void Crop(Canvas canvas)
    {
        if (crop != null && crop.gameObject == canvas.gameObject)
            return;
        Uncrop();
        if (!canvas.TryGetComponent(out RectMask2D _))
            crop = canvas.gameObject.AddComponent<RectMask2D>();
    }

    private void Uncrop()
    {
        if (crop != null)
            UnityEngine.Object.Destroy(crop);
        crop = null;
    }
}

/// <summary>
/// Per-frame driver for hand-held books: poses the open guidebook at the hand after its own
/// camera-locked pose (A/Guidebook.cs:176 LateUpdate, :180-181), re-poses books just before rendering so
/// they do not trail the tracked hand, and turns pages when the free hand swipes across the book.
/// Runs after ui.world (31000) has placed the passport canvas for the frame.
/// </summary>
[DefaultExecutionOrder(31010)]
internal sealed class HandBookRuntime : MonoBehaviour
{
    private const float TriggerBlock = 0.5f;

    private readonly PageSwipe swipe = new();

    // #432: sees only the frames the hand's pose kept the passport's page from turning.
    private readonly PageSwipe refused = new();
    private bool turnDue;
    private bool turnTold;
    private float flippedAt = float.NegativeInfinity;
    private readonly AnalogButton closeTrigger = new(0.6f, 0.4f);
    private UnityEngine.Object lastBook;
    private bool passportWasOpen;

    public static void Create()
    {
        var go = new GameObject("PeakXR_HandBook");
        DontDestroyOnLoad(go);
        go.AddComponent<HandBookRuntime>();
    }

    private void OnEnable() => LatePose.Posed += OnBeforeRender;

    private void OnDisable() => LatePose.Posed -= OnBeforeRender;

    private void LateUpdate()
    {
        var rig = VRRig.Instance;
        HeldPassport.Update(VRSession.Active);
        if (!VRSession.Active || rig == null || rig.Head == null)
        {
            passportWasOpen = false;
            HeldPassport.HideWhileOpen(false);
            HandBook.RestoreGuidebookScale();
            HandBook.DrawAsPage(null);
            Forget();
            PassportPoke.Reset();
            PassportOpenHint.Reset();
            return;
        }

        var cfg = PassportFeature.Settings;
        var left = HandBook.BookInLeftHand();
        CloseOnTrigger(left);
        var open = HandBook.OpenGuidebook();
        HandBook.DrawAsPage(open != null ? open.bookTransform : null);
        var guidebook = cfg.GuidebookAtHand.Value ? open : null;
        if (guidebook != null)
            PoseGuidebook(guidebook, rig, left);
        else
            HandBook.EaseGuidebookScaleHome();

        // The passport window wins; it blocks player input, so no guidebook is being read meanwhile.
        var passport =
            HandBook.PassportOpen
            && cfg.PassportAtHand.Value
            && UIWorldRuntime.Ready
            && HandBook.PassportCanvas != null;
        // Open at the hand, the page stands in for the closed passport in the same fist.
        HeldPassport.HideWhileOpen(passport);
        PassportOpenHint.Tick(rig, left);
        UnityEngine.Object book = passport ? PassportManager.instance : guidebook;
        // Try-on by touch: the free hand pokes a cosmetic cell (swipe setting or not).
        if (passport)
            PassportPoke.Tick(
                rig,
                PassportManager.instance,
                HandBook.PassportCanvas.transform,
                !left
            );
        else
            PassportPoke.Reset();
        if (book == null || !cfg.SwipeToFlip.Value)
        {
            Forget();
            return;
        }
        if (book != lastBook)
        {
            Forget();
            lastBook = book;
        }

        Vector3 position;
        Quaternion rotation;
        if (passport)
        {
            var rect = (RectTransform)HandBook.PassportCanvas.transform;
            position = rect.TransformPoint(rect.rect.center);
            rotation = rect.rotation;
        }
        else if (!HandBook.TryPose(rig, left, false, out position, out rotation))
            return;

        var half = HandBook.HalfExtents(passport);
        swipe.HalfWidth = half.x;
        swipe.HalfHeight = half.y;
        refused.HalfWidth = half.x;
        refused.HalfHeight = half.y;

        var freeLeft = !left;
        var free = rig.Hand(freeLeft);
        if (free == null)
            return;
        var local = Quaternion.Inverse(rotation) * (free.position - position);
        // The laser hand is busy with its own press. A pointing index presses a cell (PassportPoke), it does not turn
        // the page. A closing grip reaches for the book's edge or tray, which the open spread's swipe zone covers (the
        // open guidebook takes no second hand, ItemHoldInfo.BookPosedAway, so no join outlasts it).
        bool laser = VRInput.Hand(freeLeft).Trigger > TriggerBlock;
        bool pose =
            VRInput.Hand(freeLeft).Grip > TriggerBlock
            || (passport && PassportPoke.Pointing(freeLeft));
        var at = local.ToNumerics();
        float now = Time.unscaledTime;
        var dir = swipe.Update(at, laser || pose, Time.unscaledDeltaTime);
        // #432: a second detector fed only the frames the pose blocked the passport (not the laser's, and not the dead
        // time after a flip, when no stroke turns a page): a whole stroke there would have turned the page, so the
        // hand is told why it did not, once per opening (a pointing hand moving between cells strokes sideways too).
        bool unseen = !(passport && pose && !laser && now - flippedAt >= swipe.Cooldown);
        if (refused.Update(at, unseen, Time.unscaledDeltaTime) != 0 && !turnTold)
            turnDue = true;
        if (
            turnDue
            && Affordance.Inform(
                freeLeft,
                free.position,
                DenyReason.Coach,
                DenyHint.At(free.position),
                DenyText.OpenHandToTurn,
                forceText: true
            )
        )
        {
            turnDue = false;
            turnTold = true;
            Plugin.Log.LogDebug("[ui.passport] told the free hand to open for a page turn");
        }
        if (dir == 0)
            return;
        flippedAt = now;
        if (HandBook.FlipPage(dir))
            UIHaptics.Play(freeLeft, HapticVocabulary.Tick);
        // Past the cover: a dull bump instead of the flip tick, like a book that has no more pages that way.
        else
            Affordance.EndStop(freeLeft);
    }

    /// <summary>
    /// The trigger that opened the passport closes it again. It opened through the item's use
    /// (A/Action_Passport.cs:5 <c>ToggleOpen</c>), but the open window blocks item use, so vanilla never sees the
    /// second press. Only a fresh press on the book hand while it was already open, and not one the laser spends on
    /// the passport's own controls.
    /// </summary>
    private void CloseOnTrigger(bool left)
    {
        closeTrigger.Update(VRInput.Hand(left).Trigger, Time.unscaledDeltaTime);
        bool open = HandBook.PassportOpen;
        if (
            open
            && passportWasOpen
            && closeTrigger.Pressed
            && !(LaserPointer.Over != null && LaserPointer.OverLeft == left)
        )
        {
            PassportManager.instance.ToggleOpen();
            UIHaptics.Play(left, HapticVocabulary.Tick);
        }
        passportWasOpen = open;
    }

    private static void OnBeforeRender()
    {
        var rig = VRRig.Instance;
        if (!VRSession.Active || rig == null || rig.Head == null)
            return;
        var cfg = PassportFeature.Settings;
        var left = HandBook.BookInLeftHand();

        if (cfg.GuidebookAtHand.Value)
        {
            var guidebook = HandBook.OpenGuidebook();
            if (guidebook != null)
                PoseGuidebook(guidebook, rig, left);
        }

        var canvas = HandBook.PassportCanvas;
        if (
            cfg.PassportAtHand.Value
            && UIWorldRuntime.Ready
            && canvas != null
            && HandBook.PassportOpen
            && WorldCanvases.IsConverted(canvas)
            && HandBook.TryPose(
                rig,
                left,
                true,
                out var position,
                out var rotation,
                out float scale
            )
            // The canvas stays at the width Place set this frame: a pose for another size would sit the page off it.
            && Mathf.Abs(scale - HandBook.PassportScale) <= 0.01f * HandBook.PassportScale
        )
            canvas.transform.SetPositionAndRotation(
                HandBook.PivotFor(
                    (RectTransform)canvas.transform,
                    position,
                    rotation,
                    cfg.PassportWidth.Value * HandBook.PassportScale
                ),
                rotation
            );
    }

    /// <summary>Only the local holder's book is moved (vanilla checks the same, A/Guidebook.cs:178); the
    /// page keeps rendering through its own camera into the render texture.</summary>
    private static void PoseGuidebook(Guidebook guidebook, VRRig rig, bool left)
    {
        var book = guidebook.bookTransform;
        if (
            book != null
            && HandBook.GuidebookTarget(
                rig,
                left,
                guidebook,
                out var position,
                out var rotation,
                out float scale
            )
        )
        {
            // Scaled first: the target already places the centre at this scale.
            HandBook.ApplyGuidebookScale(guidebook, scale);
            book.SetPositionAndRotation(position, rotation);
        }
        // No hand pose (no tracked hand this frame): the game's own reading pose takes the book, at its own size.
        else if (book != null)
            HandBook.RestoreGuidebookScale();
    }

    private void Forget()
    {
        swipe.Reset();
        refused.Reset();
        turnDue = false;
        turnTold = false;
        flippedAt = float.NegativeInfinity;
        lastBook = null;
    }
}
