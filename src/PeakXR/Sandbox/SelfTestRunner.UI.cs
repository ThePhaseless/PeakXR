using System.Collections;
using System.Collections.Generic;
using BepInEx.Configuration;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.Interact.Climb;
using PeakXR.Rig;
using PeakXR.UI.Affordances;
using PeakXR.UI.Common;
using PeakXR.UI.Controllers;
using PeakXR.UI.HandWidgets;
using PeakXR.UI.Spatial;
using PeakXR.VR;
using PeakXR.XRInput;
using TMPro;
using UnityEngine;
using Zorro.Core;

namespace PeakXR.Sandbox;

/// <summary>ui.spatial steps: HUD parts carried to the world (U1-U4). Spectating is checked by mob.PlayerGhost (SelfTestRunner.Context).</summary>
internal sealed partial class SelfTestRunner
{
    IEnumerator SpatialSteps()
    {
        // Null in flat play (VR-only feature, never installed); WithOn skips a null setting and the steps skip flat.
        var s = SpatialFeature.Settings;
        yield return WithOn(
            "ui.01-target-prompt",
            26f,
            TargetPromptStep(),
            s?.TargetPrompt,
            s?.TargetNames
        );
        yield return WithOn("ui.02-held-hint", 36f, HeldHintStep(), s?.HeldHints);
        yield return WithOn(
            "ui.02b-controller-model",
            140f,
            ControllerModelStep(),
            s?.HeldHints,
            ControllerGhostFeature.Enabled
        );
        yield return WithOn("ui.02c-item-actions", 40f, ItemActionsStep(), s?.HeldHints);
        yield return WithOn("ui.02d-eat-bar", 40f, EatBarStep(), s?.HeldHints);
        yield return WithOn("ui.03-world-banner", 25f, BannerStep(), s?.WorldBanners);
        yield return WithOn("ui.04-rope-gauge", 34f, RopeGaugeStep(), s?.HeldItemGauges);
        yield return Restoring("ui.05-wrist-hud", 30f, WristHudStep());
        yield return Restoring("ui.05b-refusal-pulse-off", 12f, RefusalPulseOffStep());
        yield return Restoring("ui.06-top-stamina", 24f, TopStaminaStep());
        // Restoring: both move StaminaView, and without it the meter stays at the top of the view into the set.* steps.
        yield return Restoring("ui.07-uses-ring", 60f, UsesRingStep());
        // Pictures only, when chosen by name: eight poses of about 18 s each.
        yield return Restoring("ui.07b-uses-shots", 200f, UsesShotsStep("ui.07b-uses-shots"));
        // Pictures only, when chosen by name: five close-ups. Restoring: a timeout empties the hotbar it fills.
        yield return Restoring("ui.07c-cell-shots", 60f, CellShotsStep("ui.07c-cell-shots"));
    }

    /// <summary>
    /// ui.06: <c>UI.HUD.StaminaView</c> TopOfView moves the game's stamina bar to a small meter high in the view, drawn
    /// on top, its plate as long as the bar's frame (not the frame's 1214 px stencil mask); Both keeps the bar on the
    /// wrist and draws a copy at the top that tracks it.
    /// </summary>
    IEnumerator TopStaminaStep()
    {
        var cfg = UI.World.UIWorldFeature.Settings;
        var head = VRRig.Instance.Head;
        var was = cfg.StaminaView.Value;
        bodyRestore += () => cfg.StaminaView.Value = was;
        cfg.StaminaView.Value = UI.World.StaminaView.TopOfView;
        yield return Wait(1f);
        yield return CleanWrist(Character.localCharacter);
        if (!stepOk)
            yield break;
        var root = UI.World.HudSplit.TopRoot;
        var plate = UI.World.HudSplit.TopPlate;
        var frame = GUIManager.instance.bar.staminaBarOutline;
        var toTop = frame.TransformPoint(frame.rect.center) - head.position;
        float off = Vector3.Angle(head.forward, toTop);
        float above = Vector3.SignedAngle(head.forward, toTop, head.right) * -1f;
        float degrees =
            2f
            * Mathf.Atan2(UI.World.HudSplit.TopWidthMeters * 0.5f, toTop.magnitude)
            * Mathf.Rad2Deg;
        bool onTop = UI.Common.OnTop.AllOnTop(root);
        bool barThere = root != null && frame.IsChildOf(root);
        bool barMeasured = WristBarFrame(
            root,
            out float frameLo,
            out float frameHi,
            out var barNote
        );
        bool plateShown = MeasureWristPlate(root, out var plateMin, out var plateMax, plate);
        bool plateOnBar =
            !barMeasured
            || (
                plateShown
                && MenuBackplate.FitsSpan(
                    plateMin.x,
                    plateMax.x,
                    frameLo,
                    frameHi,
                    UI.World.HudSplit.WristPlatePad,
                    MenuBackplate.FoldPixels + 1f
                )
            );
        yield return DrawnOrRecordOnly(root, "ui-06-top-stamina-eye");
        yield return ShotAt("ui-06-top-stamina", head.position + toTop);

        cfg.StaminaView.Value = UI.World.StaminaView.Both;
        yield return Wait(1f);
        var bothRoot = UI.World.HudSplit.TopRoot;
        bool copyDrawn = MeasureWristDrawn(bothRoot, out _, out _, UI.World.HudSplit.TopPlate);
        bool wristKept =
            cfg.Hud.Value != UI.World.HudMode.Wrist
            || (
                UI.World.HudSplit.WristValid
                && GUIManager.instance.bar.transform.IsChildOf(UI.World.HudSplit.WristRoot)
            );
        stepNote = F(
            $"top meter {off:0} deg off the view centre, {above:0} deg above it, {degrees:0.0} deg wide, on top {onTop}; plate {plateMax.x - plateMin.x:0} px on bar frame {frameHi - frameLo:0} px{barNote}, fits {plateOnBar}; Both: copy drawn {copyDrawn}, bar kept on the wrist {wristKept}"
        );
        if (root == null)
            Fail("top stamina meter not posed");
        else if (above < 10f || off > 40f)
            Fail("top stamina meter is not high in the view");
        else if (degrees > 16f)
            Fail("top stamina meter is not small");
        else if (!onTop)
            Fail("top stamina meter is depth tested");
        else if (!barThere)
            Fail("stamina bar frame not in the top meter");
        else if (!plateOnBar)
            Fail("top meter plate is not as long as the stamina bar's frame");
        else if (bothRoot == null || !copyDrawn)
            Fail("Both: no stamina copy drawn at the top");
        else if (!wristKept)
            Fail("Both: the stamina bar left the wrist");
    }

    /// <summary>A hand step with <paramref name="on"/> turned on, as a player who uses the feature has it: a step that
    /// passes with its feature off proves nothing. Each value goes back after the step, after a timeout too
    /// (<see cref="Restoring"/>).</summary>
    IEnumerator WithOn(string id, float timeout, IEnumerator body, params ConfigEntry<bool>[] on)
    {
        foreach (var setting in on)
        {
            if (setting == null || setting.Value)
                continue;
            setting.Value = true;
            bodyRestore += () => setting.Value = false;
        }
        yield return Restoring(id, timeout, body);
    }

    /// <summary>
    /// <paramref name="text"/> is drawn (shown, opaque, not empty) and a player looking along
    /// <paramref name="gaze"/> can read it (<see cref="Legibility"/>): near enough to see, not so near the eyes
    /// cross, in view, facing the eye, tall enough. A miss adds to <paramref name="fails"/>. Returns the measurement.
    /// </summary>
    static string Readable(string what, TMP_Text text, Vector3 gaze, List<string> fails)
    {
        if (
            text == null
            || !text.isActiveAndEnabled
            || string.IsNullOrWhiteSpace(text.GetParsedText())
        )
        {
            fails.Add(what + " not drawn");
            return what + " not drawn";
        }
        var t = text.transform;
        var bounds = text.textBounds;
        return Readable(
            what,
            t.TransformPoint(bounds.center),
            t.forward,
            t.TransformVector(0f, bounds.size.y, 0f).magnitude,
            Alpha(text),
            gaze,
            fails
        );
    }

    static string Readable(
        string what,
        Vector3 centre,
        Vector3 facing,
        float height,
        float alpha,
        Vector3 gaze,
        List<string> fails
    )
    {
        var eye = VRRig.Instance.Head.position;
        var why = Legibility.Check(
            eye.ToNumerics(),
            gaze.ToNumerics(),
            centre.ToNumerics(),
            facing.ToNumerics(),
            height,
            out var degrees,
            out var distance,
            out var off,
            out var tilt
        );
        if (why == null && alpha < 0.5f)
            why = F($"faded (alpha {alpha:0.00})");
        if (why != null)
            fails.Add(what + " " + why);
        return F(
            $"{what} {degrees:0.00} deg tall at {distance:0.00} m, {off:0} deg off the gaze, tilt {tilt:0}, alpha {alpha:0.00}"
        );
    }

    /// <summary>What reaches the screen: the colour's alpha, the renderer's own (ui.spatial hides names and verbs
    /// with it) and its canvas groups'.</summary>
    static float Alpha(UnityEngine.UI.Graphic g) =>
        g.color.a * g.canvasRenderer.GetAlpha() * g.canvasRenderer.GetInheritedAlpha();

    /// <summary>
    /// ui.05: the wrist HUD (stamina bar and afflictions, moved by ui.world's HudSplit) on a wrist raised like a watch
    /// (fingers up, the back of the hand to the eye) lies on the back of the wrist facing the eye with its bar across
    /// the wrist, turns to face the eye at a readable size, draws over the arm (OnTop), and a fresh affliction (Cold)
    /// shows in it. Cold goes on through <c>AddStatus</c>, as the game adds it, which also holds off the body's own
    /// warmth (CharacterHeatEmission.cs:23 waits 3 s after added cold; <c>SetStatus</c> does not reset that clock).
    /// </summary>
    IEnumerator WristHudStep()
    {
        var cfg = UI.World.UIWorldFeature.Settings;
        if (cfg == null || cfg.Hud.Value != UI.World.HudMode.Wrist)
        {
            // Body mode lays the whole HUD out differently; switching it mid-run is not a test-only toggle.
            stepSkip = "UI.HUD.HudMode is not Wrist";
            yield break;
        }
        // The bar is on the wrist only in StaminaView Wrist (or Both); a player's TopOfView left it empty (run 10).
        var view = cfg.StaminaView.Value;
        cfg.StaminaView.Value = UI.World.StaminaView.Wrist;
        OnRestore(() => cfg.StaminaView.Value = view);
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var head = rig.Head;
        bool left = cfg.WristLeft;
        // God mode locks statuses (Character.statusesLocked, which AddStatus obeys, CharacterAfflictions.cs:718) and
        // its tick clears Cold, so VR run 27 read Cold 0.00 and the segment stayed hidden (BarAffliction.cs:43-55).
        // The sandbox's status actions lift it; Run puts god mode back after the step.
        SandboxActions.ClearStatus(CharacterAfflictions.STATUSTYPE.Cold);
        if (!SandboxActions.AddStatus(CharacterAfflictions.STATUSTYPE.Cold, 0.25f))
        {
            Fail("game refused Cold: " + BodyState(Character.localCharacter));
            yield break;
        }
        // Stamina past the bar, as infinite stamina (god mode, a sugar rush) leaves it: the setter then refuses the
        // clamp (CharacterData.cs:449) and the fill's rect runs past the frame (A/StaminaBar.cs:112), hidden by the
        // bar's mask. The plate drew three bar lengths long around it (user screenshot, build 7f8e6ec); AddStatus
        // lifted god mode, so the step never saw it.
        c.infiniteStam = true;
        c.data.currentStamina = 2.5f;
        bodyRestore += () =>
        {
            c.infiniteStam = false;
            c.ClampStamina();
        };
        yield return MoveTo(
            left,
            // The display sits 12 cm down the forearm from the grip: the hand a little above eye level puts it in
            // the gaze (WristHud.LookDegrees), as a player looks at a watch.
            () => head.position + Flat(head.forward) * 0.35f + Vector3.up * 0.05f,
            0.5f
        );
        // Raised like a watch: fingers up, the back of the hand (grip -x left, +x right) toward the eye.
        var away = Flat(Script(left).Position - VRInput.HeadPosition);
        Script(left).Rotation = HandLook(
            Vector3.up,
            Vector3.Cross(away * (left ? -1f : 1f), Vector3.up)
        );
        yield return Wait(1f);
        // Extra stamina as an earlier step leaves it (vr.147's morale boost in a full run), so the clean-up below runs
        // every time: measured right after it, the plate was 114-120 px tall round a 77 px bar (#390).
        c.AddExtraStamina(0.1f);
        yield return WaitFor(ExtraBarShown, 2f);
        yield return Wait(0.3f);
        yield return CleanWrist(c);
        if (!stepOk)
        {
            SandboxActions.ClearStatus(CharacterAfflictions.STATUSTYPE.Cold);
            yield break;
        }
        // #390: judged once the plate has settled after the pulse, not on a frame inside its re-fit.
        yield return WristPlateSettled();
        var wrist = UI.World.HudSplit.WristPosition;
        var toWrist = wrist - head.position;
        float facing = Vector3.Angle(UI.World.HudSplit.WristRotation * Vector3.forward, toWrist);
        var rest = UI.World.HudSplit.WristRest;
        float restFacing = Vector3.Angle(rest * Vector3.forward, toWrist);
        var hand = rig.Hand(left);
        float across = hand != null ? Vector3.Angle(rest * Vector3.right, hand.Fingers()) : 0f;
        float width = UI.World.HudSplit.WristWidthMeters;
        // The bar as drawn: its frame's own world corners, read against UI.WristWidth and the wrist anchor. VR build
        // 7c3814a scaled the groups' rects (with the frame's 1214 px stencil mask) to the setting, so the 614 px frame
        // was half as wide and its centre a few cm off the anchor while WristWidthMeters still read the setting.
        bool frameMeasured = WristFrameWorld(
            UI.World.HudSplit.WristRoot,
            out float frameMeters,
            out var frameCentre
        );
        float eye = toWrist.magnitude;
        float wanted = WristHud.Width(
            WristHud.ScaledWidth(cfg.WristWidth.Value, cfg.TextScale.Value),
            eye,
            UI.World.HudSplit.WristPulse
        );
        float wantedDegrees = 2f * Mathf.Atan2(wanted * 0.5f, eye) * Mathf.Rad2Deg;
        float degrees =
            2f * Mathf.Atan2((frameMeasured ? frameMeters : width) * 0.5f, eye) * Mathf.Rad2Deg;
        float centreOff = frameMeasured
            ? Vector3.Distance(frameCentre, wrist)
            : float.PositiveInfinity;
        // Read from where the player looks: the step raises the wrist into the level gaze (WristHud.LookDegrees).
        float off = Vector3.Angle(head.forward, toWrist);
        var root = UI.World.HudSplit.WristRoot;
        int afflictions = 0;
        if (root != null)
            foreach (var a in root.GetComponentsInChildren<BarAffliction>(false))
                if (a.afflictionType == CharacterAfflictions.STATUSTYPE.Cold)
                    afflictions++;
        bool onTop = UI.Common.OnTop.AllOnTop(root);
        float cold = c.refs.afflictions.GetCurrentStatus(CharacterAfflictions.STATUSTYPE.Cold);
        string where = afflictions > 0 ? "" : ColdSlotWhere(root);
        // The plate hugs what is drawn (bar, shown segments), not the room the bar's groups reserve. Measured here
        // from the drawn graphics' and the plate's own corners, not from what the fit stored.
        bool drawn = MeasureWristDrawn(root, out var drawnMin, out var drawnMax);
        bool plateShown = MeasureWristPlate(root, out var plateMin, out var plateMax);
        var plateSize = plateMax - plateMin;
        // The fit may lag the content by up to one signature step (MenuBackplate.FoldPixels).
        float plateTolerance = MenuBackplate.FoldPixels + 1f;
        bool plateFits =
            drawn
            && plateShown
            && MenuBackplate.FitsContent(
                ((plateMin + plateMax) * 0.5f).N(),
                plateSize.N(),
                drawnMin.N(),
                drawnMax.N(),
                UI.World.HudSplit.WristPlatePad,
                plateTolerance
            );
        var plateMid = (plateMin + plateMax) * 0.5f;
        var drawnMid = (drawnMin + drawnMax) * 0.5f;
        string axes = F(
            $"plate centre ({plateMid.x:0.0}, {plateMid.y:0.0}) px against drawn ({drawnMid.x:0.0}, {drawnMid.y:0.0}), x fits {MenuBackplate.FitsSpan(plateMin.x, plateMax.x, drawnMin.x, drawnMax.x, UI.World.HudSplit.WristPlatePad, plateTolerance)}, y fits {MenuBackplate.FitsSpan(plateMin.y, plateMax.y, drawnMin.y, drawnMax.y, UI.World.HudSplit.WristPlatePad, plateTolerance)}, {wristSettle}"
        );
        var groups = UI.World.HudSplit.WristGroupsSize;
        string widest = WidestWristPart(root);
        bool unshrunk =
            plateShown
            && MenuBackplate.Unshrunk(
                plateSize.N(),
                groups.N(),
                UI.World.HudSplit.WristPlatePad,
                plateTolerance
            );
        // Independent of any "is it drawn" rule: along its length the plate hugs the bar's own frame (VR build
        // 7c3814a drew it twice as long, round the bar's hidden OutlineMask, and both rules agreed).
        bool barOnly = WristBarFrame(
            root,
            out float frameLo,
            out float frameHi,
            out string barNote
        );
        bool plateOnBar =
            !barOnly
            || (
                plateShown
                && MenuBackplate.FitsSpan(
                    plateMin.x,
                    plateMax.x,
                    frameLo,
                    frameHi,
                    UI.World.HudSplit.WristPlatePad,
                    plateTolerance
                )
            );
        yield return DrawnOrRecordOnly(root, "ui-05-wrist-hud-eye");
        yield return GraphicsInEyes(root);
        yield return ShotAt("ui-05-wrist-hud", wrist);
        // #178 picture check: the mute icon in its wrist box. Offline the game turns it off every LateUpdate
        // (SelfTestMuteIconPatch holds it on); a missing icon is a note, not this step's verdict.
        var mute = GUIManager.instance.muteIcon;
        string muteNote = "; no mute icon";
        if (mute != null)
        {
            SelfTestMuteIconPatch.Hold = true;
            OnRestore(() => SelfTestMuteIconPatch.Hold = false);
            yield return Frames(2);
            if (!mute.activeInHierarchy)
                muteNote = "; mute icon not held on for the shot (parent inactive?)";
            else
            {
                var centre = mute.transform is RectTransform box
                    ? box.TransformPoint(box.rect.center)
                    : mute.transform.position;
                yield return ShotAt("ui-05-mute-box", centre);
                muteNote = "; mute box shot";
            }
            SelfTestMuteIconPatch.Hold = false;
            muteNote += F(
                $", under the wrist HUD {root != null && mute.transform.IsChildOf(root)}"
            );
        }
        SandboxActions.ClearStatus(CharacterAfflictions.STATUSTYPE.Cold);
        stepNote = F(
            $"wrist HUD {width * 100f:0.0} cm ({degrees:0} deg) at {toWrist.magnitude:0.00} m, {off:0} deg off the view, {facing:0} deg off facing the eye (turn {UI.World.HudSplit.WristFacing:0.00}), watch face {restFacing:0} deg off the eye, bar {across:0} deg to the forearm, on top {onTop}, stamina {c.data.currentStamina:0.00}, Cold {cold:0.00}, Cold slots {afflictions}{where}; plate {plateSize.x:0}x{plateSize.y:0} px around drawn {drawnMax.x - drawnMin.x:0}x{drawnMax.y - drawnMin.y:0} (groups reserve {groups.x:0}x{groups.y:0}, widest part {widest}), fits {plateFits} ({axes}); bar frame {frameHi - frameLo:0} px{barNote}, plate on it {plateOnBar}; frame {frameMeters * 100f:0.0} cm ({degrees:0.0} deg, UI.WristWidth wants {wanted * 100f:0.0} cm, {wantedDegrees:0.0} deg), centre {centreOff * 1000f:0} mm off the wrist anchor{muteNote}"
        );
        if (!UI.World.HudSplit.WristValid)
            Fail("wrist HUD not posed");
        else if (off > Legibility.MaxOffViewDegrees || toWrist.magnitude < Legibility.NearestMeters)
            Fail("wrist HUD out of view or too near the eye");
        else if (facing > 25f)
            Fail("wrist HUD does not face the eye");
        else if (restFacing > 50f)
            Fail("watch face is not on the side of the wrist that faces the eye");
        else if (Mathf.Abs(across - 90f) > 15f)
            Fail("wrist bar does not run across the wrist");
        else if (!frameMeasured)
            Fail("stamina bar frame not on the wrist");
        else if (Mathf.Abs(degrees - wantedDegrees) > WristSizeTolerance * wantedDegrees)
            Fail("wrist bar is not drawn at UI.WristWidth");
        else if (centreOff > WristSizeTolerance * wanted)
            Fail("wrist bar is not centred on the wrist anchor");
        else if (degrees < 12f)
            Fail("wrist HUD too small to read");
        else if (!onTop)
            Fail("wrist HUD is depth tested: the arm can cover it");
        else if (root.GetComponent<Canvas>().sortingOrder != DrawOrder.HandUi)
            Fail("wrist HUD is not sorted as hand UI with no page in front of it");
        else if (afflictions == 0)
            Fail("Cold affliction not shown on the wrist");
        else if (!drawn)
            Fail("wrist HUD draws nothing");
        else if (!plateShown)
            Fail("wrist plate not shown");
        else if (unshrunk)
            Fail("wrist plate fills the groups' reserved room, not the drawn bar");
        else if (!plateOnBar)
            Fail("wrist plate is not as long as the stamina bar's frame");
        else if (!plateFits)
            Fail("wrist plate is not fitted to the drawn bar");
    }

