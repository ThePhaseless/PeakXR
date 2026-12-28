using System;
using PeakXR.Avatar;
using PeakXR.Core;
using UnityEngine;

namespace PeakXR.UI.Guide;

/// <summary>Shooting a rope with both hands on the launcher, opening a parasol, and gliding off the hill.</summary>
internal sealed class LessonTools : LessonStation
{
    internal const string LauncherName = "RopeShooter";
    internal const string ParasolName = "Parasol";
    internal const string GliderName = "Glider";

    private const float GlideSeconds = 1f;

    /// <summary>From the cliff's middle toward the ramp to where the launcher is to be aimed: in sight from the standing
    /// spot past the signpost, and before the rock columns.</summary>
    private const float RockSide = 5.5f;

    /// <summary>That high over the ground, so the rope has room to hang.</summary>
    private const float RockHeight = 3f;

    private Item launcher;
    private Item parasol;
    private Item glider;
    private Vector3 launcherSpot;

    /// <summary>The launcher is 1.3 m long and lies along the table, its muzzle to the left.</summary>
    private float launcherYaw;
    private Vector3 parasolSpot;
    private string step;

    /// <summary>The last loaded launcher in the hand, by its data: the shot destroys the item (its prefab has one use), and
    /// the data tells afterwards that it was shot.</summary>
    private ItemInstanceData loaded;
    private bool bothHands;

    /// <summary>The parasol was seen closed in the hand.</summary>
    private bool seen;
    private float glided;

    public LessonTools()
        : base(LessonId.Tools) { }

    /// <summary>The hill's top is 16 m from the standing spot.</summary>
    protected override float ItemReach => 20f;

    /// <summary>Where the launcher is to be aimed.</summary>
    internal static Vector3 Rock =>
        IslandBuild.OnCliff(TrainingIsland.CliffFace, RockSide) + Vector3.up * RockHeight;

    /// <summary>The middle of the hill's top. The glider waits there, where its wing has room and the jump begins.</summary>
    internal static Vector3 HillTop => IslandBuild.OnCliff(TrainingIsland.CliffFace + 2.5f, 0.5f);

    protected override void Enter(string step)
    {
        this.step = step;
        seen = false;
        loaded = null;
        glided = 0f;
        switch (step)
        {
            // The next launcher comes to the table by itself once one was shot.
            case "launcher" when launcher == null:
                SetOut();
                break;
            case "parasol":
                PutUnlessHad(parasol, parasolSpot);
                break;
            case "glide":
                PutUnlessHad(glider, HillTop);
                break;
        }
    }

    /// <summary>The lesson's first step. The other two tools come with theirs.</summary>
    private void SetOut()
    {
        launcher = Kind(LauncherName);
        parasol = Kind(ParasolName);
        glider = Kind(GliderName);
        var ground = Ahead(1.3f, -15f);
        launcherSpot = Table(ground);
        launcherYaw = Quaternion.LookRotation(ground - Stand, Vector3.up).eulerAngles.y - 90f;
        // Upright in the sand, its shaft at hand height.
        parasolSpot = Ahead(2.2f, 5f);
        Put(launcher, launcherSpot, launcherYaw);
    }

    /// <summary>A launcher that was shot. Its ammo is only in the data once the game has asked for it
    /// (<c>RopeShooter.GetNew</c>, RopeShooter.cs:46).</summary>
    protected override bool Spoilt(ItemInstanceData data) =>
        data != null
        && data.TryGetDataEntry<IntItemData>(DataEntryKey.PetterItemUses, out var ammo)
        && ammo.Value <= 0;

    internal override bool Done(string step, float dt)
    {
        var held = Body.data.currentItem;
        switch (step)
        {
            case "launcher":
                Keep(launcher, launcherSpot, dt, launcherYaw);
                return ShotWithBoth(held);
            case "parasol":
                Keep(parasol, parasolSpot, dt);
                if (held == null || !held.TryGetComponent<Parasol>(out var shade))
                    return false;
                seen |= !shade.isOpen;
                return seen && shade.isOpen;
            case "glide":
                Keep(glider, HillTop, dt);
                // The wind's sound is on exactly while the game glides (Glider.cs:98).
                if (
                    held != null
                    && held.TryGetComponent<Glider>(out var wing)
                    && wing.sfxLoop.activeSelf
                )
                    glided += dt;
                return glided >= GlideSeconds;
            default:
                throw new ArgumentOutOfRangeException(nameof(step), step, null);
        }
    }

    /// <summary>The launcher that was loaded a frame ago is empty now, and both hands were on it then: the shot takes it out
    /// of the hands, so now is too late to ask.</summary>
    private bool ShotWithBoth(Item held)
    {
        if (Spoilt(loaded))
        {
            loaded = null;
            return bothHands;
        }
        if (Holding(launcher) && !Spoilt(held.data))
        {
            loaded = held.data;
            bothHands = LocalHold.TwoHand;
        }
        return false;
    }

    internal override float Partial => step == "glide" ? Mathf.Clamp01(glided / GlideSeconds) : 0f;

    internal override LessonTarget? Target
    {
        get
        {
            switch (step)
            {
                case "launcher":
                    return Holding(launcher)
                        ? new LessonTarget(Rock, 0.3f, Hint)
                        : At(Nearest(launcher), 0.35f);
                case "parasol" when !Holding(parasol):
                    return At(Nearest(parasol), 0.35f);
                case "glide" when !Holding(glider):
                    return At(Nearest(glider), 0.5f) ?? OnTop();
                // Back on the beach with it, after a short glide or a fall into the sea.
                case "glide" when Body.data.isGrounded && Body.Center.y < HillTop.y:
                    return OnTop();
                default:
                    return null;
            }
        }
    }

    private LessonTarget OnTop() => new(HillTop + Vector3.up, 0.3f, Hint);
}
