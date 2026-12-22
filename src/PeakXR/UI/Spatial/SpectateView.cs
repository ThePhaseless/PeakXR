using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Inventory;
using PeakXR.Rig;
using PeakXR.UI.Common;
using PeakXR.UI.Controllers;
using PeakXR.UI.World;
using PeakXR.VR;
using PeakXR.XRInput;
using UnityEngine;
using UnityEngine.Rendering;

namespace PeakXR.UI.Spatial;

/// <summary>
/// U6 and spectating: while you watch a friend (<c>MainCameraMovement.specCharacter</c>, A/MainCameraMovement.cs:49;
/// <c>Character.observedCharacter</c>, A/Character.cs:211), what the HUD says about them goes on them. Their name
/// (<c>spectatingNameText</c>, A/GUIManager.cs:136, set in <c>UpdateSpectate</c> :625) and the status bar, which
/// already shows the observed character (A/StaminaBar.cs:104-181, A/BarAffliction.cs:42), float above their head as
/// a nameplate, with the game's own hotbar row under the bar: <c>GUIManager.UpdateItems</c> (:1135) already fills
/// its cells from the observed character, so it shows their items. A row ui.world put on the wrist stays there and
/// shows them too. The switch hint (<c>spectatingInputs</c>, :134, shown while dead at :640) becomes the game's side
/// arrows on the stick that switches. Your own dying bar stays on your wrist (ui.world). The name goes with its
/// whole "spectating" block (<c>spectatingObject</c>, :132) minus the monitor pill behind it. Watching your own body
/// (solo, or the last one alive) shows just that block, "spectating YOURSELF", over where you fell. A dead body is
/// parked far out of the world (<c>Character.DeathPos</c>, A/Character.cs:560), so a dead player's plate sits over
/// <c>Character.VirtualCenter</c> (:258).
/// </summary>
internal sealed class SpectateView
{
    private const float PlateLift = 0.45f;

    /// <summary>Rough radius of a body lying where it fell: its label goes just above that, as you see it.</summary>
    private const float BodyRadius = 0.45f;

    /// <summary>Smallest label text, in HUD pixels, as for a target label: the game's "spectating" line is sized
    /// for a monitor and read as a speck a few metres out.</summary>
    private const float MinFontPixels = 30f;
    private const float ArrowDegrees = 2.2f;

    /// <summary>Box pixels between the status bar and the hotbar row under it, and between stacked rows.</summary>
    private const float RowGap = 10f;

    /// <summary>The nameplate holds the status bar: ui.world's HUD split leaves it alone meanwhile.</summary>
    public static bool ClaimsStatus { get; set; }

    /// <summary>The nameplate's box while it holds anything, else null: self-tests check the hotbar row is on it.</summary>
    internal static RectTransform PlateRect { get; private set; }

    private static Mesh quadMesh;

    /// <summary>The game's side arrow (sprite <c>ArrowSide</c>) copied with mips, or the generated chevron; both
    /// point along texture +x.</summary>
    private static Texture arrowTexture;
    private static Sprite arrowSprite;
    private Material arrowMat;
    private static float arrowAspect = 1f;

    /// <summary>The chevron points along texture +x; this turn lays it along the quad's up (the stick axis).</summary>
    private static readonly Quaternion ArrowTurn = Quaternion.Euler(0f, 0f, 90f);

    private readonly SpatialBox plate = new("PeakXR_SpectatePlate");
    private readonly SpatialBox inputs = new("PeakXR_SpectateInputs");
    private Transform next,
        previous;
    private GameObject root;
    private bool grabbedSelf;

    /// <summary>Box pixels from the plate's origin down to its lower edge (half the status bar, or 0).</summary>
    private float plateBelow;

    public void Release()
    {
        PlateRect = null;
        plate.Restore();
        inputs.Restore();
        if (root != null && root.activeSelf)
            root.SetActive(false);
    }

    public void Forget()
    {
        PlateRect = null;
        plate.Forget();
        inputs.Forget();
    }

