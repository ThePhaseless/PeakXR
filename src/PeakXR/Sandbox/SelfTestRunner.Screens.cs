using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.Rig;
using PeakXR.UI.Affordances;
using PeakXR.UI.Common;
using PeakXR.UI.Guide;
using PeakXR.UI.Keyboard;
using PeakXR.UI.Lobby;
using PeakXR.UI.Passport;
using PeakXR.UI.Settings;
using PeakXR.UI.World;
using PeakXR.VR;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace PeakXR.Sandbox;

/// <summary>
/// Airport UI that the rest of the run never opens, so the screenshots show it: the passport, the boarding pass
/// docked at the check-in kiosk (card off) and as a card in the hand, and the VR keyboard. Each step opens the window through the game's own call, shoots it
/// aimed at the panel and closes it again, so 04-beach still boards from a clean airport.
/// </summary>
internal sealed partial class SelfTestRunner
{
    IEnumerator AirportScreenSteps()
    {
        // Where the controllers stand as vr.70 begins, before its scripted hands take them (PassportShot's first pose).
        // The step before may have let go of its hands this very frame.
        yield return Wait(0.2f);
        passportStartLeft = VRInput.Left;
        passportStartRight = VRInput.Right;
        yield return ScreenHandStep("vr.70-passport", 35f, PassportShot());
        MenuWindow.CloseAllWindows();
        // The kiosk steps stand at the check-in kiosk, each opening it by hand as a player does; back to spawn after.
        // vr.71 to vr.130 judge the pass docked at the kiosk (also the card's no-free-hand fallback) and drive both
        // hands, which would move a card: they run with the card off. vr.623 and vr.624 cover the card. The run's
        // settings snapshot puts the player's value back even if the run dies in between.
        PinPassInHand(false);
        yield return ScreenHandStep("vr.71-kiosk", 25f, KioskShot());
        MenuWindow.CloseAllWindows();
        var customRun = RunSettings.IsCustomRun;
        yield return ScreenHandStep("vr.615-lobby-options-dock", 30f, OptionsDockStep());
        RunSettings.IsCustomRun = customRun;
        MenuWindow.CloseAllWindows();
        // A timeout with the options window open: its OnClose reopens the pass.
        if (GUIManager.instance != null && GUIManager.instance.boardingPass.isOpen)
            MenuWindow.CloseAllWindows();
        // WP6 refusals on these screens: scripted hands, each step torn down whatever its verdict.
        yield return ScreenHandStep("vr.116-disabled-control", 30f, DisabledControlStep());
        MenuWindow.CloseAllWindows();
        yield return ScreenHandStep("vr.130-connecting-wait", 25f, LoadingWaitStep());
        if (fakeLoading)
            LoadingFlag(false);
        MenuWindow.CloseAllWindows();
        UnpinPassInHand();
        // #275: the pass as a card in the free hand, boarded on the kiosk's card pad (the kiosk's start stubbed).
        yield return ScreenHandStep("vr.623-pass-card", 45f, CardIn(true, PassCardStep()));
        EndCardStep();
        yield return ScreenHandStep("vr.623b-pass-card-right", 45f, CardIn(false, PassCardStep()));
        EndCardStep();
        yield return ScreenHandStep("vr.624-pass-card-deny", 30f, CardIn(true, PassCardDenyStep()));
        EndCardStep();
        yield return ScreenHandStep(
            "vr.624b-pass-card-deny-right",
            30f,
            CardIn(false, PassCardDenyStep())
        );
        EndCardStep();
        yield return ScreenHandStep("vr.653-kiosk-walk-card", 120f, KioskWalkCardStep());
        EndCardStep();
        yield return WarpBack();
        yield return VRStep("vr.72-keyboard", 10f, KeyboardShot());
        VRKeyboard.CancelDialog();
        yield return ScreenHandStep("vr.118-passport-locked", 25f, PassportLockedStep());
        ClosePassport();
        yield return Wait(0.6f);
        yield return ScreenHandStep("vr.187-passport-swipe", 20f, PassportSwipeStep());
        ClosePassport();
        yield return Wait(0.6f);
        yield return ScreenHandStep("vr.119-keyboard-type", 35f, KeyboardTypeStep());
        VRKeyboard.CancelDialog();
        yield return ScreenHandStep("vr.614-keyboard-from-field", 25f, FieldKeyboardStep());
        VRKeyboard.CancelDialog();
        if (GUIManager.InPauseMenu)
            ClosePause();
        yield return ScreenHandStep("vr.120-invite-offline", 10f, InviteOfflineStep());
        // WP6 gap round: try-on by touch, the wait refusal, the modal bell and the communication guide rows.
        yield return ScreenHandStep("vr.129-passport-try-on", 20f, PassportTryOnStep());
        ClosePassport();
        yield return Wait(0.6f);
        yield return ScreenHandStep("vr.129b-passport-free-hand", 40f, PassportFreeHandStep());
        ClosePassport();
        yield return Wait(0.6f);
        yield return ScreenHandStep("vr.131-modal-bell", 15f, ModalBellStep());
        if (Zorro.UI.Modal.Modal.IsOpen)
            Zorro.UI.Modal.Modal.CloseModal();
        // #208: a pause menu a wall pulls into arm's reach takes a fingertip poke.
        yield return ScreenHandStep("vr.208-poke-pause", 35f, PokePauseStep());
        DestroyTestWall();
        if (GUIManager.InPauseMenu) // the filter can skip the step, leaving nothing open
        {
            ClosePause();
            yield return Wait(0.3f);
        }
        yield return VRStep("vr.132-guide-comms-rows", 25f, GuideCommsStep());
        if (guideStage != null)
            Destroy(guideStage);
        yield return VRStep("vr.134-guide-new-rows", 80f, GuideNewRowsStep());
        if (guideStage != null)
            Destroy(guideStage);
    }

    /// <summary>A screen step driven by scripted hands, which go back to the idle pose afterwards; no settle or
    /// item cleanup, since nothing here touches the body.</summary>
    IEnumerator ScreenHandStep(string id, float timeout, IEnumerator body)
    {
        // A filtered run skips the wrapper's setup and teardown too, not only the step.
        if (Filtered(id))
            yield break;
        yield return VRStep(id, timeout, Hands(body));
        EndHands();
    }

    IEnumerator Hands(IEnumerator body)
    {
        // The last step may have ended looking at something (EndHands lets go of the head, the next sample turns it back):
        // a rest pose built off that look stood 63 degrees round the body, and the chest followed it (vr.623b).
        yield return null;
        BeginHands();
        Affordance.ResetGate();
        yield return Wait(0.3f);
        yield return body;
    }

    /// <summary>Aims both lasers from beside the head at <paramref name="target"/> (as vr.19 does).</summary>
    void AimLasers(Vector3 target)
    {
        AimLaser(true, target);
        AimLaser(false, target);
    }

    /// <summary>Aims one laser from beside the head at <paramref name="target"/>; the other hand stays put (it may
    /// hold the passport, which moves with it).</summary>
    void AimLaser(bool left, Vector3 target)
    {
        HeadFrame(out var head, out var forward, out var right);
        AimLaserFrom(
            left,
            head + (left ? -right : right) * 0.15f + Vector3.down * 0.2f + forward * 0.2f,
            target
        );
    }

    /// <summary>Aims one laser from <paramref name="tracking"/> (tracking space) at <paramref name="target"/>
    /// (world), and the eyes on the target; the other hand stays put.</summary>
    void AimLaserFrom(bool left, Vector3 tracking, Vector3 target)
    {
        var rig = VRRig.Instance;
        var dir = rig.Origin.InverseTransformDirection(
            target - rig.Origin.TransformPoint(tracking)
        );
        Script(left).Position = tracking;
        Script(left).Rotation = HandLook(dir, Vector3.up);
        // A player looks at the control they point at.
        LookAtPoint(target);
    }

    /// <summary>
    /// A hand's fingertip (<see cref="Avatar.DrawnHands.PokeTip"/>, as the keyboard and passport pokes use) relative to the scripted
    /// grip, in tracking space, for the current scripted rotation. The rig shows a scripted pose only two frames after
    /// the step sets it (the sampler copies it before the step runs, the rig poses in LateUpdate), so a per-frame
    /// closed loop on the tip overshoots and oscillates; set the rotation, wait, measure once, then place open loop.
    /// </summary>
    IEnumerator MeasureTip(bool left, Quaternion trackingRotation)
    {
        tipLeft = left;
        Script(left).Rotation = trackingRotation * HandToGrip;
        for (int i = 0; i < 3; i++)
            yield return null;
        var rig = VRRig.Instance;
        tipOffset =
            rig.Origin.InverseTransformPoint(Avatar.DrawnHands.PokeTip(rig, left))
            - Script(left).Position;
    }

    Vector3 tipOffset;
    bool tipLeft;

    /// <summary>
    /// One frame of passport evidence for vr.118 and vr.129 (run 34 failed both without saying why): the window and
    /// canvas state, where <paramref name="cell"/> is on the canvas, the right aim ray and fingertip, what the laser
    /// is over and what the poke last saw.
    /// </summary>
    static void LogPassport(string tag, PassportButton cell, bool left)
    {
        var passport = PassportManager.instance;
        var canvas = HandBook.PassportCanvas;
        var aim = VRRig.Instance != null ? VRRig.Instance.Aim(left) : null;
        if (passport == null || canvas == null || aim == null || cell == null)
        {
            Plugin.Log.LogInfo(
                $"[selftest] {tag}: passport {passport != null}, canvas {canvas != null}, aim {aim != null}, cell {cell != null}"
            );
            return;
        }
        var rect = (RectTransform)cell.transform;
        var centre = rect.TransformPoint(rect.rect.center);
        var onCanvas = canvas.transform.InverseTransformPoint(centre);
        var canvasRect = ((RectTransform)canvas.transform).rect;
        var tip = Avatar.DrawnHands.PokeTip(VRRig.Instance, left);
        float offRay = Vector3.Cross(aim.forward, centre - aim.position).magnitude;
        var over = LaserPointer.Over;
        Plugin.Log.LogInfo(
            $"[selftest] {tag}: open {passport.isOpen} ui {passport.uiObject.activeInHierarchy} canvas {canvas.renderMode} at {canvas.transform.position:F3} "
                + $"rect {canvasRect.size:F0} | cell '{cell.name}' at {centre:F3} = canvas {onCanvas:F0} active {cell.gameObject.activeInHierarchy} "
                + $"| aim {aim.position:F3} fwd {aim.forward:F2} ray miss {offRay:F3} m | laser over '{(over != null ? over.name : "-")}' "
                + $"({(LaserPointer.OverLeft ? "L" : "R")}, showing {LaserPointer.Showing}) | tip {tip:F3} poke front {PassportPoke.LastFront:F3} "
                + $"hit '{(PassportPoke.LastHit != null ? PassportPoke.LastHit.name : "-")}' pointing {PassportPoke.LastPointing}"
        );
    }

