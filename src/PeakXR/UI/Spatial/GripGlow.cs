using System;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.VR;
using Zorro.Core;

namespace PeakXR.UI.Spatial;

/// <summary>
/// What a free hand's grip would take glows before the grip, through the game's own highlight: <c>HoverEnter</c> /
/// <c>HoverExit</c> of the target (Item.cs:1145-1163: <c>_Interactable</c> on mainRenderer and addtlRenderers; Luggage,
/// kiosks, fuses and FakeItem have their own). Vanilla lights only its one hover (GUIManager.OnInteractChange,
/// GUIManager.cs:1057-1069), so a second hand's target never lit. The target is
/// <see cref="PhysicalInteraction.GripPreview"/>, the grip's own decision up to its press, so what glows is what the grip
/// takes (issue #13). A target the game itself has lit stays the game's to turn off; when the game turns one of ours
/// off, it is lit again. A hover of the head's look that no grip would take is dark (#429).
/// The order: <c>Interaction</c> (600) picks, <c>GUIManager</c> (no order attribute) lights that pick in the next frame,
/// and the SpatialRuntime calling this (31200) runs last. So the glow is judged against what GUIManager has lit
/// (<see cref="GameLit"/>), never against <c>Interaction.currentHovered</c>, which is a frame ahead of it, and is
/// corrected in the same frame. Where Unity does not honour the order of a component from a runtime-loaded assembly, the
/// same rule is right one frame later. Runs before ui.affordance (31300), so a red refusal tint is applied over the glow
/// and restores it after. Local presentation only.
/// </summary>
internal sealed class GripGlow
{
    /// <summary><c>GUIManager.currentInteractable</c> (GUIManager.cs:300, internal getter), resolved in Install: the
    /// target the game last called <c>HoverEnter</c> on.</summary>
    internal static Func<GUIManager, IInteractible> GameLit;

    private readonly IInteractible[] lit = new IInteractible[2];
    private IInteractible lastShown;

    /// <summary>The glow the game put on <see cref="lastShown"/> is held off: no grip takes it.</summary>
    private bool muted;

    /// <summary>What a closed head-aimed grip takes or took: it keeps its glow while that fist stays closed (a campfire
    /// after its hold). Once the game has acted on the interact, the fist takes nothing else.</summary>
    private IInteractible gripped;
    private bool wasReady;

    private static IInteractible Shown =>
        GUIManager.instance != null ? GameLit(GUIManager.instance) : null;

    public void Tick()
    {
        var c = Character.localCharacter;
        if (!VRSession.Active || c == null)
        {
            Release();
            return;
        }
        var shown = Shown;
        bool shownMoved = !ReferenceEquals(shown, lastShown);
        lastShown = shown;
        // The game has just lit the new one.
        if (shownMoved)
            muted = false;
        for (int i = 0; i < 2; i++)
            Set(i, PhysicalInteraction.GripPreview(i == 0), shown, shownMoved);
        // Noted until the pass that spends the interact: that pass's pick is the one it acted on.
        if (!PhysicalInteraction.HeadGripRuns)
            gripped = null;
        else if (wasReady)
            gripped = PhysicalInteraction.HeadPick;
        wasReady = PhysicalInteraction.InteractReady;
        Mute(shown);
    }

    public void Release()
    {
        var shown = Shown;
        Set(0, null, shown, false);
        Set(1, null, shown, false);
        if (muted && ReferenceEquals(shown, lastShown) && shown.UnityObjectExists())
            shown.HoverEnter();
        muted = wasReady = false;
        lastShown = gripped = null;
    }

    private void Mute(IInteractible shown)
    {
        if (!shown.UnityObjectExists())
            return;
        var interaction = Interaction.instance;
        bool settled = interaction != null && ReferenceEquals(shown, interaction.currentHovered);
        // Only a plain look: a running hold, a pending pickup, a gesture's target or a grip on the head's pick keeps
        // its glow.
        bool looked =
            ReferenceEquals(shown, PhysicalInteraction.HeadPick)
            && !ReferenceEquals(shown, PhysicalInteraction.GrabTarget)
            && !(interaction != null && ReferenceEquals(shown, interaction.currentHeldInteractible))
            && !ReferenceEquals(shown, gripped);
        bool takeable =
            !looked
            || ReferenceEquals(shown, lit[0])
            || ReferenceEquals(shown, lit[1])
            || PhysicalInteraction.HeadPickTakeable;
        bool off = GripIntent.HeadGlowOff(settled, takeable, muted);
        if (off == muted)
            return;
        muted = off;
        if (off)
            shown.HoverExit();
        else
            shown.HoverEnter();
    }

    private void Set(int slot, IInteractible next, IInteractible shown, bool shownMoved)
    {
        var was = lit[slot];
        if (ReferenceEquals(was, next))
        {
            // The game's hover just left it (its HoverExit turned the glow off): light it again.
            if (
                next != null
                && shownMoved
                && !ReferenceEquals(next, shown)
                && next.UnityObjectExists()
            )
                next.HoverEnter();
            return;
        }
        lit[slot] = next;
        if (
            was.UnityObjectExists()
            && !ReferenceEquals(was, shown)
            && !ReferenceEquals(was, lit[1 - slot])
        )
            was.HoverExit();
        if (next.UnityObjectExists())
            next.HoverEnter();
    }
}