    public void Tick(GUIManager gui, RectTransform hudRoot, VRRig rig)
    {
        var spec = MainCameraMovement.specCharacter;
        // Watching your own body: the label only; your status bar stays on your wrist.
        bool self = spec != null && spec == Character.localCharacter;
        if (plate.Holding && self != grabbedSelf)
            Release();
        if (!plate.Holding)
            Grab(gui, hudRoot, self);
        EnsureQuads();
        if (!root.activeSelf)
            root.SetActive(true);
        // A device reset loses the copy's contents: copy again, or draw the chevron once the sprite is gone too.
        if (arrowTexture is RenderTexture rt && !rt.IsCreated() && !CopyArrow(arrowSprite, rt))
        {
            Plugin.Log.LogInfo(
                "[ui.spatial] ArrowSide copy lost: spectate arrows use the generated chevron"
            );
            arrowTexture = MakeArrow(128);
            arrowAspect = 1f;
            arrowMat.mainTexture = arrowTexture;
            rt.Release();
            Object.Destroy(rt);
        }

        // Your own body cannot be switched away from (MainCameraMovement.HandleSpecSelection, :189).
        bool arrows = !self && gui.spectatingInputs != null && gui.spectatingInputs.activeSelf;
        if (next.gameObject.activeSelf != arrows)
        {
            next.gameObject.SetActive(arrows);
            previous.gameObject.SetActive(arrows);
        }
        Pose(rig);
    }

    public void Pose(VRRig rig)
    {
        var spec = MainCameraMovement.specCharacter;
        if (spec == null || root == null)
            return;
        var eye = rig.Head.position;
        var dpp = SpatialRuntime.DegreesPerPixel;

        if (plate.Holding)
        {
            // Dead: over where they fell (VirtualCenter, Character.cs:258), not the parked body; just above the body
            // as you see it and in front of it, like a target label, so it never lands on a wall behind it. A fixed
            // 1.2 m lift put it on the wall 1.5 m above a body lying on the floor.
            var p = spec.data.dead
                ? SpatialMath
                    .TargetLabel(
                        spec.VirtualCenter.ToNumerics(),
                        eye.ToNumerics(),
                        BodyRadius,
                        plateBelow * dpp
                    )
                    .ToUnity()
                : spec.Head + Vector3.up * PlateLift;
            plate.Pose(
                p,
                SpatialRuntime.FaceEye(p, eye),
                SpatialMath.MetersPerPixel(Vector3.Distance(p, eye), dpp)
            );
        }

        if (next.gameObject.activeSelf)
        {
            PoseArrow(next, VRAction.SpectateNext, rig, eye, 1f);
            PoseArrow(previous, VRAction.SpectatePrevious, rig, eye, -1f);
        }
    }

    private static void PoseArrow(
        Transform arrow,
        VRAction action,
        VRRig rig,
        Vector3 eye,
        float sign
    )
    {
        if (
            !ControllerLabels.ForAction(
                action,
                VRInput.LeftHanded,
                LocalHold.ItemInLeftHand,
                out var left,
                out var control
            )
        )
            return;
        var hand = rig.Hand(left);
        if (hand == null)
            return;
        ControllerHints.Mark(left, control);
        var p = hand.TransformPoint(
            XRInputSampler.ControllerInHand(left) * ControllerLabels.Offset(control, left).ToUnity()
        );
        // Points out of the controller's front (toward the fingers): forward for stick up, back for stick down.
        var to = p - eye;
        arrow.SetPositionAndRotation(
            p,
            (
                to.sqrMagnitude > 1e-8f
                    ? Quaternion.LookRotation(to, hand.Fingers() * sign)
                    : hand.rotation
            ) * ArrowTurn
        );
        var size = SpatialMath.SpanMeters(to.magnitude, ArrowDegrees);
        arrow.localScale = new Vector3(size * arrowAspect, size, size);
    }

