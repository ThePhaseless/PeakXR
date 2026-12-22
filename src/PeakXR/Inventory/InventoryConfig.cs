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
        packSlot,
        packPanel,
        ghosts;
    private ConfigEntry<string> layout;
    private ConfigEntry<float> radius,
        height,
        distance;

    public bool BodySlots => bodySlots?.Value ?? true;
    public bool HolsterOnRelease => holsterOnRelease?.Value ?? true;
    public bool BackpackOverShoulder => backpackOverShoulder?.Value ?? true;

    /// <summary>The pack's belt slot (<see cref="BodySlotLayout"/>'s last), there while a pack is worn.</summary>
    public bool PackSlot => packSlot?.Value ?? true;
    public bool PackPanel => packPanel?.Value ?? true;
    public bool Ghosts => ghosts?.Value ?? true;
    public string Layout => layout?.Value ?? BodySlotLayout.Belt;
    public float Radius => radius?.Value ?? 0.12f;
    public float Height => height?.Value ?? 0f;
    public float Distance => distance?.Value ?? 0f;

    /// <summary>Raised when a layout setting changes, so the slot anchors are rebuilt; <see cref="Ghosts"/> too, since
    /// a belt nobody sees keeps the game's order (#444).</summary>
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
                    "How big the belt slots look, and how close your hand must be to use one.",
                    new AcceptableValueRange<float>(
                        BodySlotLayout.MinRadius,
                        BodySlotLayout.MaxRadius
                    )
                )
            ),
            height = file.Bind(
                s,
                "SlotHeight",
                0f,
                new ConfigDescription(
                    "Moves the belt slots up or down; look down to see them move.",
                    new AcceptableValueRange<float>(
                        -BodySlotLayout.MaxHeightOffset,
                        BodySlotLayout.MaxHeightOffset
                    )
                )
            ),
            distance = file.Bind(
                s,
                "SlotDistance",
                0f,
                new ConfigDescription(
                    "Moves the belt slots nearer to you or farther away; look down to see them move.",
                    new AcceptableValueRange<float>(
                        BodySlotLayout.MinDistanceOffset,
                        BodySlotLayout.MaxDistanceOffset
                    )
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
            packSlot = file.Bind(
                s,
                "BackpackSlot",
                true,
                "A belt slot for your backpack, beside the item slots on your main hand's side."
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
        cfg.distance.SettingChanged += (_, _) => cfg.Revision++;
        cfg.ghosts.SettingChanged += (_, _) => cfg.Revision++;
        Instance = cfg;
    }
}