    /// <summary>ui.05's slack on the bar's width and centre, as a fraction of the wanted width: the pose and the alert
    /// pulse it reads may be a frame apart (a 0.6 s sine pulse of +20 % moves the width at most about 1.2 % a frame at
    /// 90 Hz, SpatialUI.cs:314-315), while the bug it guards against was 50 % (a 614 px frame scaled as 1214 px).</summary>
    const float WristSizeTolerance = 0.03f;

    /// <summary>World width (bottom edge) and centre of the stamina bar's frame on the wrist; false when it is not
    /// there.</summary>
    static bool WristFrameWorld(RectTransform root, out float meters, out Vector3 centre)
    {
        meters = 0f;
        centre = default;
        var gui = GUIManager.instance;
        var frame = gui != null && gui.bar != null ? gui.bar.staminaBarOutline : null;
        if (
            root == null
            || frame == null
            || !frame.gameObject.activeInHierarchy
            || !frame.IsChildOf(root)
        )
            return false;
        var corners = new Vector3[4];
        frame.GetWorldCorners(corners);
        meters = Vector3.Distance(corners[0], corners[3]);
        centre = (corners[0] + corners[2]) * 0.5f;
        return true;
    }

    /// <summary>The first HUD part besides the stamina bar that may set the plate's length: the extra-stamina bar
    /// (shown while <c>extraStamina &gt; 0</c> or petrified, A/StaminaBar.cs:139-140, wherever it sits), or a hotbar
    /// slot, the backpack or the dying bar under <paramref name="root"/>; null when none shows.</summary>
    static string WristOthersShown(RectTransform root)
    {
        if (ExtraBarShown())
            return "extra bar";
        var gui = GUIManager.instance;
        if (gui == null || root == null)
            return null;
        static bool Shown(Component c, Transform root) =>
            c != null && c.gameObject.activeInHierarchy && c.transform.IsChildOf(root);
        if (gui.items != null && gui.items.Length > 0 && Shown(gui.items[0], root))
            return "hotbar slot";
        if (Shown(gui.backpack, root))
            return "backpack";
        if (gui.dyingBarObject != null && Shown(gui.dyingBarObject.transform, root))
            return "dying bar";
        return null;
    }

    static bool ExtraBarShown()
    {
        var bar = GUIManager.instance != null ? GUIManager.instance.bar : null;
        return bar != null && bar.extraBar != null && bar.extraBar.gameObject.activeInHierarchy;
    }

    /// <summary>How <see cref="WristPlateSettled"/> ended, for ui.05's note.</summary>
    string wristSettle = "";

    /// <summary>
    /// #390: waits out the wrist pulse (<c>HudSplit.WristPulse</c> back to 0, 3 s at most) and then up to 0.5 s for the
    /// plate and the drawn bounds to hold, to the pixel, for 2 frames with the plate fitting them
    /// (<c>MenuBackplate.FitsContent</c>), so ui.05 judges a settled plate. A plate that never fits in that time is
    /// still judged on the last frame and fails.
    /// </summary>
    IEnumerator WristPlateSettled()
    {
        yield return WaitFor(() => UI.World.HudSplit.WristPulse <= 0f, 3f);
        float pulse = UI.World.HudSplit.WristPulse;
        var root = UI.World.HudSplit.WristRoot;
        float start = Now;
        int held = 0;
        Vector4 lastPlate = default,
            lastDrawn = default;
        bool fits = false;
        while (Now - start < 0.5f)
        {
            yield return null;
            bool drawnOk = MeasureWristDrawn(root, out var dMin, out var dMax);
            bool measured = MeasureWristPlate(root, out var pMin, out var pMax) && drawnOk;
            var plate = new Vector4(pMin.x, pMin.y, pMax.x, pMax.y);
            var drawn = new Vector4(dMin.x, dMin.y, dMax.x, dMax.y);
            held =
                measured
                && (plate - lastPlate).sqrMagnitude < 0.25f
                && (drawn - lastDrawn).sqrMagnitude < 0.25f
                    ? held + 1
                    : 0;
            lastPlate = plate;
            lastDrawn = drawn;
            fits =
                measured
                && MenuBackplate.FitsContent(
                    ((pMin + pMax) * 0.5f).N(),
                    (pMax - pMin).N(),
                    dMin.N(),
                    dMax.N(),
                    UI.World.HudSplit.WristPlatePad,
                    MenuBackplate.FoldPixels + 1f
                );
            if (held >= 2 && fits)
                break;
        }
        wristSettle = F(
            $"plate {(held >= 2 && fits ? "settled and fitting" : "not settled and fitting")} {Now - start:0.00} s after the pulse ({held} frames held, pulse {pulse:0.00})"
        );
    }

    /// <summary>ui.05 and ui.06 judge a clean wrist: a leftover extra bar (#241: extra stamina from an earlier step)
    /// would set the plate's length and skip the bar check. Drops extra stamina (decomp Character.cs:1661) and waits
    /// for the bar to go, then for the bar group's layout and the plate: the extra bar turns itself off at the end of its
    /// collapse (A/StaminaBar.cs:172-177, 195-199), the group's layout lowers the stamina bar 8 px that frame's end, and the
    /// plate is fitted the frame after; read in the frame it turned off, the plate was still 114-120 px tall round a 77 px
    /// bar (#390). Fails setup when the bar stays. The hotbar, backpack and dying bar are left alone: with the body
    /// hotbar off they live on the wrist (HudLayout.cs:301-309), and <see cref="WristBarFrame"/> notes them. No
    /// restore: like the stamina clamp, a clean wrist is the step's clean state.</summary>
    IEnumerator CleanWrist(Character c)
    {
        if (c.data.extraStamina > 0f)
            c.SetExtraStamina(0f);
        yield return WaitFor(() => !ExtraBarShown(), 3f);
        if (ExtraBarShown())
            Fail(
                F(
                    $"setup: extra bar still shown after 3 s (extraStamina {c.data.extraStamina:0.00}, petrifyAmount {c.data.petrifyAmount})"
                )
            );
        yield return Frames(2);
    }

    /// <summary>Box-space x span of the stamina bar's own art: its frame (the game sizes it to the bar,
    /// A/StaminaBar.cs:135) and the shield and campfire icons beside it when shown (A/StaminaBar.cs:180-181). False,
    /// with a note, when something else on the wrist (<see cref="WristOthersShown"/>) may set the plate's length.</summary>
    static bool WristBarFrame(RectTransform root, out float lo, out float hi, out string note)
    {
        lo = hi = 0f;
        note = "";
        var gui = GUIManager.instance;
        var bar = gui != null ? gui.bar : null;
        if (root == null || bar == null || !bar.staminaBarOutline.IsChildOf(root))
        {
            note = " (bar not on the wrist)";
            return false;
        }
        var other = WristOthersShown(root);
        if (other != null)
        {
            note = $" ({other} shown, not checked)";
            return false;
        }
        lo = float.MaxValue;
        hi = float.MinValue;
        var corners = new Vector3[4];
        foreach (
            var part in new[]
            {
                bar.staminaBarOutline,
                (RectTransform)bar.shield.transform,
                (RectTransform)bar.campfire.transform,
            }
        )
        {
            if (!part.gameObject.activeInHierarchy)
                continue;
            part.GetWorldCorners(corners);
            float a = root.InverseTransformPoint(corners[0]).x;
            float b = root.InverseTransformPoint(corners[2]).x;
            lo = Mathf.Min(lo, Mathf.Min(a, b));
            hi = Mathf.Max(hi, Mathf.Max(a, b));
        }
        return true;
    }

    /// <summary>Box-space bounds of every graphic under the wrist box that reaches the screen (active, enabled, visible
    /// alpha after canvas groups, not a stencil-only mask, cut to the masks above it, not empty), the plate aside. The
    /// ui.05 oracle, apart from HudSplit's own fit.</summary>
    static bool MeasureWristDrawn(
        RectTransform root,
        out Vector2 min,
        out Vector2 max,
        UnityEngine.UI.Graphic plate = null
    )
    {
        min = new Vector2(float.MaxValue, float.MaxValue);
        max = new Vector2(float.MinValue, float.MinValue);
        if (root == null)
            return false;
        if (plate == null)
            plate = UI.World.HudSplit.WristPlate;
        bool any = false;
        foreach (var g in root.GetComponentsInChildren<UnityEngine.UI.Graphic>(false))
        {
            if (
                g == plate
                || !g.enabled
                || g.color.a < 0.01f
                || g.canvasRenderer.GetAlpha() * g.canvasRenderer.GetInheritedAlpha() <= 0.01f
                || UI.World.PointerHitRule.MaskOnly(g)
                || !UI.World.HudPlate.Visible(root, g, out var a, out var b)
            )
                continue;
            if (b.X - a.X < 0.5f || b.Y - a.Y < 0.5f)
                continue;
            min = Vector2.Min(min, new Vector2(a.X, a.Y));
            max = Vector2.Max(max, new Vector2(b.X, b.Y));
            any = true;
        }
        return any;
    }

    /// <summary>Box-space bounds of the wrist plate as drawn; false when it is missing or hidden.</summary>
    static bool MeasureWristPlate(
        RectTransform root,
        out Vector2 min,
        out Vector2 max,
        UnityEngine.UI.Graphic plate = null
    )
    {
        min = max = default;
        if (plate == null)
            plate = UI.World.HudSplit.WristPlate;
        if (
            root == null
            || plate == null
            || plate.transform.parent != root
            || !plate.isActiveAndEnabled
        )
            return false;
        var corners = new Vector3[4];
        plate.rectTransform.GetWorldCorners(corners);
        Vector2 a = root.InverseTransformPoint(corners[0]);
        Vector2 b = root.InverseTransformPoint(corners[2]);
        min = Vector2.Min(a, b);
        max = Vector2.Max(a, b);
        return true;
    }

    /// <summary>The active part under the wrist box whose rect is widest, as its path from the box and its size in box
    /// pixels: what makes the groups reserve more room than the bar (#390).</summary>
    static string WidestWristPart(RectTransform root)
    {
        if (root == null)
            return "none";
        RectTransform best = null;
        var size = Vector2.zero;
        var corners = new Vector3[4];
        foreach (var part in root.GetComponentsInChildren<RectTransform>(false))
        {
            if (part == root)
                continue;
            part.GetWorldCorners(corners);
            Vector2 a = root.InverseTransformPoint(corners[0]);
            Vector2 b = root.InverseTransformPoint(corners[2]);
            var s = new Vector2(Mathf.Abs(b.x - a.x), Mathf.Abs(b.y - a.y));
            if (s.x <= size.x)
                continue;
            best = part;
            size = s;
        }
        if (best == null)
            return "none";
        var path = best.name;
        for (var p = best.parent; p != null && p != root; p = p.parent)
            path = p.name + "/" + path;
        return F($"{path} {size.x:0}x{size.y:0}");
    }

    /// <summary>Where the stamina bar's Cold segment is when the wrist does not show it, for the step note.</summary>
    static string ColdSlotWhere(Transform wristRoot)
    {
        var bar = GUIManager.instance != null ? GUIManager.instance.bar : null;
        if (bar == null || bar.afflictions == null)
            return "; no stamina bar";
        foreach (var a in bar.afflictions)
        {
            if (a == null || a.afflictionType != CharacterAfflictions.STATUSTYPE.Cold)
                continue;
            var path = a.name;
            for (
                var t = a.transform.parent;
                t != null && t.GetComponent<Canvas>() == null;
                t = t.parent
            )
                path = t.name + "/" + path;
            bool under = wristRoot != null && a.transform.IsChildOf(wristRoot);
            return $"; Cold segment {path}, on wrist {under}, active {a.gameObject.activeInHierarchy} (self {a.gameObject.activeSelf})";
        }
        return "; no Cold segment in the bar";
    }

