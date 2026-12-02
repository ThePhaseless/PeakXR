using PeakXR.UI.Common;
using UnityEngine;
using UnityEngine.Rendering;

namespace PeakXR.Interact.Climb;

/// <summary>
/// The chalk ring where a grip would catch: the VR stand-in for the flat game's highlighted climb reticle
/// (<c>sinceCanClimb</c>, CharacterClimbing.cs:581), drawn on the rock itself so the eye reads "a hold is here" without
/// text. Solid where a grip now catches; faint on climbable rock just past the reach, so the change from faint to
/// solid (with its tick) is the moment the grip starts to work. Wider than a hand, so the fist over it never hides it.
/// Drawn with the game's own reticle sprite and colours (<c>GUIManager.reticleDefaultImage</c>,
/// <c>reticleColorHighlight</c>/<c>reticleColorDefault</c>, GUIManager.cs:238-244, :695) on a quad per hand; without a
/// GUIManager (or with a sprite it cannot map) a chalk line loop stands in, so the cue never goes silent. Built on first
/// use; no allocation per frame. Local only.
/// </summary>
internal static class ClimbHover
{
    private const int Points = 24;
    private const float Radius = 0.065f;

    /// <summary>Lift off the surface along its normal: 1 cm sank into rough rock, and the ring stays depth tested (a
    /// mark on the rock, not hand UI) so it never shows through a ledge.</summary>
    public const float Lift = 0.025f;

    /// <summary>A hand must stay off a catchable hold this long before its next one ticks again.</summary>
    private const float RetouchAfter = 0.3f;

    private static readonly Color Chalk = new(0.97f, 0.97f, 0.92f, 0.85f);
    private static readonly Color FaintChalk = new(0.97f, 0.97f, 0.92f, 0.3f);
    private static readonly LineRenderer[] Lines = new LineRenderer[2];
    private static readonly MeshRenderer[] Quads = new MeshRenderer[2];

    /// <summary>Per hand, the renderer shown last: its game quad or its chalk line.</summary>
    private static readonly Renderer[] Rings = new Renderer[2];
    private static readonly bool[] Ready = new bool[2];
    private static readonly float[] ReadyEndedAt =
    {
        float.NegativeInfinity,
        float.NegativeInfinity,
    };
    private static Material readyMaterial,
        faintMaterial,
        gameReady,
        gameFaint;
    private static GUIManager gameGui;
    private static Mesh quadMesh;

    /// <summary>The solid ring of this hand is drawn: a grip now catches (self-test vr.50).</summary>
    public static bool Drawn(bool left)
    {
        int i = left ? 0 : 1;
        var ring = Rings[i];
        return ring != null && ring.enabled && Ready[i];
    }

    /// <summary>This hand's ring shows, solid or faint: it is reaching for a hold (gesture emotes stay off).</summary>
    public static bool Shown(bool left)
    {
        var ring = Rings[left ? 0 : 1];
        return ring != null && ring.enabled;
    }

    /// <summary>The texture of this hand's ring while it is the game-reticle quad, else null (self-test vr.50).</summary>
    public static Texture GameTexture(bool left)
    {
        var ring = Rings[left ? 0 : 1];
        return ring is MeshRenderer && gameReady != null ? gameReady.mainTexture : null;
    }

    /// <summary>Where the ring of this hand sits (self-test vr.50).</summary>
    public static Vector3 Position(bool left)
    {
        var ring = Rings[left ? 0 : 1];
        return ring != null ? ring.transform.position : default;
    }

    /// <summary>Draws the ring at <paramref name="point"/> on a surface facing <paramref name="normal"/>, solid when
    /// <paramref name="ready"/> (a grip catches), faint otherwise. True on the first ready frame of a new hold, for the
    /// contact tick.</summary>
    public static bool Show(bool left, Vector3 point, Vector3 normal, bool ready, float now)
    {
        int i = left ? 0 : 1;
        bool game = GameLook();
        Renderer ring = game
            ? Quads[i] != null
                ? Quads[i]
                : Quads[i] = BuildQuad(left)
            : Lines[i] != null
                ? Lines[i]
                : Lines[i] = Build(left);
        if (Rings[i] != ring)
        {
            // The look changed (a HUD came or went): the other renderer carries this hand's state over.
            bool wasOn = Rings[i] != null && Rings[i].enabled;
            if (wasOn)
                Rings[i].enabled = false;
            ring.enabled = wasOn;
            Rings[i] = ring;
        }
        bool fresh = ready && !(ring.enabled && Ready[i]) && now - ReadyEndedAt[i] >= RetouchAfter;
        if (Ready[i] && ring.enabled && !ready)
            ReadyEndedAt[i] = now;
        // Set every frame: a look switch or a rebuilt material must never leave a stale or destroyed one shown.
        if (game)
            ring.sharedMaterial = ready ? gameReady : gameFaint;
        else
        {
            ring.sharedMaterial = ready ? readyMaterial : faintMaterial;
            ((LineRenderer)ring).widthMultiplier = ready ? 0.009f : 0.005f;
        }
        Ready[i] = ready;
        ring.transform.SetPositionAndRotation(
            point + normal * Lift,
            Quaternion.LookRotation(normal)
        );
        ring.enabled = true;
        return fresh;
    }

