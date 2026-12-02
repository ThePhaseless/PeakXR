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
    /// <summary>The game's reticle where the aiming hand's ray meets the world, while no other aim cue shows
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
                    "Width of the widest menu (settings), in metres: menus grow with it, text and all. 2.4 spans "
                        + "about 67 degrees at 1.8 m, so settings text is about 1 degree tall. Smaller menus (pause) "
                        + "grow until their text is comfortable to read.",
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
                "How menus and popups stay in view. LazyFollow: a menu stays put while you look around it; once you "
                    + "look more than MenuFollowAngle away from it for a moment (at once when you look 15 degrees "
                    + "further) it glides back in front of you within about 0.7 s (never while the laser is on it or "
                    + "a trigger is held). Fixed: it stays where it opened."
            ),
            MenuFollowAngle = cfg.Bind(
                ui,
                "MenuFollowAngle",
                LazyFollow.DefaultThreshold,
                Range(
                    "Degrees you can look away from a menu's centre before it follows (LazyFollow). A menu wider "
                        + "than that follows only once you look past its edge.",
                    15f,
                    60f
                )
            ),
            MenuPanels = cfg.Bind(
                ui,
                "MenuPanels",
                true,
                "Show the game's own panel backgrounds behind menus (full-screen dimmers stay hidden); menus without a "
                    + "game panel get the PeakXR plate. Off: buttons, text and icons float in the world on their own, "
                    + "on the plate or with a thin outline."
            ),
            MenuBackplate = cfg.Bind(
                ui,
                "MenuBackplate",
                true,
                "A dark rounded plate behind each menu, sized to the buttons and text it holds (it grows and shrinks "
                    + "with pages, tabs and open lists), so text stays readable over sand, snow or sky. Off: menus "
                    + "float with nothing behind them."
            ),
            MenuBackplateAdaptive = cfg.Bind(
                ui,
                "MenuBackplateAdaptive",
                true,
                "Fit the menu plate to what is behind it as seen from your eyes: as dark as MenuBackplateOpacity over "
                    + "bright snow or sky, lighter over a dark background, so text keeps the same contrast either way. "
                    + "Off: always MenuBackplateOpacity."
            ),
            MenuBackplateOpacity = cfg.Bind(
                ui,
                "MenuBackplateOpacity",
                MenuBackplateMath.DefaultOpacity,
                Range(
                    "How opaque the menu plate is (with MenuBackplateAdaptive, the most it gets). 0.85 keeps white text readable even against snow in sunlight.",
                    0.5f,
                    1f
                )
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
                    "Size of the text the mod puts in the world: the target prompt, item labels by the buttons, "
                        + "refusal labels and the wrist HUD. 1 is the readable minimum; it only grows from there.",
                    1f,
                    ReadableText.MaxTextScale
                )
            ),
            StatusOverlays = cfg.Bind(
                ui,
                "StatusOverlays",
                StatusOverlayMode.Peripheral,
                "Full-screen status effects (poison, cold, injury, spore warning...). Peripheral turns them into a soft glow at the edge of your view; HeadLocked draws the game's flashes on a quad in front of your eyes."
            ),

            Hud = cfg.Bind(
                hud,
                "HudMode",
                HudMode.Wrist,
                "Wrist: stamina, afflictions and the dying bar on your off-hand wrist, readable while your hands are "
                    + "on a wall. Body: one HUD panel that follows you."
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
                "Where the stamina bar reads. Wrist: on your wrist (the body panel in HudMode Body). TopOfView: a "
                    + "small meter high in your view that follows your head lazily. Both: on the wrist and at the top."
            ),
            WristHand = cfg.Bind(
                hud,
                "WristHand",
                WristSide.OffHand,
                "Wrist that carries the status bar in Wrist mode."
            ),
            WristWidth = cfg.Bind(
                hud,
                "WristWidth",
                0.16f,
                Range(
                    "Width of the wrist HUD in metres when the wrist is 40 cm from the eyes; it keeps that angular size nearer or farther.",
                    0.08f,
                    0.35f
                )
            ),
            Reticle = cfg.Bind(
                hud,
                "Reticle",
                ReticleMode.Hand,
                "Where the aiming reticle is shown. Hand: where your aiming hand points, in the game's shape for what "
                    + "you can do there (climb, rope, vine, shoot), at the end of an aim line, throw arc or ping preview while "
                    + "one shows; hidden while the menu laser or a refused aim shows. Head pins it to your view; "
                    + "Hidden turns it off."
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
                "Press menu buttons by touching them with your index fingertip when a menu is within arm's reach: a "
                    + "menu pulled in by a wall, the check-in kiosk up close, the title buttons with UI.TitleReach "
                    + "0.45. The laser works at any distance; sliders and scroll bars take the laser only."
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
                    "Hidden: 0 turns off the controller tick when the laser moves onto a button. Any other value "
                        + "plays it at the fixed haptic vocabulary strength.",
                    new AcceptableValueRange<float>(0f, 1f),
                    UI.Settings.VRTab.HiddenTag
                )
            ),
            TickHaptics = cfg.Bind(
                ui,
                "TickHaptics",
                true,
                "Controller ticks from menus and hand UI: laser hover, boot splash, title menu, radial wheels, "
                    + "keyboard, hand progress ring, passport book, interact prompt, guide and practice. Off "
                    + "silences them all; status alerts, stamina gains and setting previews still play."
            ),
        };
        Migrate(cfg, s, hud);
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
        // Layout 2: menus wider (UI.MenuWidth 1.6 to 2.4 m), so settings text is readable.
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