    /// <summary>The plate at the target (<see cref="TargetPrompt"/>) while it is drawn.</summary>
    static bool TargetPlate(out HintView view) => HintPlates.TryView(HintSlot.Target, out view);

    /// <summary>What it reads for a plain pickup, the action in the game's word for it (Item.cs:680).</summary>
    static string PickupPlate(Item item) =>
        $"{item.GetItemName()}\n[Grip] {LocalizedText.GetText("PICKUP")}";

    /// <summary>The target's plate proved in the eye's pixels (<see cref="DrawnOrRecordOnly"/>).</summary>
    IEnumerator TargetPlateDrawn(string tag) => PlateDrawn(HintSlot.Target, tag);

    /// <summary>A plate proved in the eye's pixels (<see cref="DrawnOrRecordOnly"/>).</summary>
    IEnumerator PlateDrawn(HintSlot slot, string tag)
    {
        var root = GameObject.Find("PeakXR_Hint" + slot);
        yield return DrawnOrRecordOnly(root != null ? root.transform as RectTransform : null, tag);
    }

    /// <summary>ui.01: an Apple in front of the eyes, inside the game's 2 m reach (Interaction.cs:7), becomes
    /// <c>Interaction.currentHovered</c> (Interaction.cs:15); a plate just above it as you see it reads its name
    /// (GUIManager.cs:1082) and how to pick it up (run with <c>UI.TargetNames</c> on), with vr.220's look.</summary>
    IEnumerator TargetPromptStep()
    {
        var head = VRRig.Instance.Head;
        var spot = head.position + Flat(head.forward) * 0.8f + Vector3.down * 0.2f;
        // Deterministic hover: the rest hands do not point, so the game's ray comes from the head (Interaction.cs:196);
        // hold the Apple still on that ray, 0.8 m out, instead of letting it fall off it.
        var world = SpawnTestItem(AppleFragment, spot);
        if (world == null)
            yield break;
        float until = Now + 5f;
        while (Now < until && !ReferenceEquals(Interaction.instance.currentHovered, world))
        {
            HoldOnHeadRay(world, head);
            yield return null;
        }
        if (!ReferenceEquals(Interaction.instance.currentHovered, world))
        {
            Fail(
                $"the Apple never became the hovered target (aim hand {PhysicalInteraction.AimHand})"
            );
            yield break;
        }
        for (float t = Now + 0.8f; Now < t; )
        {
            HoldOnHeadRay(world, head);
            yield return null;
        }
        if (!TargetPlate(out var view) || view.Alpha < 0.99f)
        {
            Fail(F($"no plate at the hovered Apple (alpha {view.Alpha:0.00})"));
            yield break;
        }
        var fails = new List<string>();
        var apple = world.Center();
        string want = PickupPlate(world);
        if (view.Text != want)
            fails.Add($"the plate does not read '{want.Replace('\n', '/')}'");
        if (view.HowDegrees <= 0f)
            fails.Add("the plate has no how row");
        string look = PlateBad(view, "plate", out string seen);
        if (look != null)
            fails.Add(look);
        float toItem = Vector3.Distance(view.Centre, apple);
        float eyeToPlate = Vector3.Distance(head.position, view.Centre);
        float eyeToItem = Vector3.Distance(head.position, apple);
        if (toItem > 0.6f || eyeToPlate > eyeToItem + 0.05f)
            fails.Add(
                F(
                    $"plate {toItem:0.00} m from the Apple, {eyeToPlate:0.00} m vs {eyeToItem:0.00} m from the eye"
                )
            );
        // Its lower edge over the Apple's silhouette as you see it (SpatialMath.TargetLabel), not across it.
        float above =
            Vector3.Angle(view.Centre - head.position, apple - head.position)
            - view.Degrees.y / 2f
            - Mathf.Asin(Mathf.Clamp01(HintPlates.Radius(world) / eyeToItem)) * Mathf.Rad2Deg;
        if (above < 0f || view.Centre.y <= apple.y)
            fails.Add(F($"plate {above:0.0} deg clear of the Apple's silhouette: it crosses it"));
        yield return TargetPlateDrawn("ui-01-target-prompt-eye");
        yield return Shot("ui-01-target-prompt");
        Conclude(fails, new List<string> { seen, F($"{above:0.0} deg clear above the Apple") });
    }

    static void HoldOnHeadRay(Item item, Transform head) =>
        HoldAt(item, head.position + head.forward * 0.8f);

    static void HoldAt(Item item, Vector3 at)
    {
        if (item == null)
            return;
        item.transform.position += at - item.Center();
        // The game's cast this LateUpdate reads the body, which takes a moved transform only at the next physics step,
        // and a pack never sleeps (Backpack.AddPhysics, Backpack.cs:26-30): put the body there too, as Item.Move does
        // (Item.cs:706-714), without the fall it gathered since the last move.
        if (item.rig != null && !item.rig.isKinematic)
        {
            item.rig.position = item.transform.position;
            item.rig.linearVelocity = Vector3.zero;
            item.rig.angularVelocity = Vector3.zero;
        }
    }

    static bool HeldPlate(out HintView view) => HintPlates.TryView(HintSlot.Held, out view);

    /// <summary>ui.02: an Apple taken into the hand says over itself what it does ("eat", GUIManager.cs:1202) and how: at
    /// the mouth, where its trigger routes (#249). Up within 0.5 s, gone after <see cref="HeldHint.ViewSeconds"/> in view,
    /// and a later look at the hand does not bring it back. Meanwhile the hands stay as they are: no controller model, no
    /// plate at the empty hand, and the game's own prompts unseen. Asked for again, it is drawn in the eyes' own pixels with
    /// vr.220's look, clear of the Apple.</summary>
    IEnumerator HeldHintStep()
    {
        yield return DropHeld();
        yield return GiveAndHold(FindItem(SandboxActions.Items, AppleFragment));
        if (!stepOk)
            yield break;
        bool left = LocalHold.ItemInLeftHand;
        LookAtHand(left);
        var gui = GUIManager.instance;
        var rig = VRRig.Instance;
        yield return WaitFor(() => HeldPlate(out _), 0.5f);
        if (!HeldPlate(out _))
        {
            Fail("no plate over the Apple 0.5 s after it came to the hand");
            yield break;
        }
        var fails = new List<string>();
        string want = gui.itemPromptMain.text + "\nhold it at your mouth";
        // The game writes a new item's words a frame late.
        yield return WaitFor(() => HeldPlate(out var now) && now.Text == want, 0.2f);
        float up = Now;
        string wrong = null;
        while (HeldPlate(out var view) && Now - up < HeldHint.GiveUpSeconds + 1f)
        {
            if (view.Text != want)
                wrong ??=
                    $"the plate reads '{view.Text.Replace('\n', '/')}', not '{want.Replace('\n', '/')}'";
            wrong ??= AtHands(gui, rig.Hand(!left).position);
            yield return null;
        }
        float stayed = Now - up;
        if (wrong != null)
            fails.Add(wrong);
        // The glance turns to the hand first, and the plate fades out after its time.
        if (stayed < HeldHint.ViewSeconds - 0.5f || stayed > HeldHint.ViewSeconds + 1.5f)
            fails.Add(
                F($"the plate stayed {stayed:0.0} s, not {HeldHint.ViewSeconds:0} s in view")
            );
        LookAtPoint(rig.Head.position + Flat(rig.Head.forward) * 5f + Vector3.up);
        yield return Wait(0.6f);
        LookAtHand(left);
        bool back = false;
        for (float end = Now + 1f; Now < end; )
        {
            back |= HeldPlate(out _);
            yield return null;
        }
        if (back)
            fails.Add("a look at the hand brought the plate back");

        HeldHints.Again();
        yield return WaitFor(() => HeldPlate(out var full) && full.Alpha >= 0.99f, 0.5f);
        if (!HeldPlate(out var plate))
        {
            Fail("the plate did not come up when asked for again");
            yield break;
        }
        string look = PlateBad(plate, "held plate", out string seen);
        if (look != null)
            fails.Add(look);
        float off = Vector3.Distance(plate.Anchor, HeldItem().Center());
        if (off > 0.05f)
            fails.Add(F($"the plate points {off:0.00} m off the Apple"));
        HeldHints.Again();
        yield return PlateDrawn(HintSlot.Held, "ui-02-held-hint-eye");
        HeldHints.Again();
        yield return ShotAt("ui-02-held-hint", HeldItem().Center());
        Conclude(fails, new List<string> { seen, F($"up {stayed:0.0} s, back on a look {back}") });
    }

    /// <summary>What still shows at the hands while the held item's plate is up, or null.</summary>
    static string AtHands(GUIManager gui, Vector3 empty)
    {
        foreach (bool side in new[] { true, false })
            if (ControllerGhosts.TryState(side, out _, out float model, out _) && model > 0.01f)
                return F($"a controller model shows on the {Side(side)} hand (alpha {model:0.00})");
        foreach (HintSlot slot in System.Enum.GetValues(typeof(HintSlot)))
            if (
                HintPlates.TryView(slot, out var view)
                && Vector3.Distance(view.Centre, empty) < 0.1f
            )
                return $"the {slot} plate stands at the empty hand";
        foreach (
            var words in new[]
            {
                gui.itemPromptMain,
                gui.itemPromptSecondary,
                gui.itemPromptScroll,
                gui.itemPromptDrop,
                gui.itemPromptThrow,
            }
        )
            if (words.isActiveAndEnabled && Alpha(words) > 0.01f)
                return $"the game's '{words.text}' shows beside the plate";
        return null;
    }

    /// <summary>The held item's plate, asked for again, has <paramref name="line"/> as one of its lines.</summary>
    IEnumerator HeldReads(string what, string line, List<string> fails, List<string> notes)
    {
        string text = null;
        bool Reads()
        {
            text = HeldPlate(out var view) ? view.Text : null;
            return text != null && System.Array.IndexOf(text.Split('\n'), line) >= 0;
        }
        HeldHints.Again();
        yield return WaitFor(Reads, 1f);
        // With the game's own state, which hides a launcher's words while its aim meets nothing.
        var words = GUIManager.instance.itemPromptMain;
        string note =
            $"{what}: '{text?.Replace('\n', '/') ?? "no plate"}' (the game's '{words.text}' on {words.gameObject.activeSelf}, usable {HeldItem().CanUsePrimary()})";
        notes.Add(note);
        if (!Reads())
            fails.Add($"{note} has no line '{line}'");
    }

    /// <summary>The how line of an item its trigger uses.</summary>
    static string TriggerLine(Item item) =>
        item.usingTimePrimary > 0f ? "[Trigger] hold" : "[Trigger]";

    /// <summary>ui.02c: every action the game has for an item is on its plate. A Lantern names the trigger, a RopeSpool also
    /// the stick, and with <c>Interaction.ReleaseToDrop</c> off the drop button with the game's own word. A RescueHook in one
    /// hand asks for both hands while <c>Interaction.RequireTwoHands</c> is on, and names the trigger with it off, also while
    /// its aim meets nothing and the game shows no prompt.</summary>
    IEnumerator ItemActionsStep()
    {
        var release = InteractConfig.Instance.ReleaseToDropEntry;
        var twoHands = InteractConfig.Instance.RequireTwoHandsEntry;
        if (release == null || twoHands == null)
        {
            stepSkip = "interact.physical not bound";
            yield break;
        }
        bool releaseWas = release.Value;
        bool twoHandsWas = twoHands.Value;
        OnRestore(() =>
        {
            release.Value = releaseWas;
            twoHands.Value = twoHandsWas;
        });
        release.Value = true;
        twoHands.Value = true;
        var gui = GUIManager.instance;
        var fails = new List<string>();
        var notes = new List<string>();

        yield return DropHeld();
        yield return GiveAndHold(FindItem(SandboxActions.Items, PlainUseItem));
        if (!stepOk)
            yield break;
        LookAtHand(LocalHold.ItemInLeftHand);
        yield return HeldReads(PlainUseItem, TriggerLine(HeldItem()), fails, notes);

        yield return DropHeld();
        yield return GiveAndHold(FindItem(SandboxActions.Items, "RopeSpool"));
        if (!stepOk)
            yield break;
        bool left = LocalHold.ItemInLeftHand;
        LookAtHand(left);
        // The game writes the new item's words a frame late.
        yield return Wait(0.1f);
        // Without another action (nothing to tie the rope to) the scroll is the title, with its key alone under it.
        bool alone =
            !gui.itemPromptMain.gameObject.activeSelf
            && !gui.itemPromptSecondary.gameObject.activeSelf;
        yield return HeldReads(
            "RopeSpool",
            alone ? "[Stick]" : "[Stick] " + gui.itemPromptScroll.text,
            fails,
            notes
        );
        if (
            ButtonName.TryParse(
                InteractConfig.Instance.DropButton,
                VRInput.LeftHanded,
                out bool dropLeft,
                out var control
            ) && ControllerGhosts.PrintedGlyph(control, dropLeft) is { } printed
        )
        {
            string key = ControllerLabels.KeyCap(printed, dropLeft == left ? null : dropLeft);
            string drop = gui.itemPromptDrop.text;
            if (string.IsNullOrWhiteSpace(drop))
                fails.Add("the game's drop prompt has no text");
            string throws = gui.itemPromptThrow.gameObject.activeSelf
                ? ", hold: " + gui.itemPromptThrow.text
                : "";
            release.Value = false;
            yield return HeldReads("ReleaseToDrop off", $"[{key}] {drop}{throws}", fails, notes);
            release.Value = true;
        }
        else
            notes.Add("no printed drop button: its row not checked");

        yield return DropHeld();
        yield return GiveAndHold(FindItem(SandboxActions.Items, "RescueHook"));
        if (!stepOk)
            yield break;
        left = LocalHold.ItemInLeftHand;
        // Out of the second grip's range: its plate goes before the held item's (HintOrder), as it should.
        HeadFrame(out var eyes, out _, out var right);
        yield return MoveTrack(
            !left,
            eyes + right * (left ? 0.45f : -0.45f) + Vector3.down * 0.7f,
            0.3f
        );
        LookAtHand(left);
        LocalHold.TwoHand = false;
        yield return HeldReads("RescueHook", "[Grip] hold it with both hands", fails, notes);
        yield return ShotAt("ui-02c-both-hands", HeldItem().Center());
        twoHands.Value = false;
        yield return HeldReads("RequireTwoHands off", TriggerLine(HeldItem()), fails, notes);
        twoHands.Value = twoHandsWas;
        yield return DropHeld();
        if (stepOk)
            Conclude(fails, notes);
    }

