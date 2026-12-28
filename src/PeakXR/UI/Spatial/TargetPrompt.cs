using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.Interact;
using PeakXR.Interact.Physical;
using PeakXR.Interact.Tools;
using PeakXR.Social;
using PeakXR.UI.Affordances;
using PeakXR.UI.Common;
using PeakXR.UI.HandWidgets;
using PeakXR.VR;
using TMPro;
using UnityEngine;
using Zorro.Core;
using Zorro.Settings;

namespace PeakXR.UI.Spatial;

/// <summary>
/// U1: the interact prompt as a plate at the thing it is about (<see cref="HintSlot.Target"/>), in the game's own words.
/// <c>GUIManager.RefreshInteractablePrompt</c> (A/GUIManager.cs:1071) writes them into <c>interactName</c> and
/// <c>interactPromptPrimary/Secondary/Hold</c> (:84-92) for <c>Interaction.currentHovered</c> (A/Interaction.cs:15). While
/// the plate stands in for those widgets they wait in a box at alpha 0, still active, so the game and its localisation keep
/// writing them.
/// While <c>Interaction.currentHeldInteractible</c> is set, that is the target, and the plate shows the hold's progress as
/// its bar. A pocketed piton's cast (<see cref="HandPiton"/>) shows its bar at the rock. What has no thing in the world has
/// a plate too: the web struggle (<c>strugglePrompt</c>, :100, shown from A/CharacterAfflictions.cs:803) stands ahead under
/// the gaze, the lunge (<c>interactPromptLunge</c>, :94, set at :397) at the wall hold.
/// A plain pickup gets its plate only with a name to show (<see cref="TargetNameRule"/>), and only while the grip would
/// take it, for <see cref="TakeSeconds"/>: a hand that sweeps past raises none. Without it there is the game's glow alone
/// (<see cref="GripGlow"/>, ticked by <see cref="SpatialRuntime"/> apart from this prompt, so <c>UI.TargetPrompt</c> off
/// keeps it). A lunge or struggle prompt that appears also ticks its hand and plays the notice.
/// </summary>
internal sealed class TargetPrompt
{
    /// <summary>How long the grip must have been able to take a plain pickup before its plate comes up.</summary>
    internal const float TakeSeconds = 0.3f;

    /// <summary>Where the struggle's plate stands: metres ahead, and degrees above the gaze.</summary>
    internal const float StruggleDistance = 1f;
    internal const float StruggleRaise = -20f;

    private const string Grip = "[Grip]";
    private const string GripHold = "[Grip] hold";

    private static readonly List<TMP_Text> Texts = new();
    private static bool? socialActive;

    private readonly SpatialBox box = new("PeakXR_TargetPrompt");
    private TMP_Text lungeText,
        struggleText;

    private IInteractible target;
    private bool holding;
    private float radius;

    /// <summary>Since when no grip would take the target.</summary>
    private float untakenAt;

    // What the plate reads, and what it was made of: a new string only when one of them changes.
    private string line,
        title,
        how,
        feed;
    private bool pickup,
        feedLeft;

    private string pitonText;
    private bool lungeShown,
        pitonShown,
        struggleShown;

    /// <summary>Puts the game's widgets back on the HUD. The plate fades once nobody asks for it.</summary>
    public void Release()
    {
        box.Restore();
        Clear();
    }

    public void Forget()
    {
        box.Forget();
        Clear();
    }

    private void Clear()
    {
        lungeText = struggleText = null;
        target = null;
        line = title = how = feed = pitonText = null;
        // So the next hand prompt ticks again.
        lungeShown = pitonShown = struggleShown = false;
    }

