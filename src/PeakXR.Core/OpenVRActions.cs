using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;

namespace PeakXR.Core;

/// <summary>An input action of PeakXR's SteamVR Input manifest; the value is its bit in a bound-actions mask.</summary>
public enum OpenVRAction
{
    Trigger,
    TriggerClick,
    TriggerTouch,
    Grip,
    GripClick,
    Primary,
    PrimaryTouch,
    Secondary,
    SecondaryTouch,
    Stick,
    StickClick,
    StickTouch,
    ThumbrestTouch,
    Menu,
    Pad,
    PadClick,
    PadTouch,
    PadForce,
    GripForce,
    MenuTouch,
}

public enum OpenVRActionKind
{
    Boolean,
    Vector1,
    Vector2,
}

/// <summary>
/// SteamVR Input for the OpenVR backend (#226). Valve's Unity OpenVR plugin (XRSDKOpenVR 1.2.4, Windows) gives
/// <c>InputDevices</c> only pose usages, so buttons are read through IVRInput with this action manifest and its
/// default bindings. Each action stands for one Unity OpenXR usage, so the bound actions of a hand make the same
/// <see cref="ControllerLayout"/> as the matching OpenXR profile and <see cref="ControllerMap"/> stays one mapping.
/// Controller types without bindings here (the Steam Frame, Pico, Cosmos) get SteamVR's own remapping from these.
/// </summary>
public static class OpenVRActions
{
    public const string Set = "/actions/peakxr";
    public const string Haptic = Set + "/out/haptic";
    public const string ManifestFile = "actions.json";

    static readonly (string Name, OpenVRActionKind Kind, string Usage)[] Table =
    {
        ("trigger", OpenVRActionKind.Vector1, "Trigger"),
        ("trigger_click", OpenVRActionKind.Boolean, "TriggerButton"),
        ("trigger_touch", OpenVRActionKind.Boolean, "TriggerTouch"),
        ("grip", OpenVRActionKind.Vector1, "Grip"),
        ("grip_click", OpenVRActionKind.Boolean, "GripButton"),
        ("primary", OpenVRActionKind.Boolean, "PrimaryButton"),
        ("primary_touch", OpenVRActionKind.Boolean, "PrimaryTouch"),
        ("secondary", OpenVRActionKind.Boolean, "SecondaryButton"),
        ("secondary_touch", OpenVRActionKind.Boolean, "SecondaryTouch"),
        ("stick", OpenVRActionKind.Vector2, "Primary2DAxis"),
        ("stick_click", OpenVRActionKind.Boolean, "Primary2DAxisClick"),
        ("stick_touch", OpenVRActionKind.Boolean, "Primary2DAxisTouch"),
        ("thumbrest_touch", OpenVRActionKind.Boolean, "ThumbrestTouch"),
        ("menu", OpenVRActionKind.Boolean, "MenuButton"),
        ("pad", OpenVRActionKind.Vector2, "Secondary2DAxis"),
        ("pad_click", OpenVRActionKind.Boolean, "Secondary2DAxisClick"),
        ("pad_touch", OpenVRActionKind.Boolean, "Secondary2DAxisTouch"),
        ("pad_force", OpenVRActionKind.Vector1, "Secondary2DAxisForce"),
        ("grip_force", OpenVRActionKind.Vector1, "GripForce"),
        ("menu_touch", OpenVRActionKind.Boolean, "MenuTouch"),
    };

    public static int Count => Table.Length;

    public static string Path(OpenVRAction a) => Set + "/in/" + Table[(int)a].Name;

    public static OpenVRActionKind Kind(OpenVRAction a) => Table[(int)a].Kind;

    // Default bindings, one line per source: hand (* both, l, r), component, mode, then input=action pairs.
    // Component paths are those of each driver's input profile (SteamVR drivers/*/resources/input/*_profile.json);
    // holographic_controller's come from Valve's own WMR bindings, as Linux SteamVR ships no WMR profile.
    static readonly (string Type, string[] Sources)[] Defaults =
    {
        (
            "knuckles",
            new[]
            {
                "* trigger trigger pull=trigger click=trigger_click touch=trigger_touch",
                "* grip trigger pull=grip",
                "* grip force_sensor force=grip_force",
                "* a button click=primary touch=primary_touch",
                "* b button click=secondary touch=secondary_touch",
                "* thumbstick joystick position=stick click=stick_click touch=stick_touch",
                "* trackpad trackpad position=pad touch=pad_touch",
                "* trackpad force_sensor force=pad_force",
            }
        ),
        (
            "oculus_touch",
            new[]
            {
                "* trigger trigger pull=trigger click=trigger_click touch=trigger_touch",
                "* grip trigger pull=grip click=grip_click",
                "l x button click=primary touch=primary_touch",
                "l y button click=secondary touch=secondary_touch",
                "r a button click=primary touch=primary_touch",
                "r b button click=secondary touch=secondary_touch",
                "* joystick joystick position=stick click=stick_click touch=stick_touch",
                "* thumbrest button touch=thumbrest_touch",
                "l system button click=menu touch=menu_touch",
            }
        ),
        (
            "vive_controller",
            new[]
            {
                "* trigger trigger pull=trigger click=trigger_click",
                "* grip button click=grip_click",
                "* trackpad trackpad position=stick click=stick_click touch=stick_touch",
                "* application_menu button click=menu",
            }
        ),
        (
            "holographic_controller",
            new[]
            {
                "* trigger trigger pull=trigger click=trigger_click",
                "* grip button click=grip_click",
                "* joystick joystick position=stick click=stick_click",
                "* trackpad trackpad position=pad click=pad_click touch=pad_touch",
                "* application_menu button click=menu",
            }
        ),
        (
            "generic",
            new[]
            {
                "* trigger trigger pull=trigger click=trigger_click",
                "* grip button click=grip_click",
                "* joystick joystick position=stick click=stick_click touch=stick_touch",
                "l x button click=primary",
                "l y button click=secondary",
                "r a button click=primary",
                "r b button click=secondary",
            }
        ),
    };