    /// <summary>ui.02d: an Apple eaten at the mouth fills the bar of its plate, low in view, with the cast
    /// (<c>Item.castProgress</c>). Eaten again with <c>UI.ButtonLabels</c> off there is no plate: the game's own ring and item
    /// prompts are on the HUD and the ring fills.</summary>
    IEnumerator EatBarStep()
    {
        var gui = GUIManager.instance;
        var head = VRRig.Instance.Head;
        var ring = gui.hudCanvas.GetComponentInChildren<UI_UseItemProgress>(true);
        var fails = new List<string>();
        var notes = new List<string>();
        var apple = FindItem(SandboxActions.Items, AppleFragment);

        yield return DropHeld();
        yield return GiveAndHold(apple);
        if (!stepOk)
            yield break;
        bool left = LocalHold.ItemInLeftHand;
        string eat = gui.itemPromptMain.text;
        float low = 1f,
            high = 0f,
            apart = 0f,
            top = -90f;
        int frames = 0;
        string wrong = null;
        yield return EatWatched(
            left,
            cast =>
            {
                // The plate fades in as the cast starts.
                if (cast < 0.15f)
                    return;
                frames++;
                if (!HeldPlate(out var view))
                {
                    wrong ??= F($"no held plate at {cast:0.00} of the bite");
                    return;
                }
                if (view.Bar < 0f || view.HowDegrees > 0f || view.Text != eat)
                    wrong ??= F(
                        $"the plate reads '{view.Text.Replace('\n', '/')}', bar {view.Bar:0.00}"
                    );
                if (HandWidgetsRuntime.RingHand != (left ? 0 : 1))
                    wrong ??=
                        $"the game's ring is not behind the plate (RingHand {HandWidgetsRuntime.RingHand})";
                low = Mathf.Min(low, view.Bar);
                high = Mathf.Max(high, view.Bar);
                apart = Mathf.Max(apart, Mathf.Abs(view.Bar - cast));
                var seen = HintPlace.ViewDegrees(head.InverseTransformPoint(view.Centre).N());
                top = Mathf.Max(top, seen.Y + view.Degrees.y / 2f);
            },
            "ui-02d-eat-bar"
        );
        if (!stepOk)
            yield break;
        notes.Add(
            F(
                $"bar {low:0.00} to {high:0.00} over {frames} frames, up to {apart:0.00} off the cast, its top {top:0.0} deg from the gaze"
            )
        );
        if (wrong != null)
            fails.Add(wrong);
        if (high - low < 0.3f)
            fails.Add("the bar did not fill");
        if (apart > 0.1f)
            fails.Add("the bar does not follow the bite");
        if (top > 0f)
            fails.Add("the plate at the mouth reaches over the middle of the view");

        var hints = SpatialFeature.Settings.HeldHints;
        // Before WithOn's own undo, which puts a setting it turned on back off.
        bodyRestore = (() => hints.Value = true) + bodyRestore;
        hints.Value = false;
        // The hand is still at the mouth from the first bite, and food that arrives there is not eaten until the hand
        // has moved (SelfUseDwell.Arrive).
        yield return HoldNaturally(left);
        yield return GiveAndHold(apple);
        if (!stepOk)
            yield break;
        yield return WaitFor(() => !SpatialRuntime.HeldPlates && !HeldPlate(out _), 1f);
        left = LocalHold.ItemInLeftHand;
        var words = gui.itemPromptMain;
        bool prompt =
            words.isActiveAndEnabled && OnHud(gui, words.transform) && Alpha(words) > 0.5f;
        low = 1f;
        high = 0f;
        frames = 0;
        int offHud = 0,
            plates = 0;
        float offAt = 0f;
        yield return EatWatched(
            left,
            _ =>
            {
                if (HeldPlate(out HintView _))
                    plates++;
                if (ring == null || !ring.fill.enabled)
                    return;
                frames++;
                low = Mathf.Min(low, ring.fill.fillAmount);
                high = Mathf.Max(high, ring.fill.fillAmount);
                // Read between Update and LateUpdate: the game starts its ring in the one (UI_UseItemProgress.cs:15) and
                // it is back on the HUD in the other of the same frame (HandWidgetsRuntime.PlaceRing), before it draws.
                if (frames > 1 && (HandWidgetsRuntime.RingHand != 2 || !OnHud(gui, ring.transform)))
                {
                    offHud++;
                    offAt = ring.fill.fillAmount;
                }
            },
            "ui-02d-eat-hud"
        );
        hints.Value = true;
        if (!stepOk)
            yield break;
        notes.Add(
            F(
                $"hints off: the game's ring filled {low:0.00} to {high:0.00} over {frames} frames, {offHud} of them off the HUD; '{words.text}' on the HUD {prompt}"
            )
        );
        if (high - low < 0.3f)
            fails.Add("hints off: the game's ring did not fill");
        if (offHud > 0)
            fails.Add(F($"hints off: the game's ring was not on the HUD, last at {offAt:0.00}"));
        if (plates > 0)
            fails.Add("hints off: a plate still draws over the Apple");
        if (!prompt)
            fails.Add("hints off: the game's item prompt is not on the HUD");
        Conclude(fails, notes);
    }

    /// <summary>Brings the held food to the mouth and holds it there until it is bitten, with <paramref name="look"/> on
    /// every frame of the cast, given how far it is, and one shot half way.</summary>
    IEnumerator EatWatched(bool left, System.Action<float> look, string shot)
    {
        var c = Character.localCharacter;
        var item = HeldItem();
        yield return GripTo(left, 1f, 0.1f);
        float consumedBefore = c.data.lastConsumedItem;
        int usesBefore = UsesLeft(item);
        var goal = MouthGesture
            .MouthPoint(
                VRInput.HeadPosition.N(),
                VRInput.HeadRotation.N(),
                MouthGesture.DefaultOffset
            )
            .U();
        bool taken = false;
        float best = 0f;
        for (
            float end = Now + GameTiming.Budget(GameTiming.UseSeconds(item), 3f);
            Now < end && !Bitten(c, item, consumedBefore, usesBefore) && HeldItem() == item;

        )
        {
            SetHand(left, ApproachAt(left, goal, 1.5f));
            yield return null;
            float cast = item != null ? item.castProgress : 0f;
            best = Mathf.Max(best, cast);
            if (cast > 0f)
                look(cast);
            if (taken || cast < 0.5f)
                continue;
            taken = true;
            yield return Shot(shot);
        }
        if (!Bitten(c, item, consumedBefore, usesBefore))
            Fail(F($"the Apple was not eaten (cast up to {best:0.00})"));
        yield return Wait(0.3f);
    }

    /// <summary>ui.02b's item: a plain trigger use, whose button the model used to light.</summary>
    const string PlainUseItem = "Lantern";

    /// <summary>
    /// ui.02b: the see-through model of the controller (ui.controllers). A held Lantern's hint shows none. With the trigger
    /// hinted (<see cref="ControllerHints"/>, as the spectate arrows and the guide mark it) it stands on the hand, on the
    /// hand's layer, with the trigger lit where its own model has it, and it fades once the hint goes. Then both models play
    /// every shipped controller and mirror its input (<see cref="LiveModel"/>, #466).
    /// </summary>
    IEnumerator ControllerModelStep()
    {
        if (ControllerGhosts.Instance == null)
        {
            stepSkip = "ui.controllers not active";
            yield break;
        }
        yield return DropHeld();
        yield return GiveAndHold(FindItem(SandboxActions.Items, PlainUseItem));
        if (!stepOk)
            yield break;
        bool left = LocalHold.ItemInLeftHand;
        // Scripted input brings no device, and the model loads from the device name.
        if (XRInputSampler.ControllerName(left) == null)
        {
            stepSkip = "no controller device on the item hand";
            yield break;
        }
        var fails = new List<string>();
        yield return WaitFor(() => HeldPlate(out _), 1f);
        // The model takes a mark a frame late and fades in: a moment for a wrong one to show.
        yield return Wait(0.3f);
        ControllerGhosts.TryState(left, out _, out float inPlay, out _);
        if (inPlay > 0.01f)
            fails.Add(F($"the held item's hint shows the controller model (alpha {inPlay:0.00})"));

        var hand = VRRig.Instance.Hand(left);
        string profile = null;
        float alpha = 0f;
        Transform root = null;
        OnRestore(() =>
        {
            XRInputSampler.AfterSample -= MarkLiveHint;
            liveHint = null;
        });
        liveHint = VRControl.Trigger;
        XRInputSampler.AfterSample += MarkLiveHint;
        yield return WaitFor(
            () =>
                ControllerGhosts.TryState(left, out profile, out alpha, out root) && alpha >= 0.9f,
            1.5f
        );
        if (alpha < 0.9f)
        {
            Fail(
                F(
                    $"no controller model shown for a hinted trigger (loaded {profile ?? "none"}, alpha {alpha:0.00})"
                )
            );
            yield break;
        }
        if (root == null || root.parent != hand)
            fails.Add(
                $"the model is under '{Name(root != null ? root.parent : null)}', not the item hand"
            );
        else if (Vector3.Distance(root.position, hand.position) > 0.001f)
            fails.Add(
                F(
                    $"the model sits {Vector3.Distance(root.position, hand.position) * 1000f:0.0} mm off the hand"
                )
            );
        if (root != null && root.gameObject.layer != hand.gameObject.layer)
            fails.Add(
                $"the model is on layer {root.gameObject.layer}, the hand on {hand.gameObject.layer}"
            );
        bool lit = ControllerGhosts.Lit(left, VRControl.Trigger);
        if (!lit)
            fails.Add("the hinted trigger is not lit");
        float gap = -1f;
        if (!ControllerGhosts.TryModelSpot(left, VRControl.Trigger, out var spot))
            fails.Add($"the loaded model {profile} has no trigger spot");
        else
        {
            gap = Vector3.Distance(
                ControllerGhosts.Spot(VRControl.Trigger, left).ToUnity(),
                XRInputSampler.ControllerInHand(left) * spot.ToUnity()
            );
            if (gap > 0.002f)
                fails.Add(
                    F($"the trigger's spot is {gap * 1000f:0.0} mm off the model's own trigger")
                );
        }
        yield return ShotAt("ui-02b-controller-model-eye", hand.position, 0.35f);
        yield return Witness("ui-02b-controller-model");
        liveHint = null;
        XRInputSampler.AfterSample -= MarkLiveHint;
        float ended = Now;
        yield return WaitFor(
            () =>
                ControllerGhosts.TryState(left, out _, out alpha, out root)
                && alpha <= 0.01f
                && (root == null || !root.gameObject.activeSelf),
            2f
        );
        float hidTook = Now - ended;
        if (alpha > 0.01f || (root != null && root.gameObject.activeSelf))
            fails.Add(F($"the model stays after its hint went (alpha {alpha:0.00})"));
        yield return DropHeld();
        var live = new List<string>();
        yield return LiveModel(left, fails, live);
        Conclude(
            fails,
            new List<string>
            {
                F(
                    $"in play alpha {inPlay:0.00}; hinted: model {profile}, trigger lit {lit}, its spot {gap * 1000f:0.0} mm from the model's, hidden {hidTook:0.00} s after"
                ),
                string.Join(", ", live),
            }
        );
    }

    /// <summary>A controller ui.02b shows through <see cref="ControllerGhosts.Test"/>.</summary>
    sealed class LivePad
    {
        public readonly string Tag;

        /// <summary>The device name, which picks the model.</summary>
        public readonly string Device;

        /// <summary>What the device reports; the lists of the unit tests' ControllerProfileTests.</summary>
        public readonly string[] Usages;

        /// <summary>The controls the model has a mesh of. The others are dots, or borrow the pad.</summary>
        public readonly GhostControl[] Parts;
        public readonly ControllerLayout Layout;

        public LivePad(string tag, string device, string[] usages, GhostControl[] parts)
        {
            Tag = tag;
            Device = device;
            Usages = usages;
            Parts = parts;
            Layout = ControllerLayout.From(usages);
        }

        /// <summary>A Vive wand: its pad arrives as its stick.</summary>
        public bool Wand => Layout.EmulateFaceButtons && Layout.PadIsStick;

        public bool Has(string usage) => System.Array.IndexOf(Usages, usage) >= 0;

        public bool HasPart(GhostControl c) => System.Array.IndexOf(Parts, c) >= 0;

        /// <summary>A sensor reports a finger on <paramref name="c"/>.</summary>
        public bool Senses(GhostControl c) =>
            c switch
            {
                GhostControl.Trigger => Has("TriggerTouch"),
                GhostControl.Primary => Has("PrimaryTouch"),
                GhostControl.Secondary => Has("SecondaryTouch"),
                GhostControl.Stick => Has("Primary2DAxisTouch"),
                GhostControl.Pad => Has(Wand ? "Primary2DAxisTouch" : "Secondary2DAxisTouch"),
                GhostControl.Menu => Has("MenuTouch"),
                GhostControl.Thumbrest => Has("ThumbrestTouch"),
                // Only a model that has the button shows a finger on it.
                GhostControl.East => HasPart(c) && Has("EastTouch"),
                GhostControl.West => HasPart(c) && Has("WestTouch"),
                GhostControl.North => HasPart(c) && Has("NorthTouch"),
                GhostControl.Bumper => HasPart(c) && Has("BumperTouch"),
                _ => false,
            };

        /// <summary>What the controller reports with <paramref name="c"/> touched or pressed.</summary>
        public ControllerSample Input(GhostControl c, bool touch, bool press)
        {
            var s = default(ControllerSample);
            switch (c)
            {
                case GhostControl.Trigger:
                    s.TriggerTouch = touch;
                    s.Trigger = press ? 1f : 0f;
                    break;
                case GhostControl.Primary:
                    s.PrimaryTouch = touch;
                    s.Primary = press;
                    break;
                case GhostControl.Secondary:
                    s.SecondaryTouch = touch;
                    s.Secondary = press;
                    break;
                case GhostControl.Pad when !Wand:
                    s.PadTouch = touch;
                    s.PadForce = press ? 1f : 0f;
                    break;
                case GhostControl.Stick:
                case GhostControl.Pad:
                    s.StickTouch = touch;
                    s.StickClick = press;
                    break;
                case GhostControl.Menu:
                    s.MenuTouch = touch;
                    s.Menu = press;
                    break;
                case GhostControl.Thumbrest:
                    s.ThumbrestTouch = touch;
                    break;
                case GhostControl.East:
                    s.EastTouch = touch;
                    s.East = press;
                    break;
                case GhostControl.West:
                    s.WestTouch = touch;
                    s.West = press;
                    break;
                case GhostControl.North:
                    s.NorthTouch = touch;
                    s.North = press;
                    break;
                case GhostControl.Bumper:
                    s.BumperTouch = touch;
                    s.Bumper = press;
                    break;
            }
            // The profile binds these three to Secondary too.
            if (c is GhostControl.East or GhostControl.West or GhostControl.North)
            {
                s.SecondaryTouch = touch;
                s.Secondary = press;
            }
            return s;
        }
    }

    static readonly string[] LiveTouchUsages =
    {
        "Primary2DAxis",
        "Grip",
        "GripButton",
        "MenuButton",
        "PrimaryButton",
        "PrimaryTouch",
        "SecondaryButton",
        "SecondaryTouch",
        "Trigger",
        "TriggerButton",
        "TriggerTouch",
        "Primary2DAxisClick",
        "Primary2DAxisTouch",
        "ThumbrestTouch",
    };

    static readonly GhostControl[] LiveTouchParts =
    {
        GhostControl.Trigger,
        GhostControl.Grip,
        GhostControl.Primary,
        GhostControl.Secondary,
        GhostControl.Stick,
    };

    static readonly GhostControl[] LiveGenericParts =
    {
        GhostControl.Trigger,
        GhostControl.Grip,
        GhostControl.Stick,
    };

    static readonly LivePad LiveIndex = new(
        "index",
        "Index Controller OpenXR",
        [
            "MenuButton",
            "MenuTouch",
            "PrimaryButton",
            "PrimaryTouch",
            "SecondaryButton",
            "SecondaryTouch",
            "Grip",
            "GripButton",
            "GripForce",
            "Trigger",
            "TriggerButton",
            "TriggerTouch",
            "Primary2DAxis",
            "Primary2DAxisClick",
            "Primary2DAxisTouch",
            "Secondary2DAxis",
            "Secondary2DAxisForce",
            "Secondary2DAxisTouch",
        ],
        [
            GhostControl.Trigger,
            GhostControl.Primary,
            GhostControl.Secondary,
            GhostControl.Stick,
            GhostControl.Pad,
        ]
    );

    static readonly LivePad LiveTouch = new(
        "touch",
        "Oculus Touch Controller OpenXR",
        LiveTouchUsages,
        LiveTouchParts
    );

    static readonly LivePad LivePlus = new(
        "touch-plus",
        "Meta Quest Touch Plus Controller OpenXR",
        [.. LiveTouchUsages, "TriggerForce", "TriggerCurl", "TriggerSlide"],
        LiveTouchParts
    );

    static readonly LivePad LivePro = new(
        "touch-pro",
        "Meta Quest Pro Touch Controller OpenXR",
        [.. LiveTouchUsages, "ThumbrestForce", "StylusForce", "TriggerCurl", "TriggerSlide"],
        LiveTouchParts
    );

    static readonly LivePad LiveVive = new(
        "vive",
        "HTC Vive Controller OpenXR",
        [
            "Grip",
            "GripButton",
            "MenuButton",
            "SystemButton",
            "Trigger",
            "TriggerButton",
            "Primary2DAxis",
            "Primary2DAxisTouch",
            "Primary2DAxisClick",
        ],
        [GhostControl.Trigger, GhostControl.Grip, GhostControl.Pad, GhostControl.Menu]
    );

    static readonly LivePad LiveReverb = new(
        "reverb",
        "HP Reverb G2 Controller OpenXR",
        [
            "PrimaryButton",
            "SecondaryButton",
            "MenuButton",
            "Grip",
            "GripButton",
            "Trigger",
            "TriggerButton",
            "Primary2DAxis",
            "Primary2DAxisClick",
        ],
        [.. LiveTouchParts, GhostControl.Menu]
    );

    static readonly string[] LiveFrameUsages =
    {
        "Primary2DAxis",
        "Grip",
        "GripButton",
        "MenuButton",
        "MenuTouch",
        "PrimaryButton",
        "PrimaryTouch",
        "SecondaryButton",
        "SecondaryTouch",
        "Trigger",
        "TriggerButton",
        "TriggerTouch",
        "Primary2DAxisClick",
        "Primary2DAxisTouch",
        "EastButton",
        "EastTouch",
        "WestButton",
        "WestTouch",
        "NorthButton",
        "NorthTouch",
        "BumperButton",
        "BumperTouch",
    };

