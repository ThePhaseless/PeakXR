using System.Collections.Generic;
using PeakXR.Core;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.UI.ProceduralImage;

namespace PeakXR.UI.Menu;

/// <summary>
/// The flight screen (prefab LoadingScreen) as a planetarium: its polar grid becomes a sky far ahead with its stars
/// on a dome, the globe floats larger in depth, and the plane flies a tilted orbit round it. The orbit is the game's
/// own: <c>LoadingScreenAnimation.planeRotation</c> (A/LoadingScreenAnimation.cs:10) gets its z angle from the load
/// progress every Update (:50, between <c>planeRotationMinMax</c> 30 and -30, the top of the globe); only a tilt is
/// added after it, top toward the viewer, so that arc flies in front of the globe. Anything on the far half fades, so
/// it never shows through the globe. The plane grows to <see cref="LoadingLooks.PlaneShare"/> of the globe: drawn at
/// its own size it is a speck once the screen is fitted. The question marks that take its place, the route line and
/// the route's end dots grow with it, so they keep the proportions of the flat screen, and the LOADING arc runs just
/// over them. Nothing is renamed or reparented, since the Animator binds by path. Offsets are written once at adoption;
/// the tilt, the fade and the plane's size every frame, because the game rewrites that rotation every frame and the
/// Animator may write the scale.
/// </summary>
internal sealed class LoadingPlanetarium
{
    // How far ahead the grid sky hangs, in metres.
    internal const float SkyMeters = 12f;

    // Half the view the sky disc spans each side.
    internal const float SkyHalfAngle = 55f;

    // Tilt of the orbit plane: its top comes toward the viewer.
    internal const float OrbitTilt = LoadingLooks.OrbitTilt;

    // The Animator's states (controller LoadingScreenPlane).
    private static readonly int InState = Animator.StringToHash("LoadingScreenPlaneIn");
    private static readonly int LoopState = Animator.StringToHash("LoadingScreenPlaneLoop");
    private static readonly int OutState = Animator.StringToHash("LoadingScreenPlaneOut");

    private Transform grid;
    private Vector3 gridScale;
    private Vector3 gridPosition;
    private Vector3 gridScaleSet;
    private bool skySet;
    private Vector2 skyCentre;
    private readonly List<Transform> stars = new();
    private readonly List<float> starZ = new();
    private Transform questionMarks;
    private Animator animator;
    private readonly List<Transform> routeParts = new();
    private readonly List<ProceduralImage> routeLines = new();
    private CircularTextMeshPro arc;
    private float arcRadius;
    private readonly List<Graphic> orbiting = new();
    private readonly List<Vector3> orbitLocal = new();
    private readonly List<float> orbitAlpha = new();
    private float orbitRadius;
    private RectTransform plane;
    private float planeK = 1f;
    private Vector3 planeScale;
    private Vector3 planeScaleSet;
    private LoadingScreenAnimation animation;
    private readonly List<GameObject> extraLand = new();
    private Transform bar;
    private readonly List<Image> extraImages = new();
    private Image landImage;
    private RectTransform globeWater;

    /// <summary>How far ahead the grid sky hangs (self-test): 0 until it is hung.</summary>
    internal float SkyDistance => skySet ? SkyMeters : 0f;

    /// <summary>One of the game's stars on the grid sky, the style the star sphere copies; null without one.</summary>
    internal Image StarStyle { get; private set; }

    /// <summary>How wide <see cref="StarStyle"/> looks from the eye, in radians; 0 without one.</summary>
    internal float StarAngle { get; private set; }

    /// <summary>World centre of the drawn sky disc (self-test); meaningful only while <see cref="SkyDistance"/> is
    /// above 0.</summary>
    internal Vector3 SkyCentre => grid != null ? grid.TransformPoint(skyCentre) : Vector3.zero;

