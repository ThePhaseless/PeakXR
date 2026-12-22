using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.UI.Affordances;
using PeakXR.UI.Passport;
using PeakXR.UI.World;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// <c>vr.129b-passport-free-hand</c> (#432): while one hand holds the open passport, the other has the laser by itself,
/// with the passport in the right hand and then in the left. The holding hand has the laser before it opens the passport
/// with its trigger (Action_Passport.cs:5), as a player's does. (a) The laser is up on the free hand within
/// <see cref="FreeLaserSeconds"/>, that hand untouched. (b) It presses a tab, a skin and a page button, one pull each.
/// (d) With it up, a swipe still turns the page and a pointing poke still equips. (e) Closing gives the laser back to the
/// hand that had it before the opening pull, read in the pause menu: first the holding hand, then the free one. (c) No
/// Coach notice shows on either hand meanwhile.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>How soon after the passport opens the free hand must have the laser.</summary>
    const float FreeLaserSeconds = 0.3f;

    /// <summary>The worn skin vr.129b puts back if it stops while a press may have changed it.</summary>
    int? freeHandSkinWas;

    IEnumerator PassportFreeHandStep()
    {
        var passport = PassportManager.instance;
        var item = HeldItem();
        if (
            passport == null
            || item == null
            || item.GetComponentInChildren<Action_Passport>() == null
        )
        {
            stepSkip = "no passport in hand (vr.70-passport leaves it there)";
            yield break;
        }
        if (!PassportFeature.Settings.PassportAtHand.Value)
        {
            stepSkip = "UI.Passport.PassportAtHand off: no page at the hand to poke";
            yield break;
        }
        var pointer = UIWorldFeature.Settings?.PointerHand;
        if (pointer == null)
        {
            stepSkip = "ui.world is not active: no laser";
            yield break;
        }
        bool itemWas = LocalHold.ItemInLeftHand;
        var pointerWas = pointer.Value;
        var reds = new List<string>();
        var notes = new List<string>();
        try
        {
            pointer.Value = PointerHandMode.LastUsed;
            foreach (var bookLeft in new[] { false, true })
            {
                yield return FreeHandPass(passport, bookLeft, reds, notes);
                if (!stepOk)
                    break;
            }
        }
        finally
        {
            ClosePause();
            pointer.Value = pointerWas;
            LocalHold.ItemInLeftHand = itemWas;
            LocalHold.TwoHand = false;
            RestoreFreeHandSkin();
        }
        // A step that could not be staged keeps its own reason; the reds found before it go to the log.
        if (!stepOk && reds.Count > 0)
            Plugin.Log.LogWarning("[selftest] vr.129b before it stopped: " + Joined(reds));
        else if (reds.Count > 0)
            Fail(Joined(reds) + " | " + Joined(notes));
        else
            stepNote = Joined(notes);

        static string Joined(List<string> lines) => string.Join("; ", lines);
    }

    /// <summary>Phases (a) to (e) with the passport in one hand (<see cref="LocalHold.ItemInLeftHand"/>, as GripChoice's
    /// hand change sets it).</summary>
    IEnumerator FreeHandPass(
        PassportManager passport,
        bool bookLeft,
        List<string> reds,
        List<string> notes
    )
    {
        string hand = bookLeft ? "left" : "right";
        ClosePassport();
        yield return PassportGone(passport);
        if (!stepOk)
            yield break;
        LocalHold.ItemInLeftHand = bookLeft;
        LocalHold.TwoHand = false;
        // The hold settles onto the hand.
        yield return Wait(0.8f);
        bool free = !bookLeft;
        if (HandBook.BookInLeftHand() != bookLeft)
        {
            Fail($"staging: the book did not move to the {hand} hand");
            yield break;
        }
        float mark = CueMark();
        var restPosition = Script(free).Position;
        var restRotation = Script(free).Rotation;

        yield return LaserInPause(bookLeft);
        if (!stepOk)
            yield break;

        // (a)
        yield return OpenByTrigger(bookLeft);
        if (!stepOk)
            yield break;
        float opened = Now;
        yield return WaitFor(() => LaserPointer.Showing && LaserPointer.OverLeft == free, 1f);
        float took = Now - opened;
        if (!LaserPointer.Showing || LaserPointer.OverLeft != free)
            reds.Add(
                $"(a) passport in the {hand} hand: 1 s after it opened the laser is {(LaserPointer.Showing ? "on the hand that holds it" : "not up")}"
            );
        else if (took > FreeLaserSeconds)
            reds.Add(
                F(
                    $"(a) passport in the {hand} hand: the free hand got the laser after {took:0.00} s, not within {FreeLaserSeconds:0.0}"
                )
            );
        else
            notes.Add(F($"(a) {hand}: the free hand had the laser {took:0.00} s after the open"));
        // Past the open animation.
        yield return Wait(0.5f);
        yield return ShotAt(
            $"vr-129b-free-laser-{hand}",
            CentreOf(HandBook.PassportCanvas.transform)
        );

        yield return FreeLaserPresses(passport, free, hand, reds, notes);
        BackToRest();
        if (stepOk)
            yield return FreeSwipeAndPoke(passport, free, hand, reds, notes);
        BackToRest();
        if (stepOk)
            yield return LaserComesBack(passport, bookLeft, hand, reds, notes);

        // (c), over the whole pass.
        foreach (var left in new[] { true, false })
        {
            var cue = CueLog.Capture.Hand(left);
            if (cue.ReasonAt >= mark && cue.Reason == DenyReason.Coach)
                reds.Add(
                    $"(c) passport in the {hand} hand: a Coach notice on the {(left ? "left" : "right")} hand (label '{LabelNow() ?? "none"}')"
                );
        }

        void BackToRest()
        {
            Script(free).Position = restPosition;
            Script(free).Rotation = restRotation;
        }
    }

    /// <summary>(b): the free hand's laser on a tab, an unworn skin and a page button, one pull each.</summary>
    IEnumerator FreeLaserPresses(
        PassportManager passport,
        bool free,
        string hand,
        List<string> reds,
        List<string> notes
    )
    {
        // Not the skin tab, so the skin below shows on a tab opened by the step, not by this press.
        var tab = System.Array.Find(
            passport.tabs,
            t => t != null && t.type != passport.activeType && t.type != Customization.Type.Skin
        );
        if (tab == null)
        {
            Fail($"staging: no other passport tab to press ({PassportPage(passport)})");
            yield break;
        }
        string before = PassportPage(passport);
        yield return FreeLaserPull(tab, free);
        if (!stepOk)
            yield break;
        Judge(passport.activeType == tab.type, $"tab {tab.type}", before, PassportPage(passport));

        passport.OpenTab(Customization.Type.Skin);
        yield return Wait(0.3f);
        var cell = UnwornSkinCell(passport);
        if (cell == null)
        {
            Fail("staging: no unlocked, unworn skin cell on the first page");
            yield break;
        }
        int skin = WornSkin();
        freeHandSkinWas = skin;
        yield return FreeLaserPull(cell, free, "vr-129b-laser-on-cell-" + hand);
        int worn = WornSkin();
        RestoreFreeHandSkin();
        if (!stepOk)
            yield break;
        Judge(worn != skin, $"skin cell '{cell.name}'", $"skin {skin}", $"skin {worn}");

        GameObject turn = null;
        foreach (var t in passport.tabs)
        {
            if (t == null)
                continue;
            passport.OpenTab(t.type);
            turn =
                passport.buttonNext.activeInHierarchy ? passport.buttonNext
                : passport.buttonPrev.activeInHierarchy ? passport.buttonPrev
                : null;
            if (turn != null)
                break;
        }
        if (turn == null)
        {
            notes.Add($"(b) {hand}: no tab has a second page, page button not tried");
            yield break;
        }
        yield return Wait(0.3f);
        before = PassportPage(passport);
        yield return FreeLaserPull(turn.transform, free);
        if (stepOk)
            Judge(
                PassportPage(passport) != before,
                $"page button '{turn.name}'",
                before,
                PassportPage(passport)
            );

        void Judge(bool took, string what, string from, string to)
        {
            if (took)
            {
                notes.Add($"(b) {hand}: one pull on {what}, {from} to {to}");
                return;
            }
            LogLaserHits($"vr.129b {hand} {what}");
            var over = LaserPointer.Over;
            reds.Add(
                $"(b) passport in the {hand} hand: one pull of the free hand's laser on {what} left {from} (laser over '{(over != null ? over.name : "-")}', {(LaserPointer.OverLeft ? "L" : "R")})"
            );
        }
    }

    /// <summary>Aims the free hand's laser at a passport control and pulls once. Aimed again until the beam is on it: the
    /// look turns the head, and the page turns with the eyes.</summary>
    IEnumerator FreeLaserPull(Component control, bool free, string shot = null)
    {
        for (int aim = 0; aim < 3; aim++)
        {
            AimLaser(free, CentreOf(control.transform));
            yield return Wait(0.3f);
            var over = LaserPointer.Over;
            if (
                LaserPointer.OverLeft == free
                && over != null
                && over.transform.IsChildOf(control.transform)
            )
                break;
        }
        if (shot != null)
            yield return Shot(shot);
        yield return LaserClick(free);
        yield return Wait(0.1f);
    }

    /// <summary>(d): the other two ways the free hand works the page, with its laser up: vr.187's swipe turns it, vr.129's
    /// pointing poke equips.</summary>
    IEnumerator FreeSwipeAndPoke(
        PassportManager passport,
        bool free,
        string hand,
        List<string> reds,
        List<string> notes
    )
    {
        if (PassportFeature.Settings.SwipeToFlip.Value)
        {
            passport.OpenTab(passport.tabs[0].type);
            yield return Wait(0.3f);
            string before = PassportPage(passport);
            bool up = LaserPointer.Showing && LaserPointer.OverLeft == free;
            yield return SwipeForward(free);
            yield return Wait(0.3f);
            string after = PassportPage(passport);
            if (after == before)
                reds.Add(
                    $"(d) passport in the {hand} hand: the free hand's swipe left it on {before} (its laser up {up})"
                );
            else
                notes.Add($"(d) {hand}: swiped {before} to {after}, the laser up {up}");
        }
        else
            notes.Add($"(d) {hand}: UI.Passport.SwipeToFlip off, swipe not tried");

        passport.OpenTab(Customization.Type.Skin);
        yield return Wait(0.3f);
        var cell = UnwornSkinCell(passport);
        if (cell == null)
        {
            Fail("staging: no unlocked, unworn skin cell to poke");
            yield break;
        }
        freeHandSkinWas = WornSkin();
        int equips = PassportPoke.Equips;
        yield return PokeCell(cell, free);
        int pressed = PassportPoke.Equips - equips;
        RestoreFreeHandSkin();
        if (!stepOk)
            yield break;
        if (pressed != 1)
            reds.Add(
                $"(d) passport in the {hand} hand: the free hand's pointing poke on '{cell.name}' equipped {pressed} times, not once"
            );
        else
            notes.Add($"(d) {hand}: the pointing poke equipped '{cell.name}'");
    }

    /// <summary>(e): the holding hand's trigger closes the passport, and the pause menu's laser is on the hand that had
    /// it before the passport opened: the holding hand (it had it at (a)), then the free one, given it in that menu.
    /// </summary>
    IEnumerator LaserComesBack(
        PassportManager passport,
        bool bookLeft,
        string hand,
        List<string> reds,
        List<string> notes
    )
    {
        foreach (var had in new[] { bookLeft, !bookLeft })
        {
            if (had != bookLeft)
            {
                yield return LaserInPause(had);
                if (stepOk)
                    yield return OpenByTrigger(bookLeft);
                if (!stepOk)
                    yield break;
                yield return Wait(0.3f);
            }
            Script(bookLeft).Trigger = 1f;
            yield return Until(
                () => !passport.isOpen,
                1f,
                $"the {hand} hand's trigger did not close the passport it holds"
            );
            Script(bookLeft).Trigger = 0f;
            if (!stepOk)
                yield break;
            yield return PassportGone(passport);
            if (stepOk)
                yield return OpenPauseLaser();
            if (!stepOk)
                yield break;
            bool on = LaserPointer.OverLeft;
            ClosePause();
            yield return Wait(0.3f);
            string which = had == bookLeft ? "holding" : "free";
            if (on != had)
                reds.Add(
                    $"(e) passport in the {hand} hand: the {which} hand had the laser before the passport opened, after it closed the other one has it"
                );
            else
                notes.Add($"(e) {hand}: closed, the {which} hand has the laser again");
        }
    }

    /// <summary>Gives the laser to the <paramref name="left"/> hand with one pull in the pause menu, pointed at the ground
    /// so it presses nothing, and closes the menu.</summary>
    IEnumerator LaserInPause(bool left)
    {
        yield return OpenPauseLaser();
        if (!stepOk)
            yield break;
        var was = Script(left).Rotation;
        HeadFrame(out _, out var forward, out _);
        Script(left).Rotation = HandLook(Vector3.down, forward);
        yield return Wait(0.1f);
        yield return LaserClick(left);
        bool on = LaserPointer.OverLeft;
        Script(left).Rotation = was;
        ClosePause();
        yield return Wait(0.3f);
        if (stepOk && on != left)
            Fail(
                $"staging: a pull in the pause menu did not give the {(left ? "left" : "right")} hand the laser"
            );
    }

    IEnumerator OpenPauseLaser()
    {
        Character.localCharacter.input.pauseWasPressed = true;
        GUIManager.instance.UpdatePaused();
        yield return Until(
            () => GUIManager.InPauseMenu && LaserPointer.Showing,
            5f,
            "staging: the pause menu did not open with a laser"
        );
        yield return Wait(0.1f);
    }

    /// <summary>The holding hand's trigger opens the passport, as a player's does, and lets go.</summary>
    IEnumerator OpenByTrigger(bool bookLeft)
    {
        Script(bookLeft).Trigger = 1f;
        yield return Until(
            () => HandBook.PassportOpen,
            2f,
            $"staging: the {(bookLeft ? "left" : "right")} hand's trigger did not open the passport it holds"
        );
        Script(bookLeft).Trigger = 0f;
    }

    /// <summary>Waits out the close: until its routine hides the page (PassportManager.cs:152-160, 0.5 s of game time,
    /// which a pause menu would stop) the passport takes no toggle.</summary>
    IEnumerator PassportGone(PassportManager passport)
    {
        yield return Until(
            () => !passport.isOpen && !passport.uiObject.activeSelf,
            2f,
            "staging: the passport did not close"
        );
        yield return null;
    }

    void RestoreFreeHandSkin()
    {
        if (freeHandSkinWas is int skin && WornSkin() != skin)
            CharacterCustomization.SetCharacterSkinColor(skin);
        freeHandSkinWas = null;
    }

    /// <summary>The reason label's text while it is up, else null.</summary>
    static string LabelNow() => AffordanceRuntime.LabelShown ? AffordanceRuntime.LabelText : null;

    /// <summary>The first unlocked, unworn skin cell on the open page, as vr.129 picks it.</summary>
    static PassportButton UnwornSkinCell(PassportManager passport)
    {
        foreach (var b in passport.buttons)
        {
            if (
                b != null
                && b.gameObject.activeInHierarchy
                && (b.lockedIcon == null || !b.lockedIcon.gameObject.activeSelf)
                && b.border != null
                && b.border.color != passport.activeBorderColor
            )
                return b;
        }
        return null;
    }
}
