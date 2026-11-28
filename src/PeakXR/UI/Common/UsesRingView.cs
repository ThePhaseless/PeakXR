using PeakXR.Core;
using PeakXR.UI.World;
using UnityEngine;
using UnityEngine.Rendering;

namespace PeakXR.UI.Common;

/// <summary>
/// One drawn uses/fuel ring (Core <see cref="UsesRing"/>): a mesh in its parent's XY plane, one unit across, seen
/// from -Z (as a world canvas or a <c>SlotGhosts</c> quad), drawn over everything at the hand-UI order. The caller
/// places and scales its <see cref="Transform"/>; <see cref="Show"/> rewrites the mesh only when the value moves.
/// Shared by the held-item gauge, the belt slots, the wrist jetpack gauge and any later panel that lists items.
/// </summary>
internal sealed class UsesRingView
{
    /// <summary>The spent part: a mid grey between the dark rims, so an empty ring reads on dark and bright alike.</summary>
    private static readonly Color32 TrackColor = new(140, 140, 140, 200);

    /// <summary>Fallback when the HUD's fuel bar colour is not readable (no HUD yet).</summary>
    private static readonly Color32 FallbackFill = new(255, 190, 70, 255);

    private static Texture2D profile;
    private static Material material;
    private static Color32 fill = FallbackFill;

    /// <summary>Bumped when the HUD's fuel colour is read, so a ring drawn with the fallback redraws.</summary>
    private static int fillVersion;

    private readonly GameObject go;
    private readonly Mesh mesh;
    private readonly Vector3[] vertices = new Vector3[UsesRing.Boundaries * 2];
    private readonly Color32[] colors = new Color32[UsesRing.Boundaries * 2];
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
            uvs[2 * b] = new Vector2(0f, 0.5f);
            uvs[2 * b + 1] = new Vector2(1f, 0.5f);
        }
        var triangles = new int[(UsesRing.Boundaries - 1) * 6];
        for (int b = 0, t = 0; b < UsesRing.Boundaries - 1; b++, t += 6)
        {
            int i = 2 * b;
            triangles[t] = i;
            triangles[t + 1] = i + 1;
            triangles[t + 2] = i + 3;
            triangles[t + 3] = i;
            triangles[t + 4] = i + 3;
            triangles[t + 5] = i + 2;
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
        var track = TrackColor;
        fillColor.a = (byte)(fillColor.a * alpha);
        track.a = (byte)(track.a * alpha);
        for (int b = 0; b < UsesRing.Boundaries; b++)
        {
            float a = UsesRing.Turn(b, fraction) * 2f * Mathf.PI;
            // Clockwise from the top as seen from -Z: +Y is up, +X to the viewer's right.
            var dir = new Vector3(Mathf.Sin(a), Mathf.Cos(a), 0f) * 0.5f;
            vertices[2 * b] = dir * UsesRing.Inner;
            vertices[2 * b + 1] = dir;
            var c = UsesRing.IsFill(b, fraction) ? fillColor : track;
            colors[2 * b] = colors[2 * b + 1] = c;
        }
        mesh.vertices = vertices;
        mesh.colors32 = colors;
    }

    /// <summary>The flat hotbar's fuel bar colour (<c>InventoryItemUI.fuelBarFill</c>), read once a HUD exists; until
    /// then <see cref="FallbackFill"/>, and the rings drawn with it redraw once it is read.</summary>
    private static void Fill()
    {
        if (fillVersion > 0)
            return;
        var gui = GUIManager.instance;
        var bar =
            gui != null && gui.items != null && gui.items.Length > 0 && gui.items[0] != null
                ? gui.items[0].fuelBarFill
                : null;
        if (bar == null)
            return;
        var c = bar.color;
        fill = new Color(c.r, c.g, c.b, 1f);
        fillVersion = 1;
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