    /// <summary>Which thirds of the globe have land placed in them, from the game's land and the added patches
    /// (self-test). It checks placement only (where each image's land should sit, from Core
    /// <see cref="LoadingLooks.LandPoint"/>), not that the land is drawn there:
    /// bit 0 bottom, bit 1 middle, bit 2 top.</summary>
    internal int LandThirds()
    {
        if (globeWater == null || landImage == null)
            return 0;
        var radius = globeWater.rect.width * 0.5f;
        if (radius < 1e-3f)
            return 0;
        var mask = ThirdBit(landImage.transform, radius);
        foreach (var land in extraLand)
            if (land != null)
                mask |= ThirdBit(land.transform, radius);
        return mask;
    }

    private static int ThirdBit(Transform t, float radius)
    {
        var p = t.localPosition / radius;
        var land = LoadingLooks.LandPoint(p.x, p.y, t.localEulerAngles.z, t.localScale.y);
        return 1 << (LoadingLooks.LandThird(land.Y) + 1);
    }

    /// <summary>The globe's width seen from <paramref name="eye"/>, in degrees (self-test); 0 without one.</summary>
    internal float GlobeDegrees(Vector3 eye)
    {
        if (globeWater == null)
            return 0f;
        var half = globeWater.rect.width * 0.5f * Mathf.Abs(globeWater.lossyScale.x);
        var d = Vector3.Distance(eye, globeWater.position);
        return d > 1e-3f ? 2f * Mathf.Atan(half / d) * Mathf.Rad2Deg : 0f;
    }

    /// <summary>The globe as drawn (self-test): the game's Earth, which its Animator brings up to the pivot.</summary>
    internal Transform Earth { get; private set; }

    /// <summary>Whether all the globe's added land is up (self-test).</summary>
    internal bool HasExtraLand =>
        extraLand.Count > 0 && extraLand[0] != null && extraLand[0].activeInHierarchy;

    /// <summary>The grid sky (self-test), null outside the flight screen.</summary>
    internal Transform Grid => grid;

    /// <summary>The plane's orbit pivot (self-test), null outside the flight screen.</summary>
    internal Transform Pivot { get; private set; }

    /// <summary>The plane's graphic (self-test), null without one.</summary>
    internal Graphic PlaneGraphic { get; private set; }

    /// <summary>The first question mark, the largest (self-test), null without one.</summary>
    internal RectTransform QuestionMark { get; private set; }

    /// <summary>The first question mark's width from <paramref name="eye"/> in degrees (self-test); 0 until the
    /// Animator pops it in.</summary>
    internal float MarkDegrees(Vector3 eye)
    {
        if (QuestionMark == null || !QuestionMark.gameObject.activeInHierarchy)
            return 0f;
        var half = QuestionMark.rect.width * 0.5f * Mathf.Abs(QuestionMark.lossyScale.x);
        return 2f * Mathf.Atan(half / Vector3.Distance(eye, QuestionMark.position)) * Mathf.Rad2Deg;
    }

    /// <summary>How far along the route the game has the plane (self-test).</summary>
    internal float FillNow => animation != null ? animation.fillAmount : 0f;

    /// <summary>The plane's width over the globe's (the orbit's diameter) as drawn now (self-test), 0 without one.</summary>
    internal float PlaneShareNow =>
        plane != null && orbitRadius > 1e-3f
            ? plane.rect.width * Mathf.Abs(plane.localScale.x) / (2f * orbitRadius)
            : 0f;

    /// <summary>Finds the grid, the plane pivot and the question marks, and takes the grid's graphics out of
    /// <paramref name="kept"/> so the screen fits, grows and spreads without them. A missing part is logged and
    /// skipped.</summary>
    public void Find(Canvas canvas, List<Graphic> kept)
    {
        var root = canvas.transform;
        grid = root.Find("Grid");
        Earth = root.Find("Earth");
        bar = root.Find("Bar");
        animation = canvas.GetComponentInChildren<LoadingScreenAnimation>(true);
        Pivot = animation != null ? animation.planeRotation : null;
        questionMarks = Pivot != null ? Pivot.Find("QuestionMarks") : null;
        QuestionMark = questionMarks != null ? questionMarks.Find("?1") as RectTransform : null;
        animator = canvas.GetComponentInParent<Animator>(true);
        if (grid == null || Pivot == null || questionMarks == null)
            Plugin.Log.LogInfo(
                $"[ui.menu] planetarium: grid {grid != null}, plane pivot {Pivot != null}, question marks "
                    + $"{questionMarks != null}; the missing parts stay flat"
            );
        if (grid != null)
            kept.RemoveAll(g => g == null || g.transform.IsChildOf(grid));
    }

