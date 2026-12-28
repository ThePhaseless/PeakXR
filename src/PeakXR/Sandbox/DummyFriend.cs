using System;
using System.Collections;
using System.Reflection;
using HarmonyLib;
using PeakXR.Framework;
using PeakXR.Interact;
using Photon.Pun;
using Photon.Voice.Unity;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// A second player body with no second account, so the player's side of every friend interaction runs on one machine:
/// the self-test's friend steps, and any feature that needs a friend to practise on offline. Whoever spawns one calls
/// <see cref="PatchOnce"/> in its Install first; the patches below do nothing without a dummy. The body is the game's
/// own <c>Character</c> prefab, owned by the local actor (<c>IsMine</c>) but never <see cref="Character.localCharacter"/>,
/// so it reads no input and runs the friend's own owner code; the patches keep it out of the player's identity
/// (registration, voice, global data). In the comments, A is the player and B the friend.
/// </summary>
internal static class DummyFriend
{
    static readonly Type[] Patches =
    {
        typeof(DummyRegisterPatch),
        typeof(DummyVoicePatch),
        typeof(DummyDataPatch),
        typeof(DummyConsumePatch),
        typeof(DummyPackViewPatch),
        typeof(DummyClimbPatch),
    };

    // Its own Harmony, as SelfTestProgressGuard's: a feature's rollback must not take the patches from the next one.
    static readonly Harmony harmony = new(MyPluginInfo.PLUGIN_GUID + ".dummy-friend");
    static bool patched;

    // Character.characterName's private setter (Character.cs:278).
    static Action<Character, string> setName;

    /// <summary>Applies every <see cref="Patches"/> class once, whichever feature installs first. Throws (and leaves
    /// none applied) when a target is missing.</summary>
    internal static void PatchOnce()
    {
        if (patched)
            return;
        try
        {
            setName = GameMember.Delegate<Action<Character, string>>(
                typeof(Character),
                "set_characterName"
            );
            foreach (var patch in Patches)
                harmony.CreateClassProcessor(patch).Patch();
        }
        catch
        {
            harmony.UnpatchSelf();
            throw;
        }
        patched = true;
    }

    /// <summary>The dummy's body, or null.</summary>
    public static Character Body { get; private set; }

    public static bool Active => Body != null;

    /// <summary>The dummy plays a player who keeps the climb button held (<see cref="DummyClimbPatch"/>).</summary>
    internal static bool HoldsClimb;

    /// <summary>Set only inside <see cref="Spawn"/>'s <c>Instantiate</c>, where <c>Character.Awake</c> runs.</summary>
    internal static bool Spawning;

    /// <summary>The dummy's data on its way out, which <see cref="DummyDataPatch"/> keeps from removing A's entry and
    /// then clears (the clear proves the guard ran).</summary>
    internal static CharacterData Leaving;

    /// <summary>Spawns the dummy at <paramref name="at"/> facing <paramref name="yaw"/>; false with
    /// <paramref name="why"/> when the game refused. Prompts call it <paramref name="name"/>, or by the player's own
    /// name when null.</summary>
    public static bool Spawn(Vector3 at, float yaw, out string why, string name = null)
    {
        why = null;
        // Unpatched, the new body would take the player's registration and voice.
        if (!patched)
        {
            why = "the dummy's patches are not applied";
            return false;
        }
        // Character.Awake makes any IsMine body the local character (Character.cs:332-336); put the player back before
        // a frame runs.
        var keep = Character.localCharacter;
        GameObject go;
        try
        {
            Spawning = true;
            go = PhotonNetwork.Instantiate("Character", at, Quaternion.Euler(0f, yaw, 0f), 0);
        }
        catch (Exception e)
        {
            why = $"{e.GetType().Name}: {e.Message}";
            return false;
        }
        finally
        {
            Spawning = false;
            Character.localCharacter = keep;
        }
        var body = go != null ? go.GetComponent<Character>() : null;
        if (body == null)
        {
            why = "Instantiate returned no Character";
            if (go != null)
                PhotonNetwork.Destroy(go);
            return false;
        }
        // Spawned from the runner's coroutine, after Update, the dummy meets this frame's LateUpdates before Unity starts
        // its Character and CharacterInteractible (neither has a LateUpdate): its voice handler then reads a null
        // refs.head (CharacterVoiceTransformProvider.GetTarget; set only in Character.Start, Character.cs:502) and A's
        // interact ray reads a null CharacterInteractible.character (set only in its Start, CharacterInteractible.cs:14,
        // read at :128). Both starts are idempotent (Character.cs:498 `started`; a plain assignment), so Unity's own
        // later call changes nothing.
        body.Start();
        if (body.refs.interactible != null)
            body.refs.interactible.character = body;
        // The object's own name stays: Character.Awake (:337) and Start (:503) both set it, and nothing reads it.
        if (name != null)
            body.StartCoroutine(KeepName(body, name));
        body.data.lookValues = new Vector2(yaw, 0f);
        Body = body;
        return true;
    }