    public static readonly string[] ControllerTypes = Types();

    static string[] Types()
    {
        var t = new string[Defaults.Length];
        for (int i = 0; i < t.Length; i++)
            t[i] = Defaults[i].Type;
        return t;
    }

    public static string BindingFile(string controllerType) =>
        "bindings_" + controllerType + ".json";

    /// <summary>
    /// What to log for SteamVR's VREvent_Input_BindingLoadFailed (#284). The event names no device (its index is
    /// k_unTrackedDeviceIndexInvalid; the binding comes as path handles), so the note lists the connected devices'
    /// input types (<paramref name="devices"/>: each one's Prop_ControllerType_String and whether it is the headset)
    /// that have no file here. <paramref name="expected"/> when only a headset's type lacks one: PeakXR binds no
    /// headset input, and SteamVR reports that type on every launch (ALVR's <c>oculus_hmd</c>).
    /// </summary>
    public static string BindingFailNote(
        IReadOnlyList<(string Type, bool Headset)> devices,
        out bool expected
    )
    {
        var headset = new List<string>();
        var other = new List<string>();
        var bound = new List<string>();
        foreach (var (type, isHeadset) in devices)
        {
            if (string.IsNullOrEmpty(type))
                continue;
            var list =
                Array.IndexOf(ControllerTypes, type) >= 0 ? bound
                : isHeadset ? headset
                : other;
            if (!list.Contains(type))
                list.Add(type);
        }
        expected = headset.Count > 0 && other.Count == 0;
        if (expected)
            return $"SteamVR has no PeakXR binding for the headset's input type '{string.Join("', '", headset)}': expected, PeakXR binds no headset input";
        if (other.Count > 0)
            return $"SteamVR could not load a PeakXR binding: no PeakXR file for input type '{string.Join("', '", other)}'"
                + (headset.Count > 0 ? $" or the headset's '{string.Join("', '", headset)}'" : "");
        return $"SteamVR could not load a PeakXR binding, though every connected input type has a file ({string.Join(", ", bound)}): see SteamVR's vrserver log";
    }

    /// <summary>The action manifest (SteamVR Input format, version 1) with every action and default binding, or only
    /// <paramref name="onlyType"/>'s binding (#213: SteamVR then remaps every controller to that type).</summary>
    public static string Manifest(string onlyType = null)
    {
        var sb = new StringBuilder("{\n  \"actions\": [\n");
        foreach (var (name, kind, _) in Table)
        {
            string type = kind switch
            {
                OpenVRActionKind.Boolean => "boolean",
                OpenVRActionKind.Vector1 => "vector1",
                _ => "vector2",
            };
            sb.Append("    { \"name\": \"")
                .Append(Set)
                .Append("/in/")
                .Append(name)
                .Append("\", \"type\": \"")
                .Append(type)
                .Append("\", \"requirement\": \"optional\" },\n");
        }
        sb.Append("    { \"name\": \"")
            .Append(Haptic)
            .Append("\", \"type\": \"vibration\" }\n  ],\n");
        sb.Append("  \"action_sets\": [ { \"name\": \"")
            .Append(Set)
            .Append("\", \"usage\": \"leftright\" } ],\n");
        sb.Append("  \"default_bindings\": [\n");
        var bindings = new List<string>();
        foreach (var (type, _) in Defaults)
            if (onlyType == null || type == onlyType)
                bindings.Add(
                    "    { \"controller_type\": \""
                        + type
                        + "\", \"binding_url\": \""
                        + BindingFile(type)
                        + "\" }"
                );
        sb.Append(string.Join(",\n", bindings));
        sb.Append("\n  ],\n  \"localization\": [ { \"language_tag\": \"en_US\", \"")
            .Append(Set)
            .Append("\": \"PeakXR\" } ]\n}\n");
        return sb.ToString();
    }