    /// <summary>What a Steam Frame shows as without its own model, under a name no model is known for, so this look is judged
    /// on machines with SteamVR too.</summary>
    static readonly LivePad LiveStandIn = new(
        "frame-stand-in",
        "Unknown Controller OpenXR",
        LiveFrameUsages,
        LiveGenericParts
    );

    /// <summary>The Steam Frame's own model from the installed SteamVR (#467). Its Secondary is three buttons.</summary>
    static readonly LivePad LiveFrame = new(
        "frame",
        XR.SteamFrameControllerProfile.DeviceName,
        LiveFrameUsages,
        [
            GhostControl.Trigger,
            GhostControl.Grip,
            GhostControl.Primary,
            GhostControl.Stick,
            GhostControl.Menu,
            GhostControl.East,
            GhostControl.West,
            GhostControl.North,
            GhostControl.Bumper,
        ]
    );

    static readonly LivePad LiveWmr = new(
        "wmr",
        "Windows MR Controller OpenXR",
        [
            "Primary2DAxis",
            "Secondary2DAxis",
            "Grip",
            "GripButton",
            "MenuButton",
            "Trigger",
            "TriggerButton",
            "Primary2DAxisClick",
            "Secondary2DAxisClick",
            "Secondary2DAxisTouch",
        ],
        LiveGenericParts
    );

    static readonly LivePad[] LivePads =
    {
        LiveIndex,
        LiveTouch,
        LivePlus,
        LivePro,
        LiveVive,
        LiveReverb,
        LiveStandIn,
        LiveFrame,
        LiveWmr,
    };

    /// <summary>The controls a finger presses or rests on, and the hint that means each; the pad, the thumbrest
    /// and a Steam Frame's bumper and upper buttons have none of their own.</summary>
    static readonly (GhostControl Control, VRControl? Hint)[] LiveFingered =
    {
        (GhostControl.Trigger, VRControl.Trigger),
        (GhostControl.Primary, VRControl.Primary),
        (GhostControl.Secondary, VRControl.Secondary),
        (GhostControl.Stick, VRControl.StickClick),
        (GhostControl.Menu, VRControl.Menu),
        (GhostControl.Pad, null),
        (GhostControl.Thumbrest, null),
        (GhostControl.East, null),
        (GhostControl.West, null),
        (GhostControl.North, null),
        (GhostControl.Bumper, null),
    };

    /// <summary>A thumb off the pad's middle, both ways at once.</summary>
    static readonly System.Numerics.Vector2 LiveThumb = new(0.7f, -0.5f);

    /// <summary>What a hint means on both hands while <see cref="LiveModel"/> runs; null for no hint.</summary>
    VRControl? liveHint;

    /// <summary>A mark counts only on its own frame and the next, so the hint is marked every frame.</summary>
    void MarkLiveHint()
    {
        if (liveHint is not { } c)
            return;
        ControllerHints.Mark(true, c);
        ControllerHints.Mark(false, c);
    }

    /// <summary>
    /// ui.02b (#466): both hands' models as each controller in turn, fed through <see cref="ControllerGhosts.Test"/>,
    /// since scripted hands move no real controller. In every state every part stands at its pose, every control has its
    /// look, and finger dots lie on the touched controls and nowhere else (<see cref="LiveFault"/>).
    /// </summary>
    IEnumerator LiveModel(bool itemLeft, List<string> fails, List<string> notes)
    {
        liveHint = null;
        XRInputSampler.AfterSample += MarkLiveHint;
        try
        {
            foreach (var pad in LivePads)
            {
                yield return LiveController(pad, itemLeft, fails, notes);
                // One broken rule fails in every state: enough to read.
                if (fails.Count > 20)
                {
                    fails.Add($"stopped after {pad.Tag}");
                    yield break;
                }
            }
        }
        finally
        {
            XRInputSampler.AfterSample -= MarkLiveHint;
            liveHint = null;
            ControllerGhosts.Test = null;
        }
    }

    IEnumerator LiveController(LivePad pad, bool itemLeft, List<string> fails, List<string> notes)
    {
        liveHint = null;
        // The last pad's shot stays out of the frame that takes the new model.
        yield return null;
        ControllerGhosts.Test = (pad.Device, pad.Layout, default);
        // A frame's length is known on the next one.
        yield return null;
        float longest = 0f;
        bool Up()
        {
            longest = Mathf.Max(longest, Time.unscaledDeltaTime);
            return LiveUp(pad, true) && LiveUp(pad, false);
        }
        if (pad == LiveFrame)
        {
            // Both hands are read or neither is.
            yield return WaitFor(() => Up() || SteamFrameModels.Get(true) != null, 5f);
            if (SteamFrameModels.Get(true) == null)
            {
                if (FrameControllers)
                    fails.Add("frame: no controller model from SteamVR for the controllers in use");
                else
                    notes.Add("frame: no controller model from SteamVR, not judged");
                yield break;
            }
        }
        yield return WaitFor(Up, 1.5f);
        if (!LiveUp(pad, true) || !LiveUp(pad, false))
        {
            fails.Add($"{pad.Tag}: its model did not show on both hands");
            yield break;
        }
        if (pad == LiveFrame)
            notes.Add(F($"frame longest frame while it loaded {longest * 1000f:0} ms"));
        foreach (bool left in new[] { true, false })
            for (var c = GhostControl.Trigger; c <= GhostControl.Bumper; c++)
                if (ControllerGhosts.TryPart(left, c, out _, out _, out _) != pad.HasPart(c))
                    fails.Add(
                        $"{pad.Tag} {Side(left)}: {c} {(pad.HasPart(c) ? "has no mesh" : "has a mesh")}"
                    );
        if (pad == LiveWmr)
            yield return LiveZones(pad, fails);
        else
        {
            yield return LivePulls(pad, fails, notes);
            if (pad.HasPart(GhostControl.Stick))
                yield return LiveStick(pad, fails, notes);
            yield return LiveFingers(pad, fails);
            yield return LiveHints(pad, fails);
            yield return LiveOwn(pad, itemLeft, fails, notes);
        }

        var mixed = new ControllerSample
        {
            Trigger = 0.5f,
            Grip = 0.5f,
            Stick = LiveThumb,
            StickTouch = pad.Wand,
            PrimaryTouch = pad.Senses(GhostControl.Primary),
            Secondary = pad.Has("SecondaryButton"),
            North = pad == LiveFrame,
            PadTouch = pad == LiveWmr,
        };
        yield return LiveShot(pad, true, "ui-02b-live-" + pad.Tag + "-L", mixed);
        yield return LiveShot(pad, false, "ui-02b-live-" + pad.Tag + "-R", mixed);
    }

    /// <summary>Trigger and grip at rest, half and full: still, half way, all the way.</summary>
    IEnumerator LivePulls(LivePad pad, List<string> fails, List<string> notes)
    {
        foreach (var c in new[] { GhostControl.Trigger, GhostControl.Grip })
        {
            // The Index grip has no mesh: a dot, judged in LiveOwn.
            if (!pad.HasPart(c))
                continue;
            (float Deg, float Mm)[][] read = [new (float, float)[3], new (float, float)[3]];
            for (int step = 0; step < 3; step++)
            {
                float pull = step * 0.5f;
                yield return LiveState(
                    pad,
                    F($"{c} at {pull:0.0}"),
                    c == GhostControl.Trigger
                        ? new ControllerSample { Trigger = pull }
                        : new ControllerSample { Grip = pull },
                    fails,
                    looks: pull > 0f ? [(c, GhostLook.Press)] : null
                );
                read[0][step] = LiveTravel(false, c);
                read[1][step] = LiveTravel(true, c);
            }
            for (int hand = 0; hand < 2; hand++)
            {
                var (rest, half, full) = (read[hand][0], read[hand][1], read[hand][2]);
                string who = $"{pad.Tag} {Side(hand == 1)} {c}";
                if (rest.Deg > 0.01f || rest.Mm > 0.01f)
                    fails.Add(F($"{who} rests {rest.Deg:0.00} deg, {rest.Mm:0.00} mm off"));
                if (!LiveMoved(half) || !LiveMoved(full))
                    fails.Add($"{who} does not move");
                // One that slides (the Vive's and the generic grip) turns by nothing at all.
                bool turns = full.Deg > 1f;
                if (
                    turns
                        ? Mathf.Abs(half.Deg - full.Deg * 0.5f) > 1f
                        : Mathf.Abs(half.Mm - full.Mm * 0.5f) > 0.1f
                )
                    fails.Add(
                        F(
                            $"{who} at half: {half.Deg:0.0} deg, {half.Mm:0.00} mm of {full.Deg:0.0} deg, {full.Mm:0.00} mm"
                        )
                    );
            }
            var shown = read[0][2];
            notes.Add(F($"{pad.Tag} {c} {shown.Deg:0.0} deg {shown.Mm:0.00} mm"));
        }
    }

    IEnumerator LiveStick(LivePad pad, List<string> fails, List<string> notes)
    {
        float right = 0f;
        foreach (
            var tilt in new Vector2[]
            {
                new(1f, 0f),
                new(-1f, 0f),
                new(0f, 1f),
                new(0f, -1f),
                new(0.7f, 0.7f),
            }
        )
        {
            string what = F($"stick at ({tilt.x:0.0},{tilt.y:0.0})");
            yield return LiveState(
                pad,
                what,
                new ControllerSample { Stick = new(tilt.x, tilt.y) },
                fails
            );
            foreach (bool left in new[] { true, false })
            {
                float deg = LiveTravel(left, GhostControl.Stick).Deg;
                if (deg < 5f)
                    fails.Add(F($"{pad.Tag} {Side(left)} {what} tilts {deg:0.0} deg"));
                if (!left && tilt.x > 0.9f)
                    right = deg;
            }
        }
        notes.Add(F($"{pad.Tag} stick {right:0.0} deg"));
    }

    /// <summary>A finger on each control, a press without one, and both: a touch adds the finger dot and leaves the look,
    /// a press gives the look and sinks the part.</summary>
    IEnumerator LiveFingers(LivePad pad, List<string> fails)
    {
        var model = ControllerGhosts.Instance.Model(false);
        foreach (var (c, hint) in LiveFingered)
        {
            bool there = hint is { } h ? model.Owns(h) : pad.HasPart(c) || pad.Senses(c);
            if (!there)
                continue;
            bool senses = pad.Senses(c);
            if (senses)
                yield return LiveState(
                    pad,
                    $"{c} touched",
                    pad.Input(c, touch: true, press: false),
                    fails,
                    fingers: [c]
                );
            if (c == GhostControl.Thumbrest)
                continue;
            yield return LiveState(
                pad,
                $"{c} pressed",
                pad.Input(c, touch: false, press: true),
                fails,
                looks: [(c, GhostLook.Press)]
            );
            foreach (bool left in new[] { true, false })
                if (pad.HasPart(c) && !LiveMoved(LiveTravel(left, c)))
                    fails.Add($"{pad.Tag} {Side(left)} {c} pressed does not move");
            if (senses)
                yield return LiveState(
                    pad,
                    $"{c} touched and pressed",
                    pad.Input(c, touch: true, press: true),
                    fails,
                    looks: [(c, GhostLook.Press)],
                    fingers: [c],
                    // The Index pad is pressed by force, which grows the dot by half.
                    fingerGrow: c == GhostControl.Pad && !pad.Wand ? 1.5f : 1f
                );
        }
    }

    /// <summary>A hinted trigger, then with a finger on it, then pulled too while an unhinted Secondary (North on the
    /// Steam Frame's own model) is pressed. Both Steam Frame looks get the same for Primary: a dot on the stand-in, a part on
    /// its own model.</summary>
    IEnumerator LiveHints(LivePad pad, List<string> fails)
    {
        foreach (var hint in new[] { VRControl.Trigger, VRControl.Primary })
        {
            if (hint == VRControl.Primary && pad != LiveFrame && pad != LiveStandIn)
                continue;
            var c = ControllerGhostModel.ControlOf(hint);
            GhostControl[] finger = pad.Senses(c) ? [c] : null;
            yield return LiveState(
                pad,
                $"{c} hinted",
                default,
                fails,
                looks: [(c, GhostLook.Hint)],
                hint: hint
            );
            if (finger != null)
                yield return LiveState(
                    pad,
                    $"{c} hinted and touched",
                    pad.Input(c, touch: true, press: false),
                    fails,
                    looks: [(c, GhostLook.Hint)],
                    fingers: finger,
                    hint: hint
                );
            var both = pad.Input(c, touch: finger != null, press: true);
            both.Secondary = pad.Has("SecondaryButton");
            both.North = pad == LiveFrame;
            var upper = pad == LiveFrame ? GhostControl.North : GhostControl.Secondary;
            yield return LiveState(
                pad,
                $"{c} hinted and pressed",
                both,
                fails,
                looks: both.Secondary
                    ? [(c, GhostLook.HintPress), (upper, GhostLook.Press)]
                    : [(c, GhostLook.HintPress)],
                fingers: finger,
                hint: hint
            );
        }
    }

    /// <summary>What only some controllers have.</summary>
    IEnumerator LiveOwn(LivePad pad, bool itemLeft, List<string> fails, List<string> notes)
    {
        if (pad == LiveIndex)
        {
            yield return LiveGripDot(pad, fails);
            yield return LiveIndexPad(pad, fails);
            yield return LiveLooksShot(pad, itemLeft);
        }
        else if (pad == LiveVive)
            yield return LiveVivePad(pad, itemLeft, fails);
        else if (pad == LiveFrame)
            yield return LiveFrameButtons(pad, fails, notes);
        else if (pad.Layout.HasTriggerFinger)
            yield return LiveTriggerFinger(pad, fails);

        // No touch sensor: a light pull moves the trigger and claims no finger.
        if (!pad.Senses(GhostControl.Trigger))
        {
            yield return LiveState(
                pad,
                "trigger at 0.3",
                new ControllerSample { Trigger = 0.3f },
                fails
            );
            foreach (bool left in new[] { true, false })
                if (!LiveMoved(LiveTravel(left, GhostControl.Trigger)))
                    fails.Add($"{pad.Tag} {Side(left)} trigger at 0.3 does not move");
        }
    }

    /// <summary>The Index grip has no mesh: its dot grows with the squeeze, from nothing or from the hint's size.</summary>
    IEnumerator LiveGripDot(LivePad pad, List<string> fails)
    {
        foreach (
            var (hinted, squeeze, force, mm) in new[]
            {
                (false, 0f, 0f, 0f),
                (false, 0.5f, 0f, 7.5f),
                (false, 1f, 0f, 15f),
                (false, 1f, 1f, 22.5f),
                (true, 0f, 0f, 15f),
                (true, 0.5f, 0f, 18.75f),
                (true, 1f, 0f, 22.5f),
                (true, 1f, 1f, 30f),
            }
        )
        {
            string what = F(
                $"{(hinted ? "hinted grip" : "grip")} at {squeeze:0.0}, force {force:0}"
            );
            GhostLook look = hinted
                ? squeeze > 0f
                    ? GhostLook.HintPress
                    : GhostLook.Hint
                : squeeze > 0f
                    ? GhostLook.Press
                    : GhostLook.Rest;
            yield return LiveState(
                pad,
                what,
                new ControllerSample { Grip = squeeze, GripForce = force },
                fails,
                looks: [(GhostControl.Grip, look)],
                hint: hinted ? VRControl.Grip : null
            );
            LiveDotSize(pad, what, GhostControl.Grip, mm, fails);
        }
    }

    /// <summary>The Index pad: a finger off its middle, and the Menu hint that borrows it, whose own button has no mesh
    /// to put a finger on. A hinted stick still tilts.</summary>
    IEnumerator LiveIndexPad(LivePad pad, List<string> fails)
    {
        yield return LiveState(
            pad,
            "pad touched off its middle",
            new ControllerSample { PadTouch = true, Pad = LiveThumb },
            fails,
            fingers: [GhostControl.Pad]
        );
        yield return LiveState(
            pad,
            "menu hinted and touched",
            new ControllerSample { MenuTouch = true },
            fails,
            looks: [(GhostControl.Pad, GhostLook.Hint)],
            hint: VRControl.Menu
        );
        yield return LiveState(
            pad,
            "menu hinted, menu and pad touched",
            new ControllerSample
            {
                MenuTouch = true,
                PadTouch = true,
                Pad = LiveThumb,
            },
            fails,
            looks: [(GhostControl.Pad, GhostLook.Hint)],
            fingers: [GhostControl.Pad],
            hint: VRControl.Menu
        );
        yield return LiveState(
            pad,
            "stick up hinted and tilted",
            new ControllerSample { Stick = new(0f, 1f) },
            fails,
            looks: [(GhostControl.Stick, GhostLook.Hint)],
            hint: VRControl.StickUp
        );
        foreach (bool left in new[] { true, false })
            if (LiveTravel(left, GhostControl.Stick).Deg < 5f)
                fails.Add($"{pad.Tag} {Side(left)} hinted stick does not tilt");
    }

