using System;
using System.Collections.Generic;
using System.Linq;

namespace PeakXR.Core;

/// <summary>Where a setting shows in the VR tab: on its page, under the page's Advanced expander, or only in the
/// config file (support and self-tests still read and flip it).</summary>
public enum SettingTier
{
    Main,
    Advanced,
    Hidden,
}

/// <summary>One page of the VR tab. <see cref="Id"/> is the UI's stable page key; <see cref="Hint"/> is the one
/// sentence the description strip shows while nothing more specific is pointed at.</summary>
public sealed class SettingPage
{
    internal SettingPage(string id, string title, string parent, string hint, string icon = null)
    {
        Id = id;
        Title = title;
        Parent = parent;
        Hint = hint;
        Icon = icon;
    }

    public string Id { get; }

    /// <summary>Shown on the category's button in the left column or on the page's button above the rows, so it is
    /// short: a category at most 9 characters, a category's pages 44 together with Advanced (Core-tested).</summary>
    public string Title { get; }

    /// <summary>The category a page belongs to, <see cref="SettingCatalog.MainPage"/> for a category; null on the main
    /// page.</summary>
    public string Parent { get; }

    public string Hint { get; }

    /// <summary>Name of the game sprite beside a category in the section list; null on every other page.</summary>
    public string Icon { get; }
}

/// <summary>One choice of a stepped row: the caption the dropdown shows and the value it writes.</summary>
public readonly struct SettingStep
{
    public SettingStep(string label, double value)
    {
        Label = label;
        Value = value;
    }

    public string Label { get; }

    /// <summary>A double for every entry type; the UI converts it to the entry's own type before writing.</summary>
    public double Value { get; }
}

/// <summary>Where one config entry shows in the VR tab, and how its row reads.</summary>
public sealed class SettingPlacement
{
    internal SettingPlacement(
        string section,
        string key,
        string page,
        SettingTier tier,
        string label,
        IReadOnlyList<SettingStep> steps,
        bool isKnown
    )
    {
        Section = section;
        Key = key;
        Page = page;
        Tier = tier;
        Label = label;
        Steps = steps;
        IsKnown = isKnown;
    }

    public string Section { get; }
    public string Key { get; }

    /// <summary>The id of the leaf page the row is on.</summary>
    public string Page { get; }

    public SettingTier Tier { get; }

    /// <summary>The row's label; null means <see cref="SettingsRows.Prettify"/> of the key.</summary>
    public string Label { get; }

    /// <summary>Named choices in place of the entry's own control; null for none.</summary>
    public IReadOnlyList<SettingStep> Steps { get; }

    /// <summary>False for an entry the catalog does not list: it shows under Advanced of a page picked by its
    /// section, so a new feature's setting still reaches the player without UI code.</summary>
    public bool IsKnown { get; }
}

/// <summary>
/// The VR tab's page tree and where every PeakXR setting goes in it, in one table keyed by section and key, so the
/// settings can be regrouped in players' words without touching the features that bind them.
/// </summary>
public static class SettingCatalog
{
    /// <summary>The root of the tree: its children are the categories. Never shown itself.</summary>
    public const string MainPage = "PEAKXR_PAGE_MAIN";

    public const string ComfortPage = "PEAKXR_PAGE_COMFORT";
    public const string ComfortTurningPage = "PEAKXR_PAGE_COMFORT_TURNING";
    public const string ComfortSeatedPage = "PEAKXR_PAGE_COMFORT_SEATED";
    public const string ComfortFallsPage = "PEAKXR_PAGE_COMFORT_FALLS";
    public const string ComfortFadesPage = "PEAKXR_PAGE_COMFORT_FADES";

    public const string ControlsPage = "PEAKXR_PAGE_CONTROLS";
    public const string ControlsHandsPage = "PEAKXR_PAGE_CONTROLS_HANDS";
    public const string ControlsMovingPage = "PEAKXR_PAGE_CONTROLS_MOVING";
    public const string ControlsClimbingPage = "PEAKXR_PAGE_CONTROLS_CLIMBING";
    public const string ControlsButtonsPage = "PEAKXR_PAGE_CONTROLS_BUTTONS";

    /// <summary>A category that is itself a leaf: its button opens the settings directly, so it has no page
    /// buttons.</summary>
    public const string GraphicsPage = "PEAKXR_PAGE_GRAPHICS";

