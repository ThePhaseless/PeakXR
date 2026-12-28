using BepInEx.Configuration;
using PeakXR.Core;
using PeakXR.VR;
using UnityEngine;
using MenuBackplateMath = PeakXR.Core.MenuBackplate;

namespace PeakXR.UI.World;

public enum HudMode
{
    /// <summary>Whole HUD on one panel that follows the body.</summary>
    Body,

    /// <summary>Stamina and hotbar on the wrist, the rest on the body panel.</summary>
    Wrist,
}

/// <summary>How menus and popups stay in view (<c>UI.MenuFollow</c>).</summary>
public enum MenuFollowMode
{
    /// <summary>Placed in front of you when it opens and left there.</summary>
    Fixed,

    /// <summary>Stays put while you look around it; after you look well away for a moment it glides back in front.</summary>
    LazyFollow,
}

/// <summary>Where the stamina bar reads (<c>UI.HUD.StaminaView</c>).</summary>
public enum StaminaView
{
    /// <summary>On the wrist (body panel in <see cref="HudMode.Body"/>).</summary>
    Wrist,

    /// <summary>A small meter high in your view that follows your head lazily.</summary>
    TopOfView,

    /// <summary>On the wrist and at the top of the view.</summary>
    Both,
}

public enum WristSide
{
    Left,
    Right,

    /// <summary>The hand that is not dominant (<c>Input.DominantHand</c>), so it follows a left-handed layout.</summary>
    OffHand,
}

public enum ReticleMode
{
    /// <summary>The game's reticle on what a hand can act on or a held launcher aims at, while no other aim cue shows
    /// (<see cref="HandReticle"/>).</summary>
    Hand,

    /// <summary>Small dot locked to the view, where the game aims interaction rays.</summary>
    Head,

    /// <summary>Left on the body HUD panel.</summary>
    Hud,
    Hidden,
}

public enum StatusOverlayMode
{
    /// <summary>The game's status flashes are hidden and shown as a soft coloured glow at the edge of the
    /// view (ui.status). Falls back to <see cref="HeadLocked"/> when that feature is not running.</summary>
    Peripheral,

    /// <summary>Status effect overlays drawn on a head-locked quad, moved ahead of each eye as it renders
    /// (<c>Render.EyeLockedOverlays</c>), so their pattern has no stereo offset.</summary>
    HeadLocked,
    Off,
}

/// <summary>Config entries for world-space UI. Read live every frame, so changes apply at once.</summary>
internal sealed class UIWorldSettings
{
    /// <summary>Menu and HUD placement in world units: the settings are real metres from your eyes, kept at any
    /// <c>Camera.WorldScale</c> (<see cref="Rig.RealScale"/>), and their widths grow with the distance, so the
    /// angles are the same.</summary>
    public float MenuDistanceWorld => Rig.RealScale.World(MenuDistance.Value);

    public float MenuWidthWorld => Rig.RealScale.World(MenuWidth.Value);
    public float HudDistanceWorld => Rig.RealScale.World(HudDistance.Value);
    public float HudWidthWorld => Rig.RealScale.World(HudWidth.Value);

    public ConfigEntry<float> MenuDistance,
        MenuWidth,
        MenuTilt,
        FadeSeconds,
        NameTagScale,
        TextScale;
    public ConfigEntry<MenuFollowMode> MenuFollow;
    public ConfigEntry<float> MenuFollowAngle;
    public ConfigEntry<StaminaView> StaminaView;
    public ConfigEntry<bool> MenuPanels,
        MenuBackplate,
        MenuBackplateAdaptive;
    public ConfigEntry<float> MenuBackplateOpacity;

    /// <summary><c>UI.EvenPaper</c>: the game's paper and wood as one even tint (<see cref="World.EvenPaper"/>).</summary>
    public ConfigEntry<bool> EvenPaper;
    public ConfigEntry<StatusOverlayMode> StatusOverlays;
    public ConfigEntry<HudMode> Hud;
    public ConfigEntry<float> HudDistance,
        HudWidth,
        HudTilt,
        HudFollowAngle,
        WristWidth;
    public ConfigEntry<WristSide> WristHand;

    /// <summary>The wrist HUD is on the left controller.</summary>
    public bool WristLeft => IsLeft(WristHand.Value);

    /// <summary>Whether <paramref name="side"/> is the left wrist: the off hand is the left one for a right-handed
    /// layout.</summary>
    public static bool IsLeft(WristSide side) =>
        side == WristSide.OffHand ? !VRInput.LeftHanded : side == WristSide.Left;