    /// <summary>Every frame, because <c>Character.Awake</c> writes the owner's name, the player's, from platform
    /// callbacks (Character.cs:338-352) that may answer after the spawn. Ends with the body.</summary>
    static IEnumerator KeepName(Character body, string name)
    {
        while (body != null)
        {
            if (body.characterName != name)
                setName(body, name);
            yield return null;
        }
    }

    /// <summary>Webs the dummy, which must be there; false when the game refused.</summary>
    public static bool Web() =>
        // tools/MpObserver/Observer.cs:904-911.
        Body.refs.afflictions.AddStatus(CharacterAfflictions.STATUSTYPE.Web, 0.6f);

    /// <summary>Passes the dummy out, which must be there and awake; false when its statuses will not keep it down.
    /// <paramref name="hungry"/>: Hunger alone did it, not the Injury that fills in for a refused one.</summary>
    public static bool PassOut(out bool hungry)
    {
        // Observer.cs:882-903, on the dummy: the game's PassOut command starves and passes out the local
        // character (Character.cs:1025-1030, CharacterAfflictions.cs:1420-1423). Injury fills a refused Hunger.
        var afflictions = Body.refs.afflictions;
        afflictions.AddStatus(CharacterAfflictions.STATUSTYPE.Hunger, 1f);
        hungry = afflictions.statusSum >= 1f;
        if (!hungry)
            afflictions.AddStatus(CharacterAfflictions.STATUSTYPE.Injury, 1f);
        Body.refs.view.RPC("RPCA_PassOut", RpcTarget.All);
        return afflictions.statusSum >= 1f;
    }

    /// <summary>Wakes the dummy, which must be there; false when it was dead and is despawned instead.</summary>
    public static bool Wake()
    {
        // Never the revive RPC: it writes reconnect data under the player's user id (Character.cs:1842-1864).
        // Cleared statuses let the owner un-pass itself 3 s on (Character.cs:577-583).
        Body.refs.afflictions.ClearAllStatus(excludeCurse: false, excludePetrify: false);
        if (!Body.data.dead)
            return true;
        Despawn();
        return false;
    }

    /// <summary>Drops any carry, takes the body out of <see cref="Character.AllCharacters"/> at once (so no scan picks
    /// it in the frame before Unity destroys it), then destroys it. Never throws.</summary>
    public static void Despawn()
    {
        var body = Body;
        if (body == null)
        {
            Body = null;
            return;
        }
        Body = null;
        try
        {
            // Drops the dummy from A's carry or drops what it carries (Character.cs:412-421).
            body.BreakCharacterCarrying();
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning("[sandbox] dummy carry break: " + e.Message);
        }
        // Character.OnDestroy's own Remove (Character.cs:306-308) is then a no-op.
        Character.AllCharacters.Remove(body);
        try
        {
            Leaving = body.data;
            PhotonNetwork.Destroy(body.gameObject);
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning("[sandbox] dummy destroy: " + e.Message);
        }
    }
}

/// <summary>Keeps the dummy from replacing the player in <c>PlayerHandler</c>'s actor map: <c>RegisterCharacter</c>
/// keys by owner actor and deactivates the character already there (decomp Assembly-CSharp/PlayerHandler.cs:169-185).</summary>
[HarmonyPatch]
static class DummyRegisterPatch
{
    static MethodBase TargetMethod() =>
        GameMember.Method(typeof(PlayerHandler), "RegisterCharacter", new[] { typeof(Character) });

    static bool Prefix() => !DummyFriend.Spawning;
}

/// <summary>
/// A dummy that holds the climb button (<see cref="DummyFriend.HoldsClimb"/>) takes hold of the wall again by the game's
/// own rule: <c>CharacterClimbing.Update</c> (CharacterClimbing.cs:101) already runs on this owned body and tries a grab
/// whenever it is off the wall (<c>TryToStartWallClimb</c>, :549), but casts from the one <c>MainCamera</c>, which is A's.
/// For that call the camera stands where the dummy's own flat camera would (MainCameraMovement.cs:299, :315-326), along
/// its own look.
/// </summary>
[HarmonyPatch]
static class DummyClimbPatch
{
    /// <summary>MainCameraMovement.GetHeadOffset's settled value.</summary>
    const float HeadOffset = -0.5f;

