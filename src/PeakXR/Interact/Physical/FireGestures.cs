using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Interact.Lights;
using PeakXR.UI.Affordances;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Interact.Physical;

/// <summary>
/// Fire gestures of the local VR player, all ending in the game's own hold-interact so the cook, light and fuse
/// RPCs are vanilla:
/// <list type="bullet">
/// <item>Cook (G3): a cookable held item in the heat column over a lit campfire holds interact on that campfire.
/// <c>Campfire.Interact</c> starts the cooking visuals (Campfire.cs:312-318) and the hold finishes after
/// <c>cookTime</c> (Campfire.cs:40, :321-332); pulling the item out releases interact, which is the vanilla
/// <c>CancelCast</c> (Campfire.cs:340, Interaction.cs:109-112).</item>
/// <item>Light (G6): a lit held flame touched to a scout cannon fuse (ScoutCannonFuse.cs:99), rocket fuse
/// (RocketFuse.cs:101; the wearer's own from farther at a bigger world scale, <see cref="OwnFuseTouch"/>), ghost fire (GhostFire.cs:149) or unlit campfire (Campfire.cs:334; its own solid colliders, or the
/// zone over its fire base) holds interact on it.</item>
/// <item>Fire rumble (G10): a hand at a lit campfire's flames feels a continuous crackling rumble, full in the flames
/// and fading out a hand's width past them (<see cref="EnvironmentRumble"/>). Feel only: campfire warmth stays the
/// game's passive range (Campfire.cs:237).</item>
/// </list>
/// </summary>
internal static class FireGestures
{
    /// <summary>Heat column over the fire base (audit G3; tune against the prefab in game).</summary>
    private const float CookRadius = 0.6f;
    private const float CookMinUp = 0.2f;
    private const float CookMaxUp = 1f;

    /// <summary>Light zone over an unlit campfire's base: its log pile plus a reach margin. A torch held at full
    /// reach from a body stopped by the fire ring got its flame to 0.47-0.49 m out, 0.24 m up (vr11); the old
    /// 0.35 m zone sat at the edge of what an arm can reach.</summary>
    internal const float CampfireLightRadius = 0.6f;
    private const float CampfireLightMinUp = -0.1f;
    private const float CampfireLightMaxUp = 0.6f;

    /// <summary>A held light brought closer within this of the light zone is told what it would do there.</summary>
    private const float LightHintRange = 0.4f;

    private const float TouchEnter = 0.12f;
    private const float TouchExit = 0.2f;

    /// <summary>A player's reach, eye to hand, in real metres: 0.27 m to the shoulder and a stretched arm.</summary>
    private const float PlayerReach = 1f;

    /// <summary>Time constant (s) over which the measured flame bounds follow their flicker.</summary>
    private const float FlameEaseSeconds = 0.5f;

    private static readonly ContactDwell Cook = new()
    {
        Enter = 0f,
        Exit = 0.1f,
        Dwell = 0.2f,
    };
    private static readonly ContactDwell Touch = new()
    {
        Enter = TouchEnter,
        Exit = TouchExit,
        Dwell = 0.1f,
    };

    // Room for clutter (rocks, props, the holder's own colliders) around a fuse.
    private static readonly Collider[] Overlap = new Collider[64];

    /// <summary>Collider instance id to its fuse or ghost fire, or null for any other collider, so a flame held
    /// in clutter does not run GetComponentInParent on every hit every frame.</summary>
    private static readonly Dictionary<int, IInteractible> LightableByCollider = new(256);

    /// <summary>Dwell before a refused cook (item in the column of a fire that will not cook it) is reported.</summary>
    private static readonly ContactDwell CookRefused = new()
    {
        Enter = 0f,
        Exit = 0.1f,
        Dwell = 0.2f,
    };

    private static Campfire cookFire;
    private static IInteractible touchTarget;

    // The contact tick played for touchTarget: only once the flame is at it, not when an unlit campfire 1.5 m off
    // becomes the target.
    private static bool touchContacted;
    private static IInteractible refusedTouch;

