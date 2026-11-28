using PeakXR.Core;
using UnityEngine;

namespace PeakXR.VR;

/// <summary>
/// Head-locked fade to black. Any system can request a fade level; the strongest request wins.
/// Used instead of hard cuts whenever the game moves or takes over the camera (comfort).
/// Rendering is done by the UI feature; requesters only call <see cref="Set"/> and <see cref="Clear"/>.
/// A one-shot holder that might never clear passes a safety timeout (<see cref="FadeHolds"/>).
/// </summary>
public static class VRFade
{
    private static readonly FadeHolds holds = new();

    /// <summary>0 = clear, 1 = black. The renderer eases toward this value.</summary>
    public static float Target => holds.Target(Time.unscaledTime);

    public static void Set(object owner, float alpha) => holds.Set(owner, alpha);

    /// <summary>A hold that lapses on its own after <paramref name="timeoutSeconds"/> (real time) unless set
    /// again or cleared first.</summary>
    public static void Set(object owner, float alpha, float timeoutSeconds) =>
        holds.Set(owner, alpha, Time.unscaledTime + timeoutSeconds);

    public static void Clear(object owner) => holds.Clear(owner);

    /// <summary>Who asks for the strongest fade right now, for logs and the self-test: each owner tied at the top by
    /// its text (a Unity object by its type name), sorted and joined by " + "; "none" when nothing holds.</summary>
    public static string Holder
    {
        get
        {
            holds.Strongest(Time.unscaledTime, holderScratch);
            if (holderScratch.Count == 0)
                return "none";
            if (holderScratch.Count == 1)
                return Name(holderScratch[0]);
            var names = new string[holderScratch.Count];
            for (int i = 0; i < names.Length; i++)
                names[i] = Name(holderScratch[i]);
            System.Array.Sort(names, System.StringComparer.Ordinal);
            return string.Join(" + ", names);
        }
    }

    private static readonly System.Collections.Generic.List<object> holderScratch = new();

    private static string Name(object owner) =>
        owner is Object ? owner.GetType().Name : owner.ToString();
}
