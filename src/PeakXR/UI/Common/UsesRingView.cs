using PeakXR.Core;
using PeakXR.UI.World;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace PeakXR.UI.Common;

/// <summary>
/// One drawn uses/fuel ring (Core <see cref="UsesRing"/>): a mesh in its parent's XY plane, one unit across, seen
/// from -Z (as a world canvas or a <c>SlotGhosts</c> quad), drawn over everything at the hand-UI order. The caller
/// places and scales its <see cref="Transform"/>; <see cref="Show"/> rewrites the mesh only when the value moves.
/// It draws in the flat hotbar fuel bar's palette (fill, track, outline) once a HUD exists, today's grey and dark
/// look until then. Both edges stay dark (<see cref="UsesRing.Halo"/>) whatever the palette, so the pale game colours
/// still stand off sand and snow. Shared by the held-item gauge, the belt slots, the wrist jetpack gauge and any later panel that
/// lists items.
/// </summary>
internal sealed class UsesRingView
{
    /// <summary>Fallback for the spent part: a mid grey between the dark rims, so an empty ring reads on dark and
    /// bright alike.</summary>
    private static readonly Color32 FallbackTrack = new(140, 140, 140, 200);

    /// <summary>Fallback when the HUD's fuel bar colour is not readable (no HUD yet).</summary>
    private static readonly Color32 FallbackFill = new(255, 190, 70, 255);

    /// <summary>Fallback for both rims: near black.</summary>
    private static readonly Color32 FallbackRim = new(15, 15, 15, 255);

    /// <summary>Vertices per boundary: inner rim, band and outer rim, each an inner and outer pair, so each strip
    /// keeps its own colour.</summary>
    private const int PerBoundary = 6;

    /// <summary>Radius (share of the outer) of each vertex of a boundary.</summary>
    private static readonly float[] Radii =
    [
        UsesRing.Inner,
        UsesRing.BandInner,
        UsesRing.BandInner,
        UsesRing.BandOuter,
        UsesRing.BandOuter,
        1f,
    ];

    private static Texture2D profile;
    private static float edgeValue = 1f;

    /// <summary>The outer edge's colour as drawn: the rim colour times the profile's grey there (self-test).</summary>
    internal static Color DrawnEdge
    {
        get
        {
            Color c = rim;
            return new Color(c.r * edgeValue, c.g * edgeValue, c.b * edgeValue, c.a);
        }
    }
    private static Material material;
    private static Color32 fill = FallbackFill;
    private static Color32 track = FallbackTrack;
    private static Color32 rim = FallbackRim;

    /// <summary>Bumped when the HUD's fuel colours are read, so a ring drawn with the fallback redraws.</summary>
    private static int fillVersion;

    private readonly GameObject go;
    private readonly Mesh mesh;
    private readonly Vector3[] vertices = new Vector3[UsesRing.Boundaries * PerBoundary];
    private readonly Color32[] colors = new Color32[UsesRing.Boundaries * PerBoundary];
    private float shown = -1f;
    private float shownAlpha = 1f;
    private int drawnFill = -1;

    /// <summary>A ring under <paramref name="parent"/>, sorted at <paramref name="order"/> among the hand UI (the belt
    /// draws it under its slot ring).</summary>
    public UsesRingView(string name, Transform parent, int order = DrawOrder.HandUi)
    {
        EnsureShared();
        mesh = new Mesh { name = name };
        mesh.MarkDynamic();
        var uvs = new Vector2[vertices.Length];
        for (int b = 0; b < UsesRing.Boundaries; b++)
        {
            // u is the share across the whole band, so only its two outer edges fade and darken (UsesRing.Texel).
            for (int v = 0; v < PerBoundary; v++)
                uvs[PerBoundary * b + v] = new Vector2(
                    (Radii[v] - UsesRing.Inner) / (1f - UsesRing.Inner),
                    0.5f
                );
        }
        var triangles = new int[(UsesRing.Boundaries - 1) * 3 * 6];
        for (int b = 0, t = 0; b < UsesRing.Boundaries - 1; b++)
        {
            for (int strip = 0; strip < 3; strip++, t += 6)
            {
                int i = PerBoundary * b + 2 * strip;
                int next = i + PerBoundary;
                triangles[t] = i;
                triangles[t + 1] = i + 1;
                triangles[t + 2] = next + 1;
                triangles[t + 3] = i;
                triangles[t + 4] = next + 1;
                triangles[t + 5] = next;
            }
        }
        mesh.vertices = vertices;
        mesh.colors32 = colors;
        mesh.uv = uvs;
        mesh.triangles = triangles;
        mesh.bounds = new Bounds(Vector3.zero, new Vector3(1f, 1f, 0.01f));
        go = UIMaterials.MeshObject(name, mesh, material, parent);
        // Hand-UI order (OnTop's rule): after smoke, under the comfort overlays.
        go.GetComponent<Renderer>().sortingOrder = order;
        go.SetActive(false);
    }

    public Transform Transform => go.transform;

    /// <summary>Drawn now: active in the hierarchy with a value (self-test).</summary>
    public bool Drawn => go != null && go.activeInHierarchy && shown >= 0f;

    /// <summary>The value drawn, or -1 for none.</summary>
    public float Value => shown;