    private static readonly ApproachHint Approach = new();
    private static IInteractible approachTarget;
    private static bool approachLit;
    private static string approachText;
    private static Campfire farFire;

    private static Campfire flameFire;
    private static Campfire loggedFire;
    private static Vector3 flameCentre;

    /// <summary>Live particles of the measured fire; a system past this many reads its first ones.</summary>
    private static readonly ParticleSystem.Particle[] Particles = new ParticleSystem.Particle[512];
    private static readonly FlameVolume Volume = new();

    /// <summary>Centre of the nearest lit campfire's flames as the fire rumble measures them (self-test).</summary>
    internal static Vector3 FlameCentre => flameCentre;

    /// <summary>Half size of those flames (self-test).</summary>
    internal static Vector3 FlameExtents => flameExtents;
    private static Vector3 flameExtents;

    /// <summary>The last measured flames, which <see cref="flameCentre"/> and <see cref="flameExtents"/> ease toward.</summary>
    private static Vector3 flameTargetCentre;
    private static Vector3 flameTargetExtents;
    private static float nextFlameSample;

    /// <summary>The particles are read at most this often, and only with a tracked hand this near the fire's base.</summary>
    private const float FlameSampleSeconds = 0.1f;
    private const float FlameHandNear = 1.5f;

    private static Item flameItem;
    private static HeldLightKind flameKind;
    private static Transform flamePoint;

    public static void Reset()
    {
        Cook.Reset();
        CookRefused.Reset();
        Touch.Reset();
        Approach.Reset();
        cookFire = null;
        touchTarget = null;
        refusedTouch = null;
        farFire = null;
    }

    public static void Tick(Character c, VRRig rig, ItemGesturesConfig cfg, float dt)
    {
        // The hand's contact dwells (cook, refused cook, flame touch) are the player's, in real seconds (Speedy Mode,
        // GameUtils.cs:84); the cooking and the flames' easing stay on the game's clock.
        float handDt = Time.unscaledDeltaTime;
        UpdateCook(c, cfg, handDt);
        UpdateLight(c, cfg, handDt);
        UpdateFriendsFar();
        UpdateFireRumble(c, rig, cfg, dt);
    }

    /// <summary>
    /// Any hold on an unlit campfire, by flame or bare grip (WS-W11): with a living scout outside
    /// <c>moraleBoostRadius</c> the hold ends in nothing (Campfire.cs:327-338), so it is refused as it starts.
    /// </summary>
    private static void UpdateFriendsFar()
    {
        var interaction = Interaction.instance;
        var fire = interaction != null ? interaction.currentHeldInteractible as Campfire : null;
        if (fire == null || fire.state != Campfire.FireState.Off)
        {
            farFire = null;
            return;
        }
        if (ReferenceEquals(fire, farFire))
            return;
        farFire = fire;
        // An unlit fire lights only with every living scout within moraleBoostRadius (Campfire.cs:334, EveryoneInRange
        // :384); otherwise the hold ends in nothing. One buzz; the game's own prompt lists who is missing.
        if (!fire.EveryoneInRange())
            Affordance.Deny(
                WorldHolds.HandOn(fire, ItemGestures.HoldLeft),
                ItemGestures.FireBase(fire),
                DenyReason.FriendsFar
            );
    }

    private static void UpdateCook(Character c, ItemGesturesConfig cfg, float dt)
    {
        var item = ItemGestures.Held;
        if (!cfg.CookOverFire || item == null || item.cooking == null)
        {
            Cook.Reset();
            CookRefused.Reset();
            cookFire = null;
            return;
        }
        bool cookable = item.cooking.canBeCooked;
        var point = item.Center();
        var fire = cookable ? ItemGestures.NearestCampfire(point, 2f, litOnly: true) : null;
        if (fire == null)
        {
            Cook.Reset();
            cookFire = null;
            RefuseCook(item, point, cookable, dt);
            return;
        }
        CookRefused.Reset();
        if (!ReferenceEquals(fire, cookFire))
        {
            Cook.Reset();
            cookFire = fire;
        }
        float distance = CookDistance(point, fire);
        // Vanilla: a lit campfire takes interact only while the held item can be cooked (Campfire.cs:353-368).
        // Outside the column nothing plays: no cook has started, so a ramp there would mean nothing (audit R6).
        if (!Cook.Update(distance, dt) || !fire.IsInteractible(c))
            return;
        GestureRequests.Interact(fire);

        // The cook ramp, once the game holds this campfire.
        var interaction = Interaction.instance;
        if (interaction != null && ReferenceEquals(interaction.currentHeldInteractible, fire))
            Affordance.Progress(
                ItemGestures.HoldLeft,
                Mathf.Clamp01(interaction.constantInteractableProgress)
            );
    }