    static MethodBase TargetMethod() => GameMember.Method(typeof(CharacterClimbing), "Update");

    static void Prefix(CharacterClimbing __instance, out CameraSwap __state)
    {
        __state = default;
        var body = DummyFriend.Body;
        if (!DummyFriend.HoldsClimb || body == null || body.refs.climbing != __instance)
            return;
        // What the held button writes (Character.cs:1239-1242).
        body.data.sincePressClimb = 0f;
        __state = CameraSwap.Begin(
            // Character.GetCameraPos (Character.cs:1398, internal).
            body.refs.ragdoll.partDict[BodypartType.Head]
                .transform.TransformPoint(Vector3.up + Vector3.forward * HeadOffset),
            Quaternion.LookRotation(body.data.lookDirection)
        );
    }

    static Exception Finalizer(Exception __exception, CameraSwap __state) =>
        CameraSwap.Restore(__exception, __state);
}

/// <summary>Keeps the player's recorder in voice: <c>Character.Awake</c> hands an IsMine body's recorder to
/// <c>LocalPlayerAssigned</c> (Character.cs:335, VoiceClientHandler.cs:66).</summary>
[HarmonyPatch]
static class DummyVoicePatch
{
    static MethodBase TargetMethod() =>
        GameMember.Method(
            typeof(VoiceClientHandler),
            "LocalPlayerAssigned",
            new[] { typeof(Recorder) }
        );

    static bool Prefix() => !DummyFriend.Spawning;
}

/// <summary>Keeps A's global data: <c>CharacterData.OnDestroy</c> removes its owner's entry (CharacterData.cs:582-585),
/// and the dummy's owner is A.</summary>
[HarmonyPatch]
static class DummyDataPatch
{
    static MethodBase TargetMethod() => GameMember.Method(typeof(CharacterData), "OnDestroy");

    static bool Prefix(CharacterData __instance)
    {
        if (!ReferenceEquals(__instance, DummyFriend.Leaving))
            return true;
        DummyFriend.Leaving = null;
        return false;
    }
}

/// <summary>
/// Splits a feed's <c>Consume</c> the way two clients run it. The fed item keeps the dummy as
/// <c>overrideHolderCharacter</c> while consuming (Character.cs:1700-1711), and in two clients that override exists
/// only on B, so <c>Consume</c> (Item.cs:1095-1122) stamps B's <c>lastConsumedItem</c> there and, on A, empties A's
/// slot. In one process both run on one item: this writes B's line, clears the override, and lets the original run as
/// on A's machine.
/// </summary>
[HarmonyPatch]
static class DummyConsumePatch
{
    static MethodBase TargetMethod() =>
        GameMember.Method(typeof(Item), "Consume", new[] { typeof(int) });

    static void Prefix(Item __instance)
    {
        var body = DummyFriend.Body;
        if (body == null || !ReferenceEquals(__instance.overrideHolderCharacter, body))
            return;
        body.data.lastConsumedItem = Time.time;
        __instance.overrideHolderCharacter = null;
    }
}

/// <summary>
/// Shows the dummy's worn pack as a second client shows a friend's: <c>CharacterBackpackHandler.LateUpdate</c> hides
/// it on a body this client owns (<c>photonView.IsMine</c>, CharacterBackpackHandler.cs:66-77), and the dummy is owned
/// here, so a grip or a laser on its pack found nothing drawn (dummy.pack: the hold ended Occupied, #411). That hide of
/// the dummy's worn pack becomes the show the game makes for a friend's body; <c>SetViewActive</c> does nothing while
/// the view already is as asked (BackpackOnBackVisuals.cs:40-50), so the pack is shown once, not every frame.
/// </summary>
[HarmonyPatch]
static class DummyPackViewPatch
{
    static MethodBase TargetMethod() =>
        GameMember.Method(typeof(BackpackOnBackVisuals), "SetViewActive", new[] { typeof(bool) });

    static void Prefix(BackpackOnBackVisuals __instance, ref bool active)
    {
        var body = DummyFriend.Body;
        if (
            !active
            && body != null
            && Social.SocialHands.WearsPack(body)
            && ReferenceEquals(body.refs.backpackHandler.activeBackpackVisuals, __instance)
        )
            active = true;
    }
}
