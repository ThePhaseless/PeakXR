using System.Collections;
using PeakXR.VR;

namespace PeakXR.Sandbox;

/// <summary>
/// vr.652 (#224): the two-client <c>feed-dagger-dwell</c> never set up, because the ritual dagger it spawns stands
/// upright and its centre sat 0.70 m over the ground, past the fetch's 0.5 m (MP run b50). Offline A is the master, so
/// it spawns the dagger the way that step does under <c>-mprole a-host</c> (<see cref="MpSpawnItem"/>: kinematic, upright,
/// 0.15 m over the ground), checks the fetch counts it as one this step spawned, and grabs it with the MP fetch's own
/// grip (<see cref="GrabWorld"/>). It proves the setup and the grab of an upright dagger; the exemption itself is
/// <see cref="PeakXR.Core.SelfTestChecks.FetchReachable"/>'s Core test, and the dwell at a friend's mouth needs the second client.
/// </summary>
internal sealed partial class SelfTestRunner
{
    IEnumerator SpawnedDaggerGrabStep()
    {
        yield return FreeHands();
        if (!stepOk)
            yield break;
        if (!MpSpawnItem(MpDagger, Flat(VRRig.Instance.Head.forward), out string note))
        {
            SetupSkip(note);
            yield break;
        }
        static bool Dagger(Item x) => x.name.StartsWith(MpDagger, System.StringComparison.Ordinal);
        yield return WaitFor(() => NearestGround(Dagger, null, 3f) != null, 3f);
        var dagger = NearestGround(Dagger, null, 3f);
        if (dagger == null)
        {
            SetupSkip("the spawned " + MpDagger + " did not show within 3 m");
            yield break;
        }
        string ground = GroundNote(dagger);
        if (!OnReachableGround(dagger, spawnedHere: true))
            Fail("the fetch would pass over the dagger it spawned: " + ground);
        else
        {
            // By id: the pickup destroys the ground dagger (Item.cs:620-623) and equips a new one (CharacterItems.cs:530).
            ushort id = dagger.itemID;
            yield return GrabWorld(dagger);
            var held = HeldItem();
            if (stepOk && (held == null || held.itemID != id))
                Fail(
                    $"the grip did not take the dagger (holding {(held != null ? held.name : "nothing")}); {ground}"
                );
            else if (stepOk)
                stepNote = "spawned upright and grabbed: " + ground;
        }
        // Nothing later fetches it, and a dagger left lying would be the next fetch's first reach. The drop is yet
        // another instance (CharacterItems.cs:360), so every ground dagger within 3 m goes, held or missed alike.
        yield return MpDropHeld();
        yield return Wait(1f);
        var at = Character.localCharacter.Center;
        var lying = new System.Collections.Generic.List<Item>();
        foreach (var x in Item.ALL_ITEMS)
        {
            if (
                x != null
                && x.itemState == ItemState.Ground
                && Dagger(x)
                && (x.Center() - at).sqrMagnitude < 9f
            )
                lying.Add(x);
        }
        foreach (var x in lying)
            Photon.Pun.PhotonNetwork.Destroy(x.gameObject);
    }
}
