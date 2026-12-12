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
        yield return BoardByHand(kiosk, s => miss = s);
        string walked = F(
            $"from seat 2's spawn at {from:F1}, walked {FlatDistance(from, c.Center):0.0} m"
        );
        if (miss != null)
            Fail(walked + ": " + miss);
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
            stepNote = walked + "; " + stepNote;
    }
}