    /// <summary>#262: the laser's last ray, hits on converted roots front first as LaserPointer.PickOnWorldCanvases
    /// reads them (EventSystem order: sorting before distance across roots, depth within one). Every converted root is
    /// named 'Canvas', so each is told apart by instance id, passport or not, and where it stands.</summary>
    static void LogLaserHits(string tag)
    {
        var system = EventSystem.current;
        var cam = LaserPointer.EventCamera;
        if (system == null || cam == null)
            return;
        // The laser's own pointer id: LaserOnlyRaycastPatch empties converted canvases for any other pointer.
        var data = new PointerEventData(system)
        {
            pointerId = LaserPointer.PointerId,
            position = new Vector2(cam.pixelWidth * 0.5f, cam.pixelHeight * 0.5f),
        };
        var hits = new List<RaycastResult>();
        system.RaycastAll(data, hits);
        var passport = HandBook.PassportCanvas != null ? HandBook.PassportCanvas.rootCanvas : null;
        var head = VRInput.HeadPosition;
        var sb = new System.Text.StringBuilder();
        int listed = 0,
            skipped = 0;
        foreach (var r in hits)
        {
            if (r.gameObject == null)
                continue;
            Canvas root = null;
            if (r.module is GraphicRaycaster gr && gr.TryGetComponent<Canvas>(out var canvas))
                root = canvas.rootCanvas;
            if (root == null || !WorldCanvases.IsConverted(root))
            {
                skipped++;
                continue;
            }
            if (listed == 8)
                break;
            listed++;
            var at = root.transform.position;
            sb.Append(
                    F(
                        $" | '{ScenePath(r.gameObject.transform)}' root #{root.GetInstanceID()} passport {root == passport} at ({at.x:0.00}, {at.y:0.00}, {at.z:0.00}) {Vector3.Distance(at, head):0.00} m from the head"
                    )
                )
                .Append(
                    F(
                        $" root order {root.sortingOrder} hit layer {r.sortingLayer} order {r.sortingOrder} depth {r.depth} at {r.distance:0.000} m {PointerHitRule.Classify(r.gameObject)}"
                    )
                );
        }
        var p = cam.transform.position;
        var f = cam.transform.forward;
        Plugin.Log.LogInfo(
            F(
                $"[selftest] {tag} laser hits from ({p.x:0.000}, {p.y:0.000}, {p.z:0.000}) fwd ({f.x:0.00}, {f.y:0.00}, {f.z:0.00}), passport root #{(passport != null ? passport.GetInstanceID() : 0)} order {(passport != null ? passport.sortingOrder : 0)}: {hits.Count} hit(s), {skipped} off converted roots{sb}"
            )
        );
    }

    /// <summary>Puts the measured hand's fingertip on <paramref name="world"/> (after <see cref="MeasureTip"/>).</summary>
    void TipTo(Vector3 world) =>
        Script(tipLeft).Position = VRRig.Instance.Origin.InverseTransformPoint(world) - tipOffset;

    /// <summary>Eye to grip an adult reaches without stepping: 0.6-0.75 m from the shoulder, which sits about 0.25 m
    /// below and beside the eyes (as MpArmReach). A poke placed farther is a pose no player makes.</summary>
    const float PokeReach = 0.85f;

    /// <summary>Fails the step when the poking hand was put past <see cref="PokeReach"/>.</summary>
    void CheckPokeReach(bool left, string what)
    {
        float d = Vector3.Distance(Script(left).Position, VRInput.HeadPosition);
        if (d > PokeReach)
            Fail($"{what} is {d:0.00} m from the eyes, past arm's reach ({PokeReach:0.00} m)");
    }

    /// <summary>
    /// One poke of a hand's fingertip on a control: 5 cm in front of it, 1.5 cm past its face and back, along the
    /// control's own forward (+Z goes into it; the title's near groups turn to face the eye). Placed open loop
    /// (<see cref="MeasureTip"/>) from the control's place now. A fingertip that stands beside the control fails the step
    /// before it presses: a neighbour may be QUIT.
    /// </summary>
    IEnumerator PokeFace(bool left, RectTransform rect, string what)
    {
        var rig = VRRig.Instance;
        Script(left).Trigger = 0f;
        yield return MeasureTip(left, Quaternion.Inverse(rig.Origin.rotation) * rect.rotation);
        for (int i = 0; i < 3; i++)
            yield return Reach(-0.05f);
        CheckPokeReach(left, what);
        Vector2 at = rect.InverseTransformPoint(Avatar.DrawnHands.PokeTip(rig, left));
        if (!rect.rect.Contains(at))
            Fail(
                F(
                    $"{what}: the {(left ? "left" : "right")} fingertip stands beside it (at {at.x:0}, {at.y:0} in {rect.rect}), not pressed"
                )
            );
        if (!stepOk)
            yield break;
        foreach (var d in new[] { -0.03f, -0.01f, 0.005f, 0.015f, 0.015f, -0.05f, -0.05f })
            yield return Reach(d);

        IEnumerator Reach(float depth)
        {
            TipTo(rect.TransformPoint(rect.rect.center) + rect.forward * depth);
            yield return null;
            yield return null;
        }
    }

    static void ClosePassport()
    {
        if (PassportManager.instance != null && PassportManager.instance.isOpen)
            PassportManager.instance.ToggleOpen();
    }

    IEnumerator PullRight() => LaserClick(false);

    /// <summary>A short trigger pull: the laser click. The Airport hands the passport to the right hand, so the
    /// pull must stay a UI click and not also use the passport (Action_Passport.cs:5 opens it): a step fails if it
    /// opened.</summary>
    /// <param name="held">Runs while the trigger is down.</param>
    IEnumerator LaserClick(bool left, System.Action held = null)
    {
        bool passportShut = PassportManager.instance == null || !PassportManager.instance.isOpen;
        Script(left).Trigger = 1f;
        yield return Wait(0.15f);
        held?.Invoke();
        Script(left).Trigger = 0f;
        yield return Wait(0.1f);
        if (passportShut && PassportManager.instance != null && PassportManager.instance.isOpen)
            Fail("the laser click also used the held passport");
    }

    /// <summary>vr.116: the boarding pass's lower-ascent arrow at its limit is disabled (BoardingPass.cs:186); a laser
    /// press on it refuses with the Locked buzz (no ring, no tint), and the ascent stays.</summary>
    IEnumerator DisabledControlStep()
    {
        var kiosk = FindAnyObjectByType<AirportCheckInKiosk>();
        var pass = GUIManager.instance != null ? GUIManager.instance.boardingPass : null;
        if (kiosk == null || pass == null || Character.localCharacter == null)
        {
            stepSkip = "no kiosk or boarding pass here";
            yield break;
        }
        yield return OpenKioskByHand(kiosk, pass);
        if (!stepOk)
            yield break;
        yield return Wait(0.8f);
        var arrow = pass.decrementAscentButton;
        var rect = (RectTransform)arrow.transform;
        // Down to the lowest ascent by laser clicks on the arrow (its onClick, BoardingPass.cs:108) until UpdateAscent
        // disables it; in a custom run it is disabled already.
        for (int i = 0; i < 12 && arrow.interactable; i++)
        {
            AimLasers(rect.TransformPoint(rect.rect.center));
            yield return Wait(0.2f);
            yield return PullRight();
            if (!stepOk)
                yield break;
        }
        if (arrow.interactable)
        {
            Fail("lower-ascent arrow still enabled after 12 laser clicks");
            yield break;
        }
        int ascent = pass.ascentIndex;
        AimLasers(rect.TransformPoint(rect.rect.center));
        yield return Wait(0.3f);
        float since = CueMark();
        yield return PullRight();
        // The right trigger pulled, so the right hand must get the buzz (not whichever laser last pressed).
        yield return ExpectBuzz(false, DenyReason.Locked, since);
        if (!stepOk)
            yield break;
        if (pass.ascentIndex != ascent)
            Fail($"the disabled arrow changed the ascent {ascent} to {pass.ascentIndex}");
        else
            stepNote = $"ascent {ascent}: {cueNote}";
    }

    /// <summary>vr.118: a locked cosmetic (its lock icon shown, PassportButton.cs:27-29) pressed by laser refuses with
    /// the Locked buzz (no ring, no tint); a forward swipe on the last page bumps (EndStop) instead of flipping.</summary>
    IEnumerator PassportLockedStep()
    {
        var passport = PassportManager.instance;
        if (passport == null || Character.localCharacter == null)
        {
            stepSkip = "no PassportManager or character here";
            yield break;
        }
        if (!passport.isOpen)
            passport.ToggleOpen();
        yield return Until(() => HandBook.PassportOpen, 2f, "passport did not open");
        if (!stepOk)
            yield break;
        yield return Wait(0.8f);
        var notes = new System.Collections.Generic.List<string>();

        PassportButton locked = null;
        for (int page = 0; page < 30 && locked == null; page++)
        {
            foreach (var b in passport.GetComponentsInChildren<PassportButton>(false))
                if (b.lockedIcon != null && b.lockedIcon.gameObject.activeSelf)
                {
                    locked = b;
                    break;
                }
            if (locked == null && !HandBook.FlipPage(1))
                break;
            yield return Wait(0.1f);
        }
        bool free = !HandBook.BookInLeftHand();
        if (locked != null)
        {
            // Only the free hand aims. The book rides on the hand that holds the passport item
            // (HandBook.BookInLeftHand: the right hand in vr35), so aiming that hand carried the cell along with it.
            var rect = (RectTransform)locked.transform;
            AimLaser(free, rect.TransformPoint(rect.rect.center));
            for (float until = Now + 0.3f; Now < until; )
            {
                LogPassport("vr.118 aim", locked, free);
                yield return null;
            }
            float since = CueMark();
            Script(free).Trigger = 1f;
            for (float until = Now + 0.15f; Now < until; )
            {
                LogPassport("vr.118 pull", locked, free);
                yield return null;
            }
            Script(free).Trigger = 0f;
            yield return Wait(0.1f);
            LogPassport("vr.118 after", locked, free);
            // #262: names the root whose hit takes the press (every fail so far spawned with the airport menu pulled to 0.68-0.84 m by a wall).
            LogLaserHits("vr.118 after");
            yield return ExpectBuzz(free, DenyReason.Locked, since);
            if (!stepOk)
                yield break;
            notes.Add($"locked '{locked.name}': {cueNote}");
        }
        else
            notes.Add("no locked cosmetic in this save");

        if (!PassportFeature.Settings.SwipeToFlip.Value)
        {
            notes.Add("SwipeToFlip off: page end not tried");
            // Neither half ran: say so rather than pass on nothing.
            if (locked == null)
                stepSkip = string.Join("; ", notes);
            else
                stepNote = string.Join("; ", notes);
            yield break;
        }
        for (int i = 0; i < 60 && HandBook.FlipPage(1); i++)
            yield return Wait(0.05f);
        float swiped = CueMark();
        yield return SwipeForward(free);
        yield return ExpectFeel(free, CueFeel.EndStop, swiped, 1.5f);
        if (!stepOk)
            yield break;
        notes.Add($"last page: {cueNote}");
        stepNote = string.Join("; ", notes);
    }

    /// <summary>The free hand strokes right to left across the open passport, a little in front of the page: a forward
    /// page swipe (ui.passport's PageSwipe).</summary>
    IEnumerator SwipeForward(bool free)
    {
        var page = (RectTransform)HandBook.PassportCanvas.transform;
        var origin = VRRig.Instance.Origin;
        var extents = HandBook.HalfExtents(true);
        float half = extents.x * 0.7f;
        // About the page's centre: its pivot is the lower left corner, and a stroke about that one left the swipe zone
        // 42 ms after it was long enough, so longer frames could step over the swipe (vr.187 at 25 fps).
        Vector3 Along(float x, float y = 0f) =>
            origin.InverseTransformPoint(
                page.TransformPoint(page.rect.center) + page.rotation * new Vector3(x, y, -0.06f)
            );
        Script(free).Trigger = 0f;
        // In from below the page, outside the swipe zone: a hand already on the page (vr.118's laser press) would stroke
        // back to the start, which turns a page back and leaves the forward stroke in the dead time after a flip.
        Script(free).Position = Along(half, -extents.y - 0.1f);
        yield return Wait(0.1f);
        Script(free).Position = Along(half);
        yield return Wait(0.2f);
        yield return MoveTrack(free, Along(-half), 0.15f);
    }

    /// <summary>The passport's page: its tab (<c>activeType</c>, PassportManager.cs:20) and page in it (<c>page</c>,
    /// :60, turned by PageNext :316).</summary>
    static string PassportPage(PassportManager passport) =>
        $"{passport.activeType} p{GameMember.Field<PassportManager, int>("page")(passport)}";