    /// <summary>A menu or the laser pointer is up (as the second-grip ring, #252): rings drawn over everything
    /// would sit on the menu, so they hide.</summary>
    public static bool MenuOpen
    {
        get
        {
            var gui = GUIManager.instance;
            return LaserPointer.Showing
                || (gui != null && (gui.windowBlockingInput || gui.wheelActive));
        }
    }

    /// <summary>Shows <paramref name="fraction"/> (0 to 1) at <paramref name="alpha"/>, or hides the ring for a
    /// negative value.</summary>
    public void Show(float fraction, float alpha = 1f)
    {
        if (go == null)
            return;
        bool on = fraction >= 0f;
        if (go.activeSelf != on)
            go.SetActive(on);
        if (!on)
        {
            shown = -1f;
            return;
        }
        Fill();
        if (
            !UsesRing.NeedsRedraw(shown, fraction)
            && Mathf.Abs(alpha - shownAlpha) < 0.01f
            && drawnFill == fillVersion
        )
            return;
        shown = fraction;
        shownAlpha = alpha;
        drawnFill = fillVersion;
        Rebuild(fraction, alpha);
    }

    public void Destroy()
    {
        if (go != null)
            Object.Destroy(go);
        if (mesh != null)
            Object.Destroy(mesh);
    }

    private void Rebuild(float fraction, float alpha)
    {
        var fillColor = fill;
        var trackColor = track;
        var rimColor = rim;
        fillColor.a = (byte)(fillColor.a * alpha);
        trackColor.a = (byte)(trackColor.a * alpha);
        rimColor.a = (byte)(rimColor.a * alpha);
        for (int b = 0; b < UsesRing.Boundaries; b++)
        {
            float a = UsesRing.Turn(b, fraction) * 2f * Mathf.PI;
            // Clockwise from the top as seen from -Z: +Y is up, +X to the viewer's right.
            var dir = new Vector3(Mathf.Sin(a), Mathf.Cos(a), 0f) * 0.5f;
            int o = PerBoundary * b;
            for (int v = 0; v < PerBoundary; v++)
                vertices[o + v] = dir * Radii[v];
            var c = UsesRing.IsFill(b, fraction) ? fillColor : trackColor;
            colors[o] = colors[o + 1] = colors[o + 4] = colors[o + 5] = rimColor;
            colors[o + 2] = colors[o + 3] = c;
        }
        mesh.vertices = vertices;
        mesh.colors32 = colors;
    }

    /// <summary>The flat hotbar's fuel bar palette, read once a HUD exists: the fill
    /// (<c>InventoryItemUI.fuelBarFill</c>), the track (the first other <see cref="Image"/> under <c>fuelBar</c>) and
    /// the rims (the last one, the bar's outline), each in the game's RGB at today's alpha. Until then, and for any
    /// part the bar lacks, today's look; the rings drawn with it redraw once read.</summary>
    private static void Fill()
    {
        if (fillVersion > 0)
            return;
        var gui = GUIManager.instance;
        var cell = gui != null && gui.items != null && gui.items.Length > 0 ? gui.items[0] : null;
        if (cell == null || cell.fuelBarFill == null)
            return;
        var c = cell.fuelBarFill.color;
        fill = new Color(c.r, c.g, c.b, 1f);
        fillVersion = 1;
        // Inactive while the slot holds no fuel item (InventoryItemUI.TrySetFuel), so include inactive children.
        var images = cell.fuelBar != null ? cell.fuelBar.GetComponentsInChildren<Image>(true) : [];
        Image first = null,
            last = null;
        foreach (var image in images)
        {
            if (image == cell.fuelBarFill)
                continue;
            if (first == null)
                first = image;
            last = image;
        }
        // Game RGB at today's alphas, as the fill: a faint game track would hide an empty ring over snow.
        if (first != null)
            track = new Color(first.color.r, first.color.g, first.color.b, FallbackTrack.a / 255f);
        if (last != null && last != first)
            rim = new Color(last.color.r, last.color.g, last.color.b, 1f);
        else
            Plugin.Log.LogWarning(
                "[ui.uses-ring] the HUD fuel bar has no separate outline image: rims (and track if none) stay default"
            );
    }

    /// <summary>The band profile texture and the one material every ring shares: alpha-blended, vertex-coloured
    /// (<c>UI/Default</c>, as the belt slots), no depth test.</summary>
    private static void EnsureShared()
    {
        if (profile == null)
        {
            const int width = 64;
            profile = new Texture2D(width, 1, TextureFormat.RGBA32, mipChain: true)
            {
                name = "PeakXR.UsesRing",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
            };
            var pixels = new Color32[width];
            for (int x = 0; x < width; x++)
            {
                UsesRing.Texel((x + 0.5f) / width, out float value, out float alpha);
                byte v = (byte)(255 * value);
                pixels[x] = new Color32(v, v, v, (byte)(255 * alpha));
                if (x == (int)(UsesRing.Halo * 0.5f * width))
                    edgeValue = v / 255f;
            }
            profile.SetPixels32(pixels);
            profile.Apply(updateMipmaps: true, makeNoLongerReadable: true);
        }
        if (material == null)
        {
            var shader = Shader.Find("UI/Default");
            if (shader == null)
                shader = Shader.Find("Sprites/Default");
            material = new Material(shader)
            {
                name = "PeakXR_UsesRing",
                mainTexture = profile,
                renderQueue = 3002,
            };
            material.SetInt("unity_GUIZTestMode", (int)CompareFunction.Always);
        }
    }
}