    private static float CookDistance(Vector3 point, Campfire fire) =>
        HeatZone.Distance(
            point.N(),
            ItemGestures.FireBase(fire).N(),
            CookRadius,
            CookMinUp,
            CookMaxUp
        );

    /// <summary>The point is in a campfire's cook column, lit or not, out to where a cook that began there still
    /// holds.</summary>
    internal static bool InCookColumn(Vector3 point)
    {
        var fire = ItemGestures.NearestCampfire(point, 2f, litOnly: false);
        return fire != null && CookDistance(point, fire) <= Cook.Exit;
    }

    /// <summary>
    /// Something held in the heat column that will not cook there (WS-W12): food over an unlit fire (NotLit) or a
    /// spent one (UsedUp), the fire red; anything else over a lit fire (CantUse, Campfire.cs:353-368), the item red.
    /// A held light is skipped: over an unlit fire it is the light gesture. Refused once the item has dwelt there,
    /// then the red plate stays while it does.
    /// </summary>
    private static void RefuseCook(Item item, Vector3 point, bool cookable, float dt)
    {
        var fire = ItemGestures.NearestCampfire(point, 2f, litOnly: false);
        bool light = ReferenceEquals(item, flameItem) && flameKind != HeldLightKind.None;
        if (fire == null || light)
        {
            CookRefused.Reset();
            return;
        }
        var reason = CookCheck.Reason(cookable, fire.Lit, fire.state == Campfire.FireState.Spent);
        float distance = CookDistance(point, fire);
        bool was = CookRefused.Active;
        if (reason == DenyReason.None || !CookRefused.Update(distance, dt))
            return;
        bool left = ItemGestures.HoldLeft;
        var at = ItemGestures.FireBase(fire);
        string text = reason == DenyReason.NotLit ? HintText.FireNotLit : null;
        if (!was)
            Affordance.Deny(left, at, reason, default, null, text);
        Affordance.Hover(left, at, reason, text: text, say: true);
    }

    private static void UpdateLight(Character c, ItemGesturesConfig cfg, float dt)
    {
        var item = ItemGestures.Held;
        if (ItemGestures.ItemChanged)
        {
            BindFlame(item);
            Approach.Reset();
        }
        if (!cfg.LightWithFlame || item == null || !FlameLit(item))
        {
            if (cfg.LightWithFlame && item != null && flameKind != HeldLightKind.None)
                WarnUnlit(c, item);
            else
                Approach.Reset();
            Touch.Reset();
            touchTarget = null;
            refusedTouch = null;
            return;
        }
        var flame = flamePoint != null ? flamePoint.position : HeldItemPoints.Tip(item);
        var target = FindLightable(c, flame, out float distance, out var refused);
        RefuseTouch(flame, refused);
        if (!ReferenceEquals(target, touchTarget))
        {
            Touch.Reset();
            touchTarget = target;
            touchContacted = false;
        }
        if (target != null && !touchContacted && distance <= TouchExit)
        {
            touchContacted = true;
            Affordance.Contact(ItemGestures.HoldLeft);
        }
        bool touching = target != null && Touch.Update(distance, dt);
        TraceLight(item, flame, target, distance, touching, lit: true);
        // Once it touches, the game's own hold says the rest. A burning flame needs a hint only at a campfire.
        HintApproach(touching ? null : target as Campfire, distance, lit: true);
        if (!touching)
            return;
        GestureRequests.Interact(target);
        // The progress ramp while the fuse or fire takes (the game holds it).
        var interaction = Interaction.instance;
        if (interaction != null && ReferenceEquals(interaction.currentHeldInteractible, target))
            Affordance.Progress(
                ItemGestures.HoldLeft,
                Mathf.Clamp01(interaction.constantInteractableProgress)
            );
    }