    /// <summary>vr.187: on the passport's first tab and page, a forward swipe of the free hand turns the page (a next
    /// page or the next tab, HandBook.FlipPassport) with no EndStop bump; a swipe that turned nothing fails.</summary>
    IEnumerator PassportSwipeStep()
    {
        var passport = PassportManager.instance;
        if (passport == null || Character.localCharacter == null)
        {
            stepSkip = "no PassportManager or character here";
            yield break;
        }
        if (!PassportFeature.Settings.SwipeToFlip.Value)
        {
            stepSkip = "UI.Passport.SwipeToFlip off";
            yield break;
        }
        if (passport.tabs == null || passport.tabs.Length < 2 || passport.tabs[0] == null)
        {
            stepSkip = "the passport has fewer than two tabs to turn through";
            yield break;
        }
        if (!passport.isOpen)
            passport.ToggleOpen();
        yield return Until(() => HandBook.PassportOpen, 2f, "passport did not open");
        if (!stepOk)
            yield break;
        passport.OpenTab(passport.tabs[0].type);
        yield return Wait(0.8f);
        bool free = !HandBook.BookInLeftHand();
        string before = PassportPage(passport);
        float swiped = CueMark();
        yield return SwipeForward(free);
        yield return Wait(0.3f);
        string after = PassportPage(passport);
        bool bumped = CueLog.Capture.Felt(free, CueFeel.EndStop, swiped, out _);
        if (after == before)
            Fail($"the forward swipe left the passport on {before}{(bumped ? " and bumped" : "")}");
        else if (bumped)
            Fail($"the swipe turned {before} to {after} but also gave the EndStop bump");
        else
            stepNote = $"swiped {before} to {after}";
    }

    /// <summary>vr.119: a 6-character dialog typed by poking with the right fingertip ("ab12,'"), a seventh key refused
    /// as full (PackFull: its plate asks for a letter less, no tint) with the text unchanged, two laser clicks beside the keys that do nothing
    /// (<see cref="PressBesideKeys"/>), Shift on with its label at 4.5:1 on the key
    /// (shot), then Done submits it.</summary>
    IEnumerator KeyboardTypeStep()
    {
        const string typed = "ab12,'";
        string result = null;
        bool submitted = false;
        if (
            !VRKeyboard.TryOpenDialog(
                "PeakXR self-test",
                typed.Length,
                (text, ok) =>
                {
                    result = text;
                    submitted = ok;
                }
            )
        )
        {
            Fail("keyboard refused to open (ui.world not ready or no rig)");
            yield break;
        }
        // The left hand well below the desk, so only the right one pokes.
        HeadFrame(out var head, out _, out var right);
        Script(true).Position = head - right * 0.3f + Vector3.down * 0.7f;
        yield return Until(() => VRKeyboard.HasPose, 2f, "keyboard not placed");
        yield return Wait(0.4f);
        foreach (var c in typed)
        {
            yield return PokeKey(c, KeyKind.Character);
            if (!stepOk)
                yield break;
        }
        if (VRKeyboard.DialogText != typed)
        {
            Fail($"typed '{VRKeyboard.DialogText}', not '{typed}'");
            yield break;
        }
        float since = CueMark();
        yield return PokeKey('x', KeyKind.Character);
        yield return ExpectCue(false, DenyReason.PackFull, since);
        if (stepOk)
            yield return PlateReads(HintSlot.RefusalRight, HintText.KeyFieldFull);
        if (!stepOk)
            yield break;
        if (VRKeyboard.DialogText != typed)
        {
            Fail($"the refused key typed: '{VRKeyboard.DialogText}'");
            yield break;
        }
        var note = cueNote;
        yield return PressBesideKeys();
        if (!stepOk)
            yield break;
        // Shift on turns its key cream: its label must turn navy with it, or it vanishes (types nothing).
        if (!VRKeyboard.TryKeyLook(KeyKind.Shift, out var shiftOff, out _))
        {
            Fail("no Shift key to read");
            yield break;
        }
        yield return PokeKey('\0', KeyKind.Shift);
        if (!stepOk)
            yield break;
        // The fingertip rests 5 cm over Shift after the poke: drop it out of the shot (the next poke re-measures it).
        TipTo(
            VRKeyboard.PanelPosition
                - VRKeyboard.PanelRotation * Vector3.forward * 0.15f
                + Vector3.down * 0.3f
        );
        yield return Wait(0.2f);
        VRKeyboard.TryKeyLook(KeyKind.Shift, out var shiftKey, out var shiftLabel);
        if (shiftKey == shiftOff)
        {
            Fail("Shift did not turn on: its key kept its colour");
            yield break;
        }
        float shiftContrast = Contrast.Ratio(
            new System.Numerics.Vector3(shiftLabel.r, shiftLabel.g, shiftLabel.b),
            new System.Numerics.Vector3(shiftKey.r, shiftKey.g, shiftKey.b)
        );
        yield return ShotAt("vr-119-keyboard-shift", VRKeyboard.PanelPosition);
        if (shiftContrast < Contrast.MinText)
        {
            Fail(
                $"Shift-on label contrast {shiftContrast:0.0}:1 on its key, under {Contrast.MinText}:1"
            );
            yield break;
        }
        yield return PokeKey('\0', KeyKind.Shift);
        yield return PokeKey('\0', KeyKind.Done);
        yield return Until(() => result != null, 1f, "Done did not close the dialog");
        if (!stepOk)
            yield break;
        if (!submitted || result != typed)
            Fail($"submitted {submitted} '{result}'");
        else
            stepNote =
                $"typed and submitted '{typed}'; one key more: {note}; two clicks beside the keys did nothing; Shift-on label {shiftContrast:0.0}:1";
    }

    /// <summary>
    /// Two right laser clicks on the open keyboard that hit no key: halfway between G and H, and just inside the
    /// plate's left edge. Each must end on the keyboard's plate, press nothing, and leave the keyboard open with its
    /// dialog text unchanged; a click that went through would reach the menu behind and drop the input focus.
    /// </summary>
    IEnumerator PressBesideKeys()
    {
        var plate = VRKeyboard.Plate;
        if (
            plate == null
            || !VRKeyboard.TryKey('g', KeyKind.Character, out var g)
            || !VRKeyboard.TryKey('h', KeyKind.Character, out var h)
        )
        {
            Fail("no keyboard, or no keys G and H on it");
            yield break;
        }
        const float inside = 15f;
        var edge = plate.TransformPoint(
            new Vector3(plate.rect.xMin + inside, plate.rect.center.y, 0f)
        );
        yield return Beside(Vector3.Lerp(g, h, 0.5f), "between G and H");
        if (stepOk)
            yield return Beside(edge, "in the left margin");
        EndGlance();

        IEnumerator Beside(Vector3 spot, string where)
        {
            var before = VRKeyboard.DialogText;
            AimLaser(false, spot);
            yield return Wait(0.3f);
            GameObject over = null;
            Selectable pressed = null;
            yield return LaserClick(
                false,
                () =>
                {
                    over = LaserPointer.Over;
                    pressed = LaserPointer.PressedControl;
                }
            );
            if (!stepOk)
                yield break;
            if (over != plate.gameObject)
                Fail(
                    $"the laser {where} is on '{(over != null ? over.name : "nothing")}', not the keyboard's plate"
                );
            else if (pressed != null)
                Fail($"a click {where} pressed '{pressed.name}'");
            else if (!VRKeyboard.IsOpen)
                Fail($"a click {where} closed the keyboard");
            else if (VRKeyboard.DialogText != before)
                Fail(
                    $"a click {where} changed the text from '{before}' to '{VRKeyboard.DialogText}'"
                );
        }
    }

    /// <summary>One poke of the right fingertip (<c>VRKeyboard</c>'s tip, <see cref="Avatar.DrawnHands.PokeTip"/>) on a key: from
    /// 5 cm in front of it to 1.5 cm past the face, then back. Placed open loop from the measured tip offset
    /// (<see cref="MeasureTip"/>): a per-frame closed loop overshot by the rig's two-frame lag and pressed 'a' twice.</summary>
    IEnumerator PokeKey(char c, KeyKind kind)
    {
        if (!VRKeyboard.TryKey(c, kind, out var key))
        {
            Fail($"no key '{c}' {kind}");
            yield break;
        }
        var rig = VRRig.Instance;
        var into = VRKeyboard.PanelRotation * Vector3.forward;
        yield return MeasureTip(
            false,
            Quaternion.Inverse(rig.Origin.rotation) * VRKeyboard.PanelRotation
        );
        float[] depths =
        {
            -0.05f,
            -0.05f,
            -0.05f,
            -0.03f,
            -0.01f,
            0.005f,
            0.015f,
            0.015f,
            -0.05f,
            -0.05f,
        };
        foreach (var d in depths)
        {
            TipTo(key + into * d);
            yield return null;
            yield return null;
        }
        CheckPokeReach(false, $"key '{c}'");
        yield return Wait(0.1f);
    }

    /// <summary>vr.120: the invite kiosk pressed while not in a Steam lobby (AirportInviteFriendsKiosk.cs:39-43 opens
    /// nothing) refuses with the Blocked buzz on the nearer hand (no ring, no tint). Offline the kiosk is
    /// hidden (:36) and is pressed through the same call.</summary>
    IEnumerator InviteOfflineStep()
    {
        var kiosk = FindAnyObjectByType<AirportInviteFriendsKiosk>(FindObjectsInactive.Include);
        if (kiosk == null || Character.localCharacter == null)
        {
            stepSkip = "no invite kiosk here";
            yield break;
        }
        var matchmaking = Peak.Network.NetCode.Matchmaking;
        if (matchmaking != null && matchmaking.InLobby)
        {
            stepSkip = "in a Steam lobby: pressing would open the overlay";
            yield break;
        }
        var rig = VRRig.Instance;
        var at = kiosk.transform.position;
        bool shown = kiosk.gameObject.activeInHierarchy;
        // The refusal is at the kiosk itself; a player pressing it faces it (run 50: it sat 176 degrees off,
        // behind the player, because the step pressed it from wherever the kiosk steps left the view).
        float turn = Vector3.SignedAngle(
            Flat(rig.Head.forward),
            Flat(at - rig.Head.position),
            Vector3.up
        );
        rig.RotateYaw(turn);
        LookAtPoint(at);
        yield return Wait(0.6f);
        // The hand InviteNote.Show picks: the one nearer the kiosk now, after the turn. Picked before the turn it
        // could be the other hand (run 56: Blocked went to the left hand, the step waited on the right).
        bool left =
            (rig.LeftHand.position - at).sqrMagnitude < (rig.RightHand.position - at).sqrMagnitude;
        Affordance.ResetGate();
        float since = CueMark();
        kiosk.Interact(Character.localCharacter);
        yield return ExpectBuzz(left, DenyReason.Blocked, since);
        // The airport steps after this one start from the view they had.
        rig.RotateYaw(-turn);
        // Offline the kiosk hides itself (AirportInviteFriendsKiosk.cs:36), so no hand can press it: the call stands in.
        if (stepOk)
            stepNote =
                $"kiosk {(shown ? "shown" : "hidden offline")}: {cueNote}; shortcut: Interact called directly, no player press offline";
    }

    // ---------------------------------------------------------------- WP6 gap round

    /// <summary>The fake load flag vr.130 set, cleared again whatever the step's verdict.</summary>
    bool fakeLoading;

    /// <summary>vr.132's demo stage, destroyed whatever the step's verdict.</summary>
    GameObject guideStage;

    /// <summary>LoadingScreenHandler's private load flag (A/LoadingScreenHandler.cs:26, read by <c>loading</c> :30).</summary>
    void LoadingFlag(bool on)
    {
        Traverse.Create<LoadingScreenHandler>().Field("_loading").SetValue(on);
        fakeLoading = on;
    }

    /// <summary>The local player's worn skin (what PassportManager.SetActiveButton reads, PassportManager.cs:239-240).</summary>
    static int WornSkin() =>
        GameHandler
            .GetService<PersistentPlayerDataService>()
            .GetPlayerData(Photon.Pun.PhotonNetwork.LocalPlayer)
            .customizationData.currentSkin;