    /// <summary>The Vive pad serves the face buttons and both spectate arrows: whatever lights it, the thumb shows once,
    /// where it is.</summary>
    IEnumerator LiveVivePad(LivePad pad, bool itemLeft, List<string> fails)
    {
        var thumb = new ControllerSample { StickTouch = true, Stick = LiveThumb };
        yield return LiveState(
            pad,
            "pad touched off its middle",
            thumb,
            fails,
            fingers: [GhostControl.Pad]
        );
        foreach (var hint in new[] { VRControl.Primary, VRControl.StickUp, VRControl.StickDown })
            yield return LiveState(
                pad,
                $"{hint} hinted, pad touched",
                thumb,
                fails,
                looks: [(GhostControl.Pad, GhostLook.Hint)],
                fingers: [GhostControl.Pad],
                hint: hint
            );
        yield return LiveShot(
            pad,
            itemLeft,
            "ui-02b-live-vive-arrow",
            thumb,
            hint: VRControl.StickUp
        );
    }

    /// <summary>Touch Plus and Pro know where the finger lies on the trigger, and which presses past the stop.</summary>
    IEnumerator LiveTriggerFinger(LivePad pad, List<string> fails)
    {
        foreach (var (curl, slide) in new[] { (1f, 0f), (0.5f, 0.5f), (1f, 1f) })
            yield return LiveState(
                pad,
                F($"trigger finger at curl {curl:0.0}, slide {slide:0.0}"),
                new ControllerSample
                {
                    Trigger = 1f,
                    TriggerTouch = true,
                    TriggerCurl = curl,
                    TriggerSlide = slide,
                },
                fails,
                looks: [(GhostControl.Trigger, GhostLook.Press)],
                fingers: [GhostControl.Trigger]
            );
        if (pad == LivePlus)
        {
            yield return LiveState(
                pad,
                "trigger force",
                new ControllerSample
                {
                    Trigger = 1f,
                    TriggerTouch = true,
                    TriggerCurl = 1f,
                    TriggerSlide = 0.5f,
                    TriggerForce = 1f,
                },
                fails,
                looks: [(GhostControl.Trigger, GhostLook.Press)],
                fingers: [GhostControl.Trigger],
                fingerGrow: 1.5f
            );
            yield break;
        }
        yield return LiveState(
            pad,
            "thumbrest force",
            new ControllerSample { ThumbrestTouch = true, ThumbrestForce = 1f },
            fails,
            fingers: [GhostControl.Thumbrest],
            fingerGrow: 1.5f
        );
        yield return LiveState(
            pad,
            "stylus force",
            new ControllerSample { StylusForce = 1f },
            fails,
            looks: [(GhostControl.Stylus, GhostLook.Press)]
        );
        LiveDotSize(pad, "stylus force", GhostControl.Stylus, 15f, fails);
    }

    /// <summary>The Steam Frame's own model (#467): its three buttons behind Secondary, and whether SteamVR's files still
    /// mean what the reader takes them to mean, by where the parts sit and which way they move.</summary>
    IEnumerator LiveFrameButtons(LivePad pad, List<string> fails, List<string> notes)
    {
        // The hint lights what its label names: "B/X/Y" all three on the right, "D-PAD UP" one arm on the left.
        yield return LiveInput(pad, default, VRControl.Secondary);
        foreach (bool left in new[] { true, false })
        {
            (GhostControl, GhostLook)[] lit = left
                ? [(GhostControl.North, GhostLook.Hint)]
                :
                [
                    (GhostControl.East, GhostLook.Hint),
                    (GhostControl.West, GhostLook.Hint),
                    (GhostControl.North, GhostLook.Hint),
                ];
            string bad = LiveFault(left, pad, default, lit, [], VRControl.Secondary, 1f);
            if (bad.Length > 0)
                fails.Add($"{pad.Tag} {Side(left)}, Secondary hinted: {bad}");
        }
        // Saved custom bindings without the new actions do not say which of the three it is.
        yield return LiveState(
            pad,
            "only Secondary pressed",
            new ControllerSample { Secondary = true },
            fails,
            looks:
            [
                (GhostControl.East, GhostLook.Press),
                (GhostControl.West, GhostLook.Press),
                (GhostControl.North, GhostLook.Press),
            ]
        );
        foreach (bool left in new[] { true, false })
            LiveFrameShape(pad, left, fails, notes);
        foreach (bool left in new[] { true, false })
        {
            string hand = left ? "-L" : "-R";
            yield return LiveShot(
                pad,
                left,
                "ui-02b-live-frame-up" + hand,
                pad.Input(GhostControl.North, touch: false, press: true)
            );
            yield return LiveShot(
                pad,
                left,
                "ui-02b-live-frame-hint-secondary" + hand,
                default,
                VRControl.Secondary
            );
        }
    }

    /// <summary>In grip space: the trigger is drawn toward +Y, the buttons sink toward -Y, and the stick and the four face
    /// buttons lie and lean the way their names say.</summary>
    static void LiveFrameShape(LivePad pad, bool left, List<string> fails, List<string> notes)
    {
        var model = ControllerGhosts.Instance.Model(left);
        string who = $"{pad.Tag} {Side(left)}";
        ControllerGhostPart Part(GhostControl c) =>
            System.Array.Find(model.Parts, p => p.Control == c);

        // How far the part's centre goes, in millimetres.
        Vector3 Moved(GhostControl c, in ControllerSample s)
        {
            var part = Part(c);
            part.Pose(GhostInput.Of(c, pad.Layout, s), out var pos, out var rot);
            var centre = part.Centre.U();
            return (pos.U() + rot.U() * centre - centre) * 1000f;
        }
        void Expect(string what, float mm, float least)
        {
            // Not "less than", which NaN never is.
            if (!(mm >= least))
                fails.Add(F($"{who}: {what} by {mm:0.00} mm, not {least:0.0} or more"));
        }

        Expect(
            "the trigger is drawn toward +Y",
            Moved(GhostControl.Trigger, new ControllerSample { Trigger = 1f }).y,
            0.3f
        );
        foreach (
            var c in new[]
            {
                GhostControl.Primary,
                GhostControl.East,
                GhostControl.West,
                GhostControl.North,
                GhostControl.Menu,
            }
        )
            Expect(
                $"{c} sinks toward -Y",
                -Moved(c, pad.Input(c, touch: false, press: true)).y,
                0.3f
            );
        Expect(
            "the stick leans toward +X at x = 1",
            Moved(GhostControl.Stick, new ControllerSample { Stick = new(1f, 0f) }).x,
            0.3f
        );
        Expect(
            "the stick leans toward -Y at y = 1",
            -Moved(GhostControl.Stick, new ControllerSample { Stick = new(0f, 1f) }).y,
            0.3f
        );

        foreach (
            var (c, opposite) in new[]
            {
                (GhostControl.North, GhostControl.Primary),
                (GhostControl.East, GhostControl.West),
            }
        )
        {
            var apart = (Part(c).Centre - Part(opposite).Centre).U() * 1000f;
            bool up = c == GhostControl.North;
            Expect(
                $"{c} lies on the {(up ? "-Y" : "+X")} side of {opposite}",
                up ? -apart.y : apart.x,
                3f
            );
            // One rocker under four arms: which one goes down says that the cut and the tilt agree.
            if (!left)
                continue;
            foreach (var (down, other) in new[] { (c, opposite), (opposite, c) })
            {
                var s = pad.Input(down, touch: false, press: true);
                float further = Moved(other, s).y - Moved(down, s).y;
                Expect($"D-pad {down} pressed goes further toward -Y than {other}", further, 0.5f);
                notes.Add(F($"D-pad {down} {further:0.0} mm"));
            }
        }
    }

    /// <summary>A WMR pad stands in for the face buttons by zone, on a model with no pad: the thumb shows as one finger
    /// dot at three places, and a click there turns on one dot.</summary>
    IEnumerator LiveZones(LivePad pad, List<string> fails)
    {
        var places = new Vector3[3];
        int n = 0;
        foreach (
            var (y, clicked) in new[]
            {
                (0.8f, GhostControl.Secondary),
                (-0.8f, GhostControl.Primary),
                (0f, GhostControl.Pad),
            }
        )
        {
            var thumb = new ControllerSample { PadTouch = true, Pad = new(0f, y) };
            yield return LiveState(
                pad,
                F($"pad touched at {y:0.0}"),
                thumb,
                fails,
                fingers: [GhostControl.Pad]
            );
            if (ControllerGhosts.TryFinger(false, GhostControl.Pad, out var at))
                places[n] = at.localPosition;
            n++;
            thumb.PadClick = true;
            yield return LiveState(
                pad,
                F($"pad clicked at {y:0.0}"),
                thumb,
                fails,
                looks: [(clicked, GhostLook.Press)],
                fingers: [GhostControl.Pad]
            );
        }
        float apart = Mathf.Min(
            Vector3.Distance(places[0], places[2]),
            Vector3.Distance(places[1], places[2])
        );
        if (apart < 0.003f)
            fails.Add(F($"{pad.Tag}: the thumb's places are {apart * 1000f:0.0} mm apart"));
    }

    /// <summary>The looks side by side on the item hand, for a person to compare.</summary>
    IEnumerator LiveLooksShot(LivePad pad, bool left)
    {
        const GhostControl Trigger = GhostControl.Trigger;
        yield return LiveShot(pad, left, "ui-02b-live-rest", default);
        yield return LiveShot(
            pad,
            left,
            "ui-02b-live-half",
            new ControllerSample { Trigger = 0.5f, Grip = 0.5f }
        );
        yield return LiveShot(
            pad,
            left,
            "ui-02b-live-full",
            new ControllerSample { Trigger = 1f, Grip = 1f }
        );
        yield return LiveShot(
            pad,
            left,
            "ui-02b-live-touch-trigger",
            pad.Input(Trigger, touch: true, press: false)
        );
        yield return LiveShot(
            pad,
            left,
            "ui-02b-live-touch-press",
            pad.Input(GhostControl.Primary, touch: true, press: true)
        );
        yield return LiveShot(
            pad,
            left,
            "ui-02b-live-hint-touch",
            pad.Input(Trigger, touch: true, press: false),
            VRControl.Trigger
        );
        yield return LiveShot(
            pad,
            left,
            "ui-02b-live-hint-press",
            pad.Input(Trigger, touch: true, press: true),
            VRControl.Trigger
        );
    }

    IEnumerator LiveShot(
        LivePad pad,
        bool left,
        string name,
        ControllerSample sample,
        VRControl? hint = null
    )
    {
        yield return LiveInput(pad, sample, hint);
        yield return ShotAt(name, VRRig.Instance.Hand(left).position, 0.35f);
    }

    /// <summary>Feeds the models and waits until they drew it. Three frames: a hint taken away counts on the next frame
    /// too, and this reads before that frame's LateUpdate draws the models.</summary>
    IEnumerator LiveInput(LivePad pad, ControllerSample sample, VRControl? hint)
    {
        liveHint = hint;
        ControllerGhosts.Test = (pad.Device, pad.Layout, sample);
        yield return Frames(3);
    }

    /// <summary>Feeds the models and judges both hands. A control not in <paramref name="looks"/> must be at rest, one not
    /// in <paramref name="fingers"/> must have no finger dot.</summary>
    IEnumerator LiveState(
        LivePad pad,
        string what,
        ControllerSample sample,
        List<string> fails,
        (GhostControl Control, GhostLook Look)[] looks = null,
        GhostControl[] fingers = null,
        VRControl? hint = null,
        float fingerGrow = 1f
    )
    {
        yield return LiveInput(pad, sample, hint);
        foreach (bool left in new[] { true, false })
        {
            string bad = LiveFault(left, pad, sample, looks ?? [], fingers ?? [], hint, fingerGrow);
            if (bad.Length > 0)
                fails.Add($"{pad.Tag} {Side(left)}, {what}: {bad}");
        }
    }

    /// <summary>What is wrong with the hand's model in one state, empty when nothing is.</summary>
    static string LiveFault(
        bool left,
        LivePad pad,
        in ControllerSample sample,
        (GhostControl Control, GhostLook Look)[] looks,
        GhostControl[] fingers,
        VRControl? hint,
        float fingerGrow
    )
    {
        if (!LiveUp(pad, left))
            return "its model does not show";
        ControllerGhosts.TryState(left, out _, out _, out var root);
        var model = ControllerGhosts.Instance.Model(left);
        var bad = new List<string>();
        // By node, not by control: the Vive's two grip halves are one control.
        foreach (var part in model.Parts)
        {
            if (part.Control == GhostControl.Body)
                continue;
            part.Pose(GhostInput.Of(part.Control, pad.Layout, sample), out var pos, out var rot);
            var at = root.Find(part.Node);
            float off = Vector3.Distance(at.localPosition, pos.U()) * 1000f;
            float turn = LiveTurn(at.localRotation, rot.U());
            if (off > 0.1f || turn > 0.1f)
                bad.Add(F($"{part.Node} stands {off:0.00} mm and {turn:0.00} deg off its pose"));
        }
        for (var c = GhostControl.Trigger; c <= GhostControl.Bumper; c++)
        {
            var want = GhostLook.Rest;
            foreach (var (control, look) in looks)
                if (control == c)
                    want = look;
            bool isPart = ControllerGhosts.TryPart(left, c, out _, out var partAt, out var shown);
            if (!isPart)
            {
                bool dot = ControllerGhosts.TryDot(left, c, out var dotAt, out shown);
                // The grip's and the stylus's grow with the squeeze: LiveDotSize.
                float mm = dot ? dotAt.localScale.x * 1000f : 0f;
                float wantMm = want == GhostLook.Rest ? 0f : 15f;
                if (
                    c is not (GhostControl.Grip or GhostControl.Stylus)
                    && Mathf.Abs(mm - wantMm) > 0.1f
                )
                    bad.Add(F($"{c} dot {mm:0.0} mm, not {wantMm:0}"));
            }
            if (shown != want)
                bad.Add($"{c} looks {shown}, not {want}");

            bool finger = ControllerGhosts.TryFinger(left, c, out var fingerAt);
            if (finger != System.Array.IndexOf(fingers, c) >= 0)
                bad.Add($"{(finger ? "a" : "no")} finger dot on {c}");
            else if (finger)
            {
                var place = model.FingerAt(c, GhostInput.Of(c, pad.Layout, sample), left).ToUnity();
                float off = Vector3.Distance(fingerAt.localPosition, place) * 1000f;
                float mm = fingerAt.localScale.x * 1000f;
                float fingerMm = (isPart && want != GhostLook.Rest ? 6f : 9f) * fingerGrow;
                if (off > 0.5f || Mathf.Abs(mm - fingerMm) > 0.1f)
                    bad.Add(
                        F(
                            $"{c} finger dot {off:0.0} mm off its place, {mm:0.0} mm, not {fingerMm:0.0}"
                        )
                    );
                if (fingerAt.parent != (isPart ? partAt : root))
                    bad.Add($"{c} finger dot hangs under {fingerAt.parent.name}");
            }
        }
        if (hint is { } h && !ControllerGhosts.Lit(left, h))
            bad.Add($"{h} is hinted and not lit");
        return string.Join(", ", bad);
    }

    static void LiveDotSize(
        LivePad pad,
        string what,
        GhostControl c,
        float want,
        List<string> fails
    )
    {
        foreach (bool left in new[] { true, false })
        {
            float mm = ControllerGhosts.TryDot(left, c, out var at, out _)
                ? at.localScale.x * 1000f
                : 0f;
            if (Mathf.Abs(mm - want) > 0.1f)
                fails.Add(
                    F($"{pad.Tag} {Side(left)}, {what}: {c} dot {mm:0.00} mm, not {want:0.00}")
                );
        }
    }

    /// <summary>The hand shows <paramref name="pad"/>'s own model.</summary>
    static bool LiveUp(LivePad pad, bool left, float alpha = 0.9f) =>
        ControllerGhosts.TryState(left, out var key, out float shown, out var root)
        && key
            == (
                pad == LiveFrame
                    ? SteamFrameModels.Key(left)
                    : ControllerProfiles.For(pad.Device).Key(left)
            )
        && shown >= alpha
        && root != null
        && root.gameObject.activeSelf;

