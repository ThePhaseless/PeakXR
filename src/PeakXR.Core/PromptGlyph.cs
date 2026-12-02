namespace PeakXR.Core;

/// <summary>What the game's interact or hand prompt offers. In VR the game's own text shows (cue audit D10), so only
/// <see cref="Hold"/> is still drawn; the other values keep their slots for the self-test's queries.</summary>
public enum PromptVerb : byte
{
    None,

    /// <summary>PICKUP (Item.cs:680).</summary>
    Grab,

    /// <summary>OPEN (Luggage.cs:158, Backpack.cs:225).</summary>
    Open,

    /// <summary>CARRY a passed-out friend (CharacterInteractible.cs:35).</summary>
    Carry,

    /// <summary>DROP the friend you carry (CharacterInteractible.cs:27).</summary>
    Drop,

    /// <summary>EAT (CharacterInteractible.cs:31).</summary>
    Eat,

    /// <summary>Any other interaction, and a held item used on a friend (secondary prompt).</summary>
    Use,

    /// <summary>The climbing lunge (GUIManager.cs:397).</summary>
    Lunge,

    /// <summary>SETPITON while climbing with spikes (GUIManager.cs:1106-1110).</summary>
    Piton,

    /// <summary>Struggle out of a web (CharacterAfflictions.cs:803).</summary>
    Struggle,

    /// <summary>Keep holding: an <c>IInteractibleConstant</c> target (IInteractibleConstant.cs:5-7), whose ring fills
    /// with <c>Interaction.constantInteractableProgress</c> (Interaction.cs:57).</summary>
    Hold,
}