    /// <summary>vr.129: the free hand (not the one holding the book) points and pokes an unlocked, unworn skin cell of the hand-held passport;
    /// the cell's own Click equips it (PassportButton.cs:63-68, PassportManager.SetOption :277), the worn skin changes
    /// and the hand gets a Contact tick. The original skin is put back.</summary>
    IEnumerator PassportTryOnStep()
    {
        var passport = PassportManager.instance;
        if (passport == null || Character.localCharacter == null)
        {
            stepSkip = "no PassportManager or character here";
            yield break;
        }
        if (!passport.isOpen)
            passport.ToggleOpen();
        yield return Until(() => HandBook.PassportOpen, 2f, "passport did not open");
        if (!stepOk)
            yield break;
        passport.OpenTab(Customization.Type.Skin);
        yield return Wait(0.8f);
        int before = WornSkin();
        PassportButton cell = null;
        foreach (var b in passport.buttons)
            if (
                b != null
                && b.gameObject.activeInHierarchy
                && (b.lockedIcon == null || !b.lockedIcon.gameObject.activeSelf)
                && b.border != null
                && b.border.color != passport.activeBorderColor
            )
            {
                cell = b;
                break;
            }
        if (cell == null || HandBook.PassportCanvas == null)
        {
            stepSkip = "no unlocked, unworn skin on the first page";
            yield break;
        }
        int equips = PassportPoke.Equips;
        bool free = !HandBook.BookInLeftHand();
        float since = CueMark();
        yield return PokeCell(cell, free);
        bool pressed = PassportPoke.Equips > equips;
        int after = WornSkin();
        CharacterCustomization.SetCharacterSkinColor(before);
        if (!stepOk)
            yield break;
        if (!pressed)
        {
            Fail("the poke did not press the cell");
            yield break;
        }
        yield return ExpectFeel(free, CueFeel.Contact, since);
        if (!stepOk)
            yield break;
        if (after == before)
            Fail($"worn skin stayed {before}");
        else
            stepNote = $"skin {before} to {after} by poke, restored; {cueNote}";
    }

    /// <summary>One poke of the free hand's fingertip (<see cref="Avatar.DrawnHands.PokeTip"/>, as <see cref="PassportPoke"/>) on a passport
    /// cell, with the index straight (grip closed, no trigger touch): from 5 cm in front of the page to 1.5 cm past it.
    /// Placed open loop from the measured tip offset (<see cref="MeasureTip"/>), on the cell re-read each step.</summary>
    IEnumerator PokeCell(PassportButton cell, bool left)
    {
        var rig = VRRig.Instance;
        var canvas = HandBook.PassportCanvas.transform;
        Script(left).TriggerTouch = false;
        Script(left).Trigger = 0f;
        yield return GripTo(left, 1f, 0.1f);
        float[] depths =
        {
            -0.05f,
            -0.05f,
            -0.05f,
            -0.03f,
            -0.01f,
            0.005f,
            0.015f,
            0.015f,
            -0.05f,
            -0.05f,
        };
        yield return MeasureTip(left, Quaternion.Inverse(rig.Origin.rotation) * canvas.rotation);
        var rect = (RectTransform)cell.transform;
        foreach (var d in depths)
        {
            // Re-read each step: the book rides on the other hand. The page faces the eyes along -Z: +Z goes into it.
            TipTo(rect.TransformPoint(rect.rect.center) + canvas.forward * d);
            yield return null;
            LogPassport($"vr.129 d {d:0.000}", cell, left);
            yield return null;
            LogPassport($"vr.129 d {d:0.000}", cell, left);
        }
        CheckPokeReach(left, $"passport cell '{cell.name}'");
        yield return GripTo(left, 0f, 0.1f);
        Script(left).TriggerTouch = true;
        yield return Wait(0.1f);
    }

    /// <summary>vr.130: the boarding pass's Start pressed by laser while a load runs (the load flag set for the press)
    /// does nothing in vanilla (AirportCheckInKiosk.cs:117-123) and refuses with the NotNow buzz (no ring, no
    /// tint).</summary>
    IEnumerator LoadingWaitStep()
    {
        var kiosk = FindAnyObjectByType<AirportCheckInKiosk>();
        var pass = GUIManager.instance != null ? GUIManager.instance.boardingPass : null;
        if (kiosk == null || pass == null || Character.localCharacter == null)
        {
            stepSkip = "no kiosk or boarding pass here";
            yield break;
        }
        yield return OpenKioskByHand(kiosk, pass);
        if (!stepOk)
            yield break;
        yield return Wait(0.8f);
        var start = pass.startGameButton;
        if (start == null || !start.interactable)
        {
            stepSkip = "Start not pressable here";
            yield break;
        }
        var rect = (RectTransform)start.transform;
        AimLasers(rect.TransformPoint(rect.rect.center));
        yield return Wait(0.3f);
        LoadingFlag(true);
        float since = CueMark();
        yield return PullRight();
        LoadingFlag(false);
        yield return ExpectBuzz(false, DenyReason.NotNow, since);
        if (stepOk)
            stepNote =
                $"{cueNote}; shortcut: the load flag is set by the test (LoadingScreenHandler._loading), no real load runs";
    }

    /// <summary>
    /// vr.131: a game modal opening gets no PeakXR cue (its bell is retired: the game's own modal is enough). Each hand
    /// in turn answers the open modal with a laser click (a modal button closes it, ModalButtonsField.cs:24), then a
    /// new modal must stay quiet on both hands.
    /// shortcut: the modals come from the game's console test (Modal.cs:84-87, Open :64); offline nothing else asks.
    /// </summary>
    IEnumerator ModalBellStep()
    {
        var ui = UIWorldFeature.Settings;
        if (ui != null && ui.PointerHand.Value != PointerHandMode.LastUsed)
        {
            stepSkip =
                $"UI.Pointer.PointerHand is {ui.PointerHand.Value}: the laser never changes hands";
            yield break;
        }
        Zorro.UI.Modal.Modal.TestModal();
        yield return Until(() => Zorro.UI.Modal.Modal.IsOpen, 1f, "modal did not open");
        if (!stepOk)
            yield break;
        var notes = new System.Collections.Generic.List<string>();
        foreach (bool left in new[] { true, false })
        {
            string hand = left ? "left" : "right";
            // Every modal gets the same settle the first had: a reopened one is answered as soon as its ring shows,
            // and the old modal's button can still be in the body then (run 48: the right click did nothing).
            yield return Wait(0.5f);
            UnityEngine.UI.Button button = null;
            var body = Zorro.UI.Modal.Modal.Instance.bodyParent;
            if (body != null)
                foreach (var b in body.GetComponentsInChildren<UnityEngine.UI.Button>(false))
                    if (b.IsInteractable() && b.isActiveAndEnabled)
                    {
                        button = b;
                        break;
                    }
            if (button == null)
            {
                Fail("the modal has no button to answer");
                yield break;
            }
            var rect = (RectTransform)button.transform;
            // Aimed again until the beam is on the button: right after vr.130 the modal's panel was still settling into
            // place, and the one aim taken 0.3 s before the click landed on the modal's Background.
            for (int aim = 0; aim < 4; aim++)
            {
                AimLaser(left, rect.TransformPoint(rect.rect.center));
                yield return Wait(0.3f);
                var over = LaserPointer.Over;
                if (over != null && over.transform.IsChildOf(button.transform))
                    break;
            }
            yield return LaserClick(left);
            yield return Until(
                () => !Zorro.UI.Modal.Modal.IsOpen,
                1f,
                $"the {hand} laser click did not answer the modal (button '{button.name}'; laser over '{(LaserPointer.Over != null ? LaserPointer.Over.name : "nothing")}' from the {(LaserPointer.OverLeft ? "left" : "right")})"
            );
            if (!stepOk)
                yield break;
            // Both lasers down at the floor, so the next modal's buttons do not appear under a hovering beam.
            HeadFrame(out var head, out var forward, out _);
            AimLasers(VRRig.Instance.Origin.TransformPoint(head + forward - Vector3.up * 1.5f));
            yield return Wait(0.3f);
            // The last modal's ring is captured every frame it shows, up to DenyFade.Duration: let both fade, or it
            // reads as this modal's. The first rang the hand of the last laser press before this step (LaserPointer
            // .PressLeft, false until a press), so a run filtered to this step saw it on the right.
            yield return WaitFor(
                () => CueMark() - Mathf.Max(LastRingAt(true), LastRingAt(false)) > 0.1f,
                DenyFade.Duration
            );
            float since = CueMark();
            Zorro.UI.Modal.Modal.TestModal();
            yield return Until(() => Zorro.UI.Modal.Modal.IsOpen, 1f, "modal did not reopen");
            if (!stepOk)
                yield break;
            yield return ExpectNoCue(left, since, 1.5f);
            if (!stepOk)
                yield break;
            notes.Add($"after a {hand} answer: no cue");
            yield return ExpectNoCue(!left, since, 0f);
            if (!stepOk)
                yield break;
        }
        stepNote = string.Join("; ", notes);
    }

    static float LastRingAt(bool left) => CueLog.Capture.Hand(left).RingAt;

    GameObject testWall;

    /// <summary>A wall across the view whose face stands <paramref name="metres"/> ahead of the eyes. The step's caller
    /// takes it away too (<see cref="DestroyTestWall"/>), for a step that timed out.</summary>
    void TestWall(float metres)
    {
        DestroyTestWall();
        const float thick = 0.1f;
        // World pose, not HeadFrame (tracking space).
        var head = VRRig.Instance.Head;
        var ahead = Flat(head.forward);
        testWall = GameObject.CreatePrimitive(PrimitiveType.Cube);
        testWall.name = "PeakXR_TestWall";
        testWall.layer = LayerMask.NameToLayer("Map");
        testWall.transform.SetPositionAndRotation(
            head.position + ahead * (metres + thick / 2f),
            Quaternion.LookRotation(ahead)
        );
        testWall.transform.localScale = new Vector3(3f, 2.5f, thick);
        Physics.SyncTransforms();
    }

    void DestroyTestWall()
    {
        if (testWall != null)
            Destroy(testWall);
        testWall = null;
    }

    /// <summary>
    /// vr.208 (#208): a test wall 0.75 m ahead pulls the pause menu in to about 0.65 m (WorldCanvases.ClearWalls,
    /// PanelMath.FitBeforeWall). One right-fingertip poke on Settings (PauseMenuMainPage.cs:18 m_settingsButton) opens
    /// the settings page with exactly one onClick, through MenuPoke. Then, on the settings, a poke on a section that is not
    /// lit goes there, and one on a choice sets it (<see cref="PokeSettings"/>).
    /// </summary>
    IEnumerator PokePauseStep()
    {
        var ui = UIWorldFeature.Settings;
        if (ui == null || !ui.PokeMenus.Value)
        {
            stepSkip = "UI.Pointer.PokeMenus is off";
            yield break;
        }
        var gui = GUIManager.instance;
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        if (gui == null || c == null || rig == null || rig.Head == null)
        {
            Fail("no GUIManager, character or rig head");
            yield break;
        }
        // Face 0.75 m ahead: HasRoom needs face - 0.1 >= 0.6, so the menu opens straight ahead and FitBeforeWall puts it
        // at 0.65 m.
        TestWall(0.75f);
        c.input.pauseWasPressed = true;
        gui.UpdatePaused();
        yield return Until(
            () => GUIManager.InPauseMenu && FindAnyObjectByType<PauseMenuMainPage>() != null,
            5f,
            "pause menu did not open"
        );
        if (!stepOk)
            yield break;
        yield return Wait(1f); // placed, scaled in (SettleSeconds 0.6) and wall-tested
        var page = FindAnyObjectByType<PauseMenuMainPage>();
        var handler = FindAnyObjectByType<PauseMenuHandler>();
        var root = RootCanvasOf(page);
        // The analyzer cannot see the game assembly's private members; it exists (PauseMenuMainPage.cs:18).
#pragma warning disable BHA0003
        var button =
            AccessTools.Field(typeof(PauseMenuMainPage), "m_settingsButton").GetValue(page)
            as Button;
#pragma warning restore BHA0003
        if (button == null || root == null || !button.IsInteractable())
        {
            Fail("no interactable Settings button on the pause menu");
            yield break;
        }
        var rect = (RectTransform)button.transform;
        var centre = rect.TransformPoint(rect.rect.center);
        float reach = Vector3.Distance(rig.Head.position, centre);
        if (reach > PokeReach)
        {
            Fail($"pause menu not pulled in by the wall: Settings is {reach:0.00} m from the eyes");
            yield break;
        }
        int fired = 0;
        UnityAction count = () => fired++;
        button.onClick.AddListener(count);
        int clicks = MenuPoke.Clicks;
        try
        {
            yield return PokeFace(false, rect, "pause Settings button");
            yield return WaitFor(
                () => handler != null && handler.currentPage is PauseMenuSettingsMenuPage,
                1f
            );
        }
        finally
        {
            if (button != null)
                button.onClick.RemoveListener(count);
        }
        var shown =
            handler != null && handler.currentPage != null ? handler.currentPage.name : "none";
        int poked = MenuPoke.Clicks - clicks;
        stepNote =
            $"Settings {reach:0.00} m from the eyes; {fired} onClick, {poked} poke click(s); page '{shown}'";
        if (!stepOk)
            yield break;
        if (fired != 1)
            Fail($"Settings clicked {fired} times by one poke, expected 1: {stepNote}");
        else if (poked != 1 || MenuPoke.LastClicked != button.gameObject || MenuPoke.LastLeft)
            Fail($"the click did not come from the right-hand poke: {stepNote}");
        else if (handler == null || handler.currentPage is not PauseMenuSettingsMenuPage)
            Fail($"the settings page did not open: {stepNote}");
        yield return ShotAt("vr-208-poke-pause", centre);
        if (stepOk)
            yield return PokeSettings();
    }

