using BepInEx.Configuration;
using PeakXR.Core;

namespace PeakXR.Inventory;

/// <summary>Body-slot inventory settings, bound by <see cref="InventoryFeature"/>.</summary>
internal sealed class InventoryConfig
{
    public static InventoryConfig Instance { get; private set; } = new();

    private ConfigEntry<bool> bodySlots,
        holsterOnRelease,
        backpackOverShoulder,
        packPanel,
        ghosts;
    private ConfigEntry<string> layout;
    private ConfigEntry<float> radius,
        height;

    public bool BodySlots => bodySlots?.Value ?? true;
    public bool HolsterOnRelease => holsterOnRelease?.Value ?? true;
    public bool BackpackOverShoulder => backpackOverShoulder?.Value ?? true;
    public bool PackPanel => packPanel?.Value ?? true;
    public bool Ghosts => ghosts?.Value ?? true;
    public string Layout => layout?.Value ?? BodySlotLayout.Belt;
    public float Radius => radius?.Value ?? 0.12f;
    public float Height => height?.Value ?? 0f;

    /// <summary>Raised when a layout setting changes, so the slot anchors are rebuilt.</summary>
    public int Revision { get; private set; }

    public static void Bind(ConfigFile file)
    {
        const string s = "Inventory";
        var cfg = new InventoryConfig
        {
            bodySlots = file.Bind(
                s,
                "BodySlots",
                true,
                "Reach to a slot on your body and grip to draw its item, or open your hand over a slot to put one away."
            ),
            layout = file.Bind(
                s,
                "SlotLayout",
                BodySlotLayout.Belt,
                new ConfigDescription(
                    "Where the hotbar slots sit. Belt: in front of your hips. Chest: across your chest.",
                    new AcceptableValueList<string>(BodySlotLayout.Names)
                )
            ),
            radius = file.Bind(
                s,
                "SlotRadius",
                0.12f,
                new ConfigDescription(
                    "How close your hand must be to a hotbar slot to use it.",
                    new AcceptableValueRange<float>(0.06f, 0.25f)
                )
            ),
            height = file.Bind(
                s,
                "SlotHeight",
                0f,
                new ConfigDescription(
                    "Moves the hotbar slots up or down.",
                    new AcceptableValueRange<float>(-0.25f, 0.25f)
                )
            ),
            holsterOnRelease = file.Bind(
                s,
                "HolsterOnRelease",
                true,
                "Opening your hand over a slot puts the held item away."
            ),
            backpackOverShoulder = file.Bind(
                s,
                "BackpackOverShoulder",
                true,
                "Grip over a shoulder to take your backpack or open its wheel, or let go of an item there to pack it."
            ),
            packPanel = file.Bind(
                s,
                "PackPanel",
                true,
                "Backpacks open as the game's wheel in the world, above a pack in your hand or one you point at."
            ),
            ghosts = file.Bind(
                s,
                "SlotGhosts",
                true,
                "Shows your hotbar slots on your body, each with its item's icon or a faint ring when empty."
            ),
        };
        cfg.layout.SettingChanged += (_, _) => cfg.Revision++;
        cfg.radius.SettingChanged += (_, _) => cfg.Revision++;
        cfg.height.SettingChanged += (_, _) => cfg.Revision++;
        Instance = cfg;
    }
}
