using System.Collections;
using PeakXR.UI.Lobby;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// vr.653 (#96): the two-client <c>board</c> step on one client. A starts where it spawns when B hosts (seat 2,
/// <c>SpawnPoint.GetSpawnPoint</c>, SpawnPoint.cs:16-19), walks to the kiosk as <c>board</c> does and boards by hand
/// through the same <see cref="BoardByHand"/>, the card on the kiosk's pad with the kiosk's <c>StartGame</c> stubbed
/// (<see cref="SelfTestStartGamePatch"/>). It proves the stand spot and the card's reach on foot; a walk that stalls
/// here, with no B in the room, is not B in the way. The start into a real host needs the second client.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>The deepest stoop (m) vr.653 takes for a bend to the counter: the reds it is there for need 0.16-0.22.
    /// A card slot that needs more sits too low to use standing.</summary>
    const float KioskStoopMost = 0.35f;

    IEnumerator KioskWalkCardStep()
    {
        var kiosk = FindAnyObjectByType<AirportCheckInKiosk>();
        var c = Character.localCharacter;
        if (
            kiosk == null
            || c == null
            || UILobbyFeature.Settings == null
            || PassCard.Instance == null
        )
        {
            stepSkip = "no kiosk, character or boarding card here";
            yield break;
        }
        var spawn = SpawnPoint.GetSpawnPoint(2);
        if (!SandboxActions.Warp(c, CentreOver(c, spawn.transform.position + Vector3.up * 0.1f)))
        {
            SetupSkip("could not warp to seat 2's spawn");
            yield break;
        }
        warpedForProp = true;
        yield return WaitFor(() => !c.warping, 3f);
        yield return Wait(1.5f);
        // The pass as a card in the free hand, as vr.623 (#275), and the kiosk's start stubbed.
        PinPassInHand(true);
        SelfTestStartGamePatch.Calls = 0;
        SelfTestStartGamePatch.Stub = true;
        var from = c.Center;
        yield return MpWalkPlanned(() => kiosk.transform.position, 1.6f, 15f, 6);
        string miss = null;
        int insertsBefore = PassCard.Instance.Inserts;
        yield return Sampled(BoardByHand(kiosk, s => miss = s), StoopWithCard);
        string walked = F(
            $"from seat 2's spawn at {from:F1}, walked {FlatDistance(from, c.Center):0.0} m"
        );
        if (miss != null)
            Fail(walked + ": " + miss);
        else if (headDrop > KioskStoopMost)
            Fail(
                F(
                    $"{walked}: the card only reached the kiosk with the head {headDrop:0.00} m down, past a bend to a counter ({KioskStoopMost:0.00} m)"
                )
            );
        // The count first: a loading flag left on reads as a start with no StartGame call at all.
        else if (SelfTestStartGamePatch.Calls != 1)
            Fail(F($"{walked}: StartGame reached {SelfTestStartGamePatch.Calls} times, not once"));
        // No free hand for the card (the pointer hand pinned, or both busy): the laser started it, the card never ran.
        else if (PassCard.Instance.Inserts == insertsBefore)
            SetupSkip(
                walked
                    + ": the card took no hand (laser pressed Start), so the card path did not run"
            );
        else
            stepNote = F(
                $"{walked}; {stepNote}; bent {headLean.magnitude:0.00} m in and {headDrop:0.00} m down, {ScaleNote()}"
            );
    }

    /// <summary>
    /// One frame of the head bending after the card hand, as a player bends to a counter at the end of their arm: in over
    /// it (<see cref="LeanToFollow"/>), then down (<see cref="StoopToFollow"/>). The walk cannot close that gap: in the reds at world scale 1.10 the body stood against
    /// the kiosk with the eye 0.5 m to its side, the card hand 0.84-0.92 m out and 0.45-0.60 m under the eye (b62). The
    /// reach limit stays a player's 1 m.
    /// </summary>
    void StoopWithCard()
    {
        var card = PassCard.Instance;
        if (card != null && card.Hand >= 0)
        {
            LeanToFollow(card.Hand == 0);
            StoopToFollow(card.Hand == 0);
        }
    }

    /// <summary>The farthest out on the level (m) the card hand goes before the head comes in after it: from there a stoop
    /// of a few centimetres closes the rest.</summary>
    const float CounterReach = 0.85f;

    /// <summary>The farthest in (m) a bend to the counter takes the head with the feet where they are: under
    /// <c>Locomotion.LeanRadius</c> (0.35), past which the body steps after it at once.</summary>
    const float CounterLeanMost = 0.3f;

    /// <summary>One frame of the head leaning in level, at 1 m/s, after a hand out past <see cref="CounterReach"/>. The open pass
    /// blocks the stick (A/MenuWindow.cs:21), and from 0.5 m off the kiosk's face the card hand ends 0.97 to 1.07 m out:
    /// going straight down closes none of that (b66).</summary>
    void LeanToFollow(bool left)
    {
        var outward = Script(left).Position - ScriptedEye();
        outward.y = 0f;
        float past = outward.magnitude - CounterReach;
        if (past <= 0f)
            return;
        headLean = Vector3.ClampMagnitude(
            headLean + outward.normalized * Mathf.Min(past, Time.unscaledDeltaTime),
            CounterLeanMost
        );
    }
}