    /// <summary>The default bindings file for <paramref name="controllerType"/> (one of <see cref="ControllerTypes"/>).</summary>
    public static string Bindings(string controllerType)
    {
        var sources = SourcesOf(controllerType);
        var sb = new StringBuilder("{\n  \"controller_type\": \"")
            .Append(controllerType)
            .Append("\",\n  \"name\": \"PeakXR defaults\",\n  \"bindings\": {\n    \"")
            .Append(Set)
            .Append("\": {\n      \"sources\": [\n");
        bool first = true;
        foreach (var hand in new[] { "left", "right" })
        {
            foreach (var line in sources)
            {
                var parts = line.Split(' ');
                if (!OnHand(parts[0], hand))
                    continue;
                sb.Append(first ? "        " : ",\n        ");
                first = false;
                sb.Append("{ \"path\": \"/user/hand/")
                    .Append(hand)
                    .Append("/input/")
                    .Append(parts[1])
                    .Append("\", \"mode\": \"")
                    .Append(parts[2])
                    .Append("\", \"inputs\": { ");
                for (int i = 3; i < parts.Length; i++)
                {
                    var io = parts[i].Split('=');
                    sb.Append(i > 3 ? ", \"" : "\"")
                        .Append(io[0])
                        .Append("\": { \"output\": \"")
                        .Append(Set)
                        .Append("/in/")
                        .Append(io[1])
                        .Append("\" }");
                }
                sb.Append(" } }");
            }
        }
        sb.Append("\n      ],\n      \"haptics\": [\n");
        sb.Append("        { \"path\": \"/user/hand/left/output/haptic\", \"output\": \"")
            .Append(Haptic)
            .Append("\" },\n");
        sb.Append("        { \"path\": \"/user/hand/right/output/haptic\", \"output\": \"")
            .Append(Haptic)
            .Append("\" }\n      ]\n    }\n  }\n}\n");
        return sb.ToString();
    }

    /// <summary>The actions <paramref name="controllerType"/>'s default bindings feed on one hand.</summary>
    internal static IEnumerable<OpenVRAction> Bound(string controllerType, bool left)
    {
        foreach (var line in SourcesOf(controllerType))
        {
            var parts = line.Split(' ');
            if (!OnHand(parts[0], left ? "left" : "right"))
                continue;
            for (int i = 3; i < parts.Length; i++)
            {
                string action = parts[i].Split('=')[1];
                for (int a = 0; a < Table.Length; a++)
                    if (Table[a].Name == action)
                        yield return (OpenVRAction)a;
            }
        }
    }

    static bool OnHand(string spec, string hand) => spec == "*" || spec[0] == hand[0];

    static string[] SourcesOf(string controllerType)
    {
        foreach (var (type, sources) in Defaults)
            if (type == controllerType)
                return sources;
        throw new ArgumentOutOfRangeException(nameof(controllerType), controllerType, null);
    }

    /// <summary>The usage names of the actions in <paramref name="bound"/> (bit n is <see cref="OpenVRAction"/> n),
    /// for <see cref="ControllerLayout.From"/>. Allocates; call when the mask changes.</summary>
    public static string[] Usages(uint bound)
    {
        var names = new List<string>();
        for (int a = 0; a < Table.Length; a++)
            if ((bound & (1u << a)) != 0)
                names.Add(Table[a].Usage);
        return names.ToArray();
    }

    /// <summary>Writes one action's value into the sample field its usage feeds: x for a boolean (non-zero is on)
    /// or a vector1, x and y for a vector2.</summary>
    public static void Apply(ref ControllerSample s, OpenVRAction a, float x, float y)
    {
        bool on = x != 0f;
        switch (a)
        {
            case OpenVRAction.Trigger:
                s.Trigger = x;
                break;
            case OpenVRAction.TriggerClick:
                s.TriggerButton = on;
                break;
            case OpenVRAction.TriggerTouch:
                s.TriggerTouch = on;
                break;
            case OpenVRAction.Grip:
                s.Grip = x;
                break;
            case OpenVRAction.GripClick:
                s.GripButton = on;
                break;
            case OpenVRAction.Primary:
                s.Primary = on;
                break;
            case OpenVRAction.PrimaryTouch:
                s.PrimaryTouch = on;
                break;
            case OpenVRAction.Secondary:
                s.Secondary = on;
                break;
            case OpenVRAction.SecondaryTouch:
                s.SecondaryTouch = on;
                break;
            case OpenVRAction.Stick:
                s.Stick = new Vector2(x, y);
                break;
            case OpenVRAction.StickClick:
                s.StickClick = on;
                break;
            case OpenVRAction.StickTouch:
                s.StickTouch = on;
                break;
            case OpenVRAction.ThumbrestTouch:
                s.ThumbrestTouch = on;
                break;
            case OpenVRAction.Menu:
                s.Menu = on;
                break;
            case OpenVRAction.Pad:
                s.Pad = new Vector2(x, y);
                break;
            case OpenVRAction.PadClick:
                s.PadClick = on;
                break;
            case OpenVRAction.PadTouch:
                s.PadTouch = on;
                break;
            case OpenVRAction.PadForce:
                s.PadForce = x;
                break;
            case OpenVRAction.GripForce:
                s.GripForce = x;
                break;
            case OpenVRAction.MenuTouch:
                s.MenuTouch = on;
                break;
        }
    }
}