    /// <summary>Hides this hand's ring. <paramref name="gripping"/>: the hand holds on (its grip is closed, or the
    /// climb it just let go of still keeps the ring off), so the retouch wait restarts every frame and the first ring
    /// after it ticks nothing: the hand is leaving that rock, not meeting it.</summary>
    public static void Hide(bool left, float now, bool gripping = false)
    {
        int i = left ? 0 : 1;
        if (gripping)
            ReadyEndedAt[i] = now;
        var ring = Rings[i];
        if (ring == null || !ring.enabled)
            return;
        ring.enabled = false;
        if (Ready[i])
            ReadyEndedAt[i] = now;
    }

    /// <summary>True when the game reticle look is ready: its two materials are built for the current GUIManager.
    /// Rebuilt once per HUD (a scene), so a frame costs a reference compare.</summary>
    private static bool GameLook()
    {
        var gui = GUIManager.instance;
        // No live HUD (the static outlives its scene): the chalk line stands in.
        if (gui == null)
            return false;
        if (gui == gameGui)
            return gameReady != null;
        gameGui = gui;
        if (gameReady != null)
            Object.Destroy(gameReady);
        if (gameFaint != null)
            Object.Destroy(gameFaint);
        gameReady = gameFaint = null;
        var sprite = gui.reticleDefaultImage != null ? gui.reticleDefaultImage.sprite : null;
        if (sprite == null)
        {
            Plugin.Log.LogWarning("[climb] no game reticle sprite: the chalk line ring stands in");
            return false;
        }
        // A tight-packed or rotated sprite has no rect a quad can map (textureRect throws when tight).
        if (
            sprite.packed
            && (
                sprite.packingMode == SpritePackingMode.Tight
                || sprite.packingRotation != SpritePackingRotation.None
            )
        )
        {
            Plugin.Log.LogWarning(
                $"[climb] game reticle sprite {sprite.name} is packed {sprite.packingMode}/{sprite.packingRotation}: the chalk line ring stands in"
            );
            return false;
        }
        var faint = gui.reticleColorDefault;
        faint.a = 0.3f;
        gameReady = ReticleMaterial(sprite, gui.reticleColorHighlight);
        gameFaint = ReticleMaterial(sprite, faint);
        if (gameReady == null)
        {
            gameFaint = null;
            Plugin.Log.LogWarning(
                "[climb] no UI shader for the game reticle: the chalk line ring stands in"
            );
        }
        return gameReady != null;
    }

    /// <summary>The sprite's own rect of its (maybe atlas) texture on UI/Default, which applies <c>_MainTex_ST</c>;
    /// depth tested like the line ring, so the mark never shows through a ledge.</summary>
    private static Material ReticleMaterial(Sprite sprite, Color color)
    {
        var shader = Shader.Find("UI/Default");
        if (shader == null)
            return null;
        var tex = sprite.texture;
        var size = new Vector2(tex.width, tex.height);
        var rect = sprite.textureRect;
        var material = new Material(shader)
        {
            mainTexture = tex,
            mainTextureScale = rect.size / size,
            mainTextureOffset = rect.position / size,
            color = color,
            renderQueue = 3100,
        };
        material.SetInt("unity_GUIZTestMode", (int)CompareFunction.LessEqual);
        return material;
    }

    private static MeshRenderer BuildQuad(bool left)
    {
        if (quadMesh == null)
        {
            var primitive = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quadMesh = primitive.GetComponent<MeshFilter>().sharedMesh;
            Object.Destroy(primitive);
        }
        var go = UIMaterials.MeshObject(
            left ? "PeakXR_ClimbHoverQuadL" : "PeakXR_ClimbHoverQuadR",
            quadMesh,
            gameReady,
            null
        );
        Object.DontDestroyOnLoad(go);
        // The ring is a circle, so the reticle's rect is scaled to the line ring's 13 cm outer size.
        var rect = gameReady.mainTextureScale;
        var tex = gameReady.mainTexture;
        float aspect = rect.x * tex.width > 0f ? rect.y * tex.height / (rect.x * tex.width) : 1f;
        go.transform.localScale = new Vector3(Radius * 2f, Radius * 2f * aspect, 1f);
        var quad = go.GetComponent<MeshRenderer>();
        quad.enabled = false;
        return quad;
    }

    private static LineRenderer Build(bool left)
    {
        if (readyMaterial == null)
            readyMaterial = UIMaterials.Create(Chalk, drawOnTop: false, renderQueue: 3100);
        if (faintMaterial == null)
            faintMaterial = UIMaterials.Create(FaintChalk, drawOnTop: false, renderQueue: 3100);
        var go = new GameObject(left ? "PeakXR_ClimbHoverL" : "PeakXR_ClimbHoverR");
        Object.DontDestroyOnLoad(go);
        var line = go.AddComponent<LineRenderer>();
        line.useWorldSpace = false;
        line.loop = true;
        line.positionCount = Points;
        for (int p = 0; p < Points; p++)
        {
            float a = p * Mathf.PI * 2f / Points;
            line.SetPosition(p, new Vector3(Mathf.Cos(a) * Radius, Mathf.Sin(a) * Radius, 0f));
        }
        line.widthMultiplier = 0.009f;
        line.numCapVertices = 0;
        line.shadowCastingMode = ShadowCastingMode.Off;
        line.receiveShadows = false;
        line.sharedMaterial = readyMaterial;
        line.startColor = line.endColor = Color.white;
        line.enabled = false;
        return line;
    }
}
