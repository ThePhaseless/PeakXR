using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.UI.Affordances;
using PeakXR.UI.Passport;
using PeakXR.UI.World;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// <c>vr.129b-passport-free-hand</c> (#432): the free hand on a held passport, with the inputs a player tries first,
/// the passport in the right hand and then in the left. (a) A touch and a grip on the closed passport, which only the
/// holding hand's trigger opens (Action_Passport.cs:5): the holding hand must get the opening notice
/// (PassportOpenHint, H1). (b) A plain open-hand fingertip poke through an unworn skin cell: PassportPoke presses only
/// for the pointing pose (PassportPoke.Pointing), so it must press nothing and tell the free hand to point (H2). (c) The
/// natural point (grip 0.7) stroked as a swipe, which HandBook keeps from turning the page (HandBookRuntime's pose
/// block): the page must stay and the free hand be told to open (H3). (d) The free hand's laser switches a tab: the
/// control that the hand is live. A red reads <c>setup did not hold: ...</c> when the input could not be staged,
/// <c>reproduced (H1|H2|H3): ...</c> when it went unanswered.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>The bar the passport's own poke uses (PassportPoke's <see cref="PokeButton"/>, its defaults).</summary>
    static readonly PokeButton PassportPokeBar = new();

    /// <summary>The worn skin vr.129b puts back if it stops while a poke may have changed it.</summary>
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
        bool itemWas = LocalHold.ItemInLeftHand;
        var reds = new List<string>();
        var notes = new List<string>();
        try
        {
            foreach (var bookLeft in new[] { false, true })
            {
                yield return FreeHandPass(passport, item, bookLeft, reds, notes);
                if (!stepOk)
                    yield break;
            }
        }
        finally
        {
            LocalHold.ItemInLeftHand = itemWas;
            LocalHold.TwoHand = false;
            if (freeHandSkinWas is int skin && WornSkin() != skin)
                CharacterCustomization.SetCharacterSkinColor(skin);
            freeHandSkinWas = null;
        }
        // Setup failures first: a run with one says nothing about the bug in that phase.
        var ordered = reds.FindAll(Setup);
        ordered.AddRange(reds.FindAll(r => !Setup(r)));
        if (ordered.Count > 0)
            Fail(string.Join("; ", ordered) + " | " + string.Join("; ", notes));
        else
            stepNote = string.Join("; ", notes);

        static bool Setup(string red) =>
            red.StartsWith("setup did not hold", System.StringComparison.Ordinal);
    }

    /// <summary>The four phases with the passport in one hand (<see cref="LocalHold.ItemInLeftHand"/>, as
    /// GripChoice's hand change sets it); the free hand goes back to where it stood between phases.</summary>
    IEnumerator FreeHandPass(
        PassportManager passport,
        Item item,
        bool bookLeft,
        List<string> reds,
        List<string> notes
    )
    {
        string hand = bookLeft ? "left" : "right";
        ClosePassport();
        yield return Until(
            () => !passport.isOpen,
            2f,
            $"setup did not hold: the passport in the {hand} hand did not close"
        );
        if (!stepOk)
            yield break;
        LocalHold.ItemInLeftHand = bookLeft;
        LocalHold.TwoHand = false;
        // CloseRoutine ignores toggles for 0.5 s (PassportManager.cs:152), and the hold settles onto the hand.
        yield return Wait(0.8f);
        bool free = !HandBook.BookInLeftHand();
        if (free == bookLeft)
        {
            Fail($"setup did not hold: the book did not move to the {hand} hand");
            yield break;
        }
        var restPosition = Script(free).Position;
        var restRotation = Script(free).Rotation;

        yield return ClosedTouch(passport, item, free, hand, reds, notes);
        yield return BackToRest();
        if (stepOk)
            yield return OpenHandPoke(passport, free, hand, reds, notes);
        yield return BackToRest();
        if (stepOk)
            yield return PointSwipe(passport, free, hand, reds, notes);
        yield return BackToRest();
        if (stepOk)
            yield return LaserTab(passport, free, hand, reds);
        yield return BackToRest();

        IEnumerator BackToRest()
        {
            Script(free).Position = restPosition;
            Script(free).Rotation = restRotation;
            yield return Wait(0.2f);
        }
    }

    /// <summary>(a): the free fingertip onto the closed passport's drawn face, a full grip for 0.5 s, then open. It
    /// passes on the holding hand's Coach notice with PassportOpenHint's label. Two answers that are not it are logged,
    /// not counted: the second-grip join's plain Tick (PhysicalInteraction's join) and the climb hover's Contact,
    /// which any surface near the hand gives.</summary>
    IEnumerator ClosedTouch(
        PassportManager passport,
        Item item,
        bool free,
        string hand,
        List<string> reds,
        List<string> notes
    )
    {
        if (HeldPassport.Hidden || !DrawnBounds(item, out var drawn))
        {
            reds.Add(
                $"setup did not hold: the closed passport in the {hand} hand is not drawn (hidden {HeldPassport.Hidden})"
            );
            yield break;
        }
        var rig = VRRig.Instance;
        float toBook = Vector3.Distance(drawn.center, rig.Hand(!free).position);
        float toFree = Vector3.Distance(drawn.center, rig.Hand(free).position);
        if (toBook >= toFree)
        {
            reds.Add(
                F(
                    $"setup did not hold: the closed passport is drawn {toBook:0.00} m from the {hand} hand, nearer the free one ({toFree:0.00} m)"
                )
            );
            yield break;
        }
        bool wasLeft = LocalHold.ItemInLeftHand;
        int equips = PassportPoke.Equips;
        float mark = CueMark();
        int pulses = Interact.PulseTrace.Mark;
        bool drawnBefore = AffordanceRuntime.CueDrawn(out _, out _);
        string labelBefore = LabelNow();
        bool ringBefore = AffordanceRuntime.GripRingDrawn(free, out _, out _);
        Script(free).Trigger = 0f;
        LookAtPoint(drawn.center);
        // The Passport's front is its -Z (Core ItemFront), so +Z goes into its face, as on the open page.
        yield return MeasureTip(
            free,
            Quaternion.Inverse(rig.Origin.rotation) * item.transform.rotation
        );
        foreach (var d in new[] { -0.3f, -0.05f, -0.02f, 0f })
        {
            DrawnBounds(item, out drawn);
            TipTo(drawn.center + item.transform.forward * d);
            yield return null;
            yield return null;
        }
        DrawnBounds(item, out drawn);
        float off = Mathf.Sqrt(drawn.SqrDistance(Avatar.DrawnHands.PokeTip(rig, free)));
        float reach = Vector3.Distance(Script(free).Position, VRInput.HeadPosition);
        if (off > 0.01f || reach > PokeReach)
        {
            reds.Add(
                F(
                    $"setup did not hold: the free fingertip stands {off:0.000} m off the closed passport in the {hand} hand, the hand {reach:0.00} m from the eyes (reach {PokeReach:0.00})"
                )
            );
            yield break;
        }
        bool pointing = PassportPoke.Pointing(free);
        // The holding hand (!free) is told; its text names that hand's trigger.
        string want = PassportOpenHint.Text(!free);
        bool label = false;
        yield return GripTo(free, 1f, 0.1f);
        bool joined = false,
            ring = false;
        string cue = null;
        for (float until = CueLog.Now + 0.5f; CueLog.Now < until; )
        {
            joined |= LocalHold.TwoHand;
            ring |= AffordanceRuntime.GripRingDrawn(free, out _, out _);
            cue ??= CueSince(mark, drawnBefore, labelBefore, contact: false);
            label |= ShowsCoach(!free, mark, want);
            yield return null;
        }
        yield return GripTo(free, 0f, 0.1f);
        for (float until = CueLog.Now + 1f; CueLog.Now < until; )
        {
            cue ??= CueSince(mark, drawnBefore, labelBefore, contact: false);
            label |= ShowsCoach(!free, mark, want);
            if (label && CueLog.Capture.Fired(!free, DenyReason.Coach, mark, out _))
                break;
            yield return null;
        }
        bool hinted = CueLog.Capture.Fired(!free, DenyReason.Coach, mark, out string fired);
        bool contact = CueLog.Capture.Felt(free, CueFeel.Contact, mark, out _);
        bool opened = passport.isOpen;
        PassportPhaseLine(
            hand,
            "a-closed",
            pointing,
            "-",
            off,
            PassportPoke.Equips - equips,
            "closed",
            opened ? "open" : "closed",
            cue
        );
        Plugin.Log.LogInfo(
            $"[selftest] vr.129b {hand} a-closed: joined two-handed {joined}, second-grip ring {ringBefore}->{ring}, free Contact {contact}, held left {wasLeft}->{LocalHold.ItemInLeftHand}, pulses {PulsesSince(pulses, mark)}"
        );
        string join = joined ? "; the grip joined it two-handed" : "";
        if (LocalHold.ItemInLeftHand != wasLeft)
            reds.Add(
                $"(a) passport in the {hand} hand: the free hand's grip took the closed passport over{join}"
            );
        else if (opened)
            reds.Add(
                $"(a) passport in the {hand} hand: the free hand's touch opened the closed passport{join}"
            );
        else if (cue == null)
            reds.Add(
                F(
                    $"reproduced (H1), passport in the {hand} hand: the free fingertip on the closed passport ({off:0.000} m off its face) and a grip of 1.0 for 0.5 s got no hint or cue on either hand within 1 s, still closed{join}{(contact ? "; a Contact tick (the climb hover's, not counted)" : "")}"
                )
            );
        else if (!hinted || !label)
            reds.Add(
                $"(a) passport in the {hand} hand: the closed passport answered with {cue}, not the opening notice on the holding hand ({fired}; label '{FirstLine(LabelNow())}', wanted '{FirstLine(want)}')"
            );
        else
            notes.Add(
                $"(a) {hand}: the holding hand got the opening notice ({fired}), still closed{join}"
            );
    }

    /// <summary>(b): the free hand open (grip 0, no trigger touch, no skeletal curls: curls from the axes, as on a
    /// controller without finger tracking) pokes vr.129's cell, from outside the swipe zone (PageSwipe.Reach 0.2 m) in
    /// and back out, so placing the hand is no stroke. It passes on no press, the skin kept and the free hand's Coach
    /// notice with PassportPoke.PressHint's label. The tip path is measured here, against the cell as well as the page
    /// (PassportPoke.LastFront is the page only).</summary>
    IEnumerator OpenHandPoke(
        PassportManager passport,
        bool free,
        string hand,
        List<string> reds,
        List<string> notes
    )
    {
        if (!passport.isOpen)
            passport.ToggleOpen();
        yield return Until(
            () => HandBook.PassportOpen,
            2f,
            $"setup did not hold: the passport in the {hand} hand did not open"
        );
        if (!stepOk)
            yield break;
        passport.OpenTab(Customization.Type.Skin);
        yield return Wait(0.8f);
        var cell = UnwornSkinCell(passport);
        var canvas = HandBook.PassportCanvas;
        if (cell == null || canvas == null)
        {
            reds.Add(
                $"setup did not hold: no unlocked, unworn skin cell on the first page (canvas placed {canvas != null})"
            );
            yield break;
        }
        var rig = VRRig.Instance;
        var page = canvas.transform;
        var rect = (RectTransform)cell.transform;
        var bar = PassportPokeBar;
        string pageBefore = PassportPage(passport);
        int equips = PassportPoke.Equips;
        int skin = WornSkin();
        freeHandSkinWas = skin;
        float mark = CueMark();
        int pulses = Interact.PulseTrace.Mark;
        bool drawnBefore = AffordanceRuntime.CueDrawn(out _, out _);
        bool hoverBefore = AffordanceRuntime.HoverDrawn(free, out _);
        string labelBefore = LabelNow();
        Script(free).Trigger = 0f;
        Script(free).TriggerTouch = false;
        Script(free).SkeletalCurls = null;
        yield return GripTo(free, 0f, 0.1f);
        yield return MeasureTip(free, Quaternion.Inverse(rig.Origin.rotation) * page.rotation);
        // Read after the frames above, once the scripted curls have reached VRInput.
        string want = PassportPoke.PressHint(free);
        bool label = false;
        bool pointing = false,
            armed = false,
            through = false,
            hover = false;
        string hit = "-";
        float deepest = float.PositiveInfinity;
        float reach = 0f;
        foreach (
            var d in new[]
            {
                -0.3f,
                -0.05f,
                -0.05f,
                -0.03f,
                -0.01f,
                0.005f,
                0.015f,
                0.015f,
                -0.05f,
                -0.3f,
            }
        )
        {
            TipTo(rect.TransformPoint(rect.rect.center) + page.forward * d);
            yield return null;
            yield return null;
            var tip = Avatar.DrawnHands.PokeTip(rig, free);
            var p = rect.InverseTransformPoint(tip);
            bool inside = rect.rect.Contains(new Vector2(p.x, p.y));
            // As PassportPoke.Tick: the page faces the eyes along its -Z.
            float front = -page.InverseTransformPoint(tip).z * page.lossyScale.x;
            armed |= front >= bar.ArmDistance;
            through |= inside && front <= bar.PressDepth && front >= -bar.BehindLimit;
            if (inside)
                deepest = Mathf.Min(deepest, front);
            if (d > -0.1f)
                reach = Mathf.Max(
                    reach,
                    Vector3.Distance(Script(free).Position, VRInput.HeadPosition)
                );
            pointing |= PassportPoke.LastPointing;
            if (PassportPoke.LastHit != null)
                hit = PassportPoke.LastHit.name;
            hover |= !hoverBefore && AffordanceRuntime.HoverDrawn(free, out _);
            label |= ShowsCoach(free, mark, want);
            string at = F($"vr.129b {hand} b-poke d {d:0.000}");
            LogPassport(at, cell, free);
            Plugin.Log.LogInfo(
                F($"[selftest] {at}: tip front {front:0.000} m, in the cell {inside}")
            );
        }
        Script(free).TriggerTouch = true;
        // At least 0.3 s for a late press, up to 1 s for the notice (asked until shown).
        for (float start = CueLog.Now; CueLog.Now < start + 1f; )
        {
            label |= ShowsCoach(free, mark, want);
            if (
                CueLog.Now >= start + 0.3f
                && label
                && CueLog.Capture.Fired(free, DenyReason.Coach, mark, out _)
            )
                break;
            yield return null;
        }
        bool told = CueLog.Capture.Fired(free, DenyReason.Coach, mark, out string fired);
        bool pressed = PassportPoke.Equips > equips;
        int after = WornSkin();
        if (after != skin)
            CharacterCustomization.SetCharacterSkinColor(skin);
        freeHandSkinWas = null;
        string pageAfter = PassportPage(passport);
        string cue =
            CueSince(mark, drawnBefore, labelBefore, contact: false)
            ?? (hover ? "hover ring" : null);
        bool contact = CueLog.Capture.Felt(free, CueFeel.Contact, mark, out _);
        PassportPhaseLine(
            hand,
            "b-poke",
            pointing,
            hit,
            deepest,
            PassportPoke.Equips - equips,
            pageBefore,
            pageAfter,
            cue
        );
        Plugin.Log.LogInfo($"[selftest] vr.129b {hand} b-poke: pulses {PulsesSince(pulses, mark)}");
        string depth = float.IsPositiveInfinity(deepest)
            ? "never inside it"
            : F($"{deepest:0.000} m in front at the deepest");
        int setups = reds.Count;
        if (reach > PokeReach)
            reds.Add(
                F(
                    $"setup did not hold: the poke on '{cell.name}' put the free hand {reach:0.00} m from the eyes, past arm's reach ({PokeReach:0.00} m)"
                )
            );
        else if (pageAfter != pageBefore)
            reds.Add(
                $"setup did not hold: the open-hand poke's approach turned the page {pageBefore} to {pageAfter}"
            );
        else if (!armed || !through)
            reds.Add(
                F(
                    $"setup did not hold: the open fingertip never pressed through cell '{cell.name}' with the passport in the {hand} hand ({depth}; it presses at {bar.PressDepth:0.000})"
                )
            );
        if (reds.Count > setups)
            yield break;
        if (!pressed && after == skin && told && label)
            notes.Add(
                $"(b) {hand}: the open-hand poke on '{cell.name}' pressed nothing and was told to point ({fired}), skin {skin} kept"
            );
        else if (!pressed && cue == null)
            reds.Add(
                F(
                    $"reproduced (H2), passport in the {hand} hand: the open fingertip (grip 0, no trigger touch) went through cell '{cell.name}' ({depth}, past the {bar.PressDepth:0.000} press depth) with pointing {pointing}, hit '{hit}', equips +0, skin {skin} unchanged, no cue"
                )
            );
        else
            reds.Add(
                $"(b) passport in the {hand} hand: the open-hand poke on '{cell.name}' pressed {pressed}, skin {skin} to {after}, Contact {contact}, cue {cue ?? "none"}, {fired}, label '{FirstLine(LabelNow())}' (a pass wants no press, the skin kept and the '{FirstLine(want)}' notice on the free hand)"
            );
    }

    /// <summary>(c): the natural point, grip 0.7 with the index off the trigger, stroked across the page as vr.187's
    /// swipe, its index laid along the page so the fingertip stays out of the poke's reach. It passes on the page left
    /// where it was and the free hand's Coach notice with the "Open hand to turn" label.</summary>
    IEnumerator PointSwipe(
        PassportManager passport,
        bool free,
        string hand,
        List<string> reds,
        List<string> notes
    )
    {
        if (!PassportFeature.Settings.SwipeToFlip.Value)
        {
            notes.Add($"(c) {hand}: UI.Passport.SwipeToFlip off, not tried");
            yield break;
        }
        Script(free).TriggerTouch = false;
        Script(free).Trigger = 0f;
        yield return GripTo(free, 0.7f, 0.1f);
        var rig = VRRig.Instance;
        var page = (RectTransform)HandBook.PassportCanvas.transform;
        // The index lies along the page (pointing up it), so the fingertip keeps the grip's depth: at ArmDistance or
        // more in front PokeButton cannot press (Core VRKeyboard.cs:176-180), and no cell's Locked buzz or equip lands
        // mid-stroke (a Locked reason would stand over the notice's in the capture, CueCapture.cs:173). Inlined from
        // SwipeForward, which vr.187 and vr.118 share, so the hand can be staged.
        // Held: MoveTrack's SetHand re-aims an unheld hand away from the head, its fingertip through the page.
        HoldTurn(
            free,
            HandLook(
                rig.Origin.InverseTransformDirection(page.up),
                rig.Origin.InverseTransformDirection(-page.forward)
            )
        );
        float half = HandBook.HalfExtents(true).x * 0.7f;
        Vector3 Along(float x) =>
            rig.Origin.InverseTransformPoint(
                page.TransformPoint(page.rect.center) + page.rotation * new Vector3(x, 0f, -0.06f)
            );
        Script(free).Position = Along(half);
        yield return Wait(0.2f);
        bool pointing = PassportPoke.Pointing(free);
        float lowest = PassportPoke.LastFront;
        string before = PassportPage(passport);
        int equips = PassportPoke.Equips;
        int skin = WornSkin();
        freeHandSkinWas = skin;
        float mark = CueMark();
        bool drawnBefore = AffordanceRuntime.CueDrawn(out _, out _);
        string labelBefore = LabelNow();
        bool label = false;
        var move = MoveTrack(free, Along(-half), 0.15f);
        while (move.MoveNext())
        {
            Sample();
            yield return move.Current;
        }
        // (b)'s notice on this hand holds the Coach gate for 0.9 s (DenyGate.SameSeconds): asked until shown.
        for (float until = CueLog.Now + 2f; CueLog.Now < until; )
        {
            Sample();
            if (label && CueLog.Capture.Fired(free, DenyReason.Coach, mark, out _))
                break;
            yield return null;
        }
        bool told = CueLog.Capture.Fired(free, DenyReason.Coach, mark, out string fired);
        string after = PassportPage(passport);
        string cue = CueSince(mark, drawnBefore, labelBefore);
        string labelNow = LabelNow();
        int pressedBy = PassportPoke.Equips - equips;
        int worn = WornSkin();
        if (worn != skin)
            CharacterCustomization.SetCharacterSkinColor(skin);
        freeHandSkinWas = null;
        FreeTurn(free);
        yield return GripTo(free, 0f, 0.1f);
        Script(free).TriggerTouch = true;
        PassportPhaseLine(
            hand,
            "c-point-swipe",
            pointing,
            "-",
            lowest,
            pressedBy,
            before,
            after,
            cue
        );
        float bar = PassportPokeBar.ArmDistance;
        if (lowest < bar)
            reds.Add(
                F(
                    $"setup did not hold: the pointing fingertip came {lowest:0.000} m in front of the page during the swipe in the {hand} hand, inside the poke's {bar:0.000} m: a cell could press"
                )
            );
        else if (pressedBy != 0 || worn != skin)
            reds.Add(
                $"setup did not hold: the natural point's swipe pressed a cell (equips +{pressedBy}, skin {skin} to {worn})"
            );
        else if (after != before)
            reds.Add(
                $"(c) passport in the {hand} hand: the natural point's swipe turned {before} to {after} (a pointing hand presses, it does not turn the page)"
            );
        else if (cue == null && !told)
            reds.Add(
                $"reproduced (H3), passport in the {hand} hand: the natural point (pointing {pointing}) swiped across the page left it on {before} with no cue"
            );
        else if (!told || !label)
            reds.Add(
                $"(c) passport in the {hand} hand: the natural point's swipe left {before}, cue {cue ?? "none"}, {fired}, label '{FirstLine(labelNow)}' (a pass wants the '{FirstLine(DenyText.OpenHandToTurn)}' notice on the free hand)"
            );
        else
            notes.Add(
                $"(c) {hand}: the natural point's swipe left {before} and was told to open the hand ({fired})"
            );

        void Sample()
        {
            lowest = Mathf.Min(lowest, PassportPoke.LastFront);
            label |= ShowsCoach(free, mark, DenyText.OpenHandToTurn);
        }
    }

    /// <summary>(d), the control: the free hand's laser presses another tab (vr.118's laser click), which must switch
    /// <c>activeType</c>. The first tab, or the last from it, since a page turn only moves on to the next tab. A
    /// second pull covers the laser moving to this hand on the first (PointerHands, LastUsed).</summary>
    IEnumerator LaserTab(PassportManager passport, bool free, string hand, List<string> reds)
    {
        var tabs = passport.tabs;
        var tab =
            tabs == null || tabs.Length < 2 ? null
            : tabs[0] != null && tabs[0].type != passport.activeType ? tabs[0]
            : tabs[^1];
        if (
            tab == null
            || tab.type == passport.activeType
            || tab.transform is not RectTransform rect
        )
        {
            reds.Add(
                $"setup did not hold: no other passport tab to press by laser ({PassportPage(passport)})"
            );
            yield break;
        }
        string before = PassportPage(passport);
        int pulls = 0;
        while (pulls < 2 && passport.activeType != tab.type)
        {
            pulls++;
            AimLaser(free, rect.TransformPoint(rect.rect.center));
            yield return Wait(0.3f);
            yield return LaserClick(free);
            yield return Wait(0.2f);
            if (!stepOk)
                yield break;
        }
        PassportPhaseLine(
            hand,
            "d-laser",
            PassportPoke.Pointing(free),
            "-",
            float.NaN,
            0,
            before,
            PassportPage(passport),
            $"n/a ({pulls} pull(s))"
        );
        if (passport.activeType != tab.type)
        {
            LogLaserHits($"vr.129b {hand} d-laser");
            var over = LaserPointer.Over;
            reds.Add(
                $"setup did not hold: the free hand's laser on tab {tab.type} left the passport on {before} after {pulls} pulls (laser over '{(over != null ? over.name : "-")}', {(LaserPointer.OverLeft ? "L" : "R")})"
            );
        }
    }

    /// <summary>The first cue either hand got since <paramref name="since"/>: a reason, ring or refusal pulse
    /// (<see cref="CueCapture.Quiet"/>) or a feel in the capture (Contact only with <paramref name="contact"/>), or,
    /// against what showed at the mark, a refusal or notice ring drawn now (<paramref name="drawnBefore"/>) or a new
    /// label (<paramref name="labelBefore"/>, <see cref="LabelNow"/>). Hover rings are left out: the climb hover
    /// shows one at any surface near the hand. Null when none.</summary>
    static string CueSince(float since, bool drawnBefore, string labelBefore, bool contact = true)
    {
        var capture = CueLog.Capture;
        foreach (var left in new[] { true, false })
        {
            string side = left ? "left" : "right";
            if (!capture.Quiet(left, since, out var why))
                return $"{side} {why}";
            for (int f = 0; f < CueHand.FeelCount; f++)
            {
                if (
                    (contact || f != (int)CueFeel.Contact)
                    && capture.Felt(left, (CueFeel)f, since, out _)
                )
                    return $"{side} {(CueFeel)f}";
            }
        }
        if (!drawnBefore && AffordanceRuntime.CueDrawn(out var reason, out var text))
            return $"ring {reason} '{text}'";
        var label = LabelNow();
        // The second-grip ring's label says nothing about opening the passport (#432 part a).
        return label != null && label != labelBefore && label != SecondGripRing.Label
            ? $"label '{label}'"
            : null;
    }

    /// <summary>The <paramref name="left"/> hand's latest reason since <paramref name="since"/> is Coach and the label
    /// shows <paramref name="want"/> now: the notice standing is that hand's.</summary>
    static bool ShowsCoach(bool left, float since, string want)
    {
        var h = CueLog.Capture.Hand(left);
        return h.ReasonAt >= since
            && h.Reason == DenyReason.Coach
            && AffordanceRuntime.LabelShown
            && AffordanceRuntime.LabelText == want;
    }

    /// <summary>The reason label's text while it is up, else null.</summary>
    static string LabelNow() => AffordanceRuntime.LabelShown ? AffordanceRuntime.LabelText : null;

    static string PulsesSince(int mark, float from) =>
        Interact.PulseTrace.Since(mark, from) is { Length: > 0 } pulses ? pulses : "none";

    /// <summary>One line per phase and hand, the evidence #432 asks for.</summary>
    static void PassportPhaseLine(
        string hand,
        string phase,
        bool pointing,
        string hit,
        float front,
        int equips,
        string before,
        string after,
        string cue
    ) =>
        Plugin.Log.LogInfo(
            F(
                $"[selftest] vr.129b {hand} {phase}: pointing {pointing} hit {hit} front {front:0.000} equips {equips} page {before}->{after} cue {cue ?? "none"}"
            )
        );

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

    /// <summary>The held item as drawn: its renderers' bounds, which HeldPassport shrinks, not its colliders. The
    /// passport prefab's idle smoke (Particles/VFX_Smoke) is left out, as vr.599's EyeToNearest leaves particles out:
    /// with no particles alive its bounds sit at the world origin, and the airport stands about 50 m from it (run
    /// repro-a-r1 read the closed passport 25 m from both hands).</summary>
    static bool DrawnBounds(Item item, out Bounds bounds)
    {
        bounds = default;
        bool any = false;
        foreach (var r in item.GetComponentsInChildren<Renderer>())
        {
            if (!r.enabled || r.forceRenderingOff || r is ParticleSystemRenderer)
                continue;
            if (any)
                bounds.Encapsulate(r.bounds);
            else
                bounds = r.bounds;
            any = true;
        }
        return any;
    }
}
