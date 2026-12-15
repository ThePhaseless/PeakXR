using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Rig;
using PeakXR.VR;
using Photon.Pun;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// The friend dummy's block (<see cref="DummyFriend"/>): the two-client friend steps run against a second body in this
/// process, after every step that assumes a solo player.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>The dummy block: god mode off, scripted hands on, the steps, then the hands, the dummy and the body put
    /// back whether the steps passed, failed or timed out.</summary>
    IEnumerator DummySteps()
    {
        if (
            SelfTestFeature.Hold
            || (filter != null && (filter.Complete || !filter.MayMatchUnder(MpSteps.DummyPrefix)))
        )
            yield break;
        var c = Character.localCharacter;
        if (!VRSession.Active || c == null)
        {
            // Nothing set up, so nothing to tear down: the step records why (a flat launch the filter names, VR not
            // active, no character; VRStepRuns).
            yield return VRStep("dummy.spawn", 40f, DummySpawnCheck());
            yield break;
        }
        SandboxActions.SetGodMode(false);
        EmptyHotbar(c);
        SnapshotItems();
        BeginHands();
        yield return VRStep("dummy.spawn", 40f, DummySpawnCheck());
        // The ScriptedHandsStep teardown (SelfTestRunner.Hands.cs).
        yield return Guard(
            HandsRelease(),
            Now + 5f,
            e =>
                Plugin.Log.LogWarning(
                    $"[selftest] dummy teardown: {(e == null ? "timeout" : e.Message)}"
                )
        );
        EndHands();
        ClosePause();
        yield return Guard(DropHeld(), Now + 4f, _ => { });
        yield return Wait(0.3f);
        Safe("dummy.items", Despawn);
        Safe("dummy.sweep", SweepNewItems);
        Recover();
        Safe("dummy.despawn", DummyFriend.Despawn);
        Safe("dummy.restore", RestoreSocial);
        yield return Wait(0.5f);
    }

    /// <summary>A live dummy, spawning one 2 m ahead of the player when there is none. A dead one is despawned and
    /// replaced, never revived: the revive RPC writes reconnect data under the player's user id
    /// (Character.cs:1842-1864).</summary>
    static bool EnsureDummy(out string why)
    {
        why = null;
        var body = DummyFriend.Body;
        if (body != null && body.data.dead)
            DummyFriend.Despawn();
        if (DummyFriend.Active)
            return true;
        var c = Character.localCharacter;
        if (c == null)
        {
            why = "no local character";
            return false;
        }
        var forward = c.data.lookDirection_Flat;
        forward = forward.sqrMagnitude > 0.01f ? forward.normalized : Vector3.forward;
        if (
            !Physics.Raycast(
                c.Center + forward * 2f + Vector3.up,
                Vector3.down,
                out var hit,
                4f,
                HelperFunctions.terrainMapMask,
                QueryTriggerInteraction.Ignore
            )
        )
        {
            why = "no ground 2 m ahead";
            return false;
        }
        var at = hit.point + Vector3.up * 0.5f;
        var toA = c.Center - at;
        return DummyFriend.Spawn(at, Mathf.Atan2(toA.x, toA.z) * Mathf.Rad2Deg, out why);
    }

    /// <summary>dummy.spawn: the dummy stands as a friend (not local, owned, not a bot, the runner's host) while the
    /// player keeps its identity (local character, registration, global data), and its despawn leaves no trace.</summary>
    IEnumerator DummySpawnCheck()
    {
        var a = Character.localCharacter;
        if (a == null)
        {
            Fail("no character");
            yield break;
        }
        int count = Character.AllCharacters.Count;
        int actor = PhotonNetwork.LocalPlayer.ActorNumber;
        a.TryGetGlobalPlayerData(out var global);
        int exceptions = report.VanillaExceptions;
        if (!EnsureDummy(out var why))
        {
            Fail("the dummy did not spawn: " + why);
            yield break;
        }
        var d = DummyFriend.Body;
        var problems = new List<string>();
        void Identity(string when)
        {
            if (Character.localCharacter != a || !a.gameObject.activeInHierarchy)
                problems.Add(when + ": the player is no longer the active local character");
            if (!PlayerHandler.TryGetCharacter(actor, out var registered) || registered != a)
                problems.Add(when + ": PlayerHandler no longer returns the player");
        }

        Identity("spawned");
        if (!Character.AllCharacters.Contains(d))
            problems.Add("the dummy is not in AllCharacters");
        if (d.IsLocal || !d.photonView.IsMine || d.isBot)
            problems.Add($"dummy local {d.IsLocal}, mine {d.photonView.IsMine}, bot {d.isBot}");
        if (Host() != d)
            problems.Add("Host() is not the dummy");
        // It shares A's actor: a pose meant for A must not drive its arms.
        if (AvatarPoseDriver.Of(d) is { HasFreshPose: true })
            problems.Add("the dummy has a fresh pose");

        yield return WaitFor(() => d == null || (d.data.isGrounded && !d.data.passedOut), 3f);
        if (d == null)
        {
            Fail("the dummy vanished: " + string.Join("; ", problems));
            yield break;
        }
        if (!d.data.isGrounded || d.data.passedOut)
            problems.Add($"dummy grounded {d.data.isGrounded}, passed out {d.data.passedOut}");
        if (d.input.movementInput != Vector2.zero)
            problems.Add($"the dummy reads input {d.input.movementInput}");
        if (!RigDriver.ViewOnBody)
            problems.Add("the view left the player's body");
        // The dummy's Start methods (IsMine branches) and any pose through the shared actor have run by now.
        yield return Wait(1f);
        Identity("idle");
        if (AvatarPoseDriver.Of(d) is { HasFreshPose: true })
            problems.Add("idle: the dummy has a fresh pose");
        yield return ShotNow("dummy");

        DummyFriend.Despawn();
        if (Character.AllCharacters.Contains(d) || Host() != null)
            problems.Add("the dummy is still listed after the despawn");
        // Unity destroys at the end of the frame; one more frame for Character.OnDestroy and CharacterData.OnDestroy.
        yield return WaitFor(() => d == null, 1f);
        yield return null;
        if (d != null)
            problems.Add("the dummy was not destroyed");
        else if (DummyFriend.Leaving != null)
            problems.Add("the CharacterData guard did not run");
        Identity("despawned");
        if (Character.AllCharacters.Count != count)
            problems.Add($"AllCharacters {Character.AllCharacters.Count}, was {count}");
        if (!a.TryGetGlobalPlayerData(out var after) || after != global)
            problems.Add("the player's global data is gone");
        int thrown = report.VanillaExceptions - exceptions;
        if (thrown > 0)
            problems.Add($"{thrown} vanilla exceptions");

        if (problems.Count > 0)
            Fail(string.Join("; ", problems));
        else
            Note(
                "spawned as a friend, player kept; despawn: out of the list at once, destroyed, guard ran, registry intact, no new vanilla exceptions"
            );
    }
}