    /// <summary>vr.208: the section entry nearest the middle of the list and one choice button, each by one poke. Neither
    /// draws a plate of its own at rest over the list's own hit area, which must not count as a cover.</summary>
    IEnumerator PokeSettings()
    {
        yield return Wait(1f);
        var page = FindAnyObjectByType<PauseMenuSettingsMenuPage>();
        if (page == null || SettingsWindow.On(page.sharedSettingsMenu) is not { } window)
        {
            Fail("the settings window is not on show");
            yield break;
        }
        yield return AllBuilt(page.sharedSettingsMenu);
        float middle = CentreOf(window.SideView).y;
        string id = null;
        foreach (var section in window.Sections)
            if (!window.IsLit(section.Id) && (id == null || Height(section.Id) < Height(id)))
                id = section.Id;
        yield return PokeOnce((RectTransform)window.EntryOf(id).transform, "section entry");
        if (!stepOk)
            yield break;
        if (!window.IsLit(id))
            Fail($"a poke on {id} shows {window.List.Lit}");

        yield return GoToPage(page.sharedSettingsMenu, SettingCatalog.ComfortTurningPage);
        var turning = Bound("Comfort", "TurnMode");
        var row = RowOf(turning);
        var choice = ChoicesOf(row).Find(b => !IsChosen(b));
        if (choice == null)
        {
            Fail("the Turning row has no choice to poke");
            yield break;
        }
        string was = turning.GetSerializedValue();
        yield return PokeOnce((RectTransform)choice.transform, "choice button");
        if (stepOk && turning.GetSerializedValue() == was)
            Fail("a poke on another choice did not change the setting");
        turning.SetSerializedValue(was);
        stepNote += $"; then {id} and a choice of Turning by one poke each";

        float Height(string section) =>
            Mathf.Abs(CentreOf(window.EntryOf(section).transform).y - middle);

        IEnumerator PokeOnce(RectTransform target, string what)
        {
            int clicks = MenuPoke.Clicks;
            yield return PokeFace(false, target, what);
            yield return Wait(0.2f);
            if (
                stepOk
                && (MenuPoke.Clicks != clicks + 1 || MenuPoke.LastClicked != target.gameObject)
            )
                Fail(
                    $"one poke on the {what} gave {MenuPoke.Clicks - clicks} click(s), the last on '{(MenuPoke.LastClicked != null ? MenuPoke.LastClicked.name : "nothing")}'"
                );
        }
    }

    /// <summary>The guide rows added for review row 12, plus the eat demo's new trigger refusal.</summary>
    static readonly GuideTopic[] NewGuideTopics =
    {
        GuideTopic.Eat,
        GuideTopic.Socket,
        GuideTopic.ReleaseDrop,
        GuideTopic.EdgeRing,
        GuideTopic.FirstLabel,
        GuideTopic.RopePump,
        GuideTopic.Chest,
        GuideTopic.GroundPickup,
        GuideTopic.HelpUp,
        GuideTopic.Carry,
        GuideTopic.Feed,
        GuideTopic.Struggle,
        GuideTopic.Hammer,
        GuideTopic.Glider,
        GuideTopic.GiveUp,
    };

    /// <summary>vr.134: every guide row added for the newer mechanics opens: its demo plays a loop on a ghost stage
    /// (<see cref="GhostDemo"/>, the stage a guide row opens) and sounds its cue at least once; and the practice lists the
    /// Refused and Recenter drills (PracticeFlow.Stations).</summary>
    IEnumerator GuideNewRowsStep()
    {
        var rig = VRRig.Instance;
        if (rig == null || rig.Head == null)
        {
            Fail("no rig");
            yield break;
        }
        guideStage = new GameObject("PeakXR_SelfTestGuide");
        var flat = Vector3.ProjectOnPlane(rig.Head.forward, Vector3.up).normalized;
        guideStage.transform.SetPositionAndRotation(
            rig.Head.position + flat * 0.8f,
            Quaternion.LookRotation(-flat, Vector3.up)
        );
        var demo = new GhostDemo("Demo", guideStage.transform);
        var fails = new System.Collections.Generic.List<string>();
        foreach (var topic in NewGuideTopics)
        {
            demo.Play(topic);
            float until = Now + GuideTable.Get(topic).Loop + 0.2f;
            while (Now < until)
            {
                demo.Tick(Time.unscaledDeltaTime, 1f, rig.Head);
                yield return null;
            }
            if (!demo.Alive || demo.Topic != topic)
                fails.Add($"{topic} demo not showing");
            else if (demo.SoundsPlayed < 1)
                fails.Add($"{topic} played no cue sound in a loop");
        }
        demo.Destroy();
        foreach (var drill in new[] { Core.PracticeStation.Refused, Core.PracticeStation.Recenter })
            if (System.Array.IndexOf(PracticeFlow.Stations, drill) < 0)
                fails.Add($"practice has no {drill} drill");
        Conclude(
            fails,
            new System.Collections.Generic.List<string>
            {
                $"{NewGuideTopics.Length} rows played a loop with a cue; drills Refused and Recenter listed",
            }
        );
    }

    /// <summary>vr.132: the VR Guide demos for ping, talk, mute and spectate each play a loop on a ghost stage in front
    /// of you (the stage a guide row opens, <see cref="GhostDemo"/>) and sound their cue at least once.</summary>
    IEnumerator GuideCommsStep()
    {
        var rig = VRRig.Instance;
        if (rig == null || rig.Head == null)
        {
            Fail("no rig");
            yield break;
        }
        guideStage = new GameObject("PeakXR_SelfTestGuide");
        var flat = Vector3.ProjectOnPlane(rig.Head.forward, Vector3.up).normalized;
        guideStage.transform.SetPositionAndRotation(
            rig.Head.position + flat * 0.8f,
            Quaternion.LookRotation(-flat, Vector3.up)
        );
        var demo = new GhostDemo("Demo", guideStage.transform);
        var fails = new System.Collections.Generic.List<string>();
        var notes = new System.Collections.Generic.List<string>();
        ControllerLabels.ForAction(
            VRAction.SpectateNext,
            VRInput.LeftHanded,
            LocalHold.ItemInLeftHand,
            out bool spectateLeft,
            out _
        );
        foreach (
            var topic in new[]
            {
                GuideTopic.Ping,
                GuideTopic.Mic,
                GuideTopic.Mute,
                GuideTopic.Spectate,
            }
        )
        {
            demo.Play(topic);
            var check = new GhostCheck();
            float until = Now + GuideTable.Get(topic).Loop + 0.2f;
            while (Now < until)
            {
                demo.Tick(Time.unscaledDeltaTime, 1f, rig.Head);
                check.Sample(demo, spectateLeft);
                yield return null;
            }
            notes.Add($"{topic}: {demo.SoundsPlayed} cue sounds");
            if (!demo.Alive || demo.Topic != topic)
                fails.Add($"{topic} demo not showing");
            else if (demo.SoundsPlayed < 1)
                fails.Add($"{topic} played no cue sound in a loop");
            else if (check.Wrong(topic) is { } wrong)
                fails.Add($"{topic} demo shows the wrong gesture: {wrong}");
        }
        demo.Destroy();
        Conclude(fails, notes);
    }

    /// <summary>What the ghost must show for a topic (<see cref="Wrong"/>), checked against the mechanic itself rather
    /// than against GuideTable: the upper button lit for the ping, a closed hand inside the talk gesture's
    /// mouth radius (MouthGesture), an open hand there for mute, and the stick lit on the hand the spectate binding
    /// reads (BindingTable.Default) and never on the other. Accumulates one loop's frames.</summary>
    sealed class GhostCheck
    {
        public bool PingButton,
            FistAtMouth,
            OpenAtMouth,
            StickOnBound,
            StickOnOther;

        public void Sample(GhostDemo demo, bool spectateLeft)
        {
            float radius = new MouthGesture().Radius * GhostDemo.StageScale;
            var mouth = demo.MouthPosition;
            foreach (bool left in new[] { true, false })
            {
                bool grip = demo.PadLit(left, GuideButton.Grip);
                if (demo.PadLit(left, GuideButton.Upper))
                    PingButton = true;
                if (Vector3.Distance(demo.PadPosition(left), mouth) <= radius)
                {
                    FistAtMouth |= grip;
                    OpenAtMouth |= !grip;
                }
                if (demo.PadLit(left, GuideButton.Stick))
                {
                    StickOnBound |= left == spectateLeft;
                    StickOnOther |= left != spectateLeft;
                }
            }
        }

        public string Wrong(GuideTopic topic) =>
            topic switch
            {
                GuideTopic.Ping when !PingButton => "no ghost hand taps the upper button",
                GuideTopic.Mic when !FistAtMouth => "no closed ghost hand at the mouth",
                GuideTopic.Mute when !OpenAtMouth => "no open ghost hand over the mouth",
                GuideTopic.Mute when FistAtMouth => "a closed hand at the mouth (that talks)",
                GuideTopic.Spectate when !StickOnBound =>
                    "the stick never lit on the spectate hand",
                GuideTopic.Spectate when StickOnOther =>
                    "the stick lit on the hand spectate ignores",
                _ => null,
            };
    }

    /// <summary>The controllers as vr.70 began (tracking space), before <see cref="ScreenHandStep"/> scripted them: on a
    /// run that starts with it, the rig's own pose, the one in which an earlier build's shot showed the closed passport
    /// item over the open page (#221).</summary>
    HandState passportStartLeft,
        passportStartRight;