    private void Grab(GUIManager gui, RectTransform hudRoot, bool self)
    {
        grabbedSelf = self;
        plateBelow = 0f;
        if (gui.spectatingInputs != null)
        {
            // The game's hint shows keyboard or gamepad keys; the arrows on the stick replace it. Taken first, so
            // it is out of the label block below if it sits inside it.
            inputs.Move(hudRoot, gui.spectatingInputs.transform, Vector2.zero);
            inputs.SetVisible(false);
        }
        Transform barGroup = null;
        if (!self)
        {
            // The 2D hotbar may still be hidden for your own body: HotbarHider.Sync runs from CharacterInput.Sample,
            // which the spectate camera skips (A/CharacterMovement.cs:190-198).
            HotbarHider.Restore();
            barGroup = gui.bar != null ? HudSplit.GroupOf(gui.bar.transform, hudRoot) : null;
            var numbGroup =
                gui.mushroomsCanvasGroup != null
                    ? HudSplit.GroupOf(gui.mushroomsCanvasGroup.transform, hudRoot)
                    : null;
            // A group still inside another box (the wrist, when it shares the dying bar's group) stays with its owner.
            if (barGroup != null && barGroup.parent != hudRoot)
                barGroup = null;
            if (numbGroup != null && numbGroup.parent != hudRoot)
                numbGroup = null;
            if (barGroup != null)
            {
                var barCentre = CentreIn(hudRoot, barGroup);
                plate.Move(hudRoot, barGroup, Vector2.zero);
                MoveAfflictions(gui.bar, hudRoot, barCentre);
            }
            if (numbGroup != null && numbGroup != barGroup)
                plate.Move(hudRoot, numbGroup, Vector2.zero);
        }
        var barTop = barGroup is RectTransform r ? r.rect.height * 0.5f : 0f;
        // The whole "spectating NAME" block (spectatingObject, GUIManager.cs:132), without the dark pill it sat on
        // on a monitor: outlined text over the player, its lower edge just above the status bar.
        var label =
            gui.spectatingObject != null ? gui.spectatingObject.transform
            : gui.spectatingNameText != null ? gui.spectatingNameText.transform
            : null;
        if (label is RectTransform labelRect)
        {
            plate.Move(hudRoot, labelRect, Vector2.zero);
            plate.HideBackings(labelRect);
            SpatialBox.Enlarge(labelRect, MinFontPixels);
            plateBelow = barTop;
            var content = plate.ContentBounds(labelRect);
            labelRect.anchoredPosition += new Vector2(
                -content.center.x,
                barTop + (barGroup != null ? RowGap : 0f) - content.yMin
            );
        }
        if (!self)
        {
            var below = -barTop;
            below = MoveRow(
                gui.items != null && gui.items.Length > 0 ? gui.items[0] : null,
                gui,
                hudRoot,
                below
            );
            below = MoveRow(gui.backpack, gui, hudRoot, below);
            below = MoveRow(gui.temporaryItem, gui, hudRoot, below);
            plateBelow = Mathf.Max(plateBelow, -below);
        }
        plate.SetVisible(true);
        PlateRect = plate.Holding ? plate.Rect : null;
    }

    /// <summary>Moves the row holding <paramref name="cell"/> onto the plate, centred with its top
    /// <see cref="RowGap"/> under <paramref name="below"/> (box pixels), and returns its lower edge. The row is the
    /// one inventory.vr hides (HotbarHider.HideCell): the cell's parent unless that is a canvas or holds the status
    /// bar. A row already on the plate, or on the wrist, stays. No HideBackings: the frames and icons are the
    /// point.</summary>
    private float MoveRow(InventoryItemUI cell, GUIManager gui, RectTransform hudRoot, float below)
    {
        if (cell == null)
            return below;
        var row = cell.transform.parent;
        if (
            row == null
            || row.GetComponent<Canvas>() != null
            || (gui.bar != null && gui.bar.transform.IsChildOf(row))
        )
            row = cell.transform;
        var wrist = HudSplit.WristRoot;
        if (
            row is not RectTransform rowRect
            || (plate.Rect != null && row.IsChildOf(plate.Rect))
            || (wrist != null && row.IsChildOf(wrist))
        )
            return below;
        plate.Move(hudRoot, rowRect, Vector2.zero);
        // Placed by the rect, not ContentBounds: the selected cell's item name (InventoryItemUI.UpdateNameText,
        // A/InventoryItemUI.cs:227) is text, and its bounds would place the row by the name instead of the frames.
        var height = rowRect.rect.height * rowRect.localScale.y;
        rowRect.anchoredPosition = new Vector2(0f, below - RowGap - height * 0.5f);
        return below - RowGap - height;
    }

    /// <summary>The stamina bar finds its affliction segments anywhere under its parent (A/StaminaBar.cs:85), so
    /// moving the bar's group can leave them on the panel. Moves their groups onto the plate at the same offset from
    /// the bar as on the HUD (the bar's group sits at the plate origin). Groups on the wrist stay with it.</summary>
    private void MoveAfflictions(StaminaBar bar, RectTransform hudRoot, Vector2 barCentre)
    {
        if (bar.afflictions == null)
            return;
        var wrist = HudSplit.WristRoot;
        foreach (var a in bar.afflictions)
        {
            if (a == null || (plate.Rect != null && a.transform.IsChildOf(plate.Rect)))
                continue;
            var group = HudSplit.AfflictionGroup(a, bar, hudRoot);
            if (group == null || (wrist != null && group.IsChildOf(wrist)))
                continue;
            plate.Move(hudRoot, group, CentreIn(hudRoot, group) - barCentre);
        }
    }

