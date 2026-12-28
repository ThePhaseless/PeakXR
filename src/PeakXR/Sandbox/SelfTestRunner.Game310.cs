using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using HarmonyLib;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.UI.Settings;
using PeakXR.VR;

namespace PeakXR.Sandbox;

/// <summary>Proof steps for the PEAK 3.1.0 fixes: the VR tab's slider text (#176) and the game's Climb input Toggle
/// under Grab to climb (#177).</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>
    /// vr.176 (#176): every number row of the settings shows its own format: one of the mod what <c>SliderRow.Expose</c>
    /// says, one of the game what its own cell would write (<c>FloatSettingUI.GetFormattedString</c>). Read-only.
    /// </summary>
    IEnumerator SliderDecimalsCheck()
    {
        yield return OpenVRTab();
        if (!stepOk)
            yield break;
        MoreOpen(open: true);
        int fractional = 0,
            checkedRows = 0;
        string example = null;
        var wrong = new List<string>();
        try
        {
            yield return GoToPage(vrTabMenu, SettingCatalog.DefaultPage);
            yield return AllBuilt(vrTabMenu);
            foreach (var item in SettingsWindow.On(vrTabMenu).List.Items)
            {
                if (item.Setting is not Zorro.Settings.FloatSetting setting)
                    continue;
                if (NumberOf(item) is not { } number)
                {
                    wrong.Add($"{item.Id} has no number control");
                    continue;
                }
                checkedRows++;
                string shown = Caption(number.Box),
                    expect = setting is SliderRow row ? row.Expose(row.Value) : GameNumber(setting);
                if (shown != expect)
                    wrong.Add($"{item.Id} shows '{shown}', expected '{expect}'");
                // A row the game alone would have rounded: without one the step proves nothing.
                if (
                    setting is SliderRow
                    && expect != setting.Value.ToString("0", CultureInfo.InvariantCulture)
                )
                {
                    fractional++;
                    example ??= $"{item.Id} {shown}";
                }
            }
        }
        finally
        {
            MoreOpen(open: false);
        }
        if (wrong.Count > 0)
            Fail(
                F(
                    $"{wrong.Count} of {checkedRows} number rows show the wrong text: {string.Join("; ", wrong)}"
                )
            );
        else if (fractional == 0)
            Fail($"no number row has a fraction to show ({checkedRows} read)");
        else
            stepNote = $"{checkedRows} number rows show their own text, e.g. {example}";
    }

    /// <summary>A game setting's number as its own cell writes it, asked of the cell's method.</summary>
    static string GameNumber(Zorro.Settings.FloatSetting setting)
    {
        // Fully qualified: Zorro.Settings.DebugUI has a class with the same simple name.
        var cell = Instantiate(setting.GetSettingUICell())
            .GetComponent<Zorro.Settings.UI.FloatSettingUI>();
        try
        {
            cell.Setup(setting, GameHandler.Instance.SettingsHandler);
            return cell.inputField.text;
        }
        finally
        {
            Destroy(cell.gameObject);
        }
    }

    /// <summary>
    /// vr.177 (#177): with the game's Climb input set to Toggle (3.1.0, ClimbInputSetting) and Grab to climb on, a
    /// grip climb never latches (<c>climbToggledOn</c>, CharacterClimbing.cs:49, set at :585-588, cleared by
    /// <c>InteractPatches.ClimbHold</c>). A game use press mid-climb neither ends it nor sets <c>lettingGo</c>
    /// (:152-157). After the grip opens, the next grab starts a climb with no use release in between
    /// (<c>lettingGo</c> would block it at :552 until :109-113). A stale <c>lettingGo</c> seeded with the latch off,
    /// as flat play leaves it (:152-158, :657), is cleared within a frame and the next grab climbs.
    /// </summary>
    IEnumerator ClimbToggleGripStep()
    {
        var c = Character.localCharacter;
        if (!InteractConfig.Instance.PhysicalClimb)
        {
            stepSkip = "Interaction.GrabToClimb off";
            yield break;
        }
        if (AccessTools.TypeByName("ClimbInputSetting") == null || GameHandler.Instance == null)
        {
            stepSkip = "no game Climb input setting (PEAK before 3.1.0)";
            yield break;
        }
        int saved = GameClimbMode();
        OnRestore(() => SetGameClimbMode(saved));
        OnRestore(() => SelfTestInputPatch.UsePressOnce = false);
        // 1 = ClimbInputSetting.InputMode.SettingToggle (ClimbInputSetting.cs:7-11).
        SetGameClimbMode(1);
        // Traverse never throws on a missing member, so read the write back: a Hold setting would pass vacuously.
        int mode = GameClimbMode();
        if (mode != 1)
        {
            Fail(F($"could not set the game's Climb input to Toggle (read back {mode})"));
            yield break;
        }
        yield return ToWall();
        if (!wallReady)
            yield break;
        bool left = VRInput.LeftHanded;
        yield return GripWall(left);
        if (!stepOk)
        {
            yield return LetGoAll(c);
            yield break;
        }
        yield return Wait(0.3f);
        var climbing = Traverse.Create(c.refs.climbing);
        bool latched = climbing.Field<bool>("climbToggledOn").Value;
        SelfTestInputPatch.UsePressOnce = true;
        yield return WaitFor(() => !SelfTestInputPatch.UsePressOnce, 1f);
        bool sent = !SelfTestInputPatch.UsePressOnce;
        yield return Wait(0.5f);
        bool held = c.data.isClimbing;
        bool lettingGo = climbing.Field<bool>("lettingGo").Value;
        yield return GripTo(left, 0f, 0.1f);
        float grace = InteractConfig.Instance.ClimbRegripGrace;
        yield return WaitFor(() => !c.data.isClimbing, grace + 1.5f);
        bool ended = !c.data.isClimbing;
        yield return Wait(0.3f);
        // Only after the earlier parts held, so the second climb is a fresh start.
        bool regrabbed = false;
        if (sent && held && ended)
        {
            yield return GripWall(left);
            regrabbed = stepOk && c.data.isClimbing;
        }
        // Flat play's leftover (#177): a use press sets lettingGo and StopClimbingRpc clears the latch at once
        // (CharacterClimbing.cs:152-158, :657). Seeded with the climb over, so the latch is already off.
        bool staleEnded = false,
            staleCleared = false,
            staleRegrabbed = false;
        if (regrabbed)
        {
            yield return GripTo(left, 0f, 0.1f);
            yield return WaitFor(() => !c.data.isClimbing, grace + 1.5f);
            staleEnded = !c.data.isClimbing;
            yield return Wait(0.3f);
            if (staleEnded)
            {
                climbing.Field<bool>("lettingGo").Value = true;
                // Pre-fix, nothing clears it until a use release: keep it out of the next step.
                OnRestore(() => climbing.Field<bool>("lettingGo").Value = false);
                yield return null;
                staleCleared = !climbing.Field<bool>("lettingGo").Value;
                yield return GripWall(left);
                staleRegrabbed = stepOk && c.data.isClimbing;
            }
        }
        var note = F(
            $"game Climb input Toggle; latched during the grip climb {latched}, use press sent {sent}, still climbing 0.5 s after it {held}, lettingGo {lettingGo}; climb ended on opening {ended}; regrab climbed {regrabbed}; regrab ended on opening {staleEnded}, stale release cleared {staleCleared}, stale regrab climbed {staleRegrabbed}"
        );
        if (!sent)
            Fail("the injected use press never reached the game's input: " + note);
        else if (latched)
            Fail("the grip climb latched under the game's Climb input Toggle: " + note);
        else if (!held || lettingGo)
            Fail("a use press ended the grip climb: " + note);
        else if (!ended)
            Fail("opening the grip did not end the climb: " + note);
        else if (!regrabbed)
        {
            if (stepOk)
                Fail("the next grab did not climb: " + note);
            else
                Note(note);
        }
        else if (!staleEnded)
            Fail("opening the grip did not end the second climb: " + note);
        else if (!staleCleared || !staleRegrabbed)
        {
            // An uncleared lettingGo fails GripWall first ("climb did not start"); the note still says why.
            if (stepOk)
                Fail(
                    (
                        staleCleared
                            ? "the grab after a stale lettingGo did not climb: "
                            : "a stale lettingGo from flat play was not cleared: "
                    ) + note
                );
            else
                Note(note);
        }
        else
            Note(note);
        yield return LetGoAll(c);
    }

    /// <summary>The game's Climb input setting (3.1.0) as an int. Kept out of line so older games never load the
    /// type.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    static int GameClimbMode() =>
        (int)GameHandler.Instance.SettingsHandler.GetSetting<ClimbInputSetting>().Value;

    /// <summary>Sets the game's Climb input setting for this step only: the property, not <c>SetValue</c>, so the
    /// player's settings file is never written; <c>ApplyValue</c> is empty (ClimbInputSetting.cs:13-15) and
    /// <c>TryToStartWallClimb</c> reads <c>Value</c> on each start (CharacterClimbing.cs:585).</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void SetGameClimbMode(int mode) =>
        Traverse
            .Create(GameHandler.Instance.SettingsHandler.GetSetting<ClimbInputSetting>())
            .Property("Value")
            .SetValue((ClimbInputSetting.InputMode)mode);
}