    /// <summary>vr.70: the passport through <c>PassportManager.ToggleOpen</c> (PassportManager.cs:113, what using the
    /// passport item calls, Action_Passport.cs:5); ui.passport places it at the hand. Read twice as the left eye sees it
    /// (<see cref="PageView"/>, logged <c>[selftest] page-view Passport &lt;hand&gt;</c>, the head first turned to the page,
    /// the free hand parked out of view by <see cref="ParkFreeHand"/>): with the book hand where the controllers stood as
    /// the step began, and at the natural hold (<see cref="HoldNaturally"/>, where vr.598 reads the Guidebook and master's
    /// page is measured). At both, no page sample covered by a drawn arm, palm, fist or the held item, except the
    /// holding arm inside <see cref="PageCover.RimStrip"/> along the holding edge (#221: the hand holds the rim from
    /// outside and its fingers wrap it; the closed passport in that fist is not drawn while its page is open,
    /// HeldPassport.HideWhileOpen). At the natural hold also the page centre on the book pose (BookPose.ComputeHeld
    /// through HandBook.TryPose), the holding hand bone at the canvas's outer edge where the edge hold puts it (the right
    /// hand at the right edge, the left at the left, its drawn wrist against it, <see cref="OffEdge"/>), judged whatever the pose says, and the page at
    /// least <see cref="MasterPassportPageAngle"/> of the view. The held passport's renderers are
    /// all drawn again after the close, the hide is let go once the item is put away with the page open, and the
    /// passport taken out again is drawn (<see cref="PassportItemDrawnAgain"/>).</summary>
    IEnumerator PassportShot()
    {
        var passport = PassportManager.instance;
        if (passport == null || Character.localCharacter == null)
        {
            stepSkip = "no PassportManager or character here";
            yield break;
        }
        // The held passport's renderers drawn before the open, which the open hides and every way out draws again.
        var item = HeldItem();
        var shown = new List<Renderer>();
        if (item != null && item.GetComponentInChildren<Action_Passport>() != null)
        {
            foreach (var r in item.GetComponentsInChildren<Renderer>(true))
            {
                if (r.enabled && !r.forceRenderingOff)
                    shown.Add(r);
            }
        }
        else
            item = null;
        if (!passport.isOpen)
            passport.ToggleOpen();
        yield return Until(() => HandBook.PassportOpen, 2f, "passport did not open");
        if (!stepOk)
            yield break;
        // Its open animation, and a frame for ui.world to place the canvas.
        yield return Wait(0.8f);
        var canvas = HandBook.PassportCanvas;
        // Aimed between the book and the hand under it, so the frame shows the book held, not floating.
        var hand = VRRig.Instance != null ? VRRig.Instance.Hand(HandBook.BookInLeftHand()) : null;
        if (canvas == null || hand == null)
            Fail($"passport canvas placed {canvas != null}, book hand {hand != null}");
        else if (PassportFeature.Settings.PassportAtHand.Value)
        {
            bool left = HandBook.BookInLeftHand();
            var corners = new Vector3[4];
            // First where the controllers stood as the step began, the free hand parked.
            var start = left ? passportStartLeft : passportStartRight;
            HoldTurn(left, start.Rotation);
            yield return MoveTrack(left, start.Position, 0.3f);
            yield return ParkFreeHand(left);
            yield return LookAtPassport(canvas);
            ((RectTransform)canvas.transform).GetWorldCorners(corners);
            var startWhy = PageViewJudge(
                "Passport",
                left,
                corners,
                null,
                float.NaN,
                float.NaN,
                "the step's start pose (vr.70)",
                out var startView,
                out var startCover
            );
            bool hiddenOpen = item == null || (HeldPassport.Hidden && AllOff(shown));
            string hiddenNote =
                item == null
                    ? "not judged (no held passport)"
                    : F($"{hiddenOpen} ({shown.Count} renderers)");
            FreeTurn(left);
            // Then at the natural hold. Held, not floating: the page centre on the book pose, and the hand bone at the
            // page's outer edge: its middle pushed out by the open gap along the page, then down.
            yield return HoldNaturally(left);
            yield return ParkFreeHand(left);
            yield return LookAtPassport(canvas);
            var centre = CentreOf(canvas.transform);
            HandBook.TryPose(VRRig.Instance, left, true, out var pose, out _);
            ((RectTransform)canvas.transform).GetWorldCorners(corners);
            float edge = OffEdge(BoneNow(left), corners, left);
            var moved = EdgeHoldMoved(VRRig.Instance, left, true);
            var why = PageViewJudge(
                "Passport",
                left,
                corners,
                null,
                MasterPassportPageAngle,
                float.NaN,
                "the natural hold (vr.70)",
                out var view,
                out var cover
            );
            string textNote = "";
            var textWhy = TextHidden(
                "passport page",
                corners,
                0f,
                1f,
                "the natural hold (vr.70)",
                ref textNote
            );
            float off = Vector3.Distance(centre, pose);
            stepNote = F(
                $"passport canvas {canvas.renderMode}, {(left ? "left" : "right")} book hand: page centre {Vector3.Distance(centre, hand.position):0.00} m from it, {off:0.000} m off the book pose, hand bone {edge:0.000} m from the outer edge's hand point{(moved != null ? " (" + moved + ")" : "")}{view}{textNote}{startView}, closed passport item hidden while open {hiddenNote}"
            );
            if (off > 0.03f)
                Fail("the passport page is not on the book pose: " + stepNote);
            // Unconditional: at the natural hold the bone is far enough out for the edge, whatever the pose says.
            else if (!(edge <= BookOnOpenEdge))
                Fail("the hand is not at the passport page's outer edge: " + stepNote);
            else if (startWhy != null)
                Fail(startWhy);
            else if (why != null)
                Fail(why);
            else if (textWhy != null)
                Fail(textWhy);
            else if (startCover.Covered > 0)
                Fail(
                    "a drawn arm, hand or the held item covers the passport page past the rim strip at the step's start pose: "
                        + stepNote
                );
            else if (cover.Covered > 0)
                Fail(
                    "a drawn arm, hand or the held item covers the passport page past the rim strip at the natural hold: "
                        + stepNote
                );
            else if (!hiddenOpen)
                Fail(
                    "the closed passport item is still drawn while its page is open at the hand: "
                        + stepNote
                );
            // #394: the hand pulled in under the chin, the head level; back at the natural hold after.
            if (stepOk)
                yield return NearPose(
                    left,
                    true,
                    "Passport",
                    c =>
                    {
                        ((RectTransform)canvas.transform).GetWorldCorners(c);
                        return true;
                    },
                    null
                );
        }
        else
            stepNote = $"passport canvas {canvas.renderMode} (PassportAtHand off)";
        yield return canvas != null
            ? ShotAt(
                "vr-70-passport",
                hand != null
                    ? Vector3.Lerp(CentreOf(canvas.transform), hand.position, 0.4f)
                    : CentreOf(canvas.transform)
            )
            : Shot("vr-70-passport");
        if (stepOk && canvas != null && PassportFeature.Settings.PassportAtHand.Value)
        {
            var sheet = (RectTransform)canvas.transform;
            // The paper alone: the canvas is larger, and the dark plate round the paper is see-through.
            bool Corners(Vector3[] c)
            {
                if (
                    !WorldCanvases.TryBackplate(
                        canvas,
                        out _,
                        out var min,
                        out var max,
                        out _,
                        out _,
                        out _
                    )
                )
                    return false;
                c[0] = sheet.TransformPoint(min);
                c[1] = sheet.TransformPoint(new Vector3(min.x, max.y));
                c[2] = sheet.TransformPoint(max);
                c[3] = sheet.TransformPoint(new Vector3(max.x, min.y));
                return true;
            }
            yield return PageOverSlot(HandBook.BookInLeftHand(), Corners, sheet, "vr-70-over-slot");
            stepNote += faceNote;
        }
        passport.ToggleOpen();
        yield return Until(() => !passport.isOpen, 2f, "passport did not close");
        // CloseRoutine ignores toggles for 0.5 s (PassportManager.cs:152).
        yield return Wait(0.6f);
        if (item != null && stepOk)
            yield return PassportItemDrawnAgain(passport, item, shown);
        else if (item == null)
            stepNote += "; closed passport item drawn again: not judged (no held passport)";
    }

    /// <summary>Every live renderer of <paramref name="renderers"/> hidden by HeldPassport (<c>forceRenderingOff</c>;
    /// the game owns <c>enabled</c>).</summary>
    static bool AllOff(List<Renderer> renderers)
    {
        foreach (var r in renderers)
        {
            if (r != null && !r.forceRenderingOff)
                return false;
        }
        return true;
    }

    /// <summary>No renderer of <paramref name="renderers"/> left hidden (<c>forceRenderingOff</c>); a destroyed one
    /// counts as not drawn when <paramref name="alive"/>, else it is skipped.</summary>
    static bool NoneHidden(List<Renderer> renderers, bool alive)
    {
        foreach (var r in renderers)
        {
            if (r == null ? alive : r.forceRenderingOff)
                return false;
        }
        return true;
    }

    /// <summary>vr.70's way-out clauses for the hidden closed passport (HeldPassport.HideWhileOpen): every renderer
    /// drawn before the open is drawn again after the close. Then, with a hotbar slot selected, the page is opened again
    /// and the item put away (<c>EquipSlot(None)</c>, CharacterItems.cs:482): that destroys the held instance
    /// (<c>PhotonNetwork.Destroy</c>, CharacterItems.cs:400 and :570-574), so a frame later the hide must be let go; the page is closed and the slot taken out again, which spawns a new instance
    /// (CharacterItems.cs:530): found by its <c>itemID</c>, a frame later it must draw as many renderers as were drawn
    /// before the open, none hidden. A passport the put-away would drop instead (it cannot be pocketed, or sits in the
    /// temporary slot, CharacterItems.cs:498) skips the put-away with a note, so the step never leaves it on the
    /// floor; at the end the passport must be in the hand for the steps after.</summary>
    IEnumerator PassportItemDrawnAgain(PassportManager passport, Item item, List<Renderer> shown)
    {
        bool afterClose = NoneHidden(shown, true);
        var items = Character.localCharacter.refs.items;
        var slot = items.currentSelectedSlot;
        ushort id = item.itemID;
        string putAway = "not checked (no hotbar slot selected)";
        string back = "not checked (no hotbar slot selected)";
        bool putAwayOk = true,
            backOk = true;
        var player = Character.localCharacter.player;
        bool drops =
            slot.IsSome
            && (
                !item.UIData.canPocket
                || (
                    slot.Value == 250 && player != null && !player.GetItemSlot(slot.Value).IsEmpty()
                )
            );
        if (drops)
            putAway = back =
                "not judged (the put-away would drop it: it cannot be pocketed from this slot)";
        else if (slot.IsSome)
        {
            passport.ToggleOpen();
            yield return Until(() => HandBook.PassportOpen, 2f, "passport did not open again");
            if (!stepOk)
                yield break;
            yield return Wait(0.3f);
            bool hidOpen = HeldPassport.Hidden;
            items.EquipSlot(Zorro.Core.Optionable<byte>.None);
            yield return WaitFor(() => HeldItem() == null, 2f);
            // HandBook's LateUpdate lets the hide go; WaitFor may return without a frame.
            yield return null;
            putAwayOk = HeldItem() == null && !HeldPassport.Hidden;
            putAway = F(
                $"{putAwayOk} (hidden before {hidOpen}, in hand {HeldItem() != null}, hide held {HeldPassport.Hidden})"
            );
            if (passport.isOpen)
            {
                passport.ToggleOpen();
                yield return Until(() => !passport.isOpen, 2f, "passport did not close again");
                yield return Wait(0.6f);
            }
            items.EquipSlot(slot);
            yield return WaitFor(() => HeldItem() != null && HeldItem().itemID == id, 2f);
            yield return null;
            var again = HeldItem();
            if (again == null || again.itemID != id)
                back = "False (the slot did not give the passport back)";
            else
            {
                int drawn = 0,
                    hidden = 0;
                foreach (var r in again.GetComponentsInChildren<Renderer>(true))
                {
                    if (!r.enabled)
                        continue;
                    if (r.forceRenderingOff)
                        hidden++;
                    else
                        drawn++;
                }
                backOk = drawn == shown.Count && hidden == 0 && !HeldPassport.Hidden;
                back = F($"{backOk} ({drawn} drawn, {hidden} hidden, {shown.Count} drawn before)");
            }
        }
        var held = HeldItem();
        bool inHand = held != null && held.itemID == id;
        var line = F(
            $"; closed passport item drawn again after the close {afterClose}, hide let go after it was put away with the page open {putAway}, drawn when taken out again {back}, in the hand at the end {inHand}"
        );
        stepNote += line;
        if (!afterClose)
            Fail("the closed passport item was not drawn again after the close" + line);
        else if (!putAwayOk)
            Fail("the closed passport item's hide was not let go after it was put away" + line);
        else if (!backOk)
            Fail("the passport taken out again is not drawn as before" + line);
        else if (!inHand)
            Fail("the passport is not back in the hand at the end of the step" + line);
    }

