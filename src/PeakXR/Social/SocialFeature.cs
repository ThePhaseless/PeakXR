using PeakXR.Framework;
using PeakXR.Interact;
using PeakXR.VR;

namespace PeakXR.Social;

/// <summary>
/// <c>interact.social</c>: player-to-player interactions by hand. Grip a friend to help them up, carry or drop
/// them, open their pack from behind or pluck thorns and arrows (yours too); hold food at their mouth to feed
/// them; shake free of webs; grasp haptics; and a guard so a grip cannot speed up giving up while passed out.
/// Targets come from hand proximity, actions from the game's own interact, reach and use-on-friend paths.
/// </summary>
public sealed class SocialFeature : Feature
{
    public override string Id => "interact.social";

    // After interact.physical (10), before inventory.vr (20): a grip on a friend wins over a nearby body slot.
    public override int Order => 15;

    protected internal override void Install()
    {
        SocialConfig.Bind(Plugin.Settings);
        // Optional: a renamed overload must not roll back the feature, KickMode then reads the public one.
        try
        {
            SocialHands.RunSettingValue = GameMember.Delegate<System.Func<string, bool, int>>(
                typeof(RunSettings),
                "GetValue",
                [typeof(string), typeof(bool)]
            );
        }
        catch (System.Exception e)
            when (e is System.MissingMethodException or System.ArgumentException)
        {
            SocialHands.RunSettingValue = null;
        }
        Patch(typeof(SocialPatches.SampleFirst));
        Patch(typeof(SocialPatches.SampleTick));
        Patch(typeof(SocialPatches.SampleLast));
        Patch(typeof(SocialPatches.Raycasts));
        Patch(typeof(SocialPatches.HandPick));
        Patch(typeof(SocialPatches.ThornHover));
        Patch(typeof(SocialPatches.PackPick));
        Patch(typeof(SocialPatches.CarryDropsPack));
        Patch(typeof(SocialPatches.FeedAngle));
        Patch(typeof(SocialPatches.Grasp));
        UI.Affordances.Affordance.ReasonContext = SocialHands.RefusalContext;
        GripHooks.Register(SocialHands.Instance);
        // After every extension, whatever the feature order: a body slot at the hand outranks a reach past it.
        GripHooks.Register(SocialHands.ReachOutExtension, last: true);
        // Tick only runs in VR (SocialPatches.IsLocal), so the grips it would clear are cleared when VR stops.
        VRSession.Stopped += SocialHands.Instance.Reset;
    }
}