    /// <summary>How far the control's part stands from rest.</summary>
    static (float Deg, float Mm) LiveTravel(bool left, GhostControl c) =>
        ControllerGhosts.TryPart(left, c, out _, out var at, out _)
            ? (LiveTurn(Quaternion.identity, at.localRotation), at.localPosition.magnitude * 1000f)
            : default;

    static bool LiveMoved((float Deg, float Mm) t) => t.Deg > 1f || t.Mm > 0.1f;

    /// <summary>Degrees between two turns. <see cref="Quaternion.Angle"/> reads 0 under 0.16.</summary>
    static float LiveTurn(Quaternion a, Quaternion b)
    {
        var d = Quaternion.Inverse(a) * b;
        return 2f * Mathf.Asin(Mathf.Min(1f, new Vector3(d.x, d.y, d.z).magnitude)) * Mathf.Rad2Deg;
    }

    /// <summary>ui.03: <c>GUIManager.SetHeroTitle</c> (GUIManager.cs:510) shows the title on a card in front of the head
    /// (<see cref="HeadCardFault"/>), readable, and gone when the game's title ends.</summary>
    IEnumerator BannerStep()
    {
        var gui = GUIManager.instance;
        // The title coroutine reads the day counter (GUIManager.cs:526).
        if (DayNightManager.instance == null)
        {
            stepSkip = "no DayNightManager here";
            yield break;
        }
        // The title the game shows on reaching this biome (MountainProgressHandler.cs:105), not a made-up one.
        var progress = Singleton<MountainProgressHandler>.Instance;
        var points = progress != null ? progress.progressPoints : null;
        var map = Singleton<MapHandler>.Instance;
        int segment = map != null ? (int)map.GetCurrentSegment() : 0;
        string title =
            points != null && points.Length > 0
                ? points[Mathf.Clamp(segment, 0, points.Length - 1)].localizedTitle
                : "PEAKXR";
        gui.SetHeroTitle(title, null);
        yield return Until(() => gui.heroObject.activeSelf, 3f, "hero title never showed");
        if (!stepOk)
            yield break;
        float shown = Now;
        // The title, the day and then the time of day type out (GUIManager.cs:539-558); the full line holds 1.5 s
        // before the fade, so check and shoot the finished sign.
        string timeOfDay = DayNightManager.instance.TimeOfDayString();
        yield return WaitFor(() => gui.heroTimeOfDayText.text == timeOfDay, 8f);
        string dayLine = gui.heroTimeOfDayText.text;
        var sign = gui.heroObject.transform.parent;
        var head = VRRig.Instance.Head;
        string where = "";
        string placement =
            sign != null ? HeadCardFault("title card", head, sign, HeroRaise, out where) : null;
        // The card types out and fades by design, so a pixel proof would read the fade, not the card.
        RecordOnly("title card placement (fades by design)");
        yield return Shot("ui-03-world-banner");
        var fails = new List<string>();
        string read = "";
        if (sign == null || sign.name != "PeakXR_HeroSign")
            fails.Add($"hero title under '{(sign != null ? sign.name : "none")}'");
        else if (placement != null)
            fails.Add(placement);
        else if (!UI.Common.OnTop.AllOnTop(sign))
            fails.Add("title card is depth tested");
        else
        {
            // The title render texture (heroImage, GUIManager.cs:152) is what the sign draws.
            var image = gui.heroImage.rectTransform;
            read = Readable(
                "title",
                image.TransformPoint(image.rect.center),
                image.forward,
                image.TransformVector(0f, image.rect.height, 0f).magnitude,
                Alpha(gui.heroImage),
                head.forward,
                fails
            );
        }
        // The title types out and fades over about 6 s (GUIManager.cs:522-568); later steps' frames must not show it.
        yield return WaitFor(() => !gui.heroObject.activeSelf, 12f - (Now - shown));
        if (gui.heroObject.activeSelf)
            fails.Add("hero title still up after 12 s");
        Conclude(
            fails,
            new List<string>
            {
                $"'{title}' card {where}, day line '{dayLine}' at the check, gone {Now - shown:0.0} s after it showed, {read}",
            }
        );
    }

    /// <summary>ui.04: holding a rope spool shows <c>UI_Rope</c> (GUIManager.cs:661) next to the spool, its length
    /// (<c>ropeLengthText</c>, UI_Rope.cs:68) readable to a player who looks at the spool.</summary>
    IEnumerator RopeGaugeStep()
    {
        yield return GiveAndHold(FindItem(SandboxActions.Items, "RopeSpool"));
        if (!stepOk)
            yield break;
        var rope = GUIManager.instance.ui_rope;
        yield return Until(() => rope.gameObject.activeInHierarchy, 3f, "rope gauge never showed");
        if (!stepOk)
            yield break;
        yield return Wait(0.3f);
        // ui.03's hero title runs about 6 s and its sign would stand in front of the gauge in the screenshot.
        var hero = GUIManager.instance.heroObject;
        yield return WaitFor(() => hero == null || !hero.activeInHierarchy, 8f);
        var box = rope.transform.parent;
        // What is drawn, not the rect: UI_Rope's text and coil sit far from its rect's centre.
        var text = rope.ropeLengthText;
        var drawn =
            text != null
                ? text.transform.TransformPoint(text.textBounds.center)
                : rope.transform.position;
        float d = Vector3.Distance(drawn, HeldItem().Center());
        var gauge = box as RectTransform;
        yield return DrawnOrRecordOnly(gauge, "ui-04-rope-gauge-eye");
        yield return ShotAt("ui-04-rope-gauge", drawn);
        var fails = new List<string>();
        string read = "";
        if (box == null || box.name != "PeakXR_RopeGauge")
            fails.Add($"rope gauge under '{(box != null ? box.name : "none")}'");
        else if (d > 0.4f)
            fails.Add($"gauge {d:0.00} m from the spool");
        else
        {
            var eye = VRRig.Instance.Head.position;
            read = Readable("rope length", text, HeldItem().Center() - eye, fails);
            // Drawn over the depth buffer, nothing hides it; else nothing solid may stand between the eye and the
            // text (the spool, the hand). Starts clear of the head's own collider.
            bool onTop = UI.Common.OnTop.IsOnTop(text);
            var dir = (drawn - eye).normalized;
            if (
                !onTop
                && Physics.Linecast(
                    eye + dir * 0.1f,
                    drawn,
                    out var hit,
                    Physics.DefaultRaycastLayers,
                    QueryTriggerInteraction.Ignore
                )
            )
                fails.Add(
                    F($"rope length hidden behind '{hit.collider.name}' at {hit.distance:0.00} m")
                );
            read += $", on top {onTop}";
        }
        Conclude(fails, new List<string> { $"gauge {d:0.00} m from the spool, {read}" });
    }

    /// <summary>An Apple 0.8 m out on the head's ray, held still there and hovered, handed to
    /// <paramref name="found"/>; a failed step instead if the game never makes it the target.</summary>
    IEnumerator HoveredApple(System.Action<Item> found)
    {
        var head = VRRig.Instance.Head;
        var spot = head.position + Flat(head.forward) * 0.8f + Vector3.down * 0.2f;
        var world = SpawnTestItem(AppleFragment, spot);
        if (world == null)
            yield break;
        yield return HoverOnHeadRay(world, head);
        if (!ReferenceEquals(Interaction.instance.currentHovered, world))
        {
            Fail("the Apple never became the hovered target");
            yield break;
        }
        found(world);
    }

    /// <summary>What the plate at the target reads and the angular size of its letters, for the note; a fail when there is
    /// none, or when its title is under 1.9 degrees (<see cref="ReadableText.PromptDegrees"/>) or its rows under 1.2, each
    /// 0.1 less for the eye moving between the pose and the read.</summary>
    static string PromptPartsSize(List<string> fails)
    {
        if (!TargetPlate(out var view))
        {
            fails.Add("no plate at the target");
            return "no plate at the target";
        }
        string read = F(
            $"plate '{view.Text.Replace('\n', '/')}' title em {view.TitleDegrees:0.00} deg, rows {view.HowDegrees:0.00} deg"
        );
        if (view.TitleDegrees < ReadableText.PromptDegrees - 0.1f)
            fails.Add(read + F($": title under {ReadableText.PromptDegrees - 0.1f:0.0} deg"));
        if (view.HowDegrees > 0f && view.HowDegrees < ReadableText.MinDegrees - 0.1f)
            fails.Add(read + F($": rows under {ReadableText.MinDegrees - 0.1f:0.0} deg"));
        return read;
    }

    /// <summary>vr.240: <c>UI.TextScale</c> 1.5 draws the title of the plate at a target (an Apple on the head's ray, with
    /// <c>UI.TargetNames</c> on) and a refusal plate's title (Locked at the right hand) 1.5 times the angular size they have at 1, both at or above
    /// <see cref="ReadableText.MinDegrees"/>. The settings go back.</summary>
    IEnumerator TextScaleStep()
    {
        var entry = UI.World.UIWorldFeature.Settings?.TextScale;
        if (entry == null || !Affordance.Enabled)
        {
            stepSkip = "ui.world or ui.affordance not installed";
            yield break;
        }
        float saved = entry.Value;
        bodyRestore += () => entry.Value = saved;
        entry.Value = 1f;
        Item world = null;
        yield return HoveredApple(w => world = w);
        if (world == null)
            yield break;
        var head = VRRig.Instance.Head;
        var size = new float[4];
        for (int pass = 0; pass < 2 && stepOk; pass++)
        {
            entry.Value = pass == 0 ? 1f : 1.5f;
            for (float t = Now + 0.3f; Now < t; )
            {
                HoldOnHeadRay(world, head);
                yield return null;
            }
            size[pass * 2] = TargetPlate(out var plate) ? plate.TitleDegrees : 0f;
            Affordance.ResetGate();
            if (!Affordance.DenyKeptAtHand(false, DenyReason.Locked))
            {
                Fail("Locked refusal not accepted");
                yield break;
            }
            yield return Until(
                () => HintPlates.TryView(HintSlot.RefusalRight, out _),
                1f,
                "no refusal plate"
            );
            if (!stepOk)
                yield break;
            yield return null;
            HintPlates.TryView(HintSlot.RefusalRight, out var refusal);
            size[pass * 2 + 1] = refusal.TitleDegrees;
        }
        var fails = new List<string>();
        for (int i = 0; i < 2; i++)
        {
            string what = i == 0 ? "prompt name" : "refusal title";
            float at1 = size[i],
                at15 = size[i + 2];
            if (at1 < ReadableText.MinDegrees - 0.05f)
                fails.Add(
                    F($"{what} {at1:0.00} deg at 1, under the {ReadableText.MinDegrees} deg floor")
                );
            if (Mathf.Abs(at15 / Mathf.Max(at1, 1e-4f) - 1.5f) > 0.08f)
                fails.Add(F($"{what} {at1:0.00} deg at 1 but {at15:0.00} deg at 1.5"));
        }
        yield return ShotAt("vr-240-text-scale", world.Center());
        // The larger refusal may cover the Apple's plate: proved once that is gone, the Apple still on the ray.
        yield return WaitFor(() => !RefusalUp(), 3f);
        yield return HoverOnHeadRay(world, head);
        yield return TargetPlateDrawn("vr-240-text-scale-eye");
        Conclude(
            fails,
            new List<string>
            {
                F(
                    $"name {size[0]:0.00} -> {size[2]:0.00} deg, refusal title {size[1]:0.00} -> {size[3]:0.00} deg"
                ),
            }
        );
    }

    /// <summary>vr.242 (P2-6): a slab on the game's Map layer (in <c>HelperFunctions.terrainMapMask</c>,
    /// HelperFunctions.cs:27) across the line from the eye to an Apple's middle, which its plate is about, but clear of the
    /// head's ray, which meets the Apple above its middle so it stays hovered, dims the plate to
    /// <see cref="PromptOcclusion.DimAlpha"/> within 0.8 s; with the slab gone it comes back to full. The Apple is held
    /// 1.3 m out (the game's interact reach is 2 m, Interaction.cs:7) and the slab stands at 0.8 m, outside the margin
    /// <see cref="PromptOcclusion.Blocked"/> leaves for the target's own surface.</summary>
    IEnumerator PromptOcclusionStep()
    {
        Item world = null;
        yield return HoveredApple(w => world = w);
        if (world == null)
            yield break;
        var head = VRRig.Instance.Head;
        float radius = HintPlates.Radius(world);
        float drop = radius * 0.4f;
        for (float t = Now + 0.8f; Now < t; )
        {
            HoldFar(world, head, drop);
            yield return null;
        }
        if (!TargetPlate(out _))
        {
            Fail($"no plate at the Apple (hovered {Label(Interaction.instance.currentHovered)})");
            yield break;
        }
        int map = LayerMask.NameToLayer("Map");
        var eye = head.position;
        var toApple = (world.Center() - eye).normalized;
        // 0.8 m out on the Apple's line; the gap to the head's ray there decides how high the slab may reach.
        var p = eye + toApple * 0.8f;
        var q = eye + head.forward * Vector3.Dot(p - eye, head.forward);
        float gap = Vector3.Distance(p, q);
        if (map < 0 || gap < 0.008f)
        {
            Fail(
                F(
                    $"no Map layer ({map}) or the Apple's middle sits on the head's ray ({gap:0.000} m)"
                )
            );
            yield break;
        }
        var away = (p - q) / gap;
        var near = q + away * (gap * 0.4f);
        var far = p + away * 0.2f;
        var slab = GameObject.CreatePrimitive(PrimitiveType.Cube);
        slab.name = "PeakXR_TestOccluder";
        slab.layer = map;
        spawned.Add(slab);
        slab.transform.SetPositionAndRotation(
            (near + far) * 0.5f,
            Quaternion.LookRotation(head.forward, away)
        );
        slab.transform.localScale = new Vector3(0.2f, Vector3.Distance(near, far), 0.02f);
        Physics.SyncTransforms();
        var fails = new List<string>();
        var notes = new List<string>();
        for (float t = Now + 0.8f; Now < t; )
        {
            HoldFar(world, head, drop);
            yield return null;
        }
        bool hovered = ReferenceEquals(Interaction.instance.currentHovered, world);
        float dimmed = TargetPlate(out var behind) ? behind.Alpha : 0f;
        notes.Add(
            F(
                $"behind the slab: plate alpha {dimmed:0.00}, hovered {hovered}, target radius {radius:0.00} m"
            )
        );
        if (!hovered)
            fails.Add("the slab took the Apple's hover: the test cannot see the plate");
        else if (Mathf.Abs(dimmed - PromptOcclusion.DimAlpha) > 0.05f)
            fails.Add(
                F($"plate behind terrain at {dimmed:0.00}, not {PromptOcclusion.DimAlpha:0.00}")
            );
        yield return ShotAt("vr-242-prompt-occlusion", world.Center());
        Object.Destroy(slab);
        yield return null;
        Physics.SyncTransforms();
        for (float t = Now + 0.8f; Now < t; )
        {
            HoldFar(world, head, drop);
            yield return null;
        }
        float open = TargetPlate(out var clear) ? clear.Alpha : 0f;
        notes.Add(F($"in the open: {open:0.00}"));
        if (open < 0.95f)
            fails.Add(F($"plate stayed at {open:0.00} with nothing in the way"));
        // Dimmed to 30 % it can move no pixel far enough to tell, so its pixels are read here, in the open.
        yield return TargetPlateDrawn("vr-242-prompt-occlusion-eye");
        Conclude(fails, notes);
    }

    /// <summary>vr.242's hold: the Apple 1.3 m out, its middle <paramref name="drop"/> metres under the head's ray.</summary>
    static void HoldFar(Item item, Transform head, float drop)
    {
        if (item != null)
            item.transform.position +=
                head.position + head.forward * 1.3f - head.up * drop - item.Center();
    }