    /// <summary>Which part of its clip the flight screen plays and how many seconds into it: None without one, also
    /// once the game has destroyed it. Allocation-free.</summary>
    public FlightPart Clip(out float seconds)
    {
        seconds = 0f;
        if (animator == null || !animator.isActiveAndEnabled)
            return FlightPart.None;
        var state = animator.GetCurrentAnimatorStateInfo(0);
        seconds = state.normalizedTime * state.length;
        var name = state.shortNameHash;
        return name == InState ? FlightPart.In
            : name == LoopState ? FlightPart.Loop
            : name == OutState ? FlightPart.Out
            : FlightPart.None;
    }

    /// <summary>How far <paramref name="g"/> still has to rise to its resting place, in its canvas root's units: the
    /// Animator brings the Earth and the progress ring (Bar) up about 600 units to the orbit pivot in the screen's
    /// first second, so a fit at adoption would size the screen for an edge that is gone a second later. Zero for
    /// anything else.</summary>
    public float RiseLeft(Transform g)
    {
        if (Pivot == null)
            return 0f;
        // shortcut: both are taken to rest on the pivot (the Earth settles within 20 units, the ring about 55
        // under); measure their rest if the art changes.
        if (Earth != null && g.IsChildOf(Earth))
            return PointIn(Pivot, Earth.parent).y - Earth.localPosition.y;
        if (bar != null && g.IsChildOf(bar))
            return PointIn(Pivot, bar.parent).y - bar.localPosition.y;
        return 0f;
    }

    /// <summary>The globe's centre in <paramref name="root"/>'s units: the plane's orbit pivot (PlanePivot), the one
    /// centre the game draws its grid, orbit and globe round. Not the Earth itself: its Animator brings it up from
    /// about 600 units under the pivot to the pivot in the screen's first second, so it is still low at adoption.
    /// Null without a pivot.</summary>
    public Vector2? GlobeCenter(Transform root) => Pivot != null ? PointIn(Pivot, root) : null;