    /// <summary>
    /// A flame touched to a fuse or ghost fire that no longer takes one (WS-W17): lit or burning (UsedUp), or a
    /// ground rocket pack someone holds (Occupied, RocketFuse.cs:134-139). A worn pack refuses only lit or flying
    /// (RocketFuse.cs:140-145): UsedUp. Refused once per touch.
    /// </summary>
    private static void RefuseTouch(Vector3 flame, IInteractible refused)
    {
        if (ReferenceEquals(refused, refusedTouch))
            return;
        refusedTouch = refused;
        if (refused == null)
            return;
        var reason =
            refused is RocketFuse fuse
            && fuse.rocketPack != null
            && fuse.rocketPack.backpack != null
            && fuse.rocketPack.backpack.itemState == ItemState.Held
                ? DenyReason.Occupied
                : DenyReason.UsedUp;
        Affordance.Deny(ItemGestures.HoldLeft, flame, reason);
    }

    /// <summary>
    /// An unlit torch, lantern, candle or flare brought to something it would light: its own use lights it first
    /// (Action_LightLantern, Lantern.cs:193); the touch alone never does.
    /// </summary>
    private static void WarnUnlit(Character c, Item item)
    {
        var flame = flamePoint != null ? flamePoint.position : HeldItemPoints.Tip(item);
        var target = FindLightable(c, flame, out float distance);
        TraceLight(item, flame, target, distance, false, lit: false);
        HintApproach(target, distance, lit: false);
    }

    /// <summary>
    /// A held light brought closer to what it would light says so there, in the game's own words (a campfire lists who is
    /// missing); one at rest beside it stays silent (<see cref="ApproachHint"/>).
    /// </summary>
    private static void HintApproach(IInteractible target, float distance, bool lit)
    {
        if (!ReferenceEquals(target, approachTarget) || lit != approachLit)
        {
            Approach.Reset();
            approachTarget = target;
            approachLit = lit;
        }
        bool was = Approach.On;
        // The hand's approach is the player's, in real seconds (Speedy Mode, GameUtils.cs:84).
        if (
            !Approach.Update(
                distance,
                target != null && distance <= LightHintRange,
                Time.unscaledDeltaTime
            )
        )
            return;
        if (!was)
            approachText = HeldGestures.Coaching(
                target.GetInteractionText(),
                lit ? HintText.HoldFlame : HintText.LightFirst
            );
        var at = target.Center();
        Affordance.Mark(ItemGestures.HoldLeft, at, DenyHint.At(at), approachText);
    }

    private static Item lightTraceItem;
    private static int lightTrace = -1;
    private static int lightTraceLines;
    private static float lightTraceInfoUntil;

    /// <summary>Logs the light trace at Info for <paramref name="seconds"/> (0 stops), its line budget restarted: a
    /// run log never carries Debug, so a self-test step that needs the trace turns it on (use.Rocketpack).</summary>
    internal static void TraceLightFor(float seconds)
    {
        lightTraceInfoUntil = Time.unscaledTime + seconds;
        lightTrace = -1;
        lightTraceLines = 0;
    }