    /// <summary>vr.71: the boarding pass opened by hand at the check-in kiosk (<see cref="OpenKioskByHand"/>); ui.lobby
    /// docks it at the kiosk (KioskDock), where the eyes must see all of it: a corner hidden by geometry fails. With
    /// <c>DockAtKiosk</c> on, the docked open pass must be all drawn on top, its late menu backplate included (#114:
    /// KioskDock re-marks a child added after docking on the next frame, inside the 0.8 s fade wait).</summary>
    IEnumerator KioskShot()
    {
        var kiosk = FindAnyObjectByType<AirportCheckInKiosk>();
        var pass = GUIManager.instance != null ? GUIManager.instance.boardingPass : null;
        if (kiosk == null || pass == null || Character.localCharacter == null)
        {
            stepSkip = "no kiosk or boarding pass here";
            yield break;
        }
        yield return OpenKioskByHand(kiosk, pass);
        if (!stepOk)
            yield break;
        // BoardingPass.OnOpen fades it in over 0.5 s (BoardingPass.cs:147).
        yield return Wait(0.8f);
        var at = CentreOf(pass.panel.transform);
        var eye = ViewCamera() != null ? ViewCamera().transform.position : at;
        int hidden = 0;
        var corners = new Vector3[4];
        ((RectTransform)pass.panel.transform).GetWorldCorners(corners);
        // A pass ui.world draws over the scene cannot be hidden by geometry: run 51's frame shows it whole over the
        // kiosk's screen while one corner's line of sight met that screen. Only a pass drawn in depth is judged.
        bool onTop = UI.Common.OnTop.AllOnTop(pass.panel.transform);
        if (!onTop)
            foreach (var corner in corners)
                if (Blocked(eye, Vector3.Lerp(corner, at, 0.05f), null))
                    hidden++;
        stepNote =
            $"{kioskNote}; boarding pass {Vector3.Distance(eye, at):0.0} m from the eye, drawn on top {onTop}, {hidden}/4 corners hidden by geometry";
        yield return ShotAt("vr-71-kiosk", at);
        bool docked = UILobbyFeature.Settings?.DockAtKiosk.Value == true;
        if (!docked)
            stepNote += "; DockAtKiosk off: on-top not judged";
        if (docked && !onTop)
            Fail($"the docked boarding pass is not all drawn over the kiosk (#114): {stepNote}");
        else if (hidden > 0)
            Fail($"the docked boarding pass is partly hidden: {stepNote}");
        MenuWindow.CloseAllWindows();
        yield return Until(() => !pass.isOpen, 2f, "boarding pass did not close");
        yield return Wait(0.5f);
        // KioskDock draws the pass over the kiosk only while it is docked and open: closed, it is depth-tested again.
        if (
            stepOk
            && pass.panel.gameObject.activeInHierarchy
            && UI.Common.OnTop.AllOnTop(pass.panel.transform)
        )
            Fail($"the boarding pass is still drawn on top after closing: {stepNote}");
    }

    /// <summary>Horizontal gap from the kiosk's bounds to where the player stands at it: about an arm's length, so a
    /// hand reaches its face and the pass docks between kiosk and eyes (LobbyDockLimits.StandOff is 0.45 m too).</summary>
    const float KioskStandOff = 0.45f;

    /// <summary>How the kiosk steps stood and opened the kiosk, for the step note.</summary>
    string kioskNote;

    /// <summary>Geometry other than <paramref name="ignore"/>'s (and the player's own body) lies on the line.</summary>
    static bool Blocked(Vector3 from, Vector3 to, AirportCheckInKiosk ignore)
    {
        if (
            !Physics.Linecast(
                from,
                to,
                out var hit,
                HelperFunctions.AllPhysicalExceptCharacter,
                QueryTriggerInteraction.Ignore
            )
        )
            return false;
        return ignore == null || hit.collider.GetComponentInParent<AirportCheckInKiosk>() != ignore;
    }

    /// <summary>The kiosk's solid collider bounds, the shape the hand touches (PhysicalInteraction's grab search).
    /// Triggers and the pivot are left out: either can sit well off the body, and run 48 stood the player 0.19 m
    /// from the kiosk centre, inside its footprint, so the hand line began behind the face.</summary>
    static Bounds KioskBounds(AirportCheckInKiosk kiosk)
    {
        Bounds? bounds = null;
        foreach (var col in kiosk.GetComponentsInChildren<Collider>())
        {
            if (col.isTrigger || !col.enabled)
                continue;
            if (bounds is { } b)
            {
                b.Encapsulate(col.bounds);
                bounds = b;
            }
            else
                bounds = col.bounds;
        }
        return bounds ?? new Bounds(kiosk.transform.position, Vector3.zero);
    }