    public const string InterfacePage = "PEAKXR_PAGE_INTERFACE";
    public const string InterfaceHudPage = "PEAKXR_PAGE_INTERFACE_HUD";
    public const string InterfaceMenusPage = "PEAKXR_PAGE_INTERFACE_MENUS";
    public const string InterfaceHintsPage = "PEAKXR_PAGE_INTERFACE_HINTS";
    public const string InterfaceBooksPage = "PEAKXR_PAGE_INTERFACE_BOOKS";

    public const string ItemsPage = "PEAKXR_PAGE_ITEMS";
    public const string ItemsGrabPage = "PEAKXR_PAGE_ITEMS_GRAB";
    public const string ItemsBeltPage = "PEAKXR_PAGE_ITEMS_BELT";
    public const string ItemsToolsPage = "PEAKXR_PAGE_ITEMS_TOOLS";
    public const string ItemsGesturesPage = "PEAKXR_PAGE_ITEMS_ITEM";
    public const string ItemsFriendsPage = "PEAKXR_PAGE_ITEMS_FRIENDS";

    public const string BodyPage = "PEAKXR_PAGE_BODY";
    public const string BodyYourPage = "PEAKXR_PAGE_BODY_YOUR";
    public const string BodyPlayersPage = "PEAKXR_PAGE_BODY_PLAYERS";

    public const string HelpPage = "PEAKXR_PAGE_HELP";

    /// <summary>Filled by the guide (practice and demos), not by catalog rows.</summary>
    public const string GuidePage = "PEAKXR_PAGE_HELP_GUIDE";

    /// <summary>The first-run page, filled from <see cref="SetupKeys"/>, then <see cref="SetupBeltKeys"/>.</summary>
    public const string SetupPage = "PEAKXR_PAGE_SETUP";

    public const string HelpTroubleshootingPage = "PEAKXR_PAGE_HELP_TROUBLESHOOTING";

    /// <summary>The runtime and feature report, filled by the UI.</summary>
    public const string CompatPage = "PEAKXR_PAGE_HELP_COMPAT";

    static readonly SettingStep[] FoveationSteps =
    [
        new("Off", 0),
        new("Low", 0.25),
        new("Medium", 0.5),
        new("High", 1),
    ];

    // Render.MSAA is bound with AcceptableValueList<int>(1, 2, 4): BepInEx replaces any other value.
    static readonly SettingStep[] MsaaSteps = [new("Off", 1), new("2x", 2), new("4x", 4)];