    /// <summary>Self-test diagnosis of the light gesture (vr.26): one Debug line whenever a gate on the way from a
    /// held flame to the game's light hold flips, at most 80 per held item. Names the nearest listed campfire
    /// (<c>Campfire.ALL_CAMPFIRES</c>, the list the gesture searches) so a fire missing from it shows.</summary>
    private static void TraceLight(
        Item item,
        Vector3 flame,
        IInteractible target,
        float distance,
        bool touching,
        bool lit
    )
    {
        if (!ReferenceEquals(item, lightTraceItem))
        {
            lightTraceItem = item;
            lightTrace = -1;
            lightTraceLines = 0;
        }
        var interaction = Interaction.instance;
        var hovered = interaction != null ? interaction.currentHovered : null;
        var held = interaction != null ? interaction.currentHeldInteractible : null;
        var near = ItemGestures.NearestCampfire(flame, 2f, litOnly: false);
        int mask =
            (lit ? 1 : 0)
            | (target != null ? 2 : 0)
            | (target != null && distance <= TouchEnter ? 4 : 0)
            | (touching ? 8 : 0)
            | (hovered != null && ReferenceEquals(hovered, target) ? 16 : 0)
            | (held != null && ReferenceEquals(held, target) ? 32 : 0)
            | (near != null ? 64 : 0)
            | (near != null && ReferenceEquals(near, target) ? 128 : 0);
        if (mask == lightTrace || lightTraceLines >= 80)
            return;
        lightTrace = mask;
        lightTraceLines++;
        var all = ItemGestures.Campfires;
        string nearText =
            near != null
                ? $"{near.name} ({near.state}, {(ItemGestures.FireBase(near) - flame).magnitude:0.00} m)"
                : "none";
        string line =
            $"[interact.light] f{Time.frameCount} {item.name}: lit {lit}, flame kind {flameKind}, target "
            + $"{WorldHolds.Name(target)} at {distance:0.00} m (enter {TouchEnter:0.00}{(target != null && ReferenceEquals(target, ownFuse) ? $", the own fuse's distance less {ReachLost:0.00}" : "")}), touching {touching} "
            + $"(interact requested {touching}); nearest listed campfire within 2 m {nearText} of "
            + $"{(all != null ? all.Count : -1)} listed; hovered {WorldHolds.Name(hovered)}, hold on {WorldHolds.Name(held)}";
        if (Time.unscaledTime < lightTraceInfoUntil)
            Plugin.Log.LogInfo(line);
        else
            Plugin.Log.LogDebug(line);
    }

    private static void BindFlame(Item item)
    {
        flameItem = item;
        flameKind = Kind(item);
        flamePoint = FlamePoint(item);
    }

    /// <summary>Which held light <paramref name="item"/> is, in HandLights' order (HandLights.Bind). The torch item
    /// carries a <c>Lantern</c> on its root (its <c>Action_Torch</c> is not there; vr13 traced "flame kind
    /// Lantern"), so it is lit only after its use, like a lantern (FlareActive, Lantern.cs:193-208).</summary>
    private static HeldLightKind Kind(Item item)
    {
        if (item == null)
            return HeldLightKind.None;
        if (item.TryGetComponent(out Flare _))
            return HeldLightKind.Flare;
        if (item.TryGetComponent(out Candle _))
            return HeldLightKind.Candle;
        if (item.TryGetComponent(out Lantern _))
            return HeldLightKind.Lantern;
        if (item.TryGetComponent(out Action_Torch _))
            return HeldLightKind.Torch;
        return HeldLightKind.None;
    }

    /// <summary>Where a held light's flame is: the candle's or lantern's fire particles (Candle.cs:25, Lantern.cs:31),
    /// a torch light, else null (a flare: its tip away from the grip, <see cref="HeldItemPoints.Tip"/>). The self-test
    /// carries the same point (vr.26).</summary>
    internal static Transform FlamePoint(Item item)
    {
        if (item == null)
            return null;
        if (item.TryGetComponent(out Candle candle) && candle.fireParticle != null)
            return candle.fireParticle.transform;
        if (item.TryGetComponent(out Lantern lantern) && lantern.fireParticle != null)
            return lantern.fireParticle.transform;
        var torch = item.GetComponentInChildren<Action_Torch>();
        return torch != null && torch.torchLight != null ? torch.torchLight.transform : null;
    }

    /// <summary>A bare torch light (Action_Torch.cs:3, no on state) burns while held; the rest keep FlareActive
    /// (HandLights.IsLit).</summary>
    private static bool FlameLit(Item item) =>
        ReferenceEquals(item, flameItem)
        && flameKind switch
        {
            HeldLightKind.None => false,
            HeldLightKind.Torch => true,
            _ => HandLights.IsLit(item),
        };