    /// <summary>
    /// Stands in front of the check-in kiosk as a player who walks up to it does: on the floor
    /// <see cref="KioskStandOff"/> out from its bounds, facing it, on the first of eight headings (from the kiosk's
    /// forward) where the eyes see the kiosk and the spot ui.lobby docks the pass (LobbyDock.Pose) with nothing in
    /// the way. No warp when already standing there. Sets <see cref="warpedForProp"/>, so <see cref="WarpBack"/>
    /// returns to spawn.
    /// </summary>
    IEnumerator ToKiosk(AirportCheckInKiosk kiosk)
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        KioskDock.Measure(kiosk.transform, out var centre, out var top);
        var bounds = KioskBounds(kiosk);
        // The eye's height over the floor now, kept at the new spot.
        float eyeUp = Terrain(c.Center, Vector3.down, 3f, out var floorNow)
            ? rig.Head.position.y - floorNow.point.y
            : 1.6f;
        var forward = Flat(kiosk.transform.forward);
        var tried = new System.Collections.Generic.List<string>();
        Vector3? stand = null;
        float heading = 0f;
        for (int i = 0; i < 8 && stand == null; i++)
        {
            heading = i * 45f;
            var dir = Quaternion.Euler(0f, heading, 0f) * forward;
            float reach =
                Mathf.Abs(dir.x) * bounds.extents.x
                + Mathf.Abs(dir.z) * bounds.extents.z
                + KioskStandOff;
            var spot = new Vector3(bounds.center.x, top, bounds.center.z) + dir * reach;
            // Down from the kiosk's top: the floor under the airport roof, never the roof.
            if (!Terrain(spot, Vector3.down, top - bounds.min.y + 1f, out var floor))
            {
                tried.Add($"{heading:0} deg: no floor");
                continue;
            }
            var eye = floor.point + Vector3.up * eyeUp;
            var dock = LobbyDock
                .Pose(
                    centre.N(),
                    top,
                    kiosk.transform.forward.N(),
                    eye.N(),
                    new LobbyDockLimits(),
                    out _
                )
                .U();
            if (Blocked(eye, centre, kiosk) || Blocked(eye, dock, null))
            {
                tried.Add($"{heading:0} deg: view blocked");
                continue;
            }
            stand = floor.point;
        }
        if (stand == null)
        {
            Fail("no clear spot in front of the kiosk: " + string.Join(", ", tried));
            yield break;
        }
        if (FlatDistance(c.Center, stand.Value) > 0.3f)
        {
            // Not WarpTo: its ground ray starts 3 m up, which can be above the airport roof.
            warpedForProp = true;
            // The centre, not the feet, over the floor (#246).
            SandboxActions.Warp(c, CentreOver(c, stand.Value + Vector3.up * 0.1f));
            yield return Wait(0.5f);
            yield return WaitFor(() => !c.warping, 3f);
            yield return Wait(1.5f);
        }
        // The turn, the face ray and the step-in all read the eye, so the view must be back on the body: run 22 still
        // showed the chase view 2.6 s after the warp (eye 3 m behind and 1 m over the body), and the step-in it
        // measured carried the body 3 m through the kiosk.
        yield return WaitFor(() => RigDriver.ViewOnBody, 5f);
        if (!RigDriver.ViewOnBody)
        {
            Fail(
                F(
                    $"the view stayed off the body after the warp to the kiosk (detached {RigDriver.ViewDetached}, ragdoll control {c.data.currentRagdollControll:0.00}, falling {c.data.fallSeconds:0.00} s, passed out {c.data.passedOut})"
                )
            );
            yield break;
        }
        rig.RotateYaw(
            Vector3.SignedAngle(
                Flat(rig.Head.forward),
                Flat(centre - rig.Head.position),
                Vector3.up
            )
        );
        yield return Wait(0.6f);
        var gap =
            bounds.ClosestPoint(new Vector3(c.Center.x, bounds.center.y, c.Center.z)) - c.Center;
        gap.y = 0f;
        kioskNote =
            $"stood {gap.magnitude:0.00} m from the kiosk face ({FlatDistance(c.Center, bounds.center):0.00} m from its centre, body {bounds.size.x:0.00} x {bounds.size.z:0.00} m), {heading:0} deg from its forward";
    }

    /// <summary>
    /// The boarding pass opened the way a player opens it: standing at the kiosk (<see cref="ToKiosk"/>), the dominant
    /// hand on the kiosk's near face and the grip held (a grab of an interactible, PhysicalInteraction
    /// GrabInteractible) through the kiosk's own hold (<c>interactTime</c>, AirportCheckInKiosk.cs:7, counted at
    /// Interaction.cs:120-129) until <c>Interact_CastFinished</c> (AirportCheckInKiosk.cs:112) opens the pass. Fails
    /// past arm's reach or when the pass stays shut.
    /// </summary>
    /// <param name="fixedStart">Also steps back out to 0.5 m from the face: the stand-off is the body's, and the eye ends
    /// 0.2 to 0.35 m from it, by how the arms met the kiosk at the landing.</param>
    IEnumerator OpenKioskByHand(
        AirportCheckInKiosk kiosk,
        BoardingPass pass,
        bool fixedStart = false
    )
    {
        // The stand and the face ray are measured from the kiosk's solid colliders, which may still be off just
        // after the airport loads.
        yield return Until(
            () => KioskBounds(kiosk).size.sqrMagnitude > 0.01f,
            3f,
            "the kiosk has no enabled solid collider"
        );
        if (!stepOk)
            yield break;
        yield return ToKiosk(kiosk);
        if (!stepOk)
            yield break;
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        KioskDock.Measure(kiosk.transform, out _, out var top);
        var bounds = KioskBounds(kiosk);
        var eye = rig.Head.position;
        // A hand held out at chest height (or just under the kiosk top) from where the player stands toward the
        // kiosk's solid body, cast from the player's side so it meets the near face, not the inside of the kiosk.
        float y = Mathf.Min(eye.y - 0.35f, top - 0.1f, bounds.max.y - 0.1f);
        // Cast from clearly outside the kiosk's whole bounds, on the player's side, so the line never starts inside any
        // collider. Hand height follows the eye, and at some heights the line met nothing at all (vr68, vr75 at
        // 0.67 m; passing runs at 0.65-0.76 m): re-aim once at the body's middle. Both casts are logged.
        var tried = new System.Collections.Generic.List<string>(2);
        RaycastHit face = default;
        bool found = false;
        var dir = new Vector3(bounds.center.x - eye.x, 0f, bounds.center.z - eye.z);
        float back = bounds.extents.magnitude + 0.3f;
        if (dir.sqrMagnitude > 1e-4f)
        {
            dir.Normalize();
            foreach (float height in new[] { y, bounds.center.y })
            {
                var origin = new Vector3(bounds.center.x, height, bounds.center.z) - dir * back;
                bool hit = Physics.Raycast(
                    origin,
                    dir,
                    out face,
                    back * 2f,
                    HelperFunctions.AllPhysicalExceptCharacter,
                    QueryTriggerInteraction.Ignore
                );
                tried.Add(
                    System.FormattableString.Invariant(
                        $"from {origin.x:0.00},{origin.y:0.00},{origin.z:0.00} along {dir.x:0.00},{dir.z:0.00} for {back * 2f:0.00} m: "
                    )
                        + (
                            hit
                                ? System.FormattableString.Invariant(
                                    $"{face.collider.name} (layer {LayerMask.LayerToName(face.collider.gameObject.layer)}) at {face.distance:0.00} m"
                                )
                                : "nothing"
                        )
                );
                if (hit && face.collider.GetComponentInParent<AirportCheckInKiosk>() == kiosk)
                {
                    found = true;
                    break;
                }
            }
        }
        Plugin.Log.LogInfo("[selftest] vr.71 kiosk face ray: " + string.Join("; ", tried));
        if (!found)
        {
            Fail($"no kiosk face at hand height ({string.Join("; then ", tried)}); {kioskNote}");
            yield break;
        }
        var touch = face.point + face.normal * 0.02f;
        // The stand-off is from the kiosk's bounds, which its top overhangs: at hand height the face can sit 0.96 m
        // out (run 51, vr.116: 1.014 m from the eye). Step in until it is 0.5 m ahead, as a player does. The gap is
        // the eye's but the warp moves the body, and the view lands back on the body after it: run 17 (#114) stepped
        // 0.13 m in and the eye ended 0.29 m from the face. So measure again and step again, in or back out. Each step
        // ends in a turn to the face, which can swing the eye about the body or be refused where the arms or the held
        // item sweep the kiosk, so a step's landing is measured before the next: up to two corrections. With one, a
        // fixed start ended 0.31 and 0.35 m from the face (int4d-097-k, g48-n110c); the trace logs every measure.
        float stepped = 0f;
        var steps = new System.Text.StringBuilder();
        for (int tries = 0; tries < 3; tries++)
        {
            var gap = touch - rig.Head.position;
            gap.y = 0f;
            float step = gap.magnitude - 0.5f;
            steps.Append(F($" {gap.magnitude:0.00}"));
            if (tries == 0 && !fixedStart ? step <= 0.1f : Mathf.Abs(step) <= 0.1f)
                break;
            // Not WarpTo: its ground ray starts 3 m up, which can be above the airport roof (as ToKiosk).
            var to = c.Center + gap.normalized * step;
            // The centre, not the feet, over the floor (#246); with no floor found it stays at the centre's height.
            to = Terrain(to, Vector3.down, 3f, out var floor)
                ? CentreOver(c, floor.point + Vector3.up * 0.1f)
                : to + Vector3.up * 0.1f;
            warpedForProp = true;
            SandboxActions.Warp(c, to);
            yield return Wait(0.5f);
            yield return WaitFor(() => !c.warping, 3f);
            yield return Wait(1f);
            yield return WaitFor(() => RigDriver.ViewOnBody, 3f);
            rig.RotateYaw(Vector3.SignedAngle(Flat(rig.Head.forward), gap.normalized, Vector3.up));
            yield return Wait(0.6f);
            stepped += step;
        }
        float ended = FlatDistance(touch, rig.Head.position);
        Plugin.Log.LogInfo(
            F($"[selftest] kiosk stand: the eye from the face, m:{steps} then {ended:0.00}")
        );
        if (fixedStart && Mathf.Abs(ended - 0.5f) > 0.15f)
        {
            Fail(
                F(
                    $"staging: the eye stands {ended:0.00} m from the kiosk's face, not 0.5 m (before each step:{steps})"
                )
            );
            yield break;
        }
        if (stepped != 0f)
        {
            var now = touch - rig.Head.position;
            now.y = 0f;
            kioskNote += F(
                $", stepped {stepped:0.00} m in to reach the face (eye {now.magnitude:0.00} m from it)"
            );
        }
        bool left = VRInput.LeftHanded;
        // The other hand's passport down at its side first, as the two-client board step does (ParkHolder): held up at
        // rest, the grip at the kiosk joined the passport's second grip instead (vr.623b at 1.10, 1 of 5).
        if (HeldItem() != null && LocalHold.ItemInLeftHand != left)
            yield return ParkHolder();
        yield return MoveTo(left, () => touch, 0.5f);
        if (OverReach(left) is { } far)
        {
            Fail(far);
            yield break;
        }
        float reach = Vector3.Distance(Script(left).Position, VRInput.HeadPosition);
        yield return GripTo(left, 1f, 0.1f);
        float hold = GameTiming.InteractSeconds(kiosk, c);
        yield return Until(
            () => pass.isOpen,
            GameTiming.Budget(hold, 1f),
            $"holding the grip on the kiosk did not open the boarding pass ({PeakXR.Interact.PhysicalInteraction.LastGripNote})"
        );
        yield return GripTo(left, 0f, 0.1f);
        if (stepOk)
            kioskNote +=
                $", opened by a {(left ? "left" : "right")} grip {reach:0.00} m from the eyes held {hold:0.0} s";
    }

    /// <summary>Both hands just past the keyboard's near edge (half its height is about 0.18 m), pointing along it.</summary>
    static void KeyboardHands()
    {
        var origin = VRRig.Instance != null ? VRRig.Instance.Origin : null;
        if (origin == null)
            return;
        var rotation = VRKeyboard.PanelRotation;
        var edge = VRKeyboard.PanelPosition + rotation * new Vector3(0f, -0.22f, -0.03f);
        var aim = Quaternion.Inverse(origin.rotation) * rotation;
        VRInput.Left = KeyboardHand(
            origin.InverseTransformPoint(edge + rotation * Vector3.left * 0.2f),
            aim
        );
        VRInput.Right = KeyboardHand(
            origin.InverseTransformPoint(edge + rotation * Vector3.right * 0.2f),
            aim
        );
    }

    static HandState KeyboardHand(Vector3 position, Quaternion rotation) =>
        new()
        {
            Tracked = true,
            Position = position,
            Rotation = rotation * HandToGrip,
        };

    /// <summary>vr.72: the VR keyboard as a platform text dialog opens it (<see cref="VRKeyboard.TryOpenDialog"/>):
    /// placed within poking reach of the eyes (<see cref="PokeReach"/>), its face toward them and in plain view,
    /// drawn as designed (<see cref="KeyboardFault"/>); then cancelled, which closes the dialog without submitting.</summary>
    IEnumerator KeyboardShot()
    {
        bool closed = false,
            submitted = false;
        if (
            !VRKeyboard.TryOpenDialog(
                "PeakXR self-test",
                32,
                (_, ok) =>
                {
                    closed = true;
                    submitted = ok;
                }
            )
        )
        {
            Fail("keyboard refused to open (ui.world not ready or no rig)");
            yield break;
        }
        // The idle pose holds the hands up in front of the face for the other screenshots, right over the
        // keyboard; a player about to type rests them at its near edge instead.
        var idle = VRInput.TestOverride;
        VRInput.TestOverride = KeyboardHands;
        yield return Until(() => VRKeyboard.HasPose, 2f, "keyboard not placed");
        yield return Wait(0.5f);
        var panel = VRKeyboard.PanelPosition;
        var eye = VRRig.Instance.Head.position;
        float away = Vector3.Distance(eye, panel);
        // +Z goes into the keys (PokeKey): a panel that faces the eyes points it away from them.
        bool faces = Vector3.Dot(VRKeyboard.PanelRotation * Vector3.forward, panel - eye) > 0f;
        bool hidden = Blocked(eye, Vector3.Lerp(panel, eye, 0.05f), null);
        var fault = KeyboardFault();
        yield return ShotAt("vr-72-keyboard", panel);
        VRInput.TestOverride = idle;
        VRKeyboard.CancelDialog();
        yield return Until(() => closed, 1f, "keyboard dialog did not close");
        if (!stepOk)
            yield break;
        stepNote = $"keyboard {away:0.00} m from the eyes, facing them {faces}, hidden {hidden}";
        if (away > PokeReach)
            Fail($"keyboard {away:0.00} m from the eyes, past poking reach ({PokeReach:0.00} m)");
        else if (!faces)
            Fail("the keyboard's keys face away from the eyes");
        else if (hidden)
            Fail("geometry hides the keyboard from the eyes");
        else if (fault != null)
            Fail(fault);
        else if (submitted)
            Fail("cancelling the keyboard submitted the text");
    }

    /// <summary>What is wrong with the look of the open keyboard, or null: Enter and Cancel show their icons, no text
    /// has a halo, the margins around the keys and the heading are even, and no key comes nearer than 12 units to the
    /// drawn edge of the plate.</summary>
    static string KeyboardFault()
    {
        const float clear = 12f,
            uneven = 2f;
        if (!VRKeyboard.IconsReady)
            return "Enter or Cancel shows no icon";
        var plate = VRKeyboard.Plate;
        var halos = Halos(plate);
        if (halos.Count > 0)
            return $"text with a halo on the keyboard's plate: {string.Join(", ", halos)}";

        var content = new Rect();
        var outline = new List<Vector2>();
        plate.GetComponent<CutPlate>().Outline(outline);
        for (int i = 0; i < plate.childCount; i++)
        {
            var child = (RectTransform)plate.GetChild(i);
            var rect = child.rect;
            rect.position += (Vector2)child.localPosition;
            content =
                i == 0
                    ? rect
                    : Rect.MinMaxRect(
                        Mathf.Min(content.xMin, rect.xMin),
                        Mathf.Min(content.yMin, rect.yMin),
                        Mathf.Max(content.xMax, rect.xMax),
                        Mathf.Max(content.yMax, rect.yMax)
                    );
            if (!child.TryGetComponent<LookButton>(out _))
                continue;
            float gap = Clearance(rect, outline);
            if (gap < clear)
                return F(
                    $"key '{child.GetComponentInChildren<TMPro.TMP_Text>().text}' is {gap:0.0} units inside the plate's edge, under {clear:0}"
                );
        }
        float left = content.xMin - plate.rect.xMin,
            right = plate.rect.xMax - content.xMax,
            bottom = content.yMin - plate.rect.yMin,
            top = plate.rect.yMax - content.yMax;
        return Mathf.Max(left, right, bottom, top) - Mathf.Min(left, right, bottom, top) > uneven
            ? F(
                $"uneven margins: left {left:0.0}, right {right:0.0}, bottom {bottom:0.0}, top {top:0.0}"
            )
            : null;
    }

    /// <summary>The smallest distance between <paramref name="rect"/> and an outline around the origin that runs
    /// counter-clockwise (<see cref="CutPlate.Outline"/>); -1 when a corner of the rect is outside it.</summary>
    static float Clearance(Rect rect, List<Vector2> outline)
    {
        Vector2[] corners =
        {
            rect.min,
            new(rect.xMax, rect.yMin),
            rect.max,
            new(rect.xMin, rect.yMax),
        };
        float least = float.PositiveInfinity;
        for (int i = 0; i < outline.Count; i++)
        {
            Vector2 a = outline[i],
                b = outline[(i + 1) % outline.Count];
            least = Mathf.Min(
                least,
                Vector2.Distance(a, Vector2.Max(rect.min, Vector2.Min(rect.max, a)))
            );
            foreach (var corner in corners)
            {
                // In this edge's slice of the plate, but past the edge.
                if (
                    Cross(a, corner) >= 0f
                    && Cross(corner, b) > 0f
                    && Cross(b - a, corner - a) < 0f
                )
                    return -1f;
                float along = Vector2.Dot(corner - a, b - a) / (b - a).sqrMagnitude;
                least = Mathf.Min(least, Vector2.Distance(corner, Vector2.Lerp(a, b, along)));
            }
        }
        return least;

        static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;
    }

    /// <summary>The names of the texts under <paramref name="root"/> that ui.world gave a halo. None for anything drawn
    /// on a plate of ours.</summary>
    static List<string> Halos(Transform root)
    {
        var names = new List<string>();
        foreach (var tracked in WorldCanvases.Tracked)
        foreach (var text in tracked.HaloTexts)
            if (text != null && text.transform.IsChildOf(root))
                names.Add(text.name);
        return names;
    }
}