    static readonly SettingPage[] AllPages =
    [
        new(MainPage, "VR settings", null, "Pick a category to change how VR plays."),
        new(
            ComfortPage,
            "Comfort",
            MainPage,
            "Turning, vignette, seated play and what happens when you fall.",
            "Shield"
        ),
        new(
            ComfortTurningPage,
            "Turning",
            ComfortPage,
            "How you turn, and the dark edge that calms smooth motion."
        ),
        new(
            ComfortSeatedPage,
            "Seat and height",
            ComfortPage,
            "Play sitting down, set the size of the world and recenter your view."
        ),
        new(
            ComfortFallsPage,
            "Falls",
            ComfortPage,
            "What you see and feel when you are knocked out, thrown or shaken."
        ),
        new(
            ComfortFadesPage,
            "Fades",
            ComfortPage,
            "Fades and the view during loading, warps and cutscenes."
        ),
        new(
            ControlsPage,
            "Controls",
            MainPage,
            "Hands, movement, climbing and buttons.",
            "Reticle_Grasp"
        ),
        new(
            ControlsHandsPage,
            "Hands",
            ControlsPage,
            "Your main hand, how grip works and how strongly the controllers vibrate."
        ),
        new(
            ControlsMovingPage,
            "Moving",
            ControlsPage,
            "Walking direction, sprinting, crouching and jumping with your body."
        ),
        new(
            ControlsClimbingPage,
            "Climbing",
            ControlsPage,
            "Grabbing walls, lunging and climbing ropes with your hands."
        ),
        new(
            ControlsButtonsPage,
            "Buttons",
            ControlsPage,
            "Which buttons drop items, ping and talk."
        ),
        new(GraphicsPage, "Graphics", MainPage, "Sharpness and frame rate.", "BiometricIcon"),
        new(
            InterfacePage,
            "Interface",
            MainPage,
            "HUD, menus, hints and hand-held books.",
            "custom"
        ),
        new(
            InterfaceHudPage,
            "HUD",
            InterfacePage,
            "Where the HUD sits and which bars and status effects it shows."
        ),
        new(
            InterfaceMenusPage,
            "Menus",
            InterfacePage,
            "Where menus float, how big they are and which hand points at them."
        ),
        new(
            InterfaceHintsPage,
            "Hints",
            InterfacePage,
            "Button hints, item names and prompts shown in the world."
        ),
        new(
            InterfaceBooksPage,
            "Books",
            InterfacePage,
            "The passport, guidebook and boarding pass held in your hand."
        ),
        new(
            ItemsPage,
            "Items",
            MainPage,
            "Grabbing, throwing, the belt and what your hands do with items.",
            "IC_Weight"
        ),
        new(
            ItemsGrabPage,
            "Grab",
            ItemsPage,
            "Picking up, throwing, eating and dropping items with your hands."
        ),
        new(
            ItemsBeltPage,
            "Belt",
            ItemsPage,
            "Look down to see your belt move as you set it, and choose how the backpack goes on."
        ),
        new(
            ItemsToolsPage,
            "Tools",
            ItemsPage,
            "Binoculars, ropes, scrolls and lights used by hand."
        ),
        new(
            ItemsGesturesPage,
            "Gestures",
            ItemsPage,
            "Hand motions that use items, such as cooking, lighting and healing."
        ),
        new(
            ItemsFriendsPage,
            "Friends",
            ItemsPage,
            "Grabbing, helping and feeding other players with your hands."
        ),
        new(BodyPage, "Players", MainPage, "Your body, other players and voice.", "ScoutIcon"),
        new(
            BodyYourPage,
            "Your body",
            BodyPage,
            "Whether you see your body, the size of your hands and emotes by gesture."
        ),
        new(
            BodyPlayersPage,
            "Players and voice",
            BodyPage,
            "What other players see of you, and voice chat in VR."
        ),
        new(HelpPage, "Help", MainPage, "Practice, setup and bug reports.", "QuestionMark"),
        new(
            GuidePage,
            "Practice",
            HelpPage,
            "Practice each VR move once and watch a short demo of it."
        ),
        new(SetupPage, "VR setup", HelpPage, "The few settings to choose before you play in VR."),
        new(
            HelpTroubleshootingPage,
            "Problems",
            HelpPage,
            "Debug mode, bug reports and creative mode for testing."
        ),
        new(
            CompatPage,
            "Compat",
            HelpPage,
            "Which VR features and runtime parts work on this machine."
        ),
    ];

    static readonly Dictionary<string, SettingPage> PageById = AllPages.ToDictionary(
        p => p.Id,
        StringComparer.Ordinal
    );

    static readonly Dictionary<string, List<SettingPage>> ChildrenById = AllPages
        .Where(p => p.Parent != null)
        .GroupBy(p => p.Parent, StringComparer.Ordinal)
        .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

    static readonly List<SettingPlacement> Known = BuildCatalog();

    static readonly Dictionary<(string, string), SettingPlacement> ByKey = Known.ToDictionary(p =>
        (p.Section, p.Key)
    );

    static readonly List<SettingPlacement> Shown = Known
        .Where(p => p.Tier != SettingTier.Hidden)
        .ToList();

    /// <summary>Every page, the main page first and each page before its children.</summary>
    public static IReadOnlyList<SettingPage> Pages => AllPages;

    /// <summary>Every setting the catalog shows (Main and Advanced, not Hidden), page by page in display order.</summary>
    public static IReadOnlyList<SettingPlacement> Rows => Shown;

    /// <summary>The settings of the first-run page, in display order.</summary>
    public static IReadOnlyList<(string Section, string Key)> SetupKeys { get; } =
    [
        ("Comfort", "Preset"),
        ("Comfort", "TurnMode"),
        ("Comfort", "SeatedMode"),
        ("Input", "DominantHand"),
        ("Render", "Foveation"),
        ("Render", "Antialiasing"),
        ("Render", "MSAA"),
    ];