    public ConfigEntry<ReticleMode> Reticle;
    public ConfigEntry<PointerHandMode> PointerHand;

    /// <summary><c>UI.Pointer.PokeMenus</c>: a fingertip presses controls of a menu within arm's reach (<see cref="MenuPoke"/>).</summary>
    public ConfigEntry<bool> PokeMenus;
    public ConfigEntry<float> ScrollSpeed,
        HoverHaptics;

    /// <summary><c>UI.TickHaptics</c>: every menu and hand-widget tick through <c>UIHaptics.Play</c>.</summary>
    public ConfigEntry<bool> TickHaptics;

    public static UIWorldSettings Bind(ConfigFile cfg)
    {
        const string ui = "UI",
            hud = "UI.HUD",
            pointer = "UI.Pointer";
        var s = new UIWorldSettings
        {
            MenuDistance = cfg.Bind(
                ui,
                "MenuDistance",
                PanelMath.DefaultMenuDistance,
                Range("Distance of menu panels from your head, in metres.", 1f, 3f)
            ),
            MenuWidth = cfg.Bind(
                ui,
                "MenuWidth",
                PanelMath.DefaultMenuWidth,
                Range(
                    "Width of the widest menu pages, such as settings, in metres. Very narrow pages have smaller text.",
                    0.8f,
                    3f
                )
            ),
            MenuTilt = cfg.Bind(
                ui,
                "MenuTilt",
                8f,
                Range("Degrees below eye level where menus appear.", 0f, 30f)
            ),
            MenuFollow = cfg.Bind(
                ui,
                "MenuFollow",
                MenuFollowMode.LazyFollow,
                "How menus stay in view. LazyFollow: glides back in front after you look away; Fixed: stays where it opened."
            ),
            MenuFollowAngle = cfg.Bind(
                ui,
                "MenuFollowAngle",
                LazyFollow.DefaultThreshold,
                Range(
                    "Degrees you can look away from a menu's centre before it follows you.",
                    15f,
                    60f
                )
            ),
            MenuPanels = cfg.Bind(
                ui,
                "MenuPanels",
                true,
                "Show the game's own panel backgrounds behind menus; off, buttons and text float on their own."
            ),
            MenuBackplate = cfg.Bind(
                ui,
                "MenuBackplate",
                true,
                "A dark plate behind the pause menu and other game menus keeps text readable; the settings have their own."
            ),
            MenuBackplateAdaptive = cfg.Bind(
                ui,
                "MenuBackplateAdaptive",
                true,
                "Fits the plate behind game menus to the view, so text keeps its contrast over bright snow and dark rock."
            ),
            MenuBackplateOpacity = cfg.Bind(
                ui,
                "MenuBackplateOpacity",
                MenuBackplateMath.DefaultOpacity,
                Range(
                    "How opaque the plate behind game menus is; with the adaptive plate, the most it gets.",
                    0.5f,
                    1f
                )
            ),
            EvenPaper = cfg.Bind(
                ui,
                "EvenPaper",
                true,
                "Gives menu and HUD panels one even paper tint so it stays put as you turn; turn off only to compare."
            ),
            FadeSeconds = cfg.Bind(
                ui,
                "FadeSeconds",
                0.3f,
                Range("Duration of a full fade to or from black.", 0.1f, 1.5f)
            ),
            NameTagScale = cfg.Bind(
                ui,
                "NameTagScale",
                1f,
                Range("Size of player name tags.", 0.5f, 2f)
            ),
            TextScale = cfg.Bind(
                ui,
                "TextScale",
                1f,
                Range(
                    "Size of the text PeakXR puts in the world, such as prompts, button labels and the wrist HUD.",
                    1f,
                    ReadableText.MaxTextScale
                )
            ),
            StatusOverlays = cfg.Bind(
                ui,
                "StatusOverlays",
                StatusOverlayMode.Peripheral,
                "How status flashes show. Peripheral: a soft glow at the view's edge; HeadLocked: the game's own; Off: none."
            ),

            Hud = cfg.Bind(
                hud,
                "HudMode",
                HudMode.Wrist,
                "Where the HUD sits. Wrist: status on your off-hand wrist; Body: one panel that follows you."
            ),
            HudDistance = cfg.Bind(
                hud,
                "HudDistance",
                1.2f,
                Range("Distance of the body HUD panel, in metres.", 0.6f, 2.5f)
            ),
            HudWidth = cfg.Bind(
                hud,
                "HudWidth",
                1.5f,
                Range("Width of the body HUD panel, in metres.", 0.6f, 3f)
            ),
            HudTilt = cfg.Bind(
                hud,
                "HudTilt",
                12f,
                Range("Degrees below eye level of the HUD panel centre.", 0f, 40f)
            ),
            HudFollowAngle = cfg.Bind(
                hud,
                "HudFollowAngle",
                35f,
                Range("Degrees you can turn your head before the HUD re-centres.", 10f, 90f)
            ),
            StaminaView = cfg.Bind(
                hud,
                "StaminaView",
                World.StaminaView.Wrist,
                "Where the stamina bar reads. Wrist: with the HUD; TopOfView: a small meter high in view; Both: in both."
            ),
            WristHand = cfg.Bind(
                hud,
                "WristHand",
                WristSide.OffHand,
                "Wrist that carries the status bar. OffHand: the hand that is not your main hand."
            ),
            WristWidth = cfg.Bind(
                hud,
                "WristWidth",
                0.16f,
                Range(
                    "Width of the wrist HUD, in metres; it looks the same size nearer or farther.",
                    0.08f,
                    0.35f
                )
            ),
            Reticle = cfg.Bind(
                hud,
                "Reticle",
                ReticleMode.Hand,
                "Where the reticle shows. Hand: on what your hand can use; Head: fixed in view; Hud: on the HUD; Hidden: off."
            ),

            PointerHand = cfg.Bind(
                pointer,
                "PointerHand",
                PointerHandMode.LastUsed,
                "Controller that points at menus. LastUsed follows the last trigger you pulled."
            ),
            PokeMenus = cfg.Bind(
                pointer,
                "PokeMenus",
                true,
                "Press menu buttons by touching them with your index fingertip when a menu is within arm's reach."
            ),
            ScrollSpeed = cfg.Bind(
                pointer,
                "ScrollSpeed",
                900f,
                Range(
                    "Scroll speed with the thumbstick while pointing at a list, in pixels per second.",
                    100f,
                    3000f
                )
            ),
            HoverHaptics = cfg.Bind(
                pointer,
                "HoverHaptics",
                0.2f,
                new ConfigDescription(
                    "Hidden: 0 turns off the tick when the laser moves onto a button; any other value plays it.",
                    new AcceptableValueRange<float>(0f, 1f),
                    UI.Settings.VRTab.HiddenTag
                )
            ),
            TickHaptics = cfg.Bind(
                ui,
                "TickHaptics",
                true,
                "Controller ticks from menus, wheels, the keyboard and hand UI; alerts and stamina gains still play."
            ),
        };
        Migrate(cfg, s, hud);
        // Menus smaller (#433): the old default covered 67 degrees of view.
        Framework.ConfigMigration.FromOldDefault(s.MenuWidth, 2.4f);
        return s;
    }