    public void Tick(GUIManager gui, RectTransform hudRoot, VRRig rig)
    {
        var c = Character.localCharacter;
        if (c == null)
            return;
        if (!box.Holding)
        {
            Grab(gui, hudRoot);
            if (!box.Holding)
                return;
        }
        Hands(gui, c, rig);
        Resolve(gui, c);

        bool casting =
            HandWidgetsRuntime.Progress(out var source, out float fraction)
            && source == ProgressSource.ClimbingSpike
            && HandWidgetsRuntime.BarInPlate;
        if (!casting)
            pitonText = null;
        if (casting)
            HintPlates.Show(
                HintSlot.Target,
                pitonText ??= LocalizedText.GetText("SETPITON"),
                PitonSpot(c),
                HintPlates.SpotRadius,
                fraction
            );
        else if (holding)
            ShowTarget(HandWidgetsRuntime.BarInPlate ? HeldFraction() : -1f);
        else if (struggleShown)
            Struggle(gui, rig);
        else if (lungeShown)
            AtHold(c, lungeText);
        else if (target != null)
        {
            if (!pickup || (Named() && Time.unscaledTime - untakenAt >= TakeSeconds))
                ShowTarget(-1f);
        }
        else if (pitonShown)
            AtHold(c, gui.secondaryInteractPromptText);
    }

    /// <summary>Again right before rendering: the struggle's plate goes with the head.</summary>
    public void Pose(GUIManager gui, VRRig rig)
    {
        if (box.Holding && struggleShown && !holding && pitonText == null)
            Struggle(gui, rig);
    }

    private void ShowTarget(float bar)
    {
        // One plate per suitcase: "Lift" says what the bar waits for.
        if (target is Luggage lug && LidGesture.Coaching(lug))
            return;
        HintPlates.Show(HintSlot.Target, line, target.Center(), radius, bar);
    }

    private static void AtHold(Character c, TMP_Text words)
    {
        if (words != null)
            HintPlates.Show(HintSlot.Target, words.text, c.data.climbPos, HintPlates.SpotRadius);
    }

    private void Struggle(GUIManager gui, VRRig rig)
    {
        if (struggleText == null)
            return;
        var head = rig.Head;
        var (way, _) = PanelMath.RaisedView(
            head.forward.ToNumerics(),
            head.up.ToNumerics(),
            StruggleRaise
        );
        HintPlates.Show(
            HintSlot.Target,
            struggleText.text,
            head.position + way.ToUnity() * Rig.RealScale.World(StruggleDistance),
            0f,
            // The game fades its own prompt in (CharacterAfflictions.cs:803-805).
            alpha: gui.strugglePrompt.alpha,
            pointer: false
        );
    }

    /// <summary>0 from the first held frame; also for a 0/0 on a hold that takes no time.</summary>
    private static float HeldFraction()
    {
        float progress = Interaction.instance.constantInteractableProgress;
        return progress > 0f ? Mathf.Clamp01(progress) : 0f;
    }

    /// <summary>Where the cast piton goes in: at the hand on the rock, else at the wall hold. A piton held in the hand on
    /// the ground has neither, and <c>climbPos</c> is then the last climb's.</summary>
    private static Vector3 PitonSpot(Character c)
    {
        if (HandPiton.Placing)
            return HandPiton.Point;
        var held = c.data.currentItem;
        return c.data.isClimbing || held == null ? c.data.climbPos : held.Center();
    }

    /// <summary>Follows this frame's held interaction, else the hovered target, and what the game says about it.</summary>
    private void Resolve(GUIManager gui, Character c)
    {
        var interaction = Interaction.instance;
        IInteractible held = interaction != null ? interaction.currentHeldInteractible : null;
        holding = held.UnityObjectExists();
        var next =
            holding ? held
            : interaction != null ? interaction.currentHovered
            : null;
        if (!next.UnityObjectExists())
            next = null;
        if (!ReferenceEquals(next, target))
        {
            target = next;
            line = title = how = feed = null;
            untakenAt = Time.unscaledTime;
            radius = target is Component thing ? HintPlates.Radius(thing) : HintPlates.SpotRadius;
        }
        if (target == null)
            return;
        pickup = !holding && Pickup(target);
        if (pickup && !Taken(target))
            untakenAt = Time.unscaledTime;
        // The game writes a new target's words a frame after it is hovered.
        if (ReferenceEquals(GripGlow.GameLit(gui), target))
            Read(gui, c);
    }