    /// <summary>The settings of the first-run page's second step, in display order: a step of its own, because three
    /// more rows would sit under the fold of the first.</summary>
    public static IReadOnlyList<(string Section, string Key)> SetupBeltKeys { get; } =
    [("Inventory", "SlotRadius"), ("Inventory", "SlotHeight"), ("Inventory", "SlotDistance")];

    /// <summary>The page with this id; null for an unknown id.</summary>
    public static SettingPage Page(string id) =>
        id != null && PageById.TryGetValue(id, out var page) ? page : null;

    /// <summary>The child pages of a page in display order; empty for a leaf or an unknown id.</summary>
    public static IReadOnlyList<SettingPage> Children(string id) =>
        id != null && ChildrenById.TryGetValue(id, out var children)
            ? children
            : Array.Empty<SettingPage>();

    /// <summary>The page the settings open on.</summary>
    public static string DefaultPage => ComfortTurningPage;

    /// <summary>The category a page is in: its ancestor directly under <see cref="MainPage"/>, or the id itself for a
    /// category, the main page and an unknown id.</summary>
    public static string CategoryOf(string id)
    {
        string parent = Page(id)?.Parent;
        return parent == null || parent == MainPage ? id : CategoryOf(parent);
    }

    /// <summary>Where an entry shows. An entry the catalog does not list goes under Advanced of the page its
    /// section's first word picks, with <see cref="SettingPlacement.IsKnown"/> false.</summary>
    public static SettingPlacement Of(string section, string key) =>
        ByKey.TryGetValue((section, key), out var placement)
            ? placement
            : new SettingPlacement(
                section,
                key,
                FallbackPage(section),
                SettingTier.Advanced,
                null,
                null,
                false
            );

    /// <summary>Index of the step whose value is nearest, so a hand-typed value still shows a choice. A value that
    /// counts as on (<see cref="FoveationPolicy.MinLevel"/> or more) never shows as a step below it, so a 0.4.0
    /// slider level such as 0.1 reads Low, not Off, and picking Off still writes 0.</summary>
    public static int NearestStep(IReadOnlyList<SettingStep> steps, double value)
    {
        int best = -1;
        for (int i = 0; i < steps.Count; i++)
        {
            if (value >= FoveationPolicy.MinLevel && steps[i].Value < FoveationPolicy.MinLevel)
                continue;
            if (best < 0 || Math.Abs(steps[i].Value - value) < Math.Abs(steps[best].Value - value))
                best = i;
        }
        return Math.Max(best, 0);
    }

    static string FallbackPage(string section)
    {
        int dot = section == null ? -1 : section.IndexOf('.');
        string area = dot < 0 ? section : section.Substring(0, dot);
        return area switch
        {
            "Comfort" or "ComfortEvents" or "Camera" => ComfortTurningPage,
            "Input" or "Locomotion" => ControlsHandsPage,
            "Interaction" or "Inventory" or "Social" => ItemsGrabPage,
            "UI" => InterfaceHudPage,
            "Render" => GraphicsPage,
            "Avatar" or "Multiplayer" or "Voice" or "Emotes" => BodyYourPage,
            _ => HelpTroubleshootingPage,
        };
    }

    static IReadOnlyList<SettingStep> StepsFor(string section, string key) =>
        (section, key) switch
        {
            ("Render", "Foveation") => FoveationSteps,
            ("Render", "MSAA") => MsaaSteps,
            _ => null,
        };

    /// <summary>Each entry is "Section|Key" or "Section|Key|Label".</summary>
    static void Add(
        List<SettingPlacement> list,
        string page,
        SettingTier tier,
        params string[] entries
    )
    {
        foreach (string entry in entries)
        {
            string[] parts = entry.Split('|');
            string label = parts.Length > 2 ? parts[2] : null;
            list.Add(
                new SettingPlacement(
                    parts[0],
                    parts[1],
                    page,
                    tier,
                    label,
                    StepsFor(parts[0], parts[1]),
                    true
                )
            );
        }
    }

    static void Hide(List<SettingPlacement> list, params string[] entries)
    {
        foreach (string entry in entries)
        {
            string[] parts = entry.Split('|');
            list.Add(
                new SettingPlacement(
                    parts[0],
                    parts[1],
                    FallbackPage(parts[0]),
                    SettingTier.Hidden,
                    null,
                    null,
                    true
                )
            );
        }
    }

