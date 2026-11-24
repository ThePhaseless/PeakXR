using System.Collections.Generic;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Locomotion;

/// <summary>
/// Friend contact: another character's body touching the local one is an outside force, so a friend's
/// lean-in, a crowd at a rope or someone standing on the player moves body and view together and is never walked back
/// (<see cref="LocomotionInput.MarkOutside"/>: an impulse when short, a steady force when it lasts). The local
/// character's parts subscribe to the game's public <c>Bodypart.collisionEnterAction</c> and
/// <c>collisionStayAction</c> (decomp: Bodypart.cs:55-57), which the part invokes only for colliders outside its own
/// root (Bodypart.cs:239-255); the game combines its own handler the same way (CharacterGrabbing.cs:39). The test is
/// a null check and one <c>TryGetComponent</c>, with no allocation.
/// </summary>
internal sealed class FriendContact : MonoBehaviour
{
    private static readonly System.Action<Collision> OnContact = Contact;

    private readonly List<Bodypart> parts = new();
    private Character subscribed;

    private void Update()
    {
        // Subscribed only while VR runs: leaving VR unsubscribes, starting it subscribes.
        var c = VRSession.Active ? Character.localCharacter : null;
        if (c == subscribed && (c == null || parts.Count > 0))
            return;
        Unsubscribe();
        // The part list is empty only before CharacterRagdoll.Awake registers every part at once
        // (CharacterRagdoll.cs:40-46): wait for it rather than subscribe to none.
        if (c == null || c.refs.ragdoll == null || c.refs.ragdoll.partList.Count == 0)
            return;
        foreach (var part in c.refs.ragdoll.partList)
        {
            if (part == null)
                continue;
            part.collisionEnterAction += OnContact;
            part.collisionStayAction += OnContact;
            parts.Add(part);
        }
        subscribed = c;
    }

    private void OnDestroy() => Unsubscribe();

    private void Unsubscribe()
    {
        foreach (var part in parts)
        {
            if (part == null)
                continue;
            part.collisionEnterAction -= OnContact;
            part.collisionStayAction -= OnContact;
        }
        parts.Clear();
        subscribed = null;
    }

    /// <summary>A contact whose rigidbody carries a <see cref="Bodypart"/>: another character's, since the part skips
    /// its own root.</summary>
    private static void Contact(Collision collision)
    {
        if (!VRSession.Active)
            return;
        var body = collision.rigidbody;
        if (body != null && body.TryGetComponent<Bodypart>(out _))
            LocomotionInput.MarkOutside(contact: true);
    }
}