    /// <summary>
    /// Layout 1 changed three defaults (HUD on the wrist, the off hand's wrist, no head-locked reticle), layout 2 the
    /// menu width, layout 3 the reticle (Hidden to Hand: testers missed it). A config saved before them still holds
    /// the old defaults, so move each entry that equals its old default, once.
    /// </summary>
    private static void Migrate(ConfigFile cfg, UIWorldSettings s, string section)
    {
        var version = cfg.Bind(
            section,
            "LayoutVersion",
            0,
            new ConfigDescription(
                "Internal: the default layout this file was upgraded to.",
                null,
                UI.Settings.VRTab.HiddenTag
            )
        );
        if (version.Value < 1)
        {
            if (s.Hud.Value == HudMode.Body)
                s.Hud.Value = HudMode.Wrist;
            if (s.WristHand.Value == WristSide.Left)
                s.WristHand.Value = WristSide.OffHand;
            if (s.Reticle.Value == ReticleMode.Head)
                s.Reticle.Value = ReticleMode.Hidden;
        }
        // Layout 2: menus wider than the first default (UI.MenuWidth 1.6 m), so settings text is readable.
        if (version.Value < 2 && Mathf.Approximately(s.MenuWidth.Value, 1.6f))
            s.MenuWidth.Value = PanelMath.DefaultMenuWidth;
        // Layout 3: the reticle at the aiming hand (UI.HUD.Reticle Hidden to Hand).
        if (version.Value < 3 && s.Reticle.Value == ReticleMode.Hidden)
            s.Reticle.Value = ReticleMode.Hand;
        version.Value = 3;
    }

    private static ConfigDescription Range(string text, float min, float max) =>
        new(text, new AcceptableValueRange<float>(min, max));
}
