using System.Collections;
using PeakXR.Core;
using PeakXR.UI.RunFlow;
using PeakXR.UI.World;
using PeakXR.VR;
using UnityEngine;
using Zorro.Core;

namespace PeakXR.Sandbox;

/// <summary>
/// Issue #8 reopened on 0.4.0: after a real defeat both players saw the end screen far away and at an angle, and it
/// "re-centred when you turn". vr.269 judges the screen only against the head as it opened, so it cannot see drift.
/// These steps measure the screen against the live head after the view moves. vr.269b: the laser resting on a panel
/// (<see cref="LaserPointer.Engaged"/>), which held the follow until #8 was fixed and must not
/// (<see cref="LaserPointer.HoldsPanels"/>), against the laser off. vr.269c: the game's own defeat path
/// (Character.RPCEndGame, Character.cs:977-981).
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Seconds sampled after each head move.</summary>
    const float FollowSeconds = 7f;

    /// <summary>The tail of a phase that is judged: the panel must be back in front by then.</summary>
    const float FollowSettled = 2f;

    /// <summary>Farthest the end screen may sit from the live head (its distance is 1.8 m).</summary>
    const float FollowFar = 2.2f;

    /// <summary>Degrees the end screen may sit off the live head's heading.</summary>
    const float FollowOff = 20f;

    /// <summary>The head turn: 60 degrees, past the follow's 30 degree threshold plus its 15 degree urgent margin
    /// (LazyFollow.ThresholdFor gives max(30, 24 + 5) for the 1.6 m wide screen at 1.8 m), so the laser-off leg must
    /// glide at once. A 30 degree turn sits on the threshold itself and may never glide.</summary>
    const float FollowTurn = 60f;

    /// <summary>The sideways head move in tracking metres, past EyeFollow's 0.5 m dead zone.</summary>
    const float FollowStep = 0.8f;

    const string DefeatEndId = "vr.269c-end-screen-defeat";

    /// <summary>The level <see cref="DefeatEndId"/> loads when an earlier end screen took the last one.</summary>
    static readonly string[] DefeatTripIds = { "08c-defeat-level" };

    /// <summary>The worst of a phase's settled samples.</summary>
    sealed class FollowResult
    {
        public float Off,
            Far;
        public int Samples,
            Engaged;
        public bool Held => Off <= FollowOff && Far <= FollowFar;

        public string Note(string what) =>
            F(
                $"{what}: last {FollowSettled:0} s up to {Off:0.0} deg off the heading and {Far:0.00} m away, laser engaged on {Engaged}/{Samples}"
            );
    }

    /// <summary>
    /// vr.269b: the end screen placed as if open (as vr.269) in the turned play space. Leg L: both lasers rest on a
    /// panel, trigger up, re-aimed every frame, while the scripted head turns 60 degrees and then steps 0.8 m sideways.
    /// Leg F: the same moves with the hands pointing at the floor. Every 0.25 s for 7 s after each move the screen is
    /// measured against the live head. FAILs when a leg's last 2 s are past 2.2 m or 20 degrees off the heading.
    /// </summary>
    /// <remarks>The laser rests on the pause menu, not on Canvas_End: under SelfTestOpen the game's window stays
    /// closed, so its panel draws nothing to hit and the laser is not shown for it (WorldCanvases.IsOpen). The hold is
    /// global (<see cref="LaserPointer.HoldsPanels"/>), so a laser on any panel shows whether resting counts as one;
    /// vr.269c rests the laser on the real screen. The turn is the head's, not the stick's: the game's end screen
    /// blocks player input (GUIManager.UpdateWindowStatus, GUIManager.cs:420-444), and LookPatches.CanTurn then refuses the stick turn, so
    /// with the screen open a player can only turn their body.</remarks>
    IEnumerator EndScreenLaserHeldCheck(VRRig rig)
    {
        var gui = GUIManager.instance;
        var c = Character.localCharacter;
        var end = RootCanvasOf(gui.endScreen);
        if (end == null || c == null)
        {
            Fail("setup did not hold: no end screen canvas or character");
            yield break;
        }
        WorldCanvases.Track(end);
        EndScreenPlacement.SelfTestOpen = true;
        try
        {
            yield return Wait(0.5f);
            if (end.renderMode != RenderMode.WorldSpace)
            {
                Fail("setup did not hold: the end screen canvas was not placed in the world");
                yield break;
            }
            c.input.pauseWasPressed = true;
            gui.UpdatePaused();
            yield return Until(
                () => GUIManager.InPauseMenu && FindAnyObjectByType<PauseMenuHandler>() != null,
                5f,
                "setup did not hold: the pause menu (the panel the laser rests on) did not open"
            );
            if (!stepOk)
                yield break;
            yield return Wait(1f);
            var pause = RootCanvasOf(FindAnyObjectByType<PauseMenuHandler>());
            if (pause == null || !WorldCanvases.TryMenuCentre(pause, out _))
            {
                Fail("setup did not hold: the pause menu is not a placed menu");
                yield break;
            }
            Vector3 PauseCentre() =>
                WorldCanvases.TryMenuCentre(pause, out var p) ? p : pause.transform.position;

            AimBothAt(PauseCentre());
            yield return Wait(0.5f);
            if (!LaserPointer.Engaged)
            {
                Fail(
                    $"setup did not hold: the lasers aimed at the pause menu hover '{OverName()}', LaserPointer.Engaged false"
                );
                yield break;
            }
            var lTurn = new FollowResult();
            var lStep = new FollowResult();
            yield return FollowMoves("vr.269b", "L", end, PauseCentre, lTurn, lStep);

            yield return HandsAside();
            yield return Wait(1.5f);
            if (LaserPointer.Engaged)
            {
                Fail(
                    $"setup did not hold: with the hands at the floor the laser is still engaged ('{OverName()}')"
                );
                yield break;
            }
            var fTurn = new FollowResult();
            var fStep = new FollowResult();
            yield return FollowMoves("vr.269b", "F", end, null, fTurn, fStep);

            JudgeFollow(lTurn, lStep, fTurn, fStep);
        }
        finally
        {
            EndScreenPlacement.SelfTestOpen = false;
            ClosePause();
        }
    }

    /// <summary>The verdict of a laser-on and a laser-off leg, worded so a setup fault, a regression of #8 and a fault
    /// that is not the laser hold read apart.</summary>
    void JudgeFollow(FollowResult lTurn, FollowResult lStep, FollowResult fTurn, FollowResult fStep)
    {
        var note = string.Join(
            "; ",
            lTurn.Note("laser on, head turned 60 deg"),
            lStep.Note("laser on, head 0.8 m sideways"),
            fTurn.Note("laser off, turned"),
            fStep.Note("laser off, sideways")
        );
        if (lTurn.Engaged < lTurn.Samples || lStep.Engaged < lStep.Samples)
            Fail("setup did not hold: the laser left the panel during leg L; " + note);
        else if (!fTurn.Held || !fStep.Held)
            Fail(
                "the screen stays off the head with the laser OFF too, so the laser hold is not (only) the cause; "
                    + note
            );
        else if (!lTurn.Held || !lStep.Held)
            Fail(
                "regressed (#8): a laser resting on a panel holds the end screen's follow again "
                    + "(the hold is LaserPointer.HoldsPanels in EndScreenPlacement, WorldCanvases.FollowHead and TitleStage.Follow), while laser off it comes back in front; "
                    + note
            );
        else
            stepNote = note;
    }

    /// <summary>One leg: the scripted head turns <see cref="FollowTurn"/> (leg L to the right, leg F back), then steps
    /// <see cref="FollowStep"/> to its right in tracking space; each move is sampled for <see cref="FollowSeconds"/>.
    /// With <paramref name="aim"/> both lasers are re-aimed at it every frame.</summary>
    IEnumerator FollowMoves(
        string tag,
        string leg,
        Canvas end,
        System.Func<Vector3> aim,
        FollowResult turned,
        FollowResult stepped
    )
    {
        var at = VRInput.HeadPosition;
        var turn =
            Quaternion.Euler(0f, leg == "L" ? FollowTurn : -FollowTurn, 0f) * VRInput.HeadRotation;
        ScriptHead(at, turn);
        yield return FollowPhase(tag, leg + " turn", end, aim, turned);
        ScriptHead(at + Flat(turn * Vector3.right) * FollowStep, turn);
        yield return FollowPhase(tag, leg + " step", end, aim, stepped);
    }

    /// <summary>Samples the end screen against the live head every 0.25 s for <see cref="FollowSeconds"/>, logging
    /// one line per sample; the worst of the last <see cref="FollowSettled"/> s goes to <paramref name="result"/>.</summary>
    IEnumerator FollowPhase(
        string tag,
        string phase,
        Canvas end,
        System.Func<Vector3> aim,
        FollowResult result
    )
    {
        var head = VRRig.Instance.Head;
        float start = Now;
        float next = 0f;
        while (Now - start < FollowSeconds && head != null)
        {
            if (aim != null)
                AimBothAt(aim());
            float t = Now - start;
            if (t >= next)
            {
                next += 0.25f;
                SampleFollow(tag, phase, t, head, end, out var off, out var far);
                if (t >= FollowSeconds - FollowSettled)
                {
                    result.Off = Mathf.Max(result.Off, off);
                    result.Far = Mathf.Max(result.Far, far);
                    result.Samples++;
                    if (LaserPointer.Engaged)
                        result.Engaged++;
                }
            }
            yield return null;
        }
    }

    /// <summary>One <c>[selftest] &lt;tag&gt; sample</c> line: the end screen's centre against the live head, how far
    /// it sits off the head's heading, how it faces the eye, and the head's level offset from the line the panel
    /// faces along (its placement eye point, which EndScreenPlacement keeps private).</summary>
    static void SampleFollow(
        string tag,
        string phase,
        float t,
        Transform head,
        Canvas end,
        out float off,
        out float far
    )
    {
        var centre = end.transform.position;
        var forward = end.transform.forward;
        var to = centre - head.position;
        far = to.magnitude;
        off = Vector3.Angle(Flat(head.forward), Flat(to));
        float face = Vector3.Angle(forward, to);
        float gap = Mathf.Abs(
            Vector3.Dot(head.position - centre, Vector3.Cross(Vector3.up, Flat(forward)))
        );
        Plugin.Log.LogInfo(
            F(
                $"[selftest] {tag} sample {phase} t {t:0.00}: engaged {LaserPointer.Engaged} over '{OverName()}' dist {far:0.00} off {off:0.0} face {face:0.0} eye-line gap {gap:0.00} head {head.position} centre {centre} spectating {MainCameraMovement.IsSpectating}"
            )
        );
    }

    static string OverName() => LaserPointer.Over != null ? LaserPointer.Over.name : "nothing";

    /// <summary>Both aim rays from beside the head at <paramref name="target"/>, as <see cref="LaserPress"/> aims,
    /// without turning the head (<see cref="AimLaserFrom"/> looks at the target, which would undo a head turn).</summary>
    void AimBothAt(Vector3 target)
    {
        var origin = VRRig.Instance.Origin;
        HeadFrame(out var head, out var forward, out var right);
        for (int i = 0; i < 2; i++)
        {
            bool left = i == 0;
            var p = head + (left ? -right : right) * 0.15f + Vector3.down * 0.2f + forward * 0.2f;
            Script(left).Position = p;
            Script(left).Rotation = HandLook(
                origin.InverseTransformDirection(target - origin.TransformPoint(p)),
                Vector3.up
            );
        }
    }

    /// <summary>
    /// vr.269c on a level of its own after the end-of-run slot: the run lost the game's way, on the same level when
    /// no end screen came before it.
    /// </summary>
    IEnumerator DefeatEndScreen()
    {
        if (Filtered(DefeatEndId))
            yield break;
        // A run already won (vr.86, vr.86c) or left at the airport (the Nadir's steps) is no level to lose on.
        if (InScene("Airport") || !Filtered("vr.86-end-screen"))
            yield return Run("08c-defeat-level", 480f, TripLevel("08c-defeat-level"));
        if (!Ready || InScene("Airport") || Singleton<MapHandler>.Instance == null)
            Skip(DefeatEndId, SelfTestReport.CouldNotSetUp("no level to lose the run on"));
        else
            yield return HandStep("vr.269c-end-screen-defeat", 180f, PlaySpaceStep(DefeatEndCheck));
    }

    /// <summary>
    /// vr.269c: the turned play space (as vr.269) with the head a further 40 degrees round, the hands at the floor,
    /// god mode off and the solo end game let through (<see cref="SelfTestEndGamePatch"/>), then
    /// <c>Character.Die</c> (Character.cs:695): every character dead ends the run (CheckEndGame :878, RPCEndGame
    /// :933) and a loss opens the end screen with no cutscene (:977-981), while the view is the spectate shot. Head
    /// and spectate state are logged from the death to the open; the screen must be within 2.2 m and 20 degrees of
    /// the live head's heading at the open, 1 s and 7 s after. Then the lasers rest on the real screen while the
    /// head turns 60 degrees (vr.269b's leg L), and laser off the head turns back (leg F). Next leaves for the
    /// airport.
    /// </summary>
    IEnumerator DefeatEndCheck(VRRig rig)
    {
        var c = Character.localCharacter;
        var end = GUIManager.instance.endScreen;
        var root = RootCanvasOf(end);
        if (c == null || root == null || end.nextButton == null)
        {
            Fail("setup did not hold: no character or end screen");
            yield break;
        }
        bool held = SelfTestEndGamePatch.Hold;
        try
        {
            ScriptHead(VRInput.HeadPosition, Quaternion.Euler(0f, 40f, 0f) * VRInput.HeadRotation);
            yield return Wait(0.3f);
            WorldCanvases.Track(root);
            SandboxActions.SetGodMode(false);
            SelfTestEndGamePatch.Hold = false;
            float died = Now;
            Character.Die();
            float next = 0f;
            while (!end.isOpen && Now - died < 10f)
            {
                if (Now - died >= next)
                {
                    next += 0.25f;
                    LogDeathView(Now - died, rig);
                }
                yield return null;
            }
            if (!end.isOpen)
            {
                Fail(
                    F(
                        $"setup did not hold: the end screen did not open within 10 s of the death (dead {c.data.dead})"
                    )
                );
                yield break;
            }
            float opened = Now;
            LogDeathView(opened - died, rig);
            // The placement runs in UIWorldRuntime's Update: judge from the frame after it saw the window open.
            yield return null;
            yield return null;
            var head = rig.Head;
            SampleFollow("vr.269c", "open", 0f, head, root, out var offOpen, out var farOpen);
            yield return Wait(1f);
            SampleFollow("vr.269c", "open", Now - opened, head, root, out var off1, out var far1);
            var open = new FollowResult();
            yield return FollowPhase("vr.269c", "open", root, null, open);
            var openNote = F(
                $"defeat end screen at open {farOpen:0.00} m / {offOpen:0.0} deg, at +1 s {far1:0.00} m / {off1:0.0} deg, at +7 s up to {open.Far:0.00} m / {open.Off:0.0} deg off the live head's heading"
            );

            // Leg L on the real screen: the laser must be over Canvas_End itself.
            Vector3 Panel() =>
                Usable(end.nextButton)
                    ? end.nextButton.transform.position
                    : root.transform.position;
            AimBothAt(Panel());
            yield return Wait(0.5f);
            var over = LaserPointer.Over;
            bool onScreen = over != null && over.transform.IsChildOf(root.transform);
            var lTurn = new FollowResult();
            var fTurn = new FollowResult();
            if (onScreen)
            {
                ScriptHead(
                    VRInput.HeadPosition,
                    Quaternion.Euler(0f, FollowTurn, 0f) * VRInput.HeadRotation
                );
                yield return FollowPhase("vr.269c", "L turn", root, Panel, lTurn);
                yield return HandsAside();
                ScriptHead(
                    VRInput.HeadPosition,
                    Quaternion.Euler(0f, -FollowTurn, 0f) * VRInput.HeadRotation
                );
                yield return FollowPhase("vr.269c", "F turn", root, null, fTurn);
            }
            var legNote = onScreen
                ? lTurn.Note("laser on Canvas_End, head turned 60 deg")
                    + "; "
                    + fTurn.Note("laser off, turned back")
                : $"laser leg not run: the lasers at the screen hover '{OverName()}', not Canvas_End";

            yield return LeaveEndScreen(end);

            bool openHeld =
                farOpen <= FollowFar
                && offOpen <= FollowOff
                && far1 <= FollowFar
                && off1 <= FollowOff
                && open.Held;
            var note = openNote + "; " + legNote;
            if (!openHeld)
                Fail(
                    "reproduced (hypothesis B): the defeat's end screen opens or stays off the live head with the laser off; "
                        + note
                );
            else if (onScreen && fTurn.Held && !lTurn.Held)
                Fail(
                    "regressed (#8) on the real screen: a laser resting on Canvas_End holds the end screen's follow again "
                        + "(the hold is LaserPointer.HoldsPanels in EndScreenPlacement, WorldCanvases.FollowHead and TitleStage.Follow); "
                        + note
                );
            else if (onScreen && !fTurn.Held)
                Fail("the screen stays off the head with the laser off after a turn; " + note);
            else if (!onScreen)
                Fail("setup did not hold: " + note);
            else
                stepNote = note;
        }
        finally
        {
            SelfTestEndGamePatch.Hold = held;
            SandboxActions.SetGodMode(true);
        }
    }

    /// <summary>One line of the view between the death and the end screen: the head's yaw and place, and whether
    /// the camera is the spectate shot (Character.cs:980 opens the screen from there).</summary>
    static void LogDeathView(float t, VRRig rig)
    {
        var head = rig.Head;
        Plugin.Log.LogInfo(
            F(
                $"[selftest] vr.269c death t {t:0.00}: head yaw {head.eulerAngles.y:0.0} at {head.position}, origin yaw {rig.Origin.eulerAngles.y:0.0}, spectating {MainCameraMovement.IsSpectating}, end screen open {GUIManager.instance.endScreen.isOpen}"
            )
        );
    }

    /// <summary>Presses the end screen's Next with the laser once it shows (unlock popups pressed through, as vr.86),
    /// so the game loads the airport (GameOverHandler); a note when it does not.</summary>
    IEnumerator LeaveEndScreen(EndScreen end)
    {
        float until = Now + 60f;
        while (Now < until && !Usable(end.nextButton))
        {
            var popup =
                Usable(end.cosmeticNextButton) ? end.cosmeticNextButton
                : Usable(end.ascentsNextButton) ? end.ascentsNextButton
                : Usable(end.promotionNextButton) ? end.promotionNextButton
                : null;
            if (popup != null)
            {
                yield return Wait(0.8f);
                yield return LaserPress(popup);
            }
            yield return null;
        }
        if (!Usable(end.nextButton))
        {
            stepExtras.Add("the end screen's Next never showed: the run stays on the lost level");
            yield break;
        }
        yield return LaserPress(end.nextButton);
        yield return WaitFor(() => LoadingScreenHandler.loading || InScene("Airport"), 20f);
        if (!LoadingScreenHandler.loading && !InScene("Airport"))
            stepExtras.Add("Next did not start the airport load within 20 s");
    }
}