    /// <summary>The closest fuse, ghost fire or unlit campfire the flame touches that still takes a light.</summary>
    private static IInteractible FindLightable(Character c, Vector3 flame, out float distance) =>
        FindLightable(c, flame, out distance, out _);

    /// <summary>As above; <paramref name="refused"/> is the closest fuse or ghost fire within touch that no longer
    /// takes a light (lit, or a rocket pack someone holds), or null.</summary>
    private static IInteractible FindLightable(
        Character c,
        Vector3 flame,
        out float distance,
        out IInteractible refused
    )
    {
        refused = null;
        float refusedDistance = TouchEnter;
        IInteractible best = null;
        distance = float.MaxValue;
        int hits = Physics.OverlapSphereNonAlloc(
            flame,
            TouchExit,
            Overlap,
            HelperFunctions.AllPhysical,
            QueryTriggerInteraction.Collide
        );
        for (int i = 0; i < hits; i++)
        {
            var col = Overlap[i];
            Overlap[i] = null;
            if (col == null)
                continue;
            int id = col.GetInstanceID();
            if (!LightableByCollider.TryGetValue(id, out var it))
            {
                // Destroyed colliders leave stale ids behind; a cap keeps the map small.
                if (LightableByCollider.Count >= 1024)
                    LightableByCollider.Clear();
                it = col.GetComponentInParent<IInteractible>();
                // A campfire's own solid colliders (logs) count as touched: a torch pushed into the logs stops on
                // them before the flame reaches the zone over the fire base (vr10: 0.56 m out, zone 0.47 m).
                if (
                    it is not (ScoutCannonFuse or RocketFuse or GhostFire)
                    && (it is not Campfire || col.isTrigger)
                )
                    it = null;
                LightableByCollider[id] = it;
            }
            if (it == null || (it is Object unityObject && unityObject == null))
                continue;
            if (it is Campfire touched && touched.state != Campfire.FireState.Off)
                continue;
            float d = (col.bounds.ClosestPoint(flame) - flame).magnitude;
            if (!Lightable(c, it))
            {
                if (it is not Campfire && d <= refusedDistance)
                {
                    refusedDistance = d;
                    refused = it;
                }
                continue;
            }
            if (d < distance)
            {
                distance = d;
                best = it;
            }
        }

        // Campfire logs: by distance to the light zone over the fire base, since the campfire is found through its
        // own list.
        var fire = ItemGestures.NearestCampfire(flame, 1.5f, litOnly: false, unlitOnly: true);
        if (fire != null && fire.state == Campfire.FireState.Off && Lightable(c, fire))
        {
            float d = LightZoneDistance(fire, flame);
            if (d < distance)
            {
                distance = d;
                best = fire;
            }
        }

        // The wearer's own rocket fuse: the overlap above finds it only within the plain touch of the torch as it lies.
        if (OwnFuse(c, out var fuse) is { } own && Lightable(c, fuse))
        {
            // Ranked by its real distance: a cannon's fuse at the flame stays the target.
            float real = OwnFuseGap(c, own, flame);
            float d = Mathf.Max(0f, real - ReachLost);
            if (d <= TouchExit && (real < distance || ReferenceEquals(best, fuse)))
            {
                distance = d;
                best = fuse;
            }
        }
        return best;
    }

    /// <summary>World units from the flame to the wearer's own fuse, the nearer of the torch as it lies and as the hand
    /// holds it (<see cref="FlameAtPlace"/>). The scout's arm does not follow the player's behind the hip: at world
    /// scale 1.10 its hand hung up to 0.57 units off the controller with the arm in reach, and the welded torch with it,
    /// its flame 0.20-0.34 short of a fuse the player's own hand had it on (#352).</summary>
    internal static float OwnFuseGap(Character c, Collider fuse, Vector3 flame)
    {
        var held = FlameAtPlace(c, flame);
        return Mathf.Min(
            Vector3.Distance(fuse.bounds.ClosestPoint(flame), flame),
            Vector3.Distance(fuse.bounds.ClosestPoint(held), held)
        );
    }