    /// <summary>Centre of <paramref name="t"/>'s rect in <paramref name="hudRoot"/> pixels.</summary>
    private static Vector2 CentreIn(RectTransform hudRoot, Transform t) =>
        t is RectTransform r
            ? (Vector2)hudRoot.InverseTransformPoint(r.TransformPoint(r.rect.center))
            : Vector2.zero;

    private void EnsureQuads()
    {
        if (root != null)
            return;
        if (quadMesh == null)
        {
            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quadMesh = quad.GetComponent<MeshFilter>().sharedMesh;
            Object.Destroy(quad);
        }
        if (arrowTexture == null)
            arrowTexture = GameArrow();
        if (arrowTexture == null)
            arrowTexture = MakeArrow(128);
        root = new GameObject("PeakXR_SpectateMarks");
        Object.DontDestroyOnLoad(root);
        arrowMat = OnTopTextured(arrowTexture);
        next = UIMaterials.MeshObject("Next", quadMesh, arrowMat, root.transform).transform;
        previous = UIMaterials.MeshObject("Previous", quadMesh, arrowMat, root.transform).transform;
        next.gameObject.SetActive(false);
        previous.gameObject.SetActive(false);
    }

    /// <summary>Textured, alpha-blended and drawn over the world, on a shader every player build ships.</summary>
    private static Material OnTopTextured(Texture texture)
    {
        var shader = Shader.Find("UI/Default");
        if (shader == null)
            shader = Shader.Find("Sprites/Default");
        var material = new Material(shader) { mainTexture = texture, renderQueue = 3100 };
        material.SetInt("unity_GUIZTestMode", (int)CompareFunction.Always);
        return material;
    }

    /// <summary>The game's side arrow (sprite <c>ArrowSide</c>), found by name once and copied into a small
    /// mipmapped texture: the source has one mip and may unload with its scene. Null, logged, when it is missing or
    /// packed in a way a copy cannot map.</summary>
    private static RenderTexture GameArrow()
    {
        foreach (var s in Resources.FindObjectsOfTypeAll<Sprite>())
        {
            if (s != null && s.name == "ArrowSide" && s.texture != null)
            {
                arrowSprite = s;
                break;
            }
        }
        if (
            arrowSprite == null
            || (
                arrowSprite.packed
                && (
                    arrowSprite.packingMode == SpritePackingMode.Tight
                    || arrowSprite.packingRotation != SpritePackingRotation.None
                )
            )
        )
        {
            Plugin.Log.LogInfo(
                "[ui.spatial] ArrowSide sprite not found or tightly packed: spectate arrows use the generated chevron"
            );
            arrowSprite = null;
            return null;
        }
        var rect = arrowSprite.textureRect;
        arrowAspect = rect.width / rect.height;
        // Mipmapped and trilinear like the belt rings: a mipless arrow a few dozen pixels wide read blocky.
        var rt = new RenderTexture(128, Mathf.Max(1, Mathf.RoundToInt(128f / arrowAspect)), 0)
        {
            name = "PeakXR.SpectateArrow",
            useMipMap = true,
            autoGenerateMips = true,
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Trilinear,
            anisoLevel = 4,
        };
        CopyArrow(arrowSprite, rt);
        return rt;
    }

    /// <summary>Copies just the sprite's rect of its texture into <paramref name="rt"/> (assumption 5's mapping).
    /// False when the sprite has gone with its scene.</summary>
    private static bool CopyArrow(Sprite sprite, RenderTexture rt)
    {
        if (sprite == null || sprite.texture == null)
            return false;
        var tex = sprite.texture;
        var size = new Vector2(tex.width, tex.height);
        var rect = sprite.textureRect;
        var active = RenderTexture.active;
        Graphics.Blit(tex, rt, rect.size / size, rect.position / size);
        RenderTexture.active = active;
        return true;
    }

    /// <summary>White chevron pointing right (texture +x) on a clear background, like <c>ArrowSide</c>.</summary>
    private static Texture2D MakeArrow(int size)
    {
        // Mipmapped and trilinear like the belt rings: a 32 px arrow without mips read blocky in the headset.
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: true)
        {
            name = "PeakXR.SpectateArrow",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Trilinear,
            anisoLevel = 4,
        };
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                // Distance behind the chevron's two arms (a >), an eighth of the texture thick.
                float u = (y + 0.5f) / size - 0.5f;
                float v = (x + 0.5f) / size;
                float arm = 0.8f - Mathf.Abs(u) * 1.2f;
                float a = Mathf.Clamp01(1f - Mathf.Abs(v - arm) * 8f);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(255 * a));
            }
        }
        tex.SetPixels32(pixels);
        tex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
        return tex;
    }
}
