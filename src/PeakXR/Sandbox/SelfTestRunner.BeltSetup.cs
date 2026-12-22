using System;
using System.Collections;
using System.Collections.Generic;
using BepInEx.Configuration;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Inventory;
using PeakXR.Rig;
using PeakXR.UI.Guide;
using PeakXR.UI.Settings;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// The item belt's size, height and distance (#462) and the neck it hangs from (#441): the sliders in the airport
/// (vr.664), the setup's belt step at the title (vr.665), the slots with the body ahead of the view (vr.668) and the
/// title's belt after a run (vr.669). Settings are looked up by name, so on a build without one the step fails and
/// names it.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>How far (m, tracking space) a slot may be from where the player's tracked neck puts it.</summary>
    const float SlotOnNeck = 0.005f;

    /// <summary>At the sliders' ends a slot must be this close to a look <see cref="BeltViewPitch"/> down (degrees), a
    /// side slot with the head turned up to <see cref="BeltGlance"/> toward it (BodySlotsTests has the same limits). At
    /// the defaults the belt keeps vr.09's limit, seen in one straight look.</summary>
    const float BeltEndHalfAngle = 45f;
    const float BeltGlance = 40f;

    /// <summary>Where a hand holding an item rests, from the eyes (right hand, x mirrored for the left): ahead of the
    /// player, and hanging at the hip.</summary>
    static readonly (string Name, Vector3 At)[] RestingHands =
    {
        ("resting ahead", new Vector3(0.25f, -0.45f, 0.25f)),
        ("hanging", new Vector3(0.25f, -0.8f, 0f)),
    };

    /// <summary>Size, height, distance: in the order of their rows.</summary>
    static readonly string[] BeltKeys = { "SlotRadius", "SlotHeight", "SlotDistance" };

    /// <summary>The belt's three settings; one this build does not have is a failure.</summary>
    static List<ConfigEntryBase> BeltEntries(List<string> fails)
    {
        var entries = new List<ConfigEntryBase>();
        foreach (var key in BeltKeys)
            if (Bound("Inventory", key) is { } entry)
                entries.Add(entry);
            else
                fails.Add($"there is no Inventory.{key} setting");
        return entries;
    }

    static void SetInventory(string key, object value)
    {
        if (Bound("Inventory", key) is { } entry)
            entry.BoxedValue = value;
    }

    static void SetBelt(Vector3 set)
    {
        for (int i = 0; i < BeltKeys.Length; i++)
            SetInventory(BeltKeys[i], set[i]);
    }

    /// <summary>Saves the belt's settings for <see cref="SetupRestore"/> and starts from the default belt, drawn.</summary>
    void BeltStart(List<ConfigEntryBase> belt)
    {
        setupSaved.Clear();
        foreach (var key in new[] { "BodySlots", "SlotGhosts", "SlotLayout" })
            if (Bound("Inventory", key) is { } entry)
                setupSaved.Add((entry, entry.GetSerializedValue()));
        foreach (var entry in belt)
        {
            setupSaved.Add((entry, entry.GetSerializedValue()));
            entry.BoxedValue = entry.DefaultValue;
        }
        SetInventory("BodySlots", true);
        SetInventory("SlotGhosts", true);
        SetInventory("SlotLayout", BodySlotLayout.Belt);
    }

    /// <summary>The three sliders' defaults and ends, as (size, height, distance).</summary>
    static (Vector3 Usual, Vector3 Min, Vector3 Max) BeltRange(List<ConfigEntryBase> belt)
    {
        Vector3 rest = default,
            min = default,
            max = default;
        for (int i = 0; i < belt.Count; i++)
        {
            var range = (AcceptableValueRange<float>)belt[i].Description.AcceptableValues;
            rest[i] = (float)belt[i].DefaultValue;
            min[i] = range.MinValue;
            max[i] = range.MaxValue;
        }
        return (rest, min, max);
    }

    /// <summary>Each slider at each end with the others at their defaults.</summary>
    static IEnumerable<(string Name, Vector3 Set)> BeltEnds(Vector3 rest, Vector3 min, Vector3 max)
    {
        var names = new[] { "small", "large", "low", "high", "near", "far" };
        for (int i = 0; i < names.Length; i++)
        {
            var set = rest;
            set[i / 2] = i % 2 == 0 ? min[i / 2] : max[i / 2];
            yield return ("belt-" + names[i], set);
        }
    }

    /// <summary>The player's own neck (tracking space), which every slot hangs from.</summary>
    static Vector3 TrackedNeck() =>
        HeadNeck.Point(VRInput.HeadPosition.N(), VRInput.HeadRotation.N(), HeadNeck.Offset, 1f).U();

    static bool AnySlotDrawn()
    {
        for (int i = 0; i < BodySlotLayout.MaxHotbar; i++)
            if (SlotGhosts.Drawn(i) != null)
                return true;
        return false;
    }

    /// <summary>Where the hotbar slots are drawn from the tracked neck, in the slots' own heading; null and a failure
    /// when they are not all drawn. A layout lists them first, left to right.</summary>
    static Vector3[] SlotsDrawn(string at, List<string> fails)
    {
        var slots = new Vector3[BodySlotLayout.MaxHotbar];
        var neck = TrackedNeck();
        var level = Quaternion.Euler(0f, -BodyInventory.Instance.SlotYaw, 0f);
        int drawn = 0;
        for (int i = 0; i < slots.Length; i++)
        {
            var slot = SlotGhosts.Drawn(i);
            if (slot == null)
                continue;
            slots[i] = level * (slot.localPosition - neck);
            drawn++;
        }
        if (drawn == slots.Length)
            return slots;
        fails.Add($"{at}: {drawn} of {slots.Length} slots drawn");
        return null;
    }

    /// <summary>The slots drawn at size, height and distance <paramref name="set"/>: on the tracked neck, moved from
    /// <paramref name="rest"/> (where the default height and distance, both 0, drew them) by what the sliders say, and as
    /// wide as they catch.</summary>
    static void JudgeBeltAt(string at, Vector3 set, Vector3[] rest, List<string> fails)
    {
        // Both layouts' arcs have their axis here behind the neck.
        static float Out(Vector3 p) =>
            LevelOf(p - new Vector3(0f, 0f, BodySlotLayout.BeltCenter.Z));
        var slots = SlotsDrawn(at, fails);
        if (slots == null)
            return;
        var inv = BodyInventory.Instance;
        for (int i = 0; i < slots.Length; i++)
        {
            float off = Vector3.Distance(slots[i], inv.Slot(i).Offset.U());
            if (off > SlotOnNeck)
                fails.Add(F($"{at}: slot {i} {off:0.000} m off where the tracked neck puts it"));
            float up = slots[i].y - rest[i].y;
            float away = Out(slots[i]) - Out(rest[i]);
            if (Mathf.Abs(up - set.y) > SlotOnNeck || Mathf.Abs(away - set.z) > SlotOnNeck)
                fails.Add(
                    F(
                        $"{at}: slot {i} moved {up:0.000} m up and {away:0.000} m away, want {set.y:0.000} and {set.z:0.000}"
                    )
                );
            if (SlotGhosts.Cover(i) < 1f)
                fails.Add(F($"{at}: slot {i} faded to {SlotGhosts.Cover(i):0.00} behind an arm"));
            float size = SlotGhosts.Drawn(i).localScale.x;
            float radius = inv.Slot(i).Radius;
            // The slot whose item is out is drawn larger, as the game's selected cell.
            bool selected = inv.Look(Character.localCharacter, i) == SlotLook.Selected;
            size /= SlotCell.Grow(false, selected, false);
            if (inv.Hovered(i))
                fails.Add($"{at}: a hand is in slot {i}, so its size proves nothing");
            else if (Mathf.Abs(size - 2f * radius) > 0.002f || Mathf.Abs(radius - set.x) > 0.001f)
                fails.Add(
                    F(
                        $"{at}: slot {i} drawn {size:0.000} m wide, catches at {radius:0.000} m, want {2f * set.x:0.000} and {set.x:0.000}"
                    )
                );
        }
    }

    /// <summary>Degrees above the horizon at which <paramref name="eye"/> sees <paramref name="point"/>.</summary>
    static float Elevation(Vector3 eye, Vector3 point) =>
        Mathf.Asin((point - eye).normalized.y) * Mathf.Rad2Deg;

    /// <summary>From the level head no slot reaches up to the settings window: every cell's highest corner is seen under
    /// the window's bottom edge.</summary>
    void JudgeMenuClear(string at, SharedSettingsMenu menu, List<string> fails)
    {
        var eye = VRRig.Instance.Origin.TransformPoint(VRInput.HeadPosition);
        ((RectTransform)menu.m_settingsContentParent).GetWorldCorners(edgeCorners);
        float bottom = Mathf.Min(Elevation(eye, edgeCorners[0]), Elevation(eye, edgeCorners[3]));
        const float half = 0.5f * SlotCell.RingSize;
        for (int i = 0; i < BodySlotLayout.MaxHotbar; i++)
        {
            var slot = SlotGhosts.Drawn(i);
            if (slot == null)
                continue;
            float top = -90f;
            for (int k = 0; k < 4; k++)
                top = Mathf.Max(
                    top,
                    Elevation(
                        eye,
                        slot.TransformPoint(k % 2 == 0 ? -half : half, k < 2 ? -half : half, 0f)
                    )
                );
            if (top >= bottom)
                fails.Add(
                    F(
                        $"{at}: slot {i} reaches {top:0} deg, over the settings window's bottom edge at {bottom:0} deg"
                    )
                );
        }
    }

    /// <summary>
    /// The slots seen by a player looking <see cref="BeltViewPitch"/> down, from the scripted head's own pose: straight
    /// along <paramref name="level"/> and, unless <paramref name="straight"/>, turned <see cref="BeltGlance"/> toward each
    /// side slot. The head pitches first and turns after, so <c>BodyYaw</c> holds the slots under it. Ends level.
    /// </summary>
    IEnumerator BeltSeen(
        string at,
        Vector3 eye,
        Quaternion level,
        bool straight,
        List<string> fails,
        List<string> notes
    )
    {
        var inv = BodyInventory.Instance;
        float limit = straight ? BeltViewHalfAngle : BeltEndHalfAngle;
        var best = new float[BodySlotLayout.MaxHotbar];
        Array.Fill(best, 180f);
        float yaw0 = inv.SlotYaw;
        float swung = 0f;
        var down = Quaternion.Euler(BeltViewPitch, 0f, 0f);
        foreach (float turn in straight ? new[] { 0f } : new[] { 0f, -BeltGlance, BeltGlance })
        {
            ScriptHead(eye, level, level * down);
            yield return Frames(3);
            ScriptHead(eye, level, Quaternion.Euler(0f, turn, 0f) * level * down);
            yield return Frames(3);
            swung = Mathf.Max(swung, Mathf.Abs(Mathf.DeltaAngle(yaw0, inv.SlotYaw)));
            for (int i = 0; i < best.Length; i++)
            {
                var slot = SlotGhosts.Drawn(i);
                if (slot == null || turn * inv.Slot(i).Heading < 0f)
                    continue;
                best[i] = Mathf.Min(
                    best[i],
                    SelfTestChecks.AngleOff(
                        VRInput.HeadPosition.N(),
                        (VRInput.HeadRotation * Vector3.forward).N(),
                        slot.localPosition.N()
                    )
                );
            }
        }
        ScriptHead(eye, level);
        yield return Frames(3);
        for (int i = 0; i < best.Length; i++)
            if (best[i] > limit)
                fails.Add(
                    F(
                        $"{at}: slot {i} {best[i]:0} deg off a {BeltViewPitch:0} deg look down > {limit:0}"
                    )
                );
        if (swung > 1f)
            fails.Add(
                F($"{at}: the slots turned {swung:0.0} deg under a look down, want 1 at most")
            );
        notes.Add(F($"{at}: {Mathf.Max(best):0} deg off the look down"));
    }

    static Vector3 BeltMiddle() =>
        (BeltSlotWorld(0) + BeltSlotWorld(1) + BeltSlotWorld(2)) / BodySlotLayout.MaxHotbar;

    /// <summary>The hand to a tracking-space point that may move with the body, and three frames on it.</summary>
    IEnumerator HandOnto(bool left, Func<Vector3> tracking)
    {
        yield return MoveTo(left, () => VRRig.Instance.Origin.TransformPoint(tracking()), 0.35f);
        for (int i = 0; i < 3; i++)
        {
            SetHand(left, tracking());
            yield return null;
        }
    }

    /// <summary>
    /// <c>vr.664-belt-sliders</c> (#462), airport: Items / Belt shows Belt size, height and
    /// distance with Advanced closed. The real slots follow each slider to its ends (both layouts), as wide as they
    /// catch, on the tracked neck, seen by looking down and never over the menu. With <c>Inventory.SlotGhosts</c> off
    /// they show while the page does. With the menu closed either hand reaches its side slot and the front one at both
    /// extreme corners, and at the defaults a resting or hanging hand is in no slot. The caller puts the settings back.
    /// </summary>
    IEnumerator BeltSlidersStep()
    {
        var fails = new List<string>();
        var notes = new List<string>();
        var belt = BeltEntries(fails);
        BeltStart(belt);
        yield return OpenVRTab();
        if (!stepOk)
            yield break;
        yield return HandsAside();
        try
        {
            yield return BeltPage(vrTabMenu, belt, fails, notes);
            if (belt.Count == BeltKeys.Length)
                yield return BeltHands(BeltRange(belt), fails);
        }
        finally
        {
            ReleaseHead();
        }
        Conclude(fails, notes);
    }

    /// <summary>vr.664 with the menu open; ends with it closed.</summary>
    IEnumerator BeltPage(
        SharedSettingsMenu menu,
        List<ConfigEntryBase> belt,
        List<string> fails,
        List<string> notes
    )
    {
        VRTabGrid.Select(menu, SettingCatalog.MainPage);
        yield return Wait(FillSeconds);
        yield return OpenRow(SettingCatalog.ItemsPage);
        yield return OpenRow(SettingCatalog.ItemsBeltPage);
        if (VRTab.Nav.Current != SettingCatalog.ItemsBeltPage || VRTab.Nav.AdvancedOpen)
            fails.Add(
                $"Items / Belt opened on {VRTab.Nav.Current}, Advanced open {VRTab.Nav.AdvancedOpen}"
            );
        RowsInOrder(menu, "Items / Belt", belt, false, fails);
        yield return ShotAt("vr-664-page", CentreOf(menu.transform));
        if (belt.Count < BeltKeys.Length)
            yield break;

        // The pause menu freezes the body, so the slots keep the heading they have.
        var eye = VRInput.HeadPosition;
        var level = Quaternion.Euler(0f, BodyInventory.Instance.SlotYaw, 0f);
        ScriptHead(eye, level);
        yield return Frames(3);
        var (rest, min, max) = BeltRange(belt);
        foreach (var layout in BodySlotLayout.Names)
        {
            bool chest = layout == BodySlotLayout.Chest;
            string at = layout + " at the defaults";
            SetInventory("SlotLayout", layout);
            SetBelt(rest);
            yield return Frames(2);
            var home = SlotsDrawn(at, fails);
            if (home == null)
                break;
            JudgeBeltAt(at, rest, home, fails);
            JudgeMenuClear(at, menu, fails);
            yield return BeltSeen(at, eye, level, !chest, fails, notes);
            foreach (
                var (name, set) in chest
                    ? new[] { ("chest-near", min), ("chest-far", max) }
                    : BeltEnds(rest, min, max)
            )
            {
                SetBelt(set);
                yield return Frames(2);
                JudgeBeltAt(name, set, home, fails);
                // The chest's slots at their farthest reach 2 degrees over the window's empty bottom edge.
                if (name != "chest-far")
                    JudgeMenuClear(name, menu, fails);
                yield return ShotAt("vr-664-" + name, BeltMiddle());
                yield return BeltSeen(name, eye, level, false, fails, notes);
            }
        }

        SetInventory("SlotLayout", BodySlotLayout.Belt);
        SetBelt(rest);
        SetInventory("SlotGhosts", false);
        yield return Frames(2);
        SlotsDrawn("SlotGhosts off, page on show", fails);
        ClosePause();
        yield return Frames(2);
        if (AnySlotDrawn())
            fails.Add("SlotGhosts off: the slots are still drawn 2 frames after the menu closed");
        SetInventory("SlotGhosts", true);
        yield return WaitFor(() => !GUIManager.InPauseMenu, 3f);
        yield return Wait(0.3f);
    }

    /// <summary>vr.664 with the menu closed: the reach at the extreme corners, and the hands at rest at the
    /// defaults (a player may set the belt where a hand rests, #462).</summary>
    IEnumerator BeltHands((Vector3 Usual, Vector3 Min, Vector3 Max) range, List<string> fails)
    {
        var inv = BodyInventory.Instance;
        if (!inv.Valid)
        {
            fails.Add("no body slots with the menu closed");
            yield break;
        }
        static int SideSlot(bool left) => left ? 0 : BodySlotLayout.MaxHotbar - 1;
        foreach (var (at, set) in new[] { ("all at least", range.Min), ("all at most", range.Max) })
        {
            SetBelt(set);
            yield return Frames(2);
            foreach (bool left in BothHands)
            {
                var aside = Script(left).Position;
                foreach (int slot in new[] { SideSlot(left), 1 })
                {
                    yield return HandOnto(left, () => inv.Anchor(slot));
                    if (OverReach(left) is { } far)
                        fails.Add($"{at}, slot {slot}: {far}");
                    if (!inv.HandInSlot(left) || !inv.Hovered(slot))
                        fails.Add($"{at}: the {HandName(left)} hand on slot {slot} is not in it");
                }
                yield return MoveTrack(left, aside, 0.35f);
            }
        }
        SetBelt(range.Usual);
        foreach (var layout in BodySlotLayout.Names)
        {
            SetInventory("SlotLayout", layout);
            yield return Frames(2);
            foreach (bool left in BothHands)
            {
                var aside = Script(left).Position;
                foreach (var (name, pose) in RestingHands)
                {
                    var from = new Vector3(left ? -pose.x : pose.x, pose.y, pose.z);
                    yield return HandOnto(left, () => inv.Anchor(SideSlot(left)));
                    yield return HandOnto(
                        left,
                        () => VRInput.HeadPosition + Quaternion.Euler(0f, inv.SlotYaw, 0f) * from
                    );
                    for (int i = 0; i < BodySlotLayout.MaxHotbar; i++)
                    {
                        // As far out as a slot keeps an item whose hand was in it.
                        float keeps = inv.Slot(i).Radius * BodySlotLayout.ReleaseExit;
                        float d = Vector3.Distance(Script(left).Position, inv.Anchor(i));
                        if (d <= keeps)
                            fails.Add(
                                F(
                                    $"{layout} at the defaults: the {HandName(left)} hand {name} is {d:0.000} m from slot {i}, which keeps an item to {keeps:0.000} m"
                                )
                            );
                    }
                }
                yield return MoveTrack(left, aside, 0.35f);
            }
        }
    }

    /// <summary>The title's settings on the VR tab's <paramref name="page"/>, as <c>GuideStage.OpenSetup</c> opens them;
    /// <see cref="vrTabMenu"/> is the window.</summary>
    IEnumerator OpenTitlePage(string page, bool firstRun)
    {
        // An offline rig's "Failed to connect" modal would cover the page.
        if (Zorro.UI.Modal.Modal.IsOpen)
            Zorro.UI.Modal.Modal.CloseModal();
        var handler = FindAnyObjectByType<MainMenuPageHandler>();
        if (handler == null)
        {
            Fail("no MainMenuPageHandler on the title");
            yield break;
        }
        var settings = handler.TransistionToPage<MainMenuSettingsPage>(
            new Zorro.UI.SetActivePageTransistion()
        );
        yield return null;
        GuideRows.ComfortFirst = false;
        VRTab.Nav.Open(page);
        VRTab.SetupFirstRun = firstRun;
        vrTabMenu = settings != null ? settings.SharedSettingsMenu : null;
        if (!GuideStage.OpenVRTab(vrTabMenu))
        {
            Fail("VR tab not found on the title settings page");
            yield break;
        }
        yield return Wait(1f);
    }

    /// <summary>
    /// <c>vr.665-belt-setup-title</c> (#462): the first-run setup at the title. NEXT leads to the belt's three sliders;
    /// with no character the slots are drawn while they show, follow each slider and the player's turn, and stay under the
    /// menu. DONE marks the setup done, shows the title's main page and takes the slots away. The caller puts the settings
    /// back.
    /// </summary>
    IEnumerator BeltSetupTitleStep()
    {
        var done = GuideFeature.SetupDone;
        if (done == null || !GuideRows.Shown)
        {
            stepSkip = "ui.guide not active";
            yield break;
        }
        var fails = new List<string>();
        var notes = new List<string>();
        var belt = BeltEntries(fails);
        BeltStart(belt);
        setupSaved.Add((done, done.GetSerializedValue()));
        done.Value = false;
        yield return OpenTitlePage(SettingCatalog.SetupPage, firstRun: true);
        if (!stepOk)
            yield break;
        yield return HandsAside();
        try
        {
            yield return BeltSetupTitle(vrTabMenu, done, belt, fails, notes);
        }
        finally
        {
            ReleaseHead();
        }
        Conclude(fails, notes);
    }

    IEnumerator BeltSetupTitle(
        SharedSettingsMenu menu,
        ConfigEntry<bool> done,
        List<ConfigEntryBase> belt,
        List<string> fails,
        List<string> notes
    )
    {
        NavState(menu, SettingCatalog.HelpPage, SettingCatalog.SetupPage, fails);
        EndIs(menu, SetupNav, "Next", fails);
        if (AnySlotDrawn())
            fails.Add("slots drawn on the setup's first step");
        yield return ShotAt("vr-665-setup-1", CentreOf(menu.transform));
        yield return ClickRow(SetupNav);
        NavState(menu, SettingCatalog.HelpPage, SettingCatalog.SetupPage, fails);
        EndIs(menu, SetupBeltNav, "Done", fails);
        // The step has no title of its own: the strip names the belt.
        var strip = VRTabGrid.Footer;
        if (strip == null || !strip.text.Contains("Item belt", System.StringComparison.Ordinal))
            fails.Add(
                $"the strip on the belt step reads '{(strip != null ? strip.text : null)}', want it to name the item belt"
            );
        RowsInOrder(menu, "the belt step", belt, true, fails);
        yield return ShotAt("vr-665-setup-belt", CentreOf(menu.transform));
        if (Character.localCharacter != null)
            fails.Add("set-up: there is a local character at the title");
        if (belt.Count < BeltKeys.Length)
            yield break;

        var eye = VRInput.HeadPosition;
        var level = LevelNow();
        ScriptHead(eye, level);
        yield return Wait(0.5f);
        var home = SlotsDrawn("no character", fails);
        if (home == null)
            yield break;
        // Longer than the preview a changed setting shows on its own.
        yield return Wait(4f);
        SlotsDrawn("4 s without a change", fails);
        var (rest, min, max) = BeltRange(belt);
        JudgeBeltAt("title", rest, home, fails);
        JudgeMenuClear("title", menu, fails);
        yield return BeltSeen("title", eye, level, true, fails, notes);
        foreach (var (name, set) in BeltEnds(rest, min, max))
        {
            SetBelt(set);
            yield return Frames(2);
            JudgeBeltAt("title " + name, set, home, fails);
            JudgeMenuClear("title " + name, menu, fails);
        }
        SetBelt(rest);
        yield return Frames(2);
        yield return ShotAt("vr-665-belt-title", BeltMiddle());

        var hands = HandsNow();
        yield return TurnHead(eye, level, hands, 0f, 30f, 0f);
        yield return BeltFollows("turned 30 deg", fails);
        yield return TurnHead(eye, level, hands, 30f, 0f, 0f);

        var row = ShownGuideRow(SetupBeltNav);
        if (row == null)
        {
            fails.Add("no DONE on the belt step");
            yield break;
        }
        GuideRows.Click(row);
        yield return Frames(2);
        if (AnySlotDrawn())
            fails.Add("the slots are still drawn 2 frames after DONE");
        yield return WaitFor(OnTitleMain, 3f);
        if (!OnTitleMain() || !done.Value)
            fails.Add(
                $"DONE left SetupDone {done.Value}, the title's main page on show {OnTitleMain()}"
            );
    }

    /// <summary>The title's main page is on show.</summary>
    static bool OnTitleMain()
    {
        var handler = FindAnyObjectByType<MainMenuPageHandler>();
        return handler != null
            && handler.currentPage is MainMenuMainPage page
            && page.gameObject.activeInHierarchy;
    }

    /// <summary>Within 1.5 s the slots face where the level head does (5 degrees), the front one ahead of the
    /// player.</summary>
    static IEnumerator BeltFollows(string at, List<string> fails)
    {
        static float Off() =>
            Mathf.Abs(
                Mathf.DeltaAngle(
                    BodyInventory.Instance.SlotYaw,
                    BodySlotLayout.HeadYawDeg(VRInput.HeadRotation.N())
                )
            );
        yield return WaitFor(() => Off() <= 5f, 1.5f);
        // The cells are placed after this frame's update.
        yield return Frames(2);
        if (Off() > 5f)
            fails.Add(F($"{at}: the slots face {Off():0} deg off the head after 1.5 s"));
        var front = SlotGhosts.Drawn(1);
        if (front == null)
        {
            fails.Add($"{at}: the front slot is not drawn");
            yield break;
        }
        float side = Vector3.Angle(
            Flat(front.localPosition - VRInput.HeadPosition),
            Flat(VRInput.HeadRotation * Vector3.forward)
        );
        if (side > 10f)
            fails.Add(F($"{at}: the front slot is {side:0} deg to the side of the player"));
    }

    /// <summary>
    /// <c>vr.669-belt-title-after-run</c>: back at the title after a run, whose last chest heading is still there
    /// (<c>BodyFacing.Heading</c>), the belt page's slots face where the player does, turned 90 degrees either way. The
    /// caller puts the settings back.
    /// </summary>
    IEnumerator BeltTitleAfterRunStep()
    {
        var fails = new List<string>();
        var notes = new List<string>();
        BeltStart(BeltEntries(fails));
        yield return Until(OnTitleMain, 10f, "set-up: not on the title's main page");
        if (!stepOk)
            yield break;
        // The title's first seconds may still bring up the connection popup.
        yield return Wait(3f);
        float heading = AvatarPatches.BodyFacing.Heading;
        if (Character.localCharacter != null || float.IsNaN(heading))
        {
            Fail(
                F(
                    $"set-up: local character {Character.localCharacter != null}, heading left by the run {heading:0}: this proves nothing"
                )
            );
            yield break;
        }
        yield return OpenTitlePage(SettingCatalog.ItemsBeltPage, firstRun: false);
        if (!stepOk)
            yield break;
        yield return HandsAside();
        try
        {
            var eye = VRInput.HeadPosition;
            var level = LevelNow();
            ScriptHead(eye, level);
            yield return Wait(0.5f);
            if (SlotsDrawn("belt page after a run", fails) != null)
            {
                var hands = HandsNow();
                foreach (float turn in new[] { 90f, -90f })
                {
                    string at = F($"turned {turn:0} deg");
                    yield return TurnHead(eye, level, hands, 0f, turn, 0f);
                    yield return BeltFollows(at, fails);
                    yield return BeltSeen(at, VRInput.HeadPosition, LevelNow(), true, fails, notes);
                    if (turn > 0f)
                        yield return ShotAt("vr-669-belt-turned", BeltMiddle());
                    yield return TurnHead(eye, level, hands, turn, 0f, 0f);
                }
            }
        }
        finally
        {
            ReleaseHead();
        }
        Conclude(fails, notes);
    }

    /// <summary>
    /// <c>vr.668-belt-body-ahead</c> (#441): with the drawn body held ahead of the view as in
    /// <see cref="ShoulderBodyAheadStep"/>, each hotbar slot of both layouts stays within <see cref="SlotOnNeck"/> of
    /// where the player's tracked neck puts it.
    /// </summary>
    IEnumerator BeltBodyAheadStep()
    {
        var inv = BodyInventory.Instance;
        if (!inv.Valid)
        {
            stepSkip = "body slots off";
            yield break;
        }
        OnRestore(ReleaseHead);
        var fails = new List<string>();
        var notes = new List<string>();
        var home = VRInput.HeadPosition;
        var level = LevelNow();
        var hands = HandsNow();
        var back = level * Vector3.back * HeadForDebt(0.12f);
        yield return MoveHead(home, level, hands, Vector3.zero, back, 0.6f);
        yield return Wait(1f);
        foreach (var layout in BodySlotLayout.Names)
        {
            if (SetForStep("Inventory", "SlotLayout", layout) == null)
            {
                fails.Add("there is no Inventory.SlotLayout setting");
                break;
            }
            yield return Frames(2);
            float ahead = Vector3.Dot(
                level * Vector3.forward,
                VRRig.Instance.Origin.InverseTransformVector(RigDriver.ChestFromView)
            );
            if (ahead < 0.06f)
            {
                fails.Add(
                    F(
                        $"set-up ({layout}): the drawn chest stood only {ahead:0.000} m ahead of the view, so this proves nothing"
                    )
                );
                break;
            }
            float worst = 0f;
            for (int i = 0; i < BodySlotLayout.MaxHotbar; i++)
                worst = Mathf.Max(
                    worst,
                    Vector3.Distance(
                        inv.Anchor(i),
                        BodySlotLayout.Anchor(TrackedNeck().N(), inv.SlotYaw, inv.Slot(i)).U()
                    )
                );
            var read = F(
                $"{layout}: body {ahead:0.000} m ahead, the worst slot {worst:0.000} m off where the tracked neck puts it"
            );
            notes.Add(read);
            if (worst > SlotOnNeck)
                fails.Add(read);
            yield return ShotAt("vr-668-" + layout, BeltMiddle());
        }
        yield return MoveHead(home, level, hands, back, Vector3.zero, 0.5f);
        ReleaseHead();
        Conclude(fails, notes);
    }
}
