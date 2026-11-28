using System;
using System.Numerics;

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

/// <summary>
/// The hold ring drawn beside the game's prompt for a held interaction, in units of its radius (x right, y up): an
/// empty track (<see cref="HoldRing"/>) and its fill (<see cref="HoldFill"/>).
/// </summary>
public static class PromptGlyph
{
    /// <summary>Radius of the hold glyph's track ring and of its fill.</summary>
    public const float HoldRadius = 0.7f;

    /// <summary>The empty track ring; the fill is drawn over it. Shared array: never modify.</summary>
    public static Vector2[] HoldRing { get; } = Circle(HoldRadius);

    /// <summary>
    /// The hold glyph's fill for <paramref name="progress"/> (0..1): an arc on the track ring from the top, clockwise,
    /// written into <paramref name="into"/> (allocation-free); returns its point count, 0 before any progress.
    /// </summary>
    public static int HoldFill(float progress, Vector2[] into)
    {
        float p = progress > 1f ? 1f : progress;
        if (!(p > 0f) || into.Length < 2)
            return 0;
        int n = Math.Max(2, (int)MathF.Round(1f + p * (into.Length - 1)));
        for (int i = 0; i < n; i++)
        {
            float a = MathF.PI * 0.5f - 2f * MathF.PI * p * i / (n - 1);
            into[i] = new Vector2(HoldRadius * MathF.Cos(a), HoldRadius * MathF.Sin(a));
        }
        return n;
    }

    private static Vector2[] Circle(float r)
    {
        var p = new Vector2[GlyphShape.MaxPoints];
        for (int i = 0; i < p.Length; i++)
        {
            float a = 2f * MathF.PI * i / (p.Length - 1);
            p[i] = new Vector2(r * MathF.Cos(a), r * MathF.Sin(a));
        }
        return p;
    }
}