    /// <summary>Where <paramref name="flame"/> (a point of the held item as it lies) is with the item at its
    /// controller-held pose; <paramref name="flame"/> itself while no hand carries the item.</summary>
    internal static Vector3 FlameAtPlace(Character c, Vector3 flame)
    {
        var item = c.data.currentItem;
        var driver = Avatar.AvatarPoseDriver.Of(c);
        return
            item != null
            && item.rig != null
            && driver != null
            && driver.HeldItemGap >= 0f
            && driver.HeldTarget(out var pos, out var rot)
            ? pos + rot * (Quaternion.Inverse(item.rig.rotation) * (flame - item.rig.position))
            : flame;
    }

    /// <summary>How near (world units) the flame must come to the wearer's own rocket fuse (#352). The fuse hangs about
    /// 1.6 units from the eye, behind the back, and the player cannot step up to it as to any other: at world scale 1.10
    /// a player's arm ends 0.09 units sooner than at 1, and a torch held at the end of it stopped over 0.12 short of the
    /// fuse (b60); at 1.25 it ends 0.2 sooner. The touch grows by what the world scale takes off the reach, so it asks
    /// the same of the arm as at 1.</summary>
    internal static float OwnFuseTouch => TouchEnter + ReachLost;

    private static float ReachLost =>
        VRRig.Instance != null ? WorldScale.ReachLost(PlayerReach, VRRig.Instance.Scale) : 0f;

    private static GameObject ownFuseRoot;
    private static RocketFuse ownFuse;
    private static Collider ownFuseCollider;

    /// <summary>The collider of the fuse on <paramref name="c"/>'s own back, or null with no Rocketpack worn
    /// (CharacterBackpackHandler.cs:74).</summary>
    private static Collider OwnFuse(Character c, out RocketFuse fuse)
    {
        fuse = null;
        var root = c.refs.backpackHandler != null ? c.refs.backpackHandler.rocketPackFuse : null;
        if (root == null || !root.activeInHierarchy)
            return null;
        if (root != ownFuseRoot)
        {
            ownFuseRoot = root;
            ownFuse = root.GetComponentInChildren<RocketFuse>(true);
            ownFuseCollider =
                ownFuse != null ? ownFuse.GetComponentInChildren<Collider>(true) : null;
        }
        fuse = ownFuse;
        return fuse != null && ownFuseCollider != null ? ownFuseCollider : null;
    }

    /// <summary>How far <paramref name="flame"/> is outside <paramref name="fire"/>'s light zone (0 inside); the
    /// light starts within <c>TouchEnter</c> of it. The self-test holds a torch in it (vr.26).</summary>
    internal static float LightZoneDistance(Campfire fire, Vector3 flame) =>
        HeatZone.Distance(
            flame.N(),
            ItemGestures.FireBase(fire).N(),
            CampfireLightRadius,
            CampfireLightMinUp,
            CampfireLightMaxUp
        );

    private static bool Lightable(Character c, IInteractible it) =>
        it.IsInteractible(c)
        && it is IInteractibleConstant constant
        && constant.IsConstantlyInteractable(c);

    /// <summary>
    /// The fire rumble (<see cref="EnvSource.Fire"/>): each tracked hand by the nearest lit campfire feels
    /// <see cref="EnvironmentFeel.FlameStrength"/> of its flames, full in them and fading out to
    /// <see cref="EnvironmentFeel.FlameOnset"/> past their surface. The flames are the fire particles' live bounds
    /// (<see cref="FlameBounds"/>), eased so their flicker does not shake the curve.
    /// </summary>
    private static void UpdateFireRumble(Character c, VRRig rig, ItemGesturesConfig cfg, float dt)
    {
        if (!cfg.WarmHands)
            return;
        var fire = ItemGestures.NearestCampfire(c.Center, 4f, litOnly: true);
        if (fire == null)
        {
            flameFire = null;
            return;
        }
        FlameBounds(fire, rig, dt);
        for (int h = 0; h < 2; h++)
        {
            bool left = h == 0;
            var t = rig.Hand(left);
            if (!VRInput.Hand(left).Tracked || t == null)
                continue;
            float strength = EnvironmentFeel.FlameStrength(
                t.position.N(),
                flameCentre.N(),
                flameExtents.N()
            );
            if (strength > 0f)
                EnvironmentRumble.Feed(EnvSource.Fire, left, strength);
        }
    }

