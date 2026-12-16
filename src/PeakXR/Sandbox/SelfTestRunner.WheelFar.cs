using System.Collections;
using PeakXR.Core;
using UnityEngine;

namespace PeakXR.Sandbox;

internal sealed partial class SelfTestRunner
{
    /// <summary>
    /// vr.589b (#402 F58): with <c>Inventory.PackPanel</c> off (back after the step, a timeout too) the right hand's
    /// fallback grip on a ground Backpack opens the game's backpack wheel (as vr.589's panel-off part); with the grip,
    /// the game's interact, still held, the pack is moved 8 m out. The game closes the wheel (BackpackWheel.Update,
    /// A/BackpackWheel.cs:101-105, over 6 m) within 1.5 s, and the grip hand gets an OutOfReach refusal
    /// (RadialWheels.CueClose) and no Cancel tick since the move. Red when a forced close reads as a release on nothing
    /// (the Cancel tick, no refusal).
    /// </summary>
    IEnumerator WheelPackFarStep()
    {
        const bool a = false;
        var c = Character.localCharacter;
        var prefab = PackPrefab(BackpackSlot.BackpackType.Backpack);
        if (
            !Plugin.Settings.TryGetEntry<bool>("Inventory", "PackPanel", out var panel)
            || prefab == null
        )
        {
            Fail(panel == null ? "no Inventory.PackPanel setting" : "no Backpack item");
            yield break;
        }
        bool was = panel.Value;
        bodyRestore += () => panel.Value = was;
        yield return ClearBack();
        SweepNewItems();
        EmptyHotbar(c);
        panel.Value = false;
        yield return null;
        var pack = SpawnPack(prefab, PropSetOut + 0.3f);
        if (pack == null)
            yield break;
        yield return Wait(0.8f);
        yield return FallbackGrip(a, pack, close: false);
        if (!stepOk)
            yield break;
        yield return GripTo(a, 1f, 0.1f);
        yield return WaitFor(() => c.data.usingBackpackWheel, 1.5f);
        if (!c.data.usingBackpackWheel)
        {
            Fail(
                "setup: the fallback grip on the ground pack did not open the game's backpack wheel: "
                    + PackNote()
            );
            yield break;
        }
        EndGlance();
        float mark = CueMark();
        var outward = Flat(pack.transform.position - c.Center);
        var far = pack.transform.position + outward * 8f;
        pack.transform.position = far;
        if (pack.rig != null)
            pack.rig.position = far;
        yield return WaitFor(() => !c.data.usingBackpackWheel, 1.5f);
        bool closed = !c.data.usingBackpackWheel;
        bool held = c.input.interactIsPressed;
        float off = Vector3.Distance(pack.transform.position, c.Center);
        Script(a).Grip = 0f;
        var note = F(
            $"pack moved to {off:0.0} m with the grip held (interact {held}): wheel closed {closed}"
        );
        if (!closed)
        {
            Fail("the game's backpack wheel stayed open with the pack past 6 m: " + note);
            yield break;
        }
        yield return ExpectCue(a, DenyReason.OutOfReach, mark, false, 1f, seen: false);
        if (!stepOk)
            yield break;
        if (!NoFeel(a, CueFeel.Cancel, mark))
            Fail("the forced close also ticked Cancel on the grip hand: " + note + "; " + cueNote);
        else
            Note(note + "; " + cueNote);
        panel.Value = was;
        SweepNewItems();
    }
}