    /// <summary>
    /// vr.265: <c>UI.HUD.Reticle</c> Hand (set for the step) puts the game's reticle on what a hand can act on (#431).
    /// Empty-handed it stays hidden on every frame over bare ground 3 m ahead, over the sky and with an arrow in the
    /// player's own body. On an Apple in reach, each hand in turn, it is drawn on that hand's aim ray, on the Apple,
    /// facing the eye, at least <see cref="MinReticleDegrees"/> wide with its dark edge, and a landing
    /// (GUIManager.ReticleLand, GUIManager.cs:773) does not stretch it to a bar. At a wall hold it stands on the rock. A
    /// RopeShooter aimed at the ground, held with a finger
    /// on its trigger draws its aim line, and the reticle marks the line's end (<see cref="Interact.Aim.AimReticle.EndPoint"/>)
    /// in place of PeakXR's end dot; the finger lifted, it is back on the launcher's barrel line
    /// (<see cref="HandAim.TryHeld"/>), and stays on that line over open sky. A climbing spike aimed at open sky draws its line refused, red with its own red
    /// end dot, and the reticle stands aside (<see cref="RefusedAimReticle"/>). The drawn reticle is record-only: its thin rings changed
    /// 0.6 % of the eye's pixels against 1.2 % frame noise in the 2026-11-13 run, so the placement checks and the
    /// <c>vr-265-hand-reticle</c> shot carry the step.
    /// </summary>
    IEnumerator HandReticleStep()
    {
        var cfg = UI.World.UIWorldFeature.Settings;
        var shooter = FindItem(SandboxActions.Items, "RopeShooter");
        if (cfg == null || shooter == null)
        {
            Fail("no ui.world settings or RopeShooter item");
            yield break;
        }
        var was = cfg.Reticle.Value;
        try
        {
            cfg.Reticle.Value = UI.World.ReticleMode.Hand;
            var c = Character.localCharacter;
            var rig = VRRig.Instance;
            bool left = PhysicalInteraction.UseHandLeft(c, secondary: false);
            var fails = new List<string>();
            var notes = new List<string>();
            var home = c.Center;
            var facing = Flat(rig.Head.forward);
            ClearStrayItems();
            glowFaults.Clear();
            glowNotRun.Clear();
            yield return GlowCase("over nothing", left, ReticleOverNothing(left));
            yield return GlowCase("own arrow", left, ReticleOwnArrow(left));
            yield return GlowCase("other hand's Apple", !left, ReticleOnApple(!left, fails, notes));
            yield return GlowCase("Apple", left, ReticleOnApple(left, fails, notes, landing: true));
            RecordOnly(
                "hand reticle: thin outline rings change fewer eye pixels than one frame of scene motion at 25-40 fps; the pixel proof hides the whole Canvas_HUD and its gate measures the rect, not the stroke"
            );
            // The head as tracked again: the cases above held its look on a point.
            EndGlance();
            yield return GlowCase("hold", left, ReticleAtHold(left, home, fails, notes));
            yield return Wait(0.5f);
            yield return WaitFor(() => !c.warping, 3f);
            yield return Wait(1.5f);
            rig.RotateYaw(Vector3.SignedAngle(Flat(rig.Head.forward), facing, Vector3.up));
            yield return Wait(0.3f);
            fails.AddRange(glowFaults);
            if (glowNotRun.Count > 0)
                notes.Add("NOT RUN: " + string.Join("; ", glowNotRun));

            HeadFrame(out var head, out var forward, out var right);
            SetHand(
                left,
                head + forward * 0.3f + Vector3.down * 0.25f + right * (left ? -0.15f : 0.15f)
            );
            var ground =
                rig.Head.position
                + rig.Origin.TransformDirection(forward) * 3f
                + Vector3.down * 1.6f;
            yield return GiveAndHold(shooter);
            if (!stepOk)
                yield break;
            bool hold = LocalHold.ItemInLeftHand;
            AimHand(rig, hold, ground);
            Script(hold).TriggerTouch = true;
            yield return Until(
                () => Interact.Aim.AimReticle.Showing,
                1f,
                "no aim line with a finger on the RopeShooter's trigger"
            );
            if (!stepOk)
                yield break;
            yield return null;
            bool atLine = UI.World.HudSplit.ReticleShown;
            float fromEnd = Vector3.Distance(
                UI.World.HudSplit.ReticlePoint,
                Interact.Aim.AimReticle.EndPoint
            );
            notes.Add(
                $"RopeShooter line: reticle shown {atLine}, {fromEnd * 100f:0.0} cm from the line's end, refused {Interact.Aim.AimReticle.Red}"
            );
            if (!atLine)
                fails.Add("no hand reticle at the end of the RopeShooter's aim line");
            else if (fromEnd > 0.05f)
                fails.Add(
                    $"the hand reticle stood {fromEnd:0.00} m off the end of the RopeShooter's aim line"
                );
            Script(hold).TriggerTouch = false;
            yield return Wait(0.3f);
            if (HandAim.TryHeld(out var barrel, out var turn))
                JudgeHandReticle("RopeShooter", barrel, turn * Vector3.forward, fails, notes);
            else
                fails.Add("no held aim for the RopeShooter");
            yield return LauncherOverSky(hold, fails, notes);
            yield return RefusedAimReticle(fails, notes);
            if (!stepOk)
                yield break;
            Conclude(fails, notes);
        }
        finally
        {
            cfg.Reticle.Value = was;
        }
    }

    /// <summary>vr.265: the held RopeShooter, no finger on its trigger, aimed at the sky, where the game calls it unusable
    /// (RopeShooter.cs:69): its sight stays on its barrel line on every frame for 1 s.</summary>
    IEnumerator LauncherOverSky(bool left, List<string> fails, List<string> notes)
    {
        var rig = VRRig.Instance;
        var held = Character.localCharacter.data.currentItem;
        int frames = 0,
            missed = 0,
            hidden = 0;
        float worst = 0f;
        for (float start = Now; Now < start + 1.5f; )
        {
            HeldRay(rig, left, out var from, out _);
            AimHeldAt(rig, left, from + (Vector3.up * 3f) + Flat(rig.Head.forward));
            yield return SteadyFrameEnd;
            // The hold follows the turned hand first.
            if (Now < start + 0.5f || held == null)
                continue;
            frames++;
            if (!held.CanUsePrimary())
                missed++;
            if (!UI.World.HudSplit.ReticleShown)
                hidden++;
            else if (HeldRay(rig, left, out var origin, out var dir))
                worst = Mathf.Max(
                    worst,
                    Vector3.Cross(dir.normalized, UI.World.HudSplit.ReticlePoint - origin).magnitude
                );
        }
        notes.Add(
            F(
                $"RopeShooter at the sky: {frames} frames, unusable on {missed}, sight hidden on {hidden}, at most {worst * 100f:0.0} cm off the barrel line"
            )
        );
        if (missed == 0)
            fails.Add("setup did not hold: the RopeShooter never missed over the sky");
        else if (hidden > 0)
            fails.Add(
                $"the RopeShooter's sight was hidden on {hidden} of {frames} frames over the sky"
            );
    }

    /// <summary>What is wrong while no hand has anything to act on, or null: the hand reticle shows.</summary>
    static string ReticleShows() =>
        UI.World.HudSplit.ReticleShown
            ? F(
                $"the hand reticle shows {Vector3.Distance(EyeNow(), UI.World.HudSplit.ReticlePoint):0.0} m out (hold ring L {ClimbHover.Drawn(true)} R {ClimbHover.Drawn(false)})"
            )
            : null;

    /// <summary>vr.265: the hand aimed at bare ground 3 m ahead, then at the sky; the other hand at the sky.</summary>
    IEnumerator ReticleOverNothing(bool left)
    {
        yield return GlowStage(left, touch: false);
        if (!stepOk)
            yield break;
        if (!UI.World.HandReticle.Takes)
        {
            Fail("setup: UI.HUD.Reticle Hand not applied to a HUD");
            yield break;
        }
        GlowAim(left, GlowSpot(0f, 3f, -1.6f));
        yield return GlowWatch("aimed at bare ground", 1f, ReticleShows);
        if (!stepOk)
            yield break;
        GlowFrame(left);
        yield return GlowWatch("aimed at the sky", 1f, ReticleShows);
    }

    /// <summary>vr.265: both hands at the sky with an arrow in the player's own body, which the game answers for such an
    /// aim (Interaction.cs:180-189).</summary>
    IEnumerator ReticleOwnArrow(bool left)
    {
        yield return GlowStage(left, touch: false);
        if (!stepOk)
            yield break;
        var c = Character.localCharacter;
        var arrow = StickArrow(c, out var why);
        if (arrow == null)
        {
            SetupSkip("arrow part: " + why);
            yield break;
        }
        try
        {
            yield return GlowWatch("aimed at the sky", 1f, ReticleShows);
        }
        finally
        {
            if (arrow != null && arrow.stuckIn)
                c.refs.afflictions.RemoveThorn(arrow, removedByPlayer: false);
        }
    }

    /// <summary>vr.265: the hand aimed at an Apple in reach. <paramref name="landing"/>: then a landing while the reticle
    /// shows, and the step's shot.</summary>
    IEnumerator ReticleOnApple(
        bool left,
        List<string> fails,
        List<string> notes,
        bool landing = false
    )
    {
        yield return GlowStage(left, touch: false);
        if (!stepOk)
            yield break;
        var apple = GlowApple(GlowSpot(0.5f, 1.2f, -0.2f));
        if (apple == null)
            yield break;
        GlowAim(left, CentreOf(apple));
        yield return GlowHold(0.5f);
        if (!AimOn(left, apple))
            yield break;
        var aim = VRRig.Instance.Aim(left);
        JudgeHandReticle(
            (left ? "left" : "right") + " hand on an Apple",
            aim.position,
            aim.forward,
            fails,
            notes,
            apple
        );
        if (!landing)
            yield break;
        yield return ShotAt("vr-265-hand-reticle", UI.World.HudSplit.ReticlePoint);
        var gui = GUIManager.instance;
        var dot = gui.reticleDefaultImage.rectTransform;
        gui.ReticleLand();
        float widest = 0f;
        for (float until = Now + 0.5f; Now < until; )
        {
            widest = Mathf.Max(widest, dot.rect.width / dot.rect.height);
            GlowPose();
            yield return null;
            if (!UI.World.HudSplit.ReticleShown || !gui.reticleDefault.activeSelf)
            {
                Fail("the default reticle did not show through the landing");
                yield break;
            }
        }
        notes.Add(F($"landing: the reticle at most {widest:0.00} times as wide as high"));
        if (widest > 1.2f)
            Fail(F($"a landing stretched the reticle to {widest:0.00} times its height"));
    }

    /// <summary>vr.265: the open hand at a climbable wall, its solid ring on (a grip now catches): the reticle stands on
    /// the wall. Warps back to <paramref name="home"/>.</summary>
    IEnumerator ReticleAtHold(bool left, Vector3 home, List<string> fails, List<string> notes)
    {
        var interact = InteractConfig.Instance;
        if (!interact.PhysicalClimb || !interact.ClimbHoverRing)
        {
            SetupSkip("hold part: Interaction.GrabToClimb or ClimbHoverRing off");
            yield break;
        }
        try
        {
            yield return ToWall();
            if (!wallReady)
                yield break;
            var hold = WallHold;
            yield return MoveTo(left, () => hold, 0.5f);
            yield return Until(
                () => ClimbHover.Drawn(left),
                1f,
                "setup: no solid ring under the open hand at the wall"
            );
            if (!stepOk)
                yield break;
            yield return Wait(0.3f);
            var aim = VRRig.Instance.Aim(left);
            JudgeHandReticle("hand at a hold", aim.position, aim.forward, fails, notes);
        }
        finally
        {
            SandboxActions.Warp(Character.localCharacter, home);
        }
    }

    /// <summary>vr.265's refused aim: a climbing spike with a finger on its trigger, aimed where no terrain lies within
    /// 60 m (vr.60's search), draws its line red with PeakXR's red end dot; the game reticle must stand aside, or it
    /// would mark the refused end as a fine one.</summary>
    IEnumerator RefusedAimReticle(List<string> fails, List<string> notes)
    {
        var spike = FindItemComponent<ClimbingSpikeComponent>();
        if (spike == null)
        {
            SetupSkip("refused aim: no climbing spike item");
            yield break;
        }
        yield return DropHeld();
        if (!stepOk)
            yield break;
        yield return GiveAndHold(spike.GetComponent<Item>());
        if (!stepOk)
            yield break;
        bool left = LocalHold.ItemInLeftHand;
        var rig = VRRig.Instance;
        HeadFrame(out var head, out var forward, out var right);
        SetHand(left, head + forward * 0.25f + Vector3.up * 0.2f);
        var tries = new[]
        {
            Vector3.up,
            Vector3.up + forward,
            Vector3.up - forward,
            Vector3.up + right,
            Vector3.up - right,
        };
        bool clear = false;
        foreach (var t in tries)
        {
            Script(left).Rotation = HandLook(t.normalized, -forward);
            yield return Wait(0.15f);
            // The spike's own aim (its blade, HandAim.TryBarrel), not the controller's.
            if (
                HeldRay(rig, left, out var from, out var dir)
                && !Physics.Raycast(
                    from,
                    dir,
                    60f,
                    HelperFunctions.GetMask(HelperFunctions.LayerType.TerrainMap)
                )
            )
            {
                clear = true;
                break;
            }
        }
        if (!clear)
        {
            SetupSkip("refused aim: no aim direction free of terrain within 60 m");
            yield break;
        }
        Script(left).TriggerTouch = true;
        try
        {
            yield return Until(
                () => Interact.Aim.AimReticle.Red,
                1f,
                "no red aim line with a finger on a climbing spike aimed at the open sky"
            );
            if (!stepOk)
                yield break;
            yield return null;
            bool beside = UI.World.HudSplit.ReticleShown;
            notes.Add($"refused spike aim: red line, game reticle shown {beside}");
            if (beside)
                fails.Add("game reticle beside a refused aim");
        }
        finally
        {
            Script(left).TriggerTouch = false;
        }
    }

    /// <summary>vr.265's checks of the hand reticle against the ray it should follow and what it should stand on: the
    /// <paramref name="target"/>, or terrain.</summary>
    static void JudgeHandReticle(
        string what,
        Vector3 origin,
        Vector3 dir,
        List<string> fails,
        List<string> notes,
        Item target = null
    )
    {
        var root = UI.World.HudSplit.ReticleRoot;
        if (!UI.World.HudSplit.ReticleShown || root == null || !root.gameObject.activeInHierarchy)
        {
            fails.Add($"{what}: no hand reticle shown");
            return;
        }
        var p = UI.World.HudSplit.ReticlePoint;
        float off = Vector3.Cross(dir.normalized, p - origin).magnitude;
        string surface = target != null ? target.name : "ground";
        bool on =
            target != null
                ? BoundsGap(target, p) <= 0.05f
                : Physics.CheckSphere(
                    p,
                    0.05f,
                    HelperFunctions.terrainMapMask,
                    QueryTriggerInteraction.Ignore
                );
        var eye = VRRig.Instance.Head.position;
        float facing = Vector3.Angle(root.forward, p - eye);
        float deg = ReticleDegrees(root, eye, p, out var variant, out bool edged);
        notes.Add(
            $"{what}: reticle {Vector3.Distance(origin, p):0.00} m out, {off * 100f:0.0} cm off the ray, on {surface} {on}, "
                + $"{facing:0} deg off facing the eye, variant {(variant != null ? variant.name : "none")} {deg:0.00} deg, dark edge {edged}"
        );
        if (off > 0.02f)
            fails.Add($"{what}: reticle {off * 100f:0.0} cm off the aim ray");
        else if (!on)
            fails.Add($"{what}: reticle not on the {surface} the hand aims at");
        else if (facing > 2f)
            fails.Add($"{what}: reticle turned {facing:0} deg away from the eye");
        else if (variant == null)
            fails.Add($"{what}: the game shows no reticle variant");
        else if (deg < MinReticleDegrees || deg > 5f)
            fails.Add(
                F($"{what}: reticle {deg:0.00} deg wide, outside {MinReticleDegrees:0.00} to 5")
            );
        else if (!edged)
            fails.Add($"{what}: reticle has no dark edge");
    }

    /// <summary>Least the hand reticle's rect may read: the size at which the default dot's ink is the old end dot's
    /// (Core <see cref="MarkSize.ReticleRectDegrees"/>), less a margin for the game's ScaleOnEnable pop. The flat-sized
    /// default dot read 0.37 deg.</summary>
    const float MinReticleDegrees = MarkSize.ReticleRectDegrees * 0.95f;

    /// <summary>Degrees the shown hand reticle variant's widest graphic covers from <paramref name="eye"/>, as drawn (its
    /// rect at its world scale), and whether that graphic carries the dark edge; 0 with no variant shown.</summary>
    static float ReticleDegrees(
        RectTransform root,
        Vector3 eye,
        Vector3 p,
        out RectTransform variant,
        out bool edged
    )
    {
        variant = null;
        edged = false;
        for (int i = 0; i < root.childCount; i++)
            if (root.GetChild(i).gameObject.activeSelf)
                variant = (RectTransform)root.GetChild(i);
        if (variant == null)
            return 0f;
        float widest = 0f;
        foreach (var g in variant.GetComponentsInChildren<UnityEngine.UI.Graphic>())
        {
            float w = g.rectTransform.rect.width * g.rectTransform.lossyScale.x;
            if (w > widest)
            {
                widest = w;
                edged = g.GetComponent<UnityEngine.UI.Outline>() != null;
            }
        }
        return MarkSize.Degrees(widest, Vector3.Distance(eye, p));
    }
}