    static List<SettingPlacement> BuildCatalog()
    {
        var list = new List<SettingPlacement>();
        Add(
            list,
            ComfortTurningPage,
            SettingTier.Main,
            "Comfort|Preset|Comfort preset",
            "Comfort|TurnMode|Turning",
            "Comfort|SnapTurnAngle",
            "Comfort|SmoothTurnSpeed",
            "Comfort|Vignette",
            "Comfort|VignetteStrength"
        );
        Add(list, ComfortTurningPage, SettingTier.Advanced, "Comfort|MoveSmoothing");
        Add(
            list,
            ComfortSeatedPage,
            SettingTier.Main,
            "Comfort|SeatedMode|Play seated",
            "Camera|WorldScaleMode|World size",
            "Camera|RecenterHoldSeconds",
            "Camera|CalibrateHeightOnStart|Height check at start"
        );
        Add(
            list,
            ComfortSeatedPage,
            SettingTier.Advanced,
            "Comfort|SeatedReachGain",
            "Camera|WorldScale",
            "Interaction|TriggerEats|Eat with the trigger"
        );
        Add(
            list,
            ComfortFallsPage,
            SettingTier.Main,
            "Camera|TakeoverView|Knocked-out view",
            "ComfortEvents|Intensity|Motion cue strength"
        );
        Add(
            list,
            ComfortFallsPage,
            SettingTier.Advanced,
            "Camera|DetachOnRagdoll",
            "Camera|ThirdPersonDistance",
            "Camera|ThirdPersonHeight",
            "Camera|ThirdPersonFollow",
            "Camera|FadeSeconds|View switch fade",
            "ComfortEvents|Knockback",
            "ComfortEvents|Launch",
            "ComfortEvents|Ragdoll",
            "ComfortEvents|ForcedLook",
            "ComfortEvents|Shake",
            "ComfortEvents|StatusFlash",
            "ComfortEvents|PostEffect",
            "ComfortEvents|Teleport",
            "ComfortEvents|WindPush",
            "ComfortEvents|Haptics|Impact rumble",
            "Emotes|FadeDuringBackflip",
            "Render|ForceComfortSettings|Less shake and flashes"
        );
        Add(
            list,
            ComfortFadesPage,
            SettingTier.Main,
            "ComfortEvents|CutsceneView|End cutscene view",
            "UI.RunFlow|BeachWakeup|Beach wake-up"
        );
        Add(
            list,
            ComfortFadesPage,
            SettingTier.Advanced,
            "UI.RunFlow|FadeOnWarp",
            "UI.RunFlow|FadeOnSegmentChange",
            "UI.RunFlow|FadeOnRunEnd",
            "UI.RunFlow|PortalFade",
            "UI.RunFlow|BlackDuringCutscene",
            "UI.RunFlow|CutsceneScreen",
            "UI.RunFlow|CutsceneScreenWidth",
            "UI|FadeSeconds|Fade length",
            "ComfortEvents|Mirrors",
            "UI.Passport|PhotoboothFlash"
        );
        Add(
            list,
            ControlsHandsPage,
            SettingTier.Main,
            "Input|DominantHand|Main hand",
            "Interaction|GripMode|Grip",
            "Interaction|Haptics|Vibration",
            "Interaction|HapticStrength|Vibration strength"
        );
        Add(
            list,
            ControlsHandsPage,
            SettingTier.Advanced,
            "Interaction|HapticDetail|Vibration detail",
            "Interaction|StaminaHaptics",
            "Interaction|WarmHandsAtFire",
            "UI|TickHaptics|Menu ticks",
            "Locomotion|StepWarning",
            "Avatar|WristOffsetBack",
            "Avatar|WristOffsetSide",
            "Avatar|WristOffsetUp",
            "Avatar|HandPitch",
            "Avatar|HandYaw",
            "Avatar|HandRoll"
        );
        Add(
            list,
            ControlsMovingPage,
            SettingTier.Main,
            "Locomotion|MoveRelativeTo|Walk direction",
            "Locomotion|SprintMode",
            "Locomotion|CrouchMode",
            "Locomotion|PhysicalCrouch|Crouch by crouching",
            "Locomotion|ArmSwingSprint|Sprint by arm swing",
            "Locomotion|HopToJump|Jump by hopping"
        );
        Add(
            list,
            ControlsMovingPage,
            SettingTier.Advanced,
            "Locomotion|StickDeadzone",
            "Locomotion|LeanLimit",
            "Locomotion|CrouchDepth"
        );
        Add(
            list,
            ControlsClimbingPage,
            SettingTier.Main,
            "Interaction|GrabToClimb",
            "Interaction|ArmLunge|Lunge by hand",
            "Interaction|RopeHandOverHand|Rope hand over hand",
            "Interaction|PitonGripHang|Hang by grip"
        );
        Add(
            list,
            ControlsClimbingPage,
            SettingTier.Advanced,
            "Interaction|ClimbGrabRadius",
            "Interaction|ClimbReachAssist",
            "Interaction|ClimbArmGain",
            "Interaction|ClimbRegripGrace",
            "Interaction|LungeSpeed",
            "Interaction|ClimbGrabFromHand",
            "Interaction|ClimbHoverRing",
            "Interaction|RopeSwingPump",
            "Interaction.Tools|HandSteerGlider"
        );
        Add(
            list,
            ControlsButtonsPage,
            SettingTier.Main,
            "Interaction|DropButton",
            "Interaction.Ping|PingButton|Extra ping button",
            "Interaction.Ping|Hand|Ping aims with",
            "Voice|PushToTalkButton"
        );
        Add(
            list,
            ControlsButtonsPage,
            SettingTier.Advanced,
            "Interaction.Ping|AimPreview|Ping aim preview",
            "Interaction.Ping|MarkerAngle|Ping marker size"
        );
        Add(
            list,
            GraphicsPage,
            SettingTier.Main,
            "Render|RenderScale|Resolution scale",
            "Render|Foveation|Foveated rendering",
            "Render|FoveationEyeTracked|Foveation follows eyes",
            "Render|Antialiasing|Anti-aliasing",
            "Render|MSAA|MSAA",
            "Camera|DesktopMirror|Desktop window"
        );
        Add(
            list,
            GraphicsPage,
            SettingTier.Advanced,
            "Render|ShadowDistance",
            "Render|ShadowCascades",
            "Render|ShadowResolution",
            "Render|ShadowSoftness",
            "Render|AmbientOcclusion",
            "Render|EdgeDetection|Outlines",
            "Render|LensFlare",
            "Render|NearSmokeFade",
            "Interaction.Lights|HeldLightShadows",
            "Interaction.Binoculars|LensResolution|Binoculars sharpness"
        );
        Add(
            list,
            InterfaceHudPage,
            SettingTier.Main,
            "UI.HUD|HudMode|HUD position",
            "UI.HUD|StaminaView|Stamina bar",
            "UI.HUD|WristHand|HUD wrist",
            "UI.HUD|Reticle",
            "UI|StatusOverlays|Status effects"
        );
        Add(
            list,
            InterfaceHudPage,
            SettingTier.Advanced,
            "UI.HUD|HudDistance",
            "UI.HUD|HudWidth",
            "UI.HUD|HudTilt",
            "UI.HUD|HudFollowAngle",
            "UI.HUD|WristWidth",
            "UI.Status|PeripheralIntensity",
            "UI.Status|DyingTint",
            "UI|StatusAlerts",
            "UI|HeldItemGauges",
            "UI|SpectateOnPlayer",
            "UI|WorldBanners",
            "UI.Hand|ProgressRing",
            "UI.Hand|ProgressRingSize",
            "UI.Hand|FriendFeed",
            "UI.Hand|FriendFeedWidth"
        );
        Add(
            list,
            InterfaceMenusPage,
            SettingTier.Main,
            "UI|MenuDistance",
            "UI|MenuWidth|Menu size",
            "UI|TextScale|Text size",
            "UI.Pointer|PointerHand|Menu pointer hand"
        );
        Add(
            list,
            InterfaceMenusPage,
            SettingTier.Advanced,
            "UI|MenuTilt",
            "UI|MenuFollow",
            "UI|MenuFollowAngle",
            "UI|MenuPanels",
            "UI|MenuBackplate",
            "UI|MenuBackplateAdaptive|Adaptive backplate",
            "UI|MenuBackplateOpacity",
            "UI|TitleOnBeach",
            "UI|TitleMenuDistance",
            "UI|TitleReach",
            "UI|PauseOnDashboard",
            "UI.Pointer|PokeMenus",
            "UI.Pointer|ScrollSpeed",
            "UI.Keyboard|KeyboardDistance",
            "UI.Keyboard|KeyboardWidth",
            "UI.Keyboard|KeyboardTilt",
            "UI.Keyboard|PokeKeys",
            "UI.Loading|LoadingSpace",
            "UI.RunFlow|EndScreenWidth",
            "UI.RunFlow|EndScreenDistance"
        );
        Add(
            list,
            InterfaceHintsPage,
            SettingTier.Main,
            "UI|ActionHints",
            "UI|ButtonLabels",
            "UI|TargetPrompt|Prompt at the target",
            "UI|TargetNames|Item names",
            "UI|NameTagScale|Name tag size",
            "UI|CueVolume"
        );
        Add(
            list,
            InterfaceHintsPage,
            SettingTier.Advanced,
            "UI|ReachRay",
            "UI|ActionHintText|Hint text",
            "UI|FirstTimeRefusalLabels|First-time reasons",
            "UI|ColorBlindNames",
            "UI|ControllerModel",
            "UI.Lobby|InviteNote"
        );
        Add(
            list,
            InterfaceBooksPage,
            SettingTier.Main,
            "UI.Passport|PassportAtHand|Passport in hand",
            "UI.Passport|GuidebookAtHand|Guidebook in hand",
            "UI.Lobby|PassInHand|Boarding pass in hand"
        );
        Add(
            list,
            InterfaceBooksPage,
            SettingTier.Advanced,
            "UI.Passport|PassportWidth",
            "UI.Passport|BookLift",
            "UI.Passport|BookSide",
            "UI.Passport|SwipeToFlip",
            "UI.Lobby|CardWidth",
            "UI.Lobby|DockAtKiosk",
            "UI.Lobby|PassWidth",
            "UI.Lobby|OptionsWidth",
            "UI.Lobby|MaxDistance",
            "UI.Wheels|WheelSize",
            "UI.Wheels|PickDepth"
        );
        Add(
            list,
            ItemsGrabPage,
            SettingTier.Main,
            "Interaction|GrabToPickUp|Grab to pick up",
            "Interaction|ThrowByHand|Throw by hand",
            "Interaction|EatAtMouth|Eat at your mouth",
            "Interaction|ReleaseToDrop|Open hand to drop",
            "Interaction|HandAimedInteract|Point to interact"
        );
        Add(
            list,
            ItemsGrabPage,
            SettingTier.Advanced,
            "Interaction|GrabRadius",
            "Interaction|ThrowMinSpeed",
            "Interaction|ThrowVelocityScale",
            "Interaction|ThrowFullSpeed",
            "Interaction|RequireTwoHands",
            "Interaction|AimHoldAlignment",
            "Interaction|HeldItemScale|Held item size",
            "Interaction.Aim|HandAim|Aim with the hand",
            "Interaction.Aim|TwoHandMinSeparation|Two-hand min distance",
            "Interaction.Aim|AimLine",
            "Avatar|ItemsFollowHand"
        );
        Add(
            list,
            ItemsBeltPage,
            SettingTier.Main,
            "Inventory|BodySlots|Belt slots",
            "Inventory|SlotLayout|Slot position",
            "Inventory|SlotRadius|Belt size",
            "Inventory|SlotHeight|Belt height",
            "Inventory|SlotDistance|Belt distance",
            "Inventory|BackpackOverShoulder|Backpack over shoulder",
            "Inventory|BackpackSlot|Backpack slot on belt"
        );
        Add(
            list,
            ItemsBeltPage,
            SettingTier.Advanced,
            "Inventory|HolsterOnRelease",
            "Inventory|PackPanel",
            "Inventory|SlotGhosts"
        );
        Add(
            list,
            ItemsToolsPage,
            SettingTier.Main,
            "Interaction.Binoculars|Mode|Binoculars view",
            "Interaction.Binoculars|Activation|Binoculars button",
            "Interaction.Tools|TwistScroll|Twist to scroll",
            "Interaction.Tools|PullRope|Pull rope by hand",
            "Interaction.Lights|StrikeToLight|Strike to light"
        );
        Add(
            list,
            ItemsToolsPage,
            SettingTier.Advanced,
            "Interaction.Binoculars|EyeDistance",
            "Interaction.Binoculars|TwistZoom",
            "Interaction.Lights|PullToLight",
            "Interaction.Lights|StrikeSpeed",
            "Interaction.Tools|TwistStepDegrees",
            "Interaction.Tools|HammerSpikes",
            "Interaction.Tools|HammerStrikes"
        );
        Add(
            list,
            ItemsGesturesPage,
            SettingTier.Main,
            "Interaction|CookOverFire",
            "Interaction|LiftLidToOpen",
            "Interaction|TouchStatue",
            "Interaction|BugleAtMouth",
            "Interaction|LightWithFlame",
            "Interaction|PressToBody|Heal by pressing"
        );
        Add(
            list,
            ItemsGesturesPage,
            SettingTier.Advanced,
            "Interaction|ParasolRunner",
            "Interaction|ReadAtFace",
            "Interaction|CommuneAtFace",
            "Interaction|BookOverBones",
            "Interaction|GuardWastedItems",
            "Interaction|AmuletInSocket",
            "Interaction|PalmsOnPillar",
            "Interaction|HandIntoPortal"
        );
        Add(
            list,
            ItemsFriendsPage,
            SettingTier.Main,
            "Social|HandInteract|Grab friends",
            "Social|ReachOut|Reach out to help",
            "Social|FeedAtMouth|Feed friends by hand",
            "Social|CarryWithBothHands"
        );
        Add(
            list,
            ItemsFriendsPage,
            SettingTier.Advanced,
            "Social|HandReach",
            "Social|StruggleByShaking",
            "Social|GiveUpGuard",
            "Social|PullToPluck",
            "Social|ShoveKick"
        );
        Add(
            list,
            BodyYourPage,
            SettingTier.Main,
            "Avatar|OwnBody|Visible body",
            "Avatar|HandScale|Hand size",
            "Emotes|GestureEmotes|Emote by gesture"
        );
        Add(
            list,
            BodyYourPage,
            SettingTier.Advanced,
            "Avatar|ArmIK",
            "Avatar|FingerCurls",
            "Avatar|HeadLook",
            "Avatar|BodyLean",
            "Avatar|ReachGhostHand",
            "Emotes|TrackedArms|Arms during emotes"
        );
        Add(
            list,
            BodyPlayersPage,
            SettingTier.Main,
            "Multiplayer|ShowRemotePoses|Show friends' movement",
            "Multiplayer|SendPose|Share my movement",
            "Multiplayer|SendEyeGaze|Share my eye gaze",
            "Voice|SpeakingIcons",
            "Voice|HandToMouthTalk|Hand-to-mouth talk",
            "Voice|PalmMute|Mute with palm",
            "Voice|PreferHeadsetMic|Use headset microphone"
        );
        Add(
            list,
            BodyPlayersPage,
            SettingTier.Advanced,
            "Multiplayer|PoseInterpolationDelayMs|Smoothing delay",
            "Voice|SpeakingIconRange",
            "Voice|SpeakingIconSize"
        );
        Add(
            list,
            HelpTroubleshootingPage,
            SettingTier.Main,
            "Debug|Mode|Debug mode",
            "Debug|ShowFrameStats|Frame stats on wrist"
        );
        Add(
            list,
            HelpTroubleshootingPage,
            SettingTier.Advanced,
            "Sandbox|Enabled|Creative mode",
            "Sandbox|SpawnDistance"
        );
        Hide(
            list,
            "Render|IncrementalGC",
            "Render|FrameTimingLogSeconds",
            "Render|PerfLogSeconds",
            "Render|SharedEyeCulling",
            "Render|SteadyShadows",
            "Render|SharedShadowMap",
            "Render|LeanPrepass",
            "Render|SkipIdlePasses",
            "Render|HiddenAreaMask",
            "Render|EyeLockedOverlays",
            "Render|SharedEyeEffects",
            "UI|EvenPaper",
            "XR|DepthSubmission",
            "XR|StartTimeoutSeconds",
            "XR|PauseInputOnFocusLoss",
            "Debug|PingProbe",
            "Avatar|NeckBack",
            "Avatar|NeckDrop",
            "Emotes|FullBodyEmotes"
        );
        return list;
    }
}