    private void Read(GUIManager gui, Character c)
    {
        // Off for a friend you can only use an item on.
        string action = gui.interactPromptPrimary.activeSelf ? gui.interactPromptText.text : null;
        string newTitle = pickup ? gui.interactNameText.text : action;
        string newHow =
            holding ? null
            : pickup ? action
            : HowTo(c);
        string newFeed = holding ? null : Feed(gui, c);
        // The free hand's trigger gives it.
        bool newLeft = !LocalHold.ItemInLeftHand;
        if (newTitle == title && newHow == how && newFeed == feed && newLeft == feedLeft)
            return;
        title = newTitle;
        how = newHow;
        feed = newFeed;
        feedLeft = newLeft;
        if (feed != null)
        {
            line = HintText.OnFriend(title, how, feed, feedLeft);
            return;
        }
        // A campfire that waits for a scout lists who is missing on lines of its own: those are the rows.
        line =
            string.IsNullOrWhiteSpace(title) ? null
            : how == null || title.Contains('\n') ? HintText.FromGame(title)
            : pickup ? $"{title}\n{Grip} {how}"
            : $"{title}\n{how}";
    }

    /// <summary>The game's words for the held item on the friend looked at. Null while <c>Social.FeedAtMouth</c> is on (the
    /// friend's own plate says them then), for a use the bare trigger is refused for
    /// (<see cref="SocialHands.FeedSqueezeOnly"/>), and for the piton text the game writes over them
    /// (A/GUIManager.cs:1106-1110).</summary>
    private string Feed(GUIManager gui, Character c)
    {
        if (
            target is not CharacterInteractible friend
            || pitonShown
            || !gui.interactPromptSecondary.activeSelf
        )
            return null;
        // Resolved once, after every install: without interact.social the friend has no plate of their own.
        socialActive ??= FeatureManager.IsActive<SocialFeature>();
        if (socialActive.Value && SocialConfig.Instance.FeedAtMouth)
            return null;
        var item = c.data.currentItem;
        if (item != null && SocialHands.FeedSqueezeOnly(c, item, friend.character))
            return null;
        string words = gui.secondaryInteractPromptText.text;
        return string.IsNullOrWhiteSpace(words) ? null : words;
    }

    private string HowTo(Character c)
    {
        if (target is IInteractibleConstant constant && constant.IsConstantlyInteractable(c))
            return GripHold;
        return
            target is CharacterInteractible friend
            && friend.character.data.carrier != c
            && SocialConfig.Instance.CarryBothHands
            ? HintText.CarryBothHands
            : Grip;
    }

    /// <summary>One grip puts it in the hand. A ground pack is one only with the VR backpack wheel on
    /// (Inventory.InventoryPatches.GroundPackPickup); without it the grip opens it.</summary>
    private static bool Pickup(IInteractible thing) =>
        thing is FakeItem
        || (thing is Item && (thing is not Backpack || Inventory.PackHold.PanelOn));

    /// <summary>A grip closed now would take it: the rule <see cref="GripGlow"/> lights it by (#429).</summary>
    private static bool Taken(IInteractible thing) =>
        ReferenceEquals(PhysicalInteraction.GripPreview(true), thing)
        || ReferenceEquals(PhysicalInteraction.GripPreview(false), thing)
        || (
            PhysicalInteraction.HeadPickTakeable
            && ReferenceEquals(PhysicalInteraction.HeadPick, thing)
        );

    private static bool Named()
    {
        var cfg = SpatialFeature.Settings;
        return TargetNameRule.Show(
            cfg.TargetNames.Value,
            cfg.ColorBlindNames.Value,
            GameColorBlind(),
            isItem: true
        );
    }