    /// <summary>Hangs the grid as the sky, domes its stars, grows the plane and the route and caches the orbiting
    /// graphics. Runs once, after the globe is fitted (<paramref name="layout"/>) and the text grown.</summary>
    public void Adopt(Transform root, LoadingLayout layout, float panelDistance, float eyeHeight)
    {
        AddExtraLand(root);
        HugRoute(root);
        var mpu = layout.MetersPerUnit;
        if (mpu <= 0f)
            return;
        if (grid is RectTransform rt && rt.TryGetComponent<Image>(out var image))
        {
            var drawn = LoadingSpace.Drawn(image, rt.rect, rt.pivot);
            var k = LoadingLooks.SkyScale(
                drawn.width * ScaleIn(rt, root),
                mpu,
                SkyMeters,
                SkyHalfAngle
            );
            gridScale = rt.localScale;
            gridPosition = rt.localPosition;
            rt.localScale = gridScale * k;
            gridScaleSet = rt.localScale;
            skySet = true;
            // The drawn disc's centre (not the pivot) straight ahead at eye height, SkyMeters away.
            skyCentre = drawn.center;
            var centre = rt.localRotation * Vector3.Scale(rt.localScale, drawn.center);
            rt.localPosition = new Vector3(
                -layout.CenterX / mpu - centre.x,
                (eyeHeight - layout.CenterHeight) / mpu - centre.y,
                gridPosition.z + (SkyMeters - panelDistance) / mpu
            );
            // Stars nearer the rim come toward the viewer: a dome, not a flat disc.
            var radius = drawn.width * 0.5f;
            for (int i = 0; i < rt.childCount && radius > 0f; i++)
            {
                var star = rt.GetChild(i);
                var p = star.localPosition;
                var r = Mathf.Min(
                    new Vector2(p.x - drawn.center.x, p.y - drawn.center.y).magnitude / radius,
                    1f
                );
                stars.Add(star);
                starZ.Add(p.z);
                if (
                    StarStyle == null
                    && star.TryGetComponent<Image>(out var look)
                    && look.sprite != null
                )
                {
                    StarStyle = look;
                    // From the parent chain: an Animator may pop the star itself in from scale 0.
                    StarAngle =
                        look.rectTransform.rect.width
                        * ScaleIn(star.parent, root)
                        * mpu
                        / SkyMeters;
                }
                star.localPosition = new Vector3(p.x, p.y, p.z - 0.5f * radius * r * r);
            }
        }
        if (Pivot == null)
            return;
        plane = Pivot.Find("Plane") as RectTransform;
        orbitRadius = plane != null ? plane.localPosition.magnitude : 0f;
        if (plane != null)
        {
            PlaneGraphic = plane.GetComponent<Graphic>();
            // The plane flies on the globe's rim, so the orbit's diameter is the globe's. Its own scale is left out:
            // the game's Animator pops it in from 0.
            planeK = LoadingLooks.PlaneScale(plane.rect.width, 2f * orbitRadius);
            planeScale = plane.localScale;
            plane.localScale = planeScaleSet = planeScale * planeK;
            GrowRoute();
        }
        Pivot.GetComponentsInChildren(true, orbiting);
        foreach (var g in orbiting)
        {
            orbitLocal.Add(PointIn(g.transform, Pivot));
            orbitAlpha.Add(-1f);
        }
        if (plane == null)
            Plugin.Log.LogInfo(
                "[ui.menu] planetarium: no Plane under the pivot; nothing fades on the orbit"
            );
        else
            LogOrbit(plane.localPosition);
    }

    /// <summary>The LOADING text has grown about the globe's centre to be readable, which also threw its arc far over the
    /// route: back to just over it, with the letters as large (<see cref="LoadingLooks.ArcRadius"/>).</summary>
    private void HugRoute(Transform root)
    {
        arc = root.GetComponentInChildren<CircularTextMeshPro>(true);
        if (arc == null)
            return;
        arcRadius = arc.Radius;
        arc.Radius = LoadingLooks.ArcRadius(arcRadius, arc.transform.localScale.y);
    }

    /// <summary>The question marks, the route's two dots and its line (Bar and Bar Fill, rings of BorderWidth 7.2 on a
    /// 2100-unit rect, a hair on the fitted globe) as much larger as the plane. The Animator writes the question marks'
    /// position and each mark's own scale, not these.</summary>
    private void GrowRoute()
    {
        routeParts.Add(questionMarks);
        if (bar != null)
        {
            routeParts.Add(bar.Find("BarStart"));
            routeParts.Add(bar.Find("BarEnd"));
            bar.GetComponentsInChildren(true, routeLines);
        }
        routeParts.RemoveAll(t => t == null);
        foreach (var part in routeParts)
            part.localScale *= planeK;
        foreach (var line in routeLines)
            line.BorderWidth *= planeK;
    }

