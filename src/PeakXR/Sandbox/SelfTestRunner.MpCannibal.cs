using System;
using System.Collections;
using UnityEngine;
using Zorro.Settings;

namespace PeakXR.Sandbox;

/// <summary>vr.586 (#220): the VR client's grip on a cannibalizable peer starts the game's hold, and a Hunger-based
/// safety ends it before the peer is eaten.</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>A's Hunger for the chicken: over <c>UIPlayerNames.CANNIBAL_HUNGER_THRESHOLD</c> (0.7, UIPlayerNames.cs:21).</summary>
    const float CannibalHunger = 0.75f;

    const CharacterAfflictions.STATUSTYPE CannibalHungerType = CharacterAfflictions
        .STATUSTYPE
        .Hunger;

    /// <summary>Under this the game turns the peer human again (UIPlayerNames.cs:98-101); the safety lowers A to it.</summary>
    const float CannibalSafeHunger = 0.55f;

    /// <summary>Hold progress at which the safety runs, and the progress that must never be passed (a 3 s cast,
    /// CharacterInteractible.GetInteractTime :199-202).</summary>
    const float CannibalSafeAt = 0.15f;
    const float CannibalAbortAt = 0.6f;

    /// <summary>
    /// vr.586-cannibal-hold, the VR client only. The game's own chicken driver: A's Hunger raised over 0.7 while A looks
    /// at the peer turns it into a chicken (UIPlayerNames.UpdateName :59-63, CanCannibalize :104-115, needs the peer's
    /// <c>cannibalismPermitted</c> and A's Cannibalism setting ON). A grip on the peer's torso then holds interact on it
    /// (SocialIntent: Cannibalizable is Interact; CharacterInteractible.IsConstantlyInteractable :194-197). At progress
    /// 0.15 a safety that does not depend on the hand lowers A's Hunger (the peer turns human, so
    /// <c>Interact_CastFinished</c> :204-209 refuses to eat) and opens the grip; past 0.6 the step fails at once. The
    /// safety runs again in <c>finally</c> and in <see cref="bodyRestore"/> (a timeout drops the finally), and A's Hunger
    /// goes back to its value from before the step, so later steps start from A's own.
    /// </summary>
    IEnumerator CannibalHoldStep()
    {
        var c = Character.localCharacter;
        var host = Host();
        if (host == null || c == null)
        {
            SetupSkip("no host");
            yield break;
        }
        // CharacterInteractible.cs:15 and UIPlayerNames.cs:41 read A's own setting.
        if (
            GameHandler.Instance.SettingsHandler.GetSetting<CannibalismSetting>().Value
            != OffOnMode.ON
        )
        {
            SetupSkip("A's game setting Cannibalism is off");
            yield break;
        }
        if (!host.data.cannibalismPermitted)
        {
            SetupSkip("the host does not permit cannibalism (its own Cannibalism setting is off)");
            yield break;
        }
        yield return ToHost(0.6f);
        if (!stepOk || stepSkip != null)
            yield break;
        host = Host();
        if (host == null)
        {
            SetupSkip("no host");
            yield break;
        }

        var aff = c.refs.afflictions;
        float before = aff.GetCurrentStatus(CannibalHungerType);
        // statusSum over 0.99 passes A out (CharacterAfflictions.cs:220), and a passed-out A sees no chicken (UIPlayerNames.cs:110).
        float sumAfter = aff.statusSum - before + CannibalHunger;
        if (sumAfter >= 0.99f)
        {
            SetupSkip(
                F(
                    $"raising Hunger to {CannibalHunger} would pass A out (statuses would sum {sumAfter:0.00})"
                )
            );
            yield break;
        }
        bool left = false;
        bodyRestore = () => CannibalRestore(c, left, before);
        try
        {
            // SetStatus, not AddStatus: the beach's own lit campfire gives everyone in its radius a no-hunger effect
            // (Campfire.cs:243-248), which refuses a rise (b62, r2).
            if (before < CannibalHunger)
                aff.SetStatus(CannibalHungerType, CannibalHunger);
            yield return null;
            yield return null;
            float raised = aff.GetCurrentStatus(CannibalHungerType);
            if (raised <= 0.71f)
            {
                SetupSkip(
                    F(
                        $"could not raise Hunger: {before:0.00} -> {raised:0.00} (can get hungry {aff.canGetHungry}, god mode {SandboxActions.GodMode}, {BodyState(c)})"
                    )
                );
                yield break;
            }

            // The name shows within 8 m and about 45 degrees of the camera (IsLookedAt.Update :36-49), and only then the
            // game turns the peer into a chicken. The step never sets isCannibalizable itself.
            LookAtPoint(host.Center);
            var custom = host.refs.customization;
            yield return WaitFor(() => custom.isCannibalizable, 3f);
            if (!custom.isCannibalizable)
            {
                // IsLookedAt hides the name of a blind or webbed character (:38-41).
                if (host.refs.afflictions.isStruggling || host.data.isBlind)
                    SetupSkip(
                        $"the host's name cannot show (webbed {host.refs.afflictions.isStruggling}, blind {host.data.isBlind}), so the game makes no chicken"
                    );
                else
                    Fail(CannibalState("the game never turned the host into a chicken", c, host));
                yield break;
            }

            Func<Vector3> torso = () => HostPart(host, BodypartType.Torso);
            yield return StepInToReach(left, torso, () => host.Head);
            LookAtPoint(host.Center);
            float past = PastArm(left, torso());
            if (past > 0f)
            {
                SetupSkip(F($"the host's torso is {past:0.00} m past a real arm's reach"));
                yield break;
            }
            yield return MoveTo(left, torso, 0.5f);
            if (!custom.isCannibalizable)
            {
                SetupSkip(CannibalState("the host turned human again before the grip", c, host));
                yield break;
            }
            yield return GripTo(left, 1f, 0.1f);

            // Every frame: the safety at 0.15, a hard abort past 0.6 (CharacterInteractible.GetEaten :183-192 kills).
            var interaction = Interaction.instance;
            float progress = 0f;
            float heldFrom = -1f;
            float end = Now + 2f;
            while (true)
            {
                bool held =
                    interaction != null
                    && ReferenceEquals(interaction.currentHeldInteractible, host.refs.interactible);
                progress = held ? interaction.constantInteractableProgress : 0f;
                if (held && heldFrom < 0f)
                    heldFrom = Now;
                if (progress > CannibalAbortAt)
                {
                    CannibalSafe(c, left, before);
                    Fail(F($"cannibal hold ran past {CannibalAbortAt} (progress {progress:0.00})"));
                    yield break;
                }
                if (progress >= CannibalSafeAt)
                    break;
                if (Now > end)
                {
                    CannibalSafe(c, left, before);
                    Fail(
                        CannibalState(
                            F(
                                $"the grip on the chicken did not hold it (progress {progress:0.00})"
                            ),
                            c,
                            host
                        )
                    );
                    yield break;
                }
                yield return null;
            }
            float heldFor = Now - heldFrom;
            float hungerAtHold = aff.GetCurrentStatus(CannibalHungerType);
            CannibalSafe(c, left, before);
            float safeAt = Now;
            yield return WaitFor(
                () =>
                    !custom.isCannibalizable
                    && !ReferenceEquals(
                        interaction.currentHeldInteractible,
                        host.refs.interactible
                    ),
                0.5f
            );
            bool human = !custom.isCannibalizable;
            bool released = !ReferenceEquals(
                interaction.currentHeldInteractible,
                host.refs.interactible
            );
            float hungerAfter = aff.GetCurrentStatus(CannibalHungerType);
            yield return Wait(Mathf.Max(0f, 1f - (Now - safeAt)));
            EndGlance();
            string note = F(
                $"chicken after the Hunger raise ({before:0.00} -> {raised:0.00}), held {heldFor:0.00} s; safety at progress {progress:0.00}: Hunger {hungerAtHold:0.00} -> {hungerAfter:0.00}, human again {human}, hold released {released}, host dead {host.data.dead}"
            );
            if (host.data.dead)
                Fail("the host died after the cannibal hold: " + note);
            else if (!human || !released)
                Fail("the safety did not end the hold: " + note);
            else
                stepNote = note;
        }
        finally
        {
            EndGlance();
            CannibalRestore(c, left, before);
        }
    }

    /// <summary>The safety, then A's Hunger back up to its value from before the step when that was under the chicken
    /// line (a hungrier A stays at <see cref="CannibalSafeHunger"/>, so the peer does not turn into a chicken again).</summary>
    void CannibalRestore(Character c, bool left, float before)
    {
        CannibalSafe(c, left, before);
        if (c == null || before >= UIPlayerNames.CANNIBAL_HUNGER_THRESHOLD)
            return;
        var aff = c.refs.afflictions;
        float now = aff.GetCurrentStatus(CannibalHungerType);
        if (now < before - 0.001f)
            aff.AddStatus(CannibalHungerType, before - now);
    }

    /// <summary>The safety, idempotent and without yields: the grip open and A's Hunger under the chicken line (and
    /// never above its value from before the step).</summary>
    void CannibalSafe(Character c, bool left, float before)
    {
        Script(left).Grip = 0f;
        if (c == null)
            return;
        var aff = c.refs.afflictions;
        float now = aff.GetCurrentStatus(CannibalHungerType);
        float target = Mathf.Min(CannibalSafeHunger, before);
        if (now > target)
            aff.SubtractStatus(CannibalHungerType, now - target);
    }

    /// <summary>What decides the chicken (UIPlayerNames.CanCannibalize :104-115, IsLookedAt.Update :36-49).</summary>
    static string CannibalState(string what, Character c, Character host)
    {
        var cam = MainCamera.instance != null ? MainCamera.instance.transform : null;
        float dist = cam != null ? Vector3.Distance(cam.position, host.Head) : -1f;
        float angle = cam != null ? Vector3.Angle(cam.forward, host.Head - cam.position) : -1f;
        return F(
            $"{what}: A Hunger {c.refs.afflictions.GetCurrentStatus(CannibalHungerType):0.00}, A conscious {c.data.fullyConscious}, host chicken {host.refs.customization.isCannibalizable}, camera {dist:0.0} m and {angle:0} deg from the host's head, interact held {c.input.interactIsPressed}, held {(Interaction.instance != null ? Label(Interaction.instance.currentHeldInteractible) : "no Interaction")}"
        );
    }
}