    private static ColorblindSetting colorblind;

    /// <summary>The game's colour-blind setting, read live: <c>GUIManager.colorblindness</c> is only copied from it at
    /// the HUD's Start (A/GUIManager.cs:352-354), so a change in the settings menu would wait for the next scene.</summary>
    private static bool GameColorBlind()
    {
        if (colorblind == null)
        {
            var game = GameHandler.Instance;
            if (game == null || game.SettingsHandler == null)
                return false;
            colorblind = game.SettingsHandler.GetSetting<ColorblindSetting>();
        }
        return colorblind != null && colorblind.Value == OffOnMode.ON;
    }

    /// <summary>A hand prompt that just appeared ticks its hand; lunge and struggle also play the notice.</summary>
    private void Hands(GUIManager gui, Character c, VRRig rig)
    {
        // SETPITON (A/GUIManager.cs:1106-1110) shows only while Tools.HandPiton is off (AimPatches.PitonPrompt).
        bool piton =
            gui.interactPromptSecondary.activeSelf
            && c.data.isClimbing
            && c.data.climbingSpikeCount > 0;
        bool lunge = gui.interactPromptLunge.activeSelf;
        bool struggle = gui.strugglePrompt != null && gui.strugglePrompt.gameObject.activeSelf;

        bool acting = ActingLeft(piton, c);
        if (piton && !pitonShown)
            Affordance.Contact(acting);
        if (lunge && !lungeShown)
            Appeared(acting, rig);
        if (struggle && !struggleShown)
        {
            Appeared(true, rig);
            Affordance.Contact(false);
        }
        pitonShown = piton;
        lungeShown = lunge;
        struggleShown = struggle;
    }

    /// <summary>The hand a prompt without a target belongs to: the secondary-use hand for the piton prompt, else the
    /// pointing hand, else the dominant one.</summary>
    private static bool ActingLeft(bool piton, Character c)
    {
        if (piton)
            return PhysicalInteraction.UseHandLeft(c, secondary: true);
        var aim = PhysicalInteraction.AimHand;
        return aim >= 0 ? aim == 0 : VRInput.LeftHanded;
    }

    private static void Appeared(bool left, VRRig rig)
    {
        Affordance.Contact(left);
        var hand = rig.Hand(left);
        if (hand != null)
            Affordance.Play(CueSound.Notice, hand.position, 0.6f);
    }

    /// <summary>Takes the game's prompt widgets off the HUD. Hidden by alpha and never inactive: a <c>LocalizedText</c>
    /// writes its text only while it is active (A/LocalizedText.cs:155, :520).</summary>
    private void Grab(GUIManager gui, RectTransform hudRoot)
    {
        Move(gui.interactName);
        Move(gui.interactPromptPrimary);
        Move(gui.interactPromptSecondary);
        Move(gui.interactPromptHold);
        Move(gui.interactPromptLunge);
        lungeText = Words(gui.interactPromptLunge);
        if (gui.strugglePrompt != null)
        {
            Move(gui.strugglePrompt.gameObject);
            struggleText = Words(gui.strugglePrompt.gameObject);
        }
        box.SetVisible(true);
        box.SetAlpha(0f);

        void Move(GameObject part)
        {
            if (part != null)
                box.Move(hudRoot, part.transform, Vector2.zero);
        }
    }

    /// <summary>The text of a widget the game only shows and hides: its first one that is no key glyph.</summary>
    internal static TMP_Text Words(GameObject part)
    {
        if (part == null)
            return null;
        part.GetComponentsInChildren(true, Texts);
        TMP_Text words = null;
        foreach (var t in Texts)
        {
            if (words == null && !t.TryGetComponent<InputIcon>(out _))
                words = t;
        }
        Texts.Clear();
        return words;
    }
}
