using System;
using PeakXR.Core;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.UI.Guide;

/// <summary>Moving, turning, sprinting, crouching, the menu and the recenter, read from the game's own state.</summary>
internal sealed class LessonFirstSteps : LessonStation
{
    private const float WalkMetres = 3f;
    private const float TurnDegrees = 60f;
    private const float SprintSeconds = 1f;
    private const float CrouchSeconds = 0.5f;

    private readonly TurnTracker turn = new();
    private Vector3 last;

    /// <summary>Metres or seconds so far, by step.</summary>
    private float done;

    /// <summary>The state before the one the step waits for was seen: upright, or the menu shut.</summary>
    private bool before;
    private bool opened;
    private bool recentered;
    private VRRig listening;
    private float partial;

    public LessonFirstSteps()
        : base(LessonId.FirstSteps) { }

    internal override float Partial => partial;

    protected override void Enter(string step)
    {
        done = partial = 0f;
        before = opened = recentered = false;
        Landed();
        if (step == "recenter" && listening == null)
        {
            listening = Rig;
            listening.Recentered += OnRecentered;
        }
    }

    internal override void Landed()
    {
        last = Body.Center;
        turn.Reset(Rig.Origin.eulerAngles.y);
    }

    internal override bool Done(string step, float dt)
    {
        var data = Body.data;
        switch (step)
        {
            case "walk":
                var way = Vector3.ProjectOnPlane(Body.Center - last, Vector3.up);
                last = Body.Center;
                if (Body.input.movementInput.magnitude > 0.1f)
                    done += way.magnitude;
                return Reached(done, WalkMetres);
            case "turn":
                turn.Update(Rig.Origin.eulerAngles.y);
                return Reached(turn.Total, TurnDegrees);
            case "sprint":
                done = data.isSprinting ? done + dt : 0f;
                return Reached(done, SprintSeconds);
            case "crouch":
                before |= !data.isCrouching;
                done = before && data.isCrouching ? done + dt : 0f;
                return Reached(done, CrouchSeconds);
            case "menu":
                // A lesson started from the menu does not count that menu's own closing.
                bool open = GUIManager.InPauseMenu;
                before |= !open;
                opened |= before && open;
                partial = opened ? 0.5f : 0f;
                return opened && !open;
            case "recenter":
                return recentered;
            default:
                throw new ArgumentOutOfRangeException(nameof(step), step, null);
        }
    }

    private bool Reached(float so, float goal)
    {
        partial = Mathf.Clamp01(so / goal);
        return so >= goal;
    }

    private void OnRecentered() => recentered = true;

    internal override void Exit()
    {
        if (listening != null)
            listening.Recentered -= OnRecentered;
        listening = null;
        base.Exit();
    }
}
