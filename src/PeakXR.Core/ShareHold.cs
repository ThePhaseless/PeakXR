namespace PeakXR.Core;

/// <summary>
/// The front-turn share a held item shows (#221): its first measure, kept until the hold's inputs change (the item,
/// its grip, its drawn size). A book keeps it through every open and close: no re-measure once its covers settle, so
/// no ease and nothing the weld, angular-locked to the hand, would have to follow. Three rounds of weld-follow fixes
/// for a share re-measured mid-hold each added reds (round 5: the book turned 0-3.4 degrees of the 5-17 asked).
/// </summary>
public struct ShareHold
{
    float share;

    /// <summary>A share is kept.</summary>
    public bool Has { readonly get; private set; }

    /// <summary>Whether to measure now: only before the first share.</summary>
    public readonly bool Remeasure => !Has;

    /// <summary>Keeps <paramref name="measured"/> as the share when none is kept yet; a later measure changes
    /// nothing.</summary>
    public void Set(float measured)
    {
        if (Has)
            return;
        share = measured;
        Has = true;
    }

    /// <summary>The share shown: the kept one, the whole turn (1) before any.</summary>
    public readonly float Shown => Has ? share : 1f;
}