    /// <summary>
    /// The flames of <paramref name="fire"/> as a box: its fire particles (Campfire.cs:51) read live, each centre
    /// widened by part of its current size (<see cref="FlameVolume"/>), else a 0.6 m wide, 0.7 m tall flame on
    /// <see cref="ItemGestures.FireBase"/>. The renderer's bounds were 2.96 x 3.46 x 2.92 m on the beach campfire
    /// (VR run 5): every billboard at full size, so the whole body felt in the flames. Eased over
    /// <see cref="FlameEaseSeconds"/>; a new fire snaps. Measured when the fire is new, then at most every
    /// <see cref="FlameSampleSeconds"/> while a tracked hand is within <see cref="FlameHandNear"/> of it: away from the
    /// hands nobody feels the flames.
    /// </summary>
    private static void FlameBounds(Campfire fire, VRRig rig, float dt)
    {
        bool fresh = !ReferenceEquals(fire, flameFire);
        flameFire = fire;
        float now = Time.unscaledTime;
        if (fresh || (now >= nextFlameSample && HandNear(rig, ItemGestures.FireBase(fire))))
        {
            nextFlameSample = now + FlameSampleSeconds;
            if (Measure(fire, fresh))
                return;
        }
        float k = 1f - Mathf.Exp(-dt / FlameEaseSeconds);
        flameCentre += (flameTargetCentre - flameCentre) * k;
        flameExtents += (flameTargetExtents - flameExtents) * k;
    }

    private static bool HandNear(VRRig rig, Vector3 at)
    {
        for (int h = 0; h < 2; h++)
        {
            bool left = h == 0;
            var t = rig.Hand(left);
            if (
                VRInput.Hand(left).Tracked
                && t != null
                && (t.position - at).sqrMagnitude <= FlameHandNear * FlameHandNear
            )
                return true;
        }
        return false;
    }

    /// <summary>Reads the flames into the target; a <paramref name="fresh"/> fire snaps to it and is logged once
    /// (returns true, no easing this frame).</summary>
    private static bool Measure(Campfire fire, bool fresh)
    {
        var ps = fire.fireParticles;
        Volume.Reset();
        if (ps != null)
        {
            int n = ps.GetParticles(Particles);
            bool local = ps.main.simulationSpace == ParticleSystemSimulationSpace.Local;
            var t = ps.transform;
            for (int i = 0; i < n; i++)
            {
                var at = local ? t.TransformPoint(Particles[i].position) : Particles[i].position;
                Volume.Add(at.N(), Particles[i].GetCurrentSize(ps));
            }
        }
        bool any = Volume.Count > 0;
        var centre = any ? Volume.Centre.U() : ItemGestures.FireBase(fire) + Vector3.up * 0.35f;
        var extents = any ? Volume.Extents.U() : new Vector3(0.3f, 0.35f, 0.3f);
        flameTargetCentre = centre;
        flameTargetExtents = extents;
        if (fresh)
        {
            flameCentre = centre;
            flameExtents = extents;
            if (!ReferenceEquals(fire, loggedFire))
            {
                loggedFire = fire;
                Plugin.Log.LogInfo(
                    System.FormattableString.Invariant(
                        $"[interact.items] fire rumble: {fire.name} flames {(any ? $"measured from {Volume.Count} particles" : "assumed")} {2f * extents.x:0.00} x {2f * extents.y:0.00} x {2f * extents.z:0.00} m, centre {centre.y - ItemGestures.FireBase(fire).y:0.00} m over the base"
                    )
                );
            }
            return true;
        }
        return false;
    }
}