    /// <summary>The flat screen only ever shows the globe's top, so the game's land art (Earth/Water/Land, mirrored,
    /// over the upper part) leaves the bottom bare water. Turned, smaller copies (Core
    /// <see cref="LoadingLooks.ExtraLand"/>) go under the same mask (Earth/Water's Mask clips them to the globe) as
    /// the southern land, their shadows still falling the original's way. Added beside the original under a new
    /// name: nothing the Animator binds moves.</summary>
    private void AddExtraLand(Transform root)
    {
        var land = root.Find("Earth/Water/Land");
        // Without the globe's mask a copy would hang off the globe instead of being clipped to it.
        if (
            land == null
            || land.parent is not RectTransform water
            // A Mask clips to the round water sprite; a RectMask2D would clip to its square.
            || !water.TryGetComponent<Mask>(out _)
            || !land.TryGetComponent(out landImage)
        )
        {
            Plugin.Log.LogInfo(
                "[ui.menu] planetarium: no masked Earth/Water/Land image; only the globe's top has land"
            );
            return;
        }
        globeWater = water;
        var radius = water.rect.width * 0.5f;
        var index = land.GetSiblingIndex();
        foreach (var patch in LoadingLooks.ExtraLand)
        {
            var copy = Object.Instantiate(land.gameObject, water, false);
            copy.name = "Land (PeakXR)";
            // Right after the original, so anything drawn over the land still draws over these.
            copy.transform.SetSiblingIndex(++index);
            extraLand.Add(copy);
            extraImages.Add(copy.GetComponent<Image>());
            var t = copy.transform;
            var mirror = patch.FlipMirror ? -1f : 1f;
            t.SetLocalPositionAndRotation(
                new Vector3(patch.X * radius, patch.Y * radius, land.localPosition.z),
                Quaternion.Euler(0f, 0f, land.localEulerAngles.z + patch.TurnDeg)
            );
            t.localScale = new Vector3(
                land.localScale.x * patch.Scale * mirror,
                land.localScale.y * patch.Scale,
                land.localScale.z
            );
            foreach (var shadow in copy.GetComponents<Shadow>())
            {
                // An Outline's offsets are symmetric about the art: left as they are.
                if (shadow is Outline)
                    continue;
                var d = shadow.effectDistance;
                Vector2 parent =
                    land.localRotation * Vector3.Scale(land.localScale, new Vector3(d.x, d.y));
                var local = LoadingLooks.LocalOffset(
                    new System.Numerics.Vector2(parent.x, parent.y),
                    t.localEulerAngles.z,
                    t.localScale.x,
                    t.localScale.y
                );
                shadow.effectDistance = new Vector2(local.X, local.Y);
            }
        }
    }

    /// <summary>The plane's alpha at the start, middle and end of the load: if the game's arc is the top of the
    /// globe, most of the flight is on the far side.</summary>
    private void LogOrbit(Vector3 plane)
    {
        if (animation == null || orbitRadius < 1e-3f)
            return;
        var range = animation.planeRotationMinMax;
        float At(float fill) =>
            LoadingLooks.OrbitAlpha(
                (Quaternion.Euler(OrbitTilt, 0f, Mathf.Lerp(range.x, range.y, fill)) * plane).z
                    / orbitRadius
            );
        Plugin.Log.LogInfo(
            $"[ui.menu] planetarium: sky {SkyMeters:0} m, {stars.Count} star(s) domed, plane orbit radius "
                + $"{orbitRadius:0} units, angles {range.x:0}..{range.y:0}, plane alpha {At(0f):0.00}/{At(0.5f):0.00}/{At(1f):0.00} "
                + $"at fill 0/0.5/1, plane grown x{planeK:0.00}"
        );
    }

    /// <summary>Each frame: tilt the game's orbit and fade what is on its far side. Allocation-free.</summary>
    public void Tick()
    {
        // The southern land follows the north's colour and fade, whoever writes them.
        if (landImage != null)
        {
            var c = landImage.color;
            var a = landImage.canvasRenderer.GetAlpha();
            for (int i = 0; i < extraImages.Count; i++)
            {
                var image = extraImages[i];
                if (image == null)
                    continue;
                if (image.color != c)
                    image.color = c;
                if (!Mathf.Approximately(image.canvasRenderer.GetAlpha(), a))
                    image.canvasRenderer.SetAlpha(a);
            }
        }
        if (Pivot == null)
            return;
        // Unity's ZXY order with y = 0 is Rx * Rz, so the game's z angle reads back unchanged on a frame it skips.
        var rotation = Quaternion.Euler(OrbitTilt, 0f, Pivot.localEulerAngles.z);
        Pivot.localRotation = rotation;
        if (plane != null && plane.localScale != planeScaleSet)
        {
            // The Animator wrote the scale: grow what it wrote.
            planeScale = plane.localScale;
            plane.localScale = planeScaleSet = planeScale * planeK;
        }
        if (orbitRadius < 1e-3f)
            return;
        for (int i = 0; i < orbiting.Count; i++)
        {
            var g = orbiting[i];
            if (g == null)
                continue;
            var a = LoadingLooks.OrbitAlpha((rotation * orbitLocal[i]).z / orbitRadius);
            if (Mathf.Abs(a - orbitAlpha[i]) < 0.002f)
                continue;
            orbitAlpha[i] = a;
            g.canvasRenderer.SetAlpha(a);
        }
    }

