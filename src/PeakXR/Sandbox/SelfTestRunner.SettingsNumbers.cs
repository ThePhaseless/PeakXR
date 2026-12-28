using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using PeakXR.Core;
using PeakXR.UI.Common;
using PeakXR.UI.Settings;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Zorro.ControllerSupport;
using Zorro.Settings;
using Zorro.Settings.DebugUI;

namespace PeakXR.Sandbox;

/// <summary>
/// The settings' number rows (vr.682), what filling the window costs (vr.683), and what several settings steps share: the
/// game on its gamepad scheme, how a control looks that is off, and settings and tabs as another mod adds them.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>
    /// vr.682: the bar, the four step buttons and the number pad of Vignette strength, Belt height (a range under zero) and
    /// the game's Field of view. A press on the bar at 25 % and 75 % of what its fill can reach sets that share of the
    /// range, with the drawn edge where the press was; a drag follows; a press on the frame gives the limit. Each step
    /// button takes its own step; at a dead end the two of that side look off and refuse. Then the pad
    /// (<see cref="PadTakes"/>) and a gamepad (<see cref="GamepadNumbers"/>). The values are put back.
    /// </summary>
    IEnumerator SettingsNumbersStep()
    {
        yield return OpenVRTab();
        if (!stepOk)
            yield break;
        var menu = vrTabMenu;
        var fails = new List<string>();
        var notes = new List<string>();
        yield return HandsAside();
        yield return AllBuilt(menu);
        var window = SettingsWindow.On(menu);
        var vignette = RowOf("Comfort", "VignetteStrength");
        var belt = RowOf("Inventory", "SlotHeight");
        var fov = window.List.Items.FirstOrDefault(i => i.Setting is FovSetting);
        foreach (var item in new[] { vignette, belt, fov })
        {
            if (NumberOf(item) is not { } number)
            {
                fails.Add($"no number row for {item?.Id ?? "one of the three settings"}");
                continue;
            }
            float was = number.Value;
            try
            {
                window.List.ScrollTo(item);
                yield return Frames(2);
                yield return BarTakesLaser(item.Id, number, fails);
                yield return StepsTakeLaser(item.Id, number, fails);
                yield return HandsAside();
                yield return PadTakes(window, item, fails);
                yield return OnGamepadScheme(GamepadNumbers(window, item, fails));
            }
            finally
            {
                number.Take(was);
            }
            if (!stepOk)
                yield break;
            notes.Add($"{item.Id} {number.Scale.Range}");
        }
        yield return OnGamepadScheme(FocusOutlivesRebuild(window, fails, notes));
        if (!stepOk)
            yield break;
        yield return ShotAt("vr-682-numbers", CentreOf(menu.transform));
        Conclude(fails, notes);
    }

    IEnumerator BarTakesLaser(string id, NumberControl number, List<string> fails)
    {
        var scale = number.Scale;
        var bar = (RectTransform)number.transform.Find("Bar");
        var area = (RectTransform)bar.Find("Area");
        float step = (float)scale.Small / scale.Factor,
            range = scale.Max - scale.Min;
        float half = 0.5f * step / range * area.rect.width;
        foreach (float share in new[] { 0.25f, 0.75f })
        {
            AimLaser(false, At(share));
            yield return Wait(0.3f);
            yield return LaserClick(false);
            Holds(share, F($"a press at {share:0.00}"));
        }

        // Held from 75 % to 25 %.
        AimLaser(false, At(0.75f));
        yield return Wait(0.3f);
        Script(false).Trigger = 1f;
        yield return Wait(0.1f);
        for (float share = 0.75f; share > 0.24f; share -= 0.05f)
        {
            AimLaser(false, At(share));
            yield return Frames(3);
        }
        AimLaser(false, At(0.25f));
        yield return Wait(0.2f);
        Holds(0.25f, "a drag to 0.25");
        Script(false).Trigger = 0f;
        yield return Wait(0.1f);

        foreach (bool high in new[] { false, true })
        {
            AimLaser(
                false,
                bar.TransformPoint(
                    new Vector2(high ? bar.rect.xMax - 2f : bar.rect.xMin + 2f, bar.rect.center.y)
                )
            );
            yield return Wait(0.3f);
            yield return LaserClick(false);
            if (high ? !scale.AtMax(number.Value) : !scale.AtMin(number.Value))
                fails.Add(
                    F(
                        $"{id}: a press on the frame's {(high ? "right" : "left")} end gives {number.Value}"
                    )
                );
        }

        Vector3 At(float share) =>
            area.TransformPoint(
                new Vector2(Mathf.Lerp(area.rect.xMin, area.rect.xMax, share), area.rect.center.y)
            );

        void Holds(float share, string what)
        {
            float want = scale.Min + share * range;
            if (Mathf.Abs(number.Value - want) > 1.01f * step)
                fails.Add(F($"{id}: {what} gives {number.Value}, want about {want}"));
            float drawn =
                CutShape.FillX(bar.rect.width, (number.Value - scale.Min) / range)
                - CutShape.BarInset;
            float off = Mathf.Abs(drawn - share * area.rect.width);
            if (off > 2f + half)
                fails.Add(F($"{id}: {what} leaves the drawn edge {off:0.0} units beside it"));
        }
    }

    IEnumerator StepsTakeLaser(string id, NumberControl number, List<string> fails)
    {
        var scale = number.Scale;
        number.Take(scale.Snap((scale.Min + scale.Max) / 2f));
        yield return Frames(2);
        foreach (
            var (part, up, big) in new[]
            {
                ("Small up", true, false),
                ("Big up", true, true),
                ("Small down", false, false),
                ("Big down", false, true),
            }
        )
        {
            float want = scale.Step(number.Value, up, big);
            AimLaser(false, CentreOf(StepButton(number, part).transform));
            yield return Wait(0.3f);
            yield return LaserClick(false);
            if (scale.Text(number.Value) != scale.Text(want))
                fails.Add(
                    $"{id}: {part} gives {scale.Text(number.Value)}, want {scale.Text(want)}"
                );
        }
        foreach (bool high in new[] { false, true })
        {
            // Off the button of the click before this: the laser on it makes its plate yellow. The wait is past the
            // plates' fade.
            yield return HandsAside();
            number.Take(high ? scale.Max : scale.Min);
            yield return Wait(0.3f);
            foreach (var part in new[] { "Small up", "Big up", "Small down", "Big down" })
            {
                var button = StepButton(number, part);
                bool off = part.EndsWith("up", StringComparison.Ordinal) == high;
                if (LookFault(button, button.GetComponentInChildren<Sign>(), off) is { } fault)
                    fails.Add($"{id} at its {(high ? "highest" : "lowest")}: {part} {fault}");
            }
            AimLaser(
                false,
                CentreOf(StepButton(number, high ? "Small up" : "Small down").transform)
            );
            yield return Wait(0.3f);
            float since = CueMark();
            yield return LaserClick(false);
            yield return ExpectBuzz(false, DenyReason.Locked, since);
            if (!stepOk)
                yield break;
        }
    }

    /// <summary>vr.682: a laser click on the number box opens its pad and turns the box yellow. Digits, the point, the sign
    /// and delete write what they say, a number outside the range leaves accept off, and cancel, accept and a scroll close
    /// it, each with the box cream again.</summary>
    IEnumerator PadTakes(SettingsWindow window, SettingItem item, List<string> fails)
    {
        var number = NumberOf(item);
        var scale = number.Scale;
        var pad = window.Pad;
        number.Take(scale.Snap((scale.Min + scale.Max) / 2f));
        float before = number.Value;
        AimLaser(false, CentreOf(number.Box.transform));
        yield return Wait(0.3f);
        yield return LaserClick(false);
        yield return HandsAside();
        if (!pad.IsOpen)
        {
            fails.Add($"{item.Id}: a click on the number box opens no pad");
            yield break;
        }
        BoxIs(LookKit.Yellow, "open");
        yield return ShotAt("vr-682-pad", CentreOf(PadKey(window, "Accept").transform));

        // Far past any of the three ranges.
        foreach (var key in "9999")
            Press("Key " + key);
        yield return Wait(0.3f);
        var accept = PadKey(window, "Accept");
        if (LookFault(accept, accept.GetComponentInChildren<LookIcon>(), off: true) is { } fault)
            fails.Add($"{item.Id}: with 9999 typed accept {fault}");
        accept.OnPointerClick(new PointerEventData(EventSystem.current));
        if (!pad.IsOpen || number.Value != before)
            fails.Add($"{item.Id}: accept took a number outside the range");
        Press("Delete");
        Shows("999");
        Press("Cancel");
        Closed("cancel", before);

        number.Box.onClick.Invoke();
        // A number inside the range, typed key by key.
        float target = scale.Snap(Mathf.Lerp(scale.Min, scale.Max, 0.25f));
        var text = scale.Number(target);
        foreach (char c in text)
            if (c != '-')
                Press("Key " + c);
        if (target < 0f)
            Press("Sign");
        Shows(text);
        Press("Accept");
        Closed("accept", target);

        number.Box.onClick.Invoke();
        window.List.Bar.value = window.List.Bar.value > 0.5f ? 0f : 1f;
        yield return Frames(2);
        Closed("a scroll", target);
        window.List.ScrollTo(item);
        yield return Frames(2);

        void Press(string name) => PadKey(window, name).onClick.Invoke();

        void Shows(string want)
        {
            var shown = PadKey(window, "Accept")
                .transform.parent.Find("Number")
                .GetComponent<TMP_Text>();
            if (shown.text != want)
                fails.Add($"{item.Id}: the pad reads '{shown.text}', want '{want}'");
        }

        void BoxIs(Color color, string when)
        {
            if (number.Box.colors.normalColor != color)
                fails.Add($"{item.Id}: the number box has the wrong colour with its pad {when}");
        }

        void Closed(string by, float want)
        {
            if (pad.IsOpen)
                fails.Add($"{item.Id}: {by} leaves the pad open");
            BoxIs(LookKit.Cream, "closed by " + by);
            if (scale.Text(number.Value) != scale.Text(want))
                fails.Add(
                    $"{item.Id}: after {by} it is {scale.Text(number.Value)}, want {scale.Text(want)}"
                );
        }
    }

    static Button PadKey(SettingsWindow window, string name) =>
        window
            .Plate.GetComponentsInChildren<Button>(true)
            .First(b => b.name == name && b.GetComponentInParent<SettingRow>(true) == null);

    /// <summary>vr.682, on the gamepad scheme: left and right on the bar take the small step and keep the focus there, and
    /// the sixth move of a run the big one; at the end nothing moves; a step button that reaches its end hands the focus to
    /// the bar; the pad takes the focus and gives it back.</summary>
    static IEnumerator GamepadNumbers(SettingsWindow window, SettingItem item, List<string> fails)
    {
        var number = NumberOf(item);
        var scale = number.Scale;
        var events = EventSystem.current;
        var bar = number.GetComponentInChildren<BarSlider>().gameObject;
        float middle = scale.Snap((scale.Min + scale.Max) / 2f);
        number.Take(middle);
        events.SetSelectedGameObject(bar);
        yield return Frames(2);
        Move(bar, MoveDirection.Right);
        Is(scale.Step(middle, up: true, big: false), "one move right");
        yield return Frames(3);
        FocusOn(bar, "after a move right");
        Move(bar, MoveDirection.Left);
        Is(scale.Step(scale.Step(middle, true, false), up: false, big: false), "one move left");
        // Longer than a run holds together.
        yield return Wait(0.4f);
        for (int i = 1; i <= 6; i++)
        {
            float want = scale.Step(number.Value, up: true, big: i == 6);
            Move(bar, MoveDirection.Right);
            Is(want, $"move {i} of a run");
            yield return null;
        }
        number.Take(scale.Max);
        Move(bar, MoveDirection.Right);
        Is(scale.Max, "a move past the end");

        number.Take(scale.Step(scale.Max, up: false, big: false));
        var up = StepButton(number, "Small up");
        events.SetSelectedGameObject(up.gameObject);
        yield return Frames(2);
        up.onClick.Invoke();
        yield return Frames(3);
        FocusOn(bar, "after the step button that had it reached the end");

        events.SetSelectedGameObject(number.Box.gameObject);
        number.Box.onClick.Invoke();
        yield return Frames(2);
        var first = events.currentSelectedGameObject;
        if (first == null || first.name != "Key 1")
            fails.Add(
                $"{item.Id}: the open pad has the focus on '{(first != null ? first.name : "nothing")}', want its first digit"
            );
        window.Pad.Close();
        FocusOn(number.Box.gameObject, "after the pad closed");

        void Is(float want, string what)
        {
            if (scale.Text(number.Value) != scale.Text(want))
                fails.Add(
                    $"{item.Id}: {what} gives {scale.Text(number.Value)}, want {scale.Text(want)}"
                );
        }

        void FocusOn(GameObject want, string when)
        {
            var now = events.currentSelectedGameObject;
            if (now != want)
                fails.Add(
                    $"{item.Id}: {when} the focus is on '{(now != null ? now.name : "nothing")}', want '{want.name}'"
                );
        }
    }

    /// <summary>vr.682, on the gamepad scheme: Text size builds its own row again with each change, and the control that
    /// had the focus has it again in the new one; after a number accepted on the pad that is the number box.</summary>
    static IEnumerator FocusOutlivesRebuild(
        SettingsWindow window,
        List<string> fails,
        List<string> notes
    )
    {
        var entry = Bound("UI", "TextScale");
        var events = EventSystem.current;
        string was = entry.GetSerializedValue();
        try
        {
            window.List.ScrollTo(RowOf(entry));
            yield return Frames(2);
            var number = NumberOf(RowOf(entry));
            number.Take(number.Scale.Min);
            yield return Frames(3);
            foreach (var part in new[] { "Small up", "Bar", "Number" })
            {
                number = NumberOf(RowOf(entry));
                events.SetSelectedGameObject(number.transform.Find(part).gameObject);
                yield return Frames(2);
                float want = number.Scale.Step(number.Value, up: true, big: false);
                if (part == "Bar")
                    Move(events.currentSelectedGameObject, MoveDirection.Right);
                else if (part == "Number")
                {
                    number.Box.onClick.Invoke();
                    // The list has to see the focus on the pad.
                    yield return Frames(2);
                    foreach (char c in number.Scale.Number(want))
                        PadKey(window, "Key " + c).onClick.Invoke();
                    PadKey(window, "Accept").onClick.Invoke();
                }
                else
                    StepButton(number, part).onClick.Invoke();
                yield return Frames(3);
                var built = NumberOf(RowOf(entry));
                notes.Add($"Text size by '{part}': row built again {built != number}");
                if (built.Scale.Text(built.Value) != built.Scale.Text(want))
                    fails.Add($"Text size: '{part}' gives {built.Scale.Text(built.Value)}");
                var now = events.currentSelectedGameObject;
                if (now != built.transform.Find(part).gameObject)
                    fails.Add(
                        $"Text size: after a change by '{part}' the focus is on '{(now != null ? now.name : "nothing")}'"
                    );
            }
        }
        finally
        {
            entry.SetSerializedValue(was);
        }
        yield return Frames(3);
    }

    /// <summary>vr.683: a first opening of the window, with nothing kept, and a reopening with every row built each take at
    /// most 40 ms in one frame; the frames after them at most 8 ms; every row is measured within a second.</summary>
    IEnumerator SettingsFillStep()
    {
        yield return OpenVRTab();
        if (!stepOk)
            yield break;
        var menu = vrTabMenu;
        var fails = new List<string>();
        var notes = new List<string>();
        MoreOpen(open: false);
        ClosePause();
        yield return Until(() => !GUIManager.InPauseMenu, 3f, "pause menu did not close");
        if (!stepOk)
            yield break;
        SettingsWindow.Restore(menu);
        yield return Wait(0.3f);
        foreach (var what in new[] { "first opening", "reopening" })
        {
            yield return CloseAndOpen(menu);
            if (!stepOk)
                yield break;
            yield return AllBuilt(menu);
            if (SettingsWindow.On(menu) is not { } window)
            {
                Fail("the settings window did not open");
                yield break;
            }
            var list = window.List;
            notes.Add(
                F(
                    $"{what}: {window.ShowMs:0.0} ms, then at most {list.SlowestMs:0.0} ms a frame, {list.Items.Count} rows measured after {list.MeasuredAfter:0.00} s"
                )
            );
            if (window.ShowMs > 40.0)
                fails.Add(F($"{what} took {window.ShowMs:0.0} ms in one frame"));
            if (list.SlowestMs > 8.0)
                fails.Add(F($"{what}: a later frame took {list.SlowestMs:0.0} ms"));
            if (list.Pending > 0 || list.MeasuredAfter is < 0f or > 1f)
                fails.Add(
                    F(
                        $"{what}: {list.Pending} rows pending, measured after {list.MeasuredAfter:0.00} s"
                    )
                );
        }
        Conclude(fails, notes);
    }

    // ---------------------------------------------------------------- shared

    /// <summary>What is wrong with the look of a control that should be off, or on; null for nothing.
    /// <paramref name="mark"/> is its sign or caption, null where the text is the value that is set.</summary>
    static string LookFault(Selectable control, Graphic mark, bool off)
    {
        if (control.interactable == off)
            return off ? "can still be used" : "cannot be used";
        var shown = control.targetGraphic.canvasRenderer.GetColor();
        var want = off ? control.colors.disabledColor : control.colors.normalColor;
        for (int channel = 0; channel < 4; channel++)
            if (Mathf.Abs(shown[channel] - want[channel]) > 0.03f)
                return F($"has a plate of {shown}, want {want}");
        if (mark != null && mark.color.a < 1f != off)
            return F($"has a sign at {mark.color.a:0.00}");
        return null;
    }

    Gamepad testPad;
    (PlayerInput Input, string Scheme, InputDevice[] Devices, bool Never)? schemeWas;

    /// <summary>
    /// Runs a part of a step with the game really on its gamepad scheme, on a virtual gamepad. On the keyboard scheme
    /// <c>NavigationContainerHandler.LateUpdate</c> clears every selection that is no input field in every frame, and
    /// writing the scheme by hand is undone by <c>InputHandler.Update</c>, so it is switched where the game reads it from.
    /// </summary>
    IEnumerator OnGamepadScheme(IEnumerator body)
    {
        var handler = FindAnyObjectByType<InputHandler>();
        var input = handler != null ? handler.PlayerInput : null;
        if (input == null || !input.user.valid)
        {
            Fail("set-up: the game has no player input to switch to a gamepad");
            yield break;
        }
        schemeWas = (
            input,
            input.currentControlScheme,
            input.devices.ToArray(),
            input.neverAutoSwitchControlSchemes
        );
        try
        {
            testPad = InputSystem.AddDevice<Gamepad>();
            // A touched mouse would switch back.
            input.neverAutoSwitchControlSchemes = true;
            input.SwitchCurrentControlScheme("Gamepad", testPad);
            yield return WaitFor(
                () => InputHandler.GetCurrentUsedInputScheme() == InputScheme.Gamepad,
                1f
            );
            if (InputHandler.GetCurrentUsedInputScheme() != InputScheme.Gamepad)
            {
                Fail(
                    $"set-up: the game stays on {InputHandler.GetCurrentUsedInputScheme()} ('{input.currentControlScheme}') with a gamepad"
                );
                yield break;
            }
            yield return body;
        }
        finally
        {
            GamepadSchemeRestore();
        }
    }

    /// <summary>The scheme and the devices the game had; also after a timed-out step (its caller runs it). Does nothing
    /// the second time. The gamepad goes last, so the player never stands on a lost device.</summary>
    void GamepadSchemeRestore()
    {
        if (schemeWas is { } was)
        {
            schemeWas = null;
            if (was.Input != null && was.Input.user.valid)
            {
                if (was.Scheme != null && was.Devices.Length > 0)
                    was.Input.SwitchCurrentControlScheme(was.Scheme, was.Devices);
                was.Input.neverAutoSwitchControlSchemes = was.Never;
            }
        }
        if (testPad != null && testPad.added)
            InputSystem.RemoveDevice(testPad);
        testPad = null;
    }

    readonly List<Setting> standIns = new();

    static List<Setting> HandlerSettings =>
        (List<Setting>)GameHandler.Instance.SettingsHandler.GetAllSettings();

    void AddStandIn(Setting setting)
    {
        standIns.Add(setting);
        HandlerSettings.Add(setting);
    }

    /// <summary>Takes the stand-ins out of the game's settings; also after a timed-out step (its caller runs it).</summary>
    void StandInsRestore()
    {
        foreach (var setting in standIns)
            HandlerSettings.Remove(setting);
        standIns.Clear();
        if (throwingCell != null)
            Destroy(throwingCell);
        throwingCell = null;
    }

    SettingsTABSButton testTab;
    GameObject testMarker;

    /// <summary>A tab as another mod adds one: a clone of the game's with a plain name and a category of its own, and on
    /// the game's page a text of the mod.</summary>
    void AddTestTab(SharedSettingsMenu menu, SettingsCategory category, string name)
    {
        var tabs = UISettingsFeature.TabsRef(menu);
        var source = SettingsSections.TabOf(menu, SettingsCategory.General);
        testTab = Instantiate(source, source.transform.parent);
        testTab.name = "TestTab";
        testTab.category = category;
        testTab.Deselect();
        if (testTab.text.TryGetComponent<LocalizedText>(out var localized))
            DestroyImmediate(localized);
        testTab.text.text = name;
        tabs.AddButton(testTab);
        testMarker = new GameObject("TestPage", typeof(RectTransform));
        testMarker.transform.SetParent(menu.m_settingsContentParent, false);
        var text = testMarker.AddComponent<TextMeshProUGUI>();
        text.font = source.text.font;
        text.text = "A page of another mod";
    }

    void TestTabRestore()
    {
        StandInsRestore();
        if (testMarker != null)
            Destroy(testMarker);
        testMarker = null;
        if (testTab == null)
            return;
        var tabs = testTab.GetComponentInParent<SettingsTABS>(true);
        tabs.buttons.Remove(testTab);
        if (tabs.selectedButton == testTab)
        {
            var general = SettingsSections.TabOf(tabs.SettingsMenu, SettingsCategory.General);
            if (tabs.SettingsMenu.isActiveAndEnabled)
                tabs.Select(general);
            else
                tabs.selectedButton = general;
        }
        Destroy(testTab.gameObject);
        testTab = null;
    }

    GameObject throwingCell;

    /// <summary>A control that throws only when it is built.</summary>
    GameObject ThrowingCell()
    {
        throwingCell = new GameObject("PeakXR_SelfTestCell", typeof(RectTransform));
        throwingCell.SetActive(false);
        throwingCell.AddComponent<FaultyCell>();
        DontDestroyOnLoad(throwingCell);
        return throwingCell;
    }

    sealed class FaultyCell : SettingInputUICell
    {
        public override void Setup(Setting setting, ISettingHandler settingHandler) =>
            throw new InvalidOperationException("self-test cell");
    }

    /// <summary>A setting as another mod adds one, with the game's mapper having no control for it.</summary>
    class StandIn : Setting, IExposedSetting
    {
        readonly string category;

        public StandIn(SettingsCategory category, string name)
        {
            this.category = category.ToString();
            Name = name;
        }

        protected string Name { get; }

        /// <summary>The cell it brings along; null as the game's own mapper gives for most kinds.</summary>
        public GameObject Cell { get; init; }

        public override void Load(ISettingsSaveLoad loader) { }

        public override void Save(ISettingsSaveLoad saver)
        {
            // Never stored.
        }

        public override void ApplyValue() { }

        public override SettingUI GetDebugUI(ISettingHandler settingHandler) => null;

        public override GameObject GetSettingUICell() => Cell;

        public virtual string GetDisplayName() => Name;

        public virtual string GetCategory() => category;
    }

    sealed class NamelessStandIn : StandIn
    {
        public NamelessStandIn(SettingsCategory category)
            : base(category, "") { }

        public override string GetDisplayName() =>
            throw new InvalidOperationException("self-test name");
    }

    sealed class HomelessStandIn : StandIn
    {
        public HomelessStandIn(SettingsCategory category)
            : base(category, "Homeless") { }

        public override string GetCategory() =>
            throw new InvalidOperationException("self-test category");
    }

    sealed class LockStandIn : StandIn, IConditionalSetting
    {
        public LockStandIn(SettingsCategory category, string name)
            : base(category, name) { }

        public bool ShouldShow() => throw new InvalidOperationException("self-test lock");
    }

    /// <summary>A setting with choices that can change, or throw.</summary>
    sealed class ListStandIn : StandIn, IEnumSetting
    {
        int value;

        public ListStandIn(SettingsCategory category, string name, params string[] choices)
            : base(category, name) => Choices = choices.ToList();

        /// <summary>Null: asking for them throws.</summary>
        public List<string> Choices { get; set; }

        public int Writes { get; private set; }

        public List<string> GetUnlocalizedChoices() =>
            Choices ?? throw new InvalidOperationException("self-test choices");

        public int GetValue() => value;

        public void SetValue(int v, ISettingHandler settingHandler, bool fromUI)
        {
            value = v;
            Writes++;
        }
    }
}