    /// <summary>Whether the grid still has the scale written at adoption (an Animator may undo it).</summary>
    public bool SkyHolds => grid == null || !skySet || grid.localScale == gridScaleSet;

    /// <summary>Puts the screen back as the game made it; only values still holding ours are restored.</summary>
    public void Undo()
    {
        if (grid != null && skySet)
        {
            if (grid.localScale == gridScaleSet)
                grid.localScale = gridScale;
            grid.localPosition = gridPosition;
        }
        for (int i = 0; i < stars.Count; i++)
            if (stars[i] != null)
            {
                var p = stars[i].localPosition;
                stars[i].localPosition = new Vector3(p.x, p.y, starZ[i]);
            }
        foreach (var part in routeParts)
            if (part != null)
                part.localScale /= planeK;
        foreach (var line in routeLines)
            if (line != null)
                line.BorderWidth /= planeK;
        if (arc != null)
            arc.Radius = arcRadius;
        if (Pivot != null && orbiting.Count > 0)
            Pivot.localEulerAngles = new Vector3(0f, 0f, Pivot.localEulerAngles.z);
        for (int i = 0; i < orbiting.Count; i++)
        {
            var g = orbiting[i];
            if (g != null && Mathf.Abs(g.canvasRenderer.GetAlpha() - orbitAlpha[i]) < 1e-3f)
                g.canvasRenderer.SetAlpha(1f);
        }
        if (plane != null && plane.localScale == planeScaleSet)
            plane.localScale = planeScale;
        foreach (var land in extraLand)
            if (land != null)
            {
                // Out of the screen at once: Destroy waits for the frame's end, and a screen adopted again this frame
                // scans inactive children too.
                land.transform.SetParent(null, false);
                Object.Destroy(land);
            }
        extraLand.Clear();
        extraImages.Clear();
        landImage = null;
        globeWater = null;
        plane = null;
        PlaneGraphic = null;
        StarStyle = null;
        StarAngle = 0f;
        Earth = null;
        bar = null;
        planeK = 1f;
        routeParts.Clear();
        routeLines.Clear();
        arc = null;
        animator = null;
        QuestionMark = null;
        stars.Clear();
        starZ.Clear();
        orbiting.Clear();
        orbitLocal.Clear();
        orbitAlpha.Clear();
        skySet = false;
        orbitRadius = 0f;
        grid = null;
        animation = null;
        questionMarks = null;
        Pivot = null;
    }

    /// <summary>Scale of <paramref name="t"/>'s local units in <paramref name="ancestor"/>'s, from local scales only
    /// (a hidden canvas has world scale 0).</summary>
    private static float ScaleIn(Transform t, Transform ancestor)
    {
        var s = 1f;
        for (var p = t; p != null && p != ancestor; p = p.parent)
            s *= Mathf.Abs(p.localScale.x);
        return s;
    }

    /// <summary><paramref name="t"/>'s position in <paramref name="ancestor"/>'s local space, from local
    /// transforms only.</summary>
    private static Vector3 PointIn(Transform t, Transform ancestor)
    {
        var p = Vector3.zero;
        for (var c = t; c != null && c != ancestor; c = c.parent)
            p = c.localPosition + c.localRotation * Vector3.Scale(c.localScale, p);
        return p;
    }
}
