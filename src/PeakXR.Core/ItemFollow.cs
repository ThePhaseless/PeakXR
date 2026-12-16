using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// When the held item may ride the ragdoll hand it is welded to, and when it must leave it. The avatar's arm stops
/// at its own reach from a shoulder at standing height, so a hand stooped toward the ground (a fuse, a fire, a build
/// spot) drags the item away from the controller. The rule reads the arm, not the item: the weld lets go only when
/// the ragdoll hand itself stays more than <see cref="Release"/> from its controller for <see cref="ReleaseHold"/>
/// (long enough for a physical crouch to lower the shoulder, vr61 vr.230; an item's grip offset never counts, vr53).
/// It rejoins once the hand is within <see cref="Rejoin"/> of its controller and the free item is within
/// <see cref="Release"/> of the hand (the rejoin puts the hand on the item's grip), or once the hand has stopped
/// closing in short of <see cref="Release"/> (an arm out of reach, which a weld would keep), and a fresh weld stays for
/// <see cref="Settle"/> before it may let go again, so the rejoin's own jolt never flips it back. An item the world
/// holds back (a wall the walk or the hand presses it on) stays in the hand for it, as in vanilla (#17), up to
/// <see cref="KeepLag"/> or while its way is shut (#124); the arm then reaches no further than
/// <see cref="ItemFollow.HeldBackReach"/>, so the kept item never pushes the body (#116). A free item inside a closed
/// shape never rejoins (#295).
/// </summary>
public sealed class WeldGate
{
    /// <summary>Ragdoll hand to its controller that releases the weld, metres: past what a crouched arm falls short
    /// at a deep stoop (about 0.13 m, vr65 vr.230), well short of an arm that cannot reach at all (0.5-1.2 m, vr50).</summary>
    public float Release = 0.2f;

    /// <summary>Ragdoll hand to its controller that rejoins it, metres: within a stooped arm's own shortfall, so a
    /// free item rejoins without standing up.</summary>
    public float Rejoin = 0.1f;

    /// <summary>How long the arm must stay out of reach before the weld lets go, seconds: a stuck arm, not one catching
    /// up with a fast swing or a jump of the controller (mp31: 0.2 s let the passport flap while standing). The ghost
    /// hand shows the real hand meanwhile. After a keep, see <see cref="KeptQuiet"/>.</summary>
    public float ReleaseHold = 0.9f;

    /// <summary>The hold when terrain lies between the shoulder and the controller: stuck at once.</summary>
    public float BlockedHold = 0.2f;

    /// <summary>How long the arm must be back before the item rejoins, seconds.</summary>
    public float RejoinHold = 0.08f;

    /// <summary>A fresh weld holds at least this long, seconds.</summary>
    public float Settle = 0.5f;

    /// <summary>How long a free hand short of <see cref="Release"/> must stop closing in before the item rejoins it,
    /// seconds: an arm that cannot reach its controller settled 0.15 m past its shortfall and never got within
    /// <see cref="Rejoin"/>, so its item stayed free 22 s (live run of 0e8ad7e).</summary>
    public float SettledHold = 0.3f;

    /// <summary>Closing in by less than this (m) over <see cref="SettledHold"/> counts as settled.</summary>
    public float SettledStep = 0.01f;

    /// <summary>Hand lag past the arm's shortfall up to which whatever the probe meets keeps the weld, metres. Past it a
    /// release can only jump (<see cref="Release"/> plus <see cref="ItemFollow.SnapGap"/>), so the keep needs a way that is
    /// shut. Fitted: walls and props overlap in the data (run 22: a wall at 0.75 m, props at 0.63-1.15 m), and a wall past
    /// the limit keeps through <c>blocked</c> (#124).</summary>
    public float KeepLag => Release + ItemFollow.SnapGap;

    /// <summary>How long a hand may stay within <see cref="KeepLag"/> with the world off its item before it lets go,
    /// once it has been past <see cref="Release"/> for <see cref="ReleaseHold"/>, its time on a keep included, seconds.
    /// The arm's limit lingers 0.3 s after the last held-back tick and a freed arm gets 0.2 s to close in; a probe
    /// drops out for up to 0.16 s on an item a wall still holds. Left to a hold started again at the keep's end, a
    /// torch jammed on a cannon stayed welded: the arm's push moved the body back, the lag fell under
    /// <see cref="Release"/> as the shortfall grew, and the torch stayed 0.25-0.28 m off its place (#193). A hand
    /// farther off has the hold's own 0.9 s to swing in (vr.246's wind-down, 0.9 m off).</summary>
    public float KeptQuiet = 0.5f;

    private float timer;
    private float settle;
    private float still;
    private float best = float.PositiveInfinity;
    private float off;
    private float clear = float.PositiveInfinity;
    private float comes;

    public bool Released { get; private set; }

    /// <param name="handToController">Ragdoll hand to where its controller puts the hand bone, metres.</param>
    /// <param name="handToItem">Ragdoll hand to where the item's grip puts the hand bone, metres.</param>
    /// <param name="shortfall">How far the arm cannot reach its controller right now (<see cref="Shortfall"/>):
    /// release and rejoin are judged past it, so an arm that cannot physically get there keeps its weld
    /// (vr69 vr.230: crouched at a stoop the welded hand sat 0.33 m off).</param>
    /// <param name="blocked">Terrain between the shoulder and the controller (the hand cannot get through).</param>
    /// <param name="itemBlocked">The world holds the item itself back from where its controller puts it (a wall the
    /// walk presses it on, #17): a free carry could not get it there either, and a snap would put it inside the wall.
    /// Up to <see cref="KeepLag"/>, or past it with <paramref name="blocked"/> or <paramref name="placeBlocked"/>, the
    /// weld does not let go of it and a free item rejoins its hand; the ghost hand shows the controller. Once it has
    /// been false for <see cref="KeptQuiet"/> with the hand within <see cref="KeepLag"/>, the hand's time on the keep
    /// counts toward the hold.</param>
    /// <param name="placeBlocked">Where the item goes is shut off: terrain between the shoulder and the item's place,
    /// or another player's body in the sweep (#124, #119).</param>
    /// <param name="inside">The free item is inside a closed shape (the held-back probe's inside read), or a warp left
    /// it in or behind a prop (<see cref="ItemFollow.WarpLanded"/>). It never
    /// rejoins: the rejoin puts the hand on its grip in there, and the weld's first step dragged it out through a face
    /// (b32 d3, #295). Its way out is its place (<see cref="ItemFollow.SnapAsks"/> gives
    /// <see cref="ItemFollow.SnapProbe.Place"/>).</param>
    public bool Update(
        float handToController,
        float handToItem,
        float dt,
        float shortfall = 0f,
        bool blocked = false,
        bool itemBlocked = false,
        bool placeBlocked = false,
        bool inside = false
    )
    {
        if (settle > 0f)
            settle -= dt;
        if (Released && inside)
        {
            timer = 0f;
            still = 0f;
            best = float.PositiveInfinity;
            return true;
        }
        float reach = MathF.Max(shortfall, 0f);
        float lag = handToController - reach;
        // The item is judged past the shortfall too: free, it sits on the controller the arm cannot reach.
        float itemLag = handToItem - reach;
        if (Released && comes > 0f)
        {
            comes -= dt;
            if (itemLag >= Release)
            {
                timer = 0f;
                return true;
            }
        }
        bool kept = itemBlocked && (lag <= KeepLag || blocked || placeBlocked);
        bool toward = Released
            ? kept || (lag < Rejoin && itemLag < Release)
            : !kept && settle <= 0f && lag > Release;
        timer = toward ? timer + dt : 0f;
        // The welded hand's whole time past Release, kept or not, and its time in the keep's band with the world off
        // the item.
        off = !Released && settle <= 0f && lag > Release ? off + dt : 0f;
        clear = itemBlocked || lag > KeepLag ? 0f : clear + dt;
        if (Released && lag < Release && itemLag < Release)
        {
            if (lag < best - SettledStep)
            {
                best = lag;
                still = 0f;
            }
            else
                still += dt;
        }
        else
        {
            best = float.PositiveInfinity;
            still = 0f;
        }
        if (
            timer
                >= (
                    Released ? RejoinHold
                    : blocked ? BlockedHold
                    : ReleaseHold
                )
            || still >= SettledHold
            || (off >= ReleaseHold && clear >= KeptQuiet)
        )
        {
            Released = !Released;
            timer = 0f;
            off = 0f;
            still = 0f;
            best = float.PositiveInfinity;
            if (!Released)
                settle = Settle;
        }
        return Released;
    }

    /// <summary>Whether to ask if the world holds the item back: for a free item, and for a welded one whose hand
    /// lags its controller (<paramref name="lag"/>, past the arm's shortfall) once the equip has settled, as the gate
    /// itself waits. Before that the arm is on its way and the item can be metres from its place (#121).
    /// <paramref name="shifted"/>: the welded item rides out past an arm too short for its controller, so it moves
    /// with no hand lag at all and went 0.15 m into a prop unasked (#206).
    /// <paramref name="landed"/>: a warp left the item in or behind a prop (<see cref="ItemFollow.WarpLanded"/>); the
    /// warp moved its hand with it, so no lag ever asks (#295).</summary>
    public bool ProbesHeldBack(
        float lag,
        bool equipSettled,
        bool shifted = false,
        bool landed = false
    ) => Released || (equipSettled && (shifted || landed || lag > Rejoin));

    public void Reset()
    {
        Released = false;
        comes = 0f;
        timer = 0f;
        settle = 0f;
        still = 0f;
        best = float.PositiveInfinity;
        off = 0f;
        clear = float.PositiveInfinity;
    }

    /// <summary>Hands the item to the free carry now, as a release would; the rejoin rules weld it again once it has
    /// arrived (#230: a hand change welded the new hand to an item still on its way).</summary>
    /// <param name="handComes">How long (s) the hand has to come to an item put away from it before a rejoin may take it
    /// there: the rejoin puts the hand on the grip at once, and half a metre of that throws the body (#230, #383).</param>
    public void LetGo(float handComes = 0f)
    {
        Released = true;
        comes = handComes;
        timer = 0f;
        settle = 0f;
        still = 0f;
        best = float.PositiveInfinity;
        off = 0f;
        clear = float.PositiveInfinity;
    }

    /// <summary>How far a straight arm of <paramref name="armLength"/> from <paramref name="shoulder"/> falls short of
    /// <paramref name="target"/>, metres; 0 within reach.</summary>
    public static float Shortfall(Vector3 shoulder, Vector3 target, float armLength) =>
        MathF.Max(0f, Vector3.Distance(shoulder, target) - armLength);
}

/// <summary>
/// A just taken item on its way to the hand. The equip puts it where the game holds it (CharacterItems.cs:618), which can
/// be inside the suitcase it came from, and the weld kept it there as it keeps an item the player presses on a wall: a
/// rope shooter hung 0.3-1.2 m from its hand for 12 s, held by the case, its lid and a palm in turn (#383). Until it has
/// once been at the hand nobody has pressed it on anything: held back past <see cref="ItemFollow.SnapGap"/> for
/// <see cref="Hold"/> it is caught, and goes to the nearest open spot to its place
/// (<see cref="ItemFollow.OpenBack"/>).
/// </summary>
public sealed class TakenItem
{
    /// <summary>How long (s) the world holds it back before it is caught: with the equip's own settle, under a second
    /// after the grip.</summary>
    public const float Hold = 0.3f;

    /// <summary>How long (s) the hand has to follow a put item (<see cref="WeldGate.LetGo"/>): an arm let go came 0.4 m in
    /// 0.1 s.</summary>
    public const float HandComes = 0.3f;

    /// <summary>This near its place (m) it has reached the hand.</summary>
    public const float Arrived = 0.1f;

    private float heldFor;

    /// <summary>Taken and not yet at the hand.</summary>
    public bool Coming { get; private set; }

    public void Taken()
    {
        Coming = true;
        heldFor = 0f;
    }

    /// <summary>It reached the hand, or was put as near as the world lets it: from here on it is the player's to press on
    /// things.</summary>
    public void Done() => Coming = false;

    /// <param name="settled">The equip has settled: before that its pose and colliders are not its own.</param>
    /// <param name="itemBlocked">The world holds it back from its place.</param>
    /// <param name="byBody">Another player's body does: it gives way on its own, and no spot past it is open (#119).</param>
    /// <param name="gap">The item from its place (m), an arm too short for it not taken off: the item rides out past the
    /// hand (<see cref="ArmReach.HeldShift"/>).</param>
    /// <param name="dt">Seconds since the last update.</param>
    /// <returns>True while it is caught.</returns>
    public bool Update(bool settled, bool itemBlocked, bool byBody, float gap, float dt)
    {
        if (!Coming || !settled)
            return false;
        if (gap <= Arrived)
        {
            Done();
            return false;
        }
        // Counted down, not cleared: on its way from the case to its lid a probe or two reads clear.
        bool held = itemBlocked && !byBody && ItemFollow.Snaps(gap);
        heldFor = held ? heldFor + dt : MathF.Max(0f, heldFor - dt);
        return held && heldFor >= Hold;
    }
}

/// <summary>A held item carried by its rigidbody's velocity onto the controller-held pose: the hand's own motion plus a
/// fast pull onto the target, so it neither lags a moving hand nor springs past it.</summary>
public static class ItemFollow
{
    /// <summary>Time constant of the pull onto the target, seconds.</summary>
    public const float Tau = 0.06f;

    /// <summary>Fastest the item is carried, m/s (a hand swing; a thrown item leaves the hand first).</summary>
    public const float MaxSpeed = 15f;

    /// <summary>Fastest spin, rad/s.</summary>
    public const float MaxSpin = 30f;

    /// <summary>A free item farther than this from its place is put there at once, metres: a chase at
    /// <see cref="MaxSpeed"/> falls behind a target that jumps (a recentre, a warp) or something knocks it off.</summary>
    public const float SnapGap = 0.3f;

    public static bool Snaps(float gap) => gap > SnapGap;

    /// <summary>The held item is never welded to its hand and rides the free carry: a peer's copy (not
    /// <paramref name="local"/>) always, and the local player's pack on the <paramref name="strap"/> hold (#257). A pack
    /// weighs 50 kg where every other holdable but the Ancient Idol weighs 5 or 1 (<c>Item.mass</c>, Item.cs:117, as
    /// serialized on the prefabs), and its strap is 0.23-0.45 m from its held collider's centre: a weld there ties
    /// the light ragdoll hand to it. Welded, the Backpack sat 0.43-0.69 m and 30-38 degrees off its hold and the
    /// Jetpack 0.13-0.28 m (vr.594). The free carry writes the velocity itself, whatever the mass.</summary>
    public static bool RidesFree(bool local, bool strap) => !local || strap;

    /// <summary>A <paramref name="strap"/> pack the game's weld holds (not <paramref name="free"/> yet, an equip as the
    /// arms come back after a fall) stays on that weld until the arms have finished blending in
    /// (<paramref name="arms"/> at 1): breaking both hands' joints mid-blend, at arms 0.12, kicked the ragdoll to
    /// 2.2 m/s while the pack sat still on its target (vr.594b). A pack already free keeps riding free.</summary>
    public static bool StrapWaitsOnWeld(bool strap, bool free, float arms) =>
        strap && !free && arms < 1f;

    /// <summary>The held-back item has no way back but its place: it is <paramref name="inside"/> a closed shape
    /// (#295 gap 1), or in the map (<paramref name="room"/> 0) with no weld gate to bring it away, a strap pack (#257)
    /// or a peer's copy (gap 4), as <paramref name="ridesFree"/>. A gated item pressed into a wall is not stuck: its
    /// gate keeps it as vanilla does (#17). Letting the weld go there jumped vr.246's apple off its weld and case 4's
    /// torch across a slab (b29). The driver passes an item a warp left in or behind a prop as inside
    /// (<see cref="WarpLanded"/>).</summary>
    public static bool Stuck(bool inside, bool ridesFree, float room) =>
        inside || (ridesFree && room <= 0f);

    /// <summary>The held item a warp moved stays landed until a probe after the warp sees it clear. The warp turns
    /// the item's colliders off, moves it with the body and turns them on wherever it lands (Character.cs:1934-1940,
    /// 1966-1975, 1994-2000), in a prop or behind its face, where the keep held it until the hand pulled 0.5 m away
    /// for 0.9 s (vr.87, b41 g1). The driver passes a landed item as <see cref="Stuck"/>'s inside, so it leaves only
    /// through its clear, reachable place, and only after the <paramref name="warped"/> window, when its place is no
    /// longer stale. <paramref name="seenClear"/>: out of the map with its centre in the shoulder's reach (#295).
    /// <paramref name="sinceWarp"/>: seconds since the warp ended; past <see cref="WarpLandedFor"/> the latch goes, so
    /// an item whose own pose lies in the map (a Glider's hull in beach ground) is not held by it for good.</summary>
    public static bool WarpLanded(bool landed, bool warped, bool seenClear, float sinceWarp) =>
        warped || (landed && !seenClear && sinceWarp < WarpLandedFor);

    /// <summary>A probe sees a warp-landed item clear for <see cref="WarpLanded"/>: nothing holds it back on its way to
    /// its place (<paramref name="itemBlocked"/> false) and its probe box starts in nothing of the map
    /// (<paramref name="boxInMap"/> false). A held-back read is never clear, whatever room the sweep left: behind the
    /// shell's face, or pressed on a face its box starts in, it let the latch go with the torch still there (b46 w6,
    /// b47 rc3, #295). The box asks no own-shape test: through both faces of a thin concave shell, ComputePenetration
    /// read the torch out of it from tick to tick (b47 rc2, rc4).</summary>
    public static bool WarpSeenClear(bool itemBlocked, bool boxInMap) => !itemBlocked && !boxInMap;

    /// <summary>The world holds the held item back: the driver's read (<paramref name="itemBlocked"/>), or, while a
    /// warp's latch is on (<paramref name="landed"/>, past its warp window), its probe box starting in the map
    /// (<paramref name="boxInMap"/>). Through both faces of a thin concave shell the own-shape test and the sweep read
    /// the torch as only grazing it, so it was never shut in and its place exit never asked (b48 rc3, #295). Held back,
    /// it leaves through its place, clear and reachable (<see cref="SnapAsks"/>). Without the latch a box in the map is
    /// only a graze: an apple on a wall stays on its weld (vr.246).</summary>
    public static bool WarpHeldBack(bool itemBlocked, bool landed, bool boxInMap) =>
        itemBlocked || (landed && boxInMap);

    /// <summary>How long after a warp its latch (<see cref="WarpLanded"/>) can last: vr.509 case 9 opens the place
    /// about 1.3 s after the warp and wants the item back within 1 s.</summary>
    public const float WarpLandedFor = 5f;

    /// <summary>What must be clear before a free item is put in its place at once
    /// (<see cref="SnapAsks"/>).</summary>
    public enum SnapProbe
    {
        /// <summary>No snap: the item chases its place, or stays where the world holds it.</summary>
        None,

        /// <summary>Snap whatever lies between.</summary>
        Unguarded,

        /// <summary>Snap when nothing of the map lies between the item and its place.</summary>
        Way,

        /// <summary>Snap when the place itself is clear of the map: a stuck or past-keep held-back item's way out
        /// (#295).</summary>
        Place,
    }

    /// <summary>Which probe decides the snap of a free item <paramref name="gap"/> from its place, local or a peer's
    /// copy alike (#295 gap 4: a peer's copy snapped unguarded). A <paramref name="warped"/> item snaps unguarded past
    /// <see cref="SnapGap"/>, and an item nothing holds back snaps there along a clear way (#206). One the world holds
    /// back goes to its place, if that is clear, when it is <paramref name="stuck"/> (no velocity gets it out, so it
    /// would press on a prop's inner face for good, gap 1) or <paramref name="pastKeep"/> (resting at a wall the gate
    /// would rejoin its hand to in a loop, gap 6), at any gap; otherwise it stays for its weld gate. Never with its
    /// place shut off (<paramref name="placeBlocked"/>): the far side of a fence or a rock fin is clear, so a hand
    /// reached 0.3 m through one took the item with it (#124), and another player's body is in the way (#119).</summary>
    /// <param name="itemBlocked">The world holds the item back: the driver's sweep, or the item's own shape meeting a
    /// face its box starts in, which a sweep cannot see (the driver's ShapeRoom, #295).</param>
    /// <param name="stuck">See <see cref="Stuck"/>; read only with <paramref name="itemBlocked"/>.</param>
    /// <param name="placeBlocked">Terrain between the shoulder and the item's place either way, or a body in the
    /// sweep, as <see cref="WeldGate.Update"/> takes it.</param>
    /// <param name="pastKeep">The item lags its place past <see cref="WeldGate.KeepLag"/> beyond the arm's
    /// shortfall.</param>
    public static SnapProbe SnapAsks(
        float gap,
        bool warped,
        bool itemBlocked,
        bool stuck,
        bool placeBlocked,
        bool pastKeep
    ) =>
        warped ? (Snaps(gap) ? SnapProbe.Unguarded : SnapProbe.None)
        : !itemBlocked ? (Snaps(gap) ? SnapProbe.Way : SnapProbe.None)
        : placeBlocked ? SnapProbe.None
        : stuck || pastKeep ? SnapProbe.Place
        : SnapProbe.None;

    /// <summary>What every held-item probe shrinks the item's collider box by on each side, metres: Unity's default
    /// contact offset, so an item resting on a wall does not read as in it (#295).</summary>
    public const float ProbeSkin = 0.01f;

    /// <summary>Smallest half-extent of the probe box, metres, so a thin item's probe never collapses.</summary>
    public const float ProbeMin = 0.005f;

    /// <summary>The probe box's half-extents from the item's own collider box <paramref name="half"/>: its real
    /// extent, where the old renderer-bounds sphere missed a long item's far end and read a wall a turned thin one
    /// only grazed (#295 gaps 2 and 5).</summary>
    public static Vector3 ProbeHalf(Vector3 half) =>
        Vector3.Max(half - new Vector3(ProbeSkin), new Vector3(ProbeMin));

    /// <summary>Spacing of the samples <see cref="RoomAlong{TProbe}"/> takes along a held item's way, metres: two skins.
    /// A sample sinks only while the item is a skin into a collider and a skin short of through it, so the item cannot
    /// step over one when its own thickness along the way plus the collider's exceeds 2 x ShapeStep (0.04 m): a torch and
    /// case 4's 0.03 m slab (#295).</summary>
    // shortcut: an item thinner than 0.01 m along its way can step over a 0.03 m slab between samples; halve the step
    // (or step by the item's own extent) if a flat item is seen to pass a thin wall.
    // Past MaxShapeSamples (a way over 1.28 m) the samples spread out and thicker items can step over it too; such a gap
    // is usually a warp, which snaps unguarded, so cap the spacing instead if an unwarped long snap is seen to pass one.
    public const float ShapeStep = 2f * ProbeSkin;

    /// <summary>Most samples one way takes: past 64 steps (1.28 m) they spread out instead.</summary>
    public const int MaxShapeSamples = 64;

    /// <summary>The held item's own shape, moved <c>along</c> metres on its way, sinks deeper than
    /// <see cref="ProbeSkin"/> into one collider. The driver tests the item's colliders; a test gives a slab.</summary>
    public interface IShapeProbe
    {
        bool SinksAt(float along);
    }

    /// <summary>How far a held item may move along its way of <paramref name="dist"/> metres before its own shape sinks
    /// into the probed collider: the sample before the first that sinks, never under <see cref="ProbeSkin"/> (a contact's
    /// worth, so a hand pushed into the face still slides it along), or infinity. One sample each
    /// <see cref="ShapeStep"/>, at most <see cref="MaxShapeSamples"/>, the last on the place; the start is the caller's.
    /// For a collider the probe box starts in, where a sweep sees no face (#295).</summary>
    public static float RoomAlong<TProbe>(float dist, ref TProbe probe)
        where TProbe : struct, IShapeProbe
    {
        if (!(dist > 0f))
            return float.PositiveInfinity;
        // The 1e-4 keeps an exact multiple (0.04 / 0.02) at 2 samples, not 3.
        int n = Math.Clamp((int)MathF.Ceiling(dist / ShapeStep - 1e-4f), 1, MaxShapeSamples);
        for (int k = 1; k <= n; k++)
        {
            if (probe.SinksAt(dist * k / n))
                return MathF.Max(ProbeSkin, dist * (k - 1) / n);
        }
        return float.PositiveInfinity;
    }

    /// <summary>Spacing (m) of the spots <see cref="OpenBack{TProbe}"/> tries.</summary>
    public const float BackStep = 0.05f;

    /// <summary>Farthest (m) short of its place a taken item is put.</summary>
    public const float BackMost = 0.6f;

    /// <summary>Nearest (m) to the shoulder a spot short of the place is: no item before the player's face.</summary>
    public const float BackClear = 0.3f;

    /// <summary>A spot <c>back</c> metres short of the held item's place on the line to the holder's shoulder is open: the
    /// item clears the map there and nothing lies between it and the shoulder.</summary>
    public interface IBackProbe
    {
        bool OpenAt(float back);
    }

    /// <summary>How far short of its place, toward the shoulder, a caught item (<see cref="TakenItem"/>) is put: 0 on the
    /// place itself, else the first open spot that brings it at least <see cref="SnapGap"/> nearer, -1 for none. The
    /// place can lie in something else again (#383: a palm beside the suitcase), and the item then stops on its near side,
    /// as a hand carrying it there would. On the shoulder's line, so it is never put past a fence or a fin (#124).</summary>
    /// <param name="gap">The item from its place (m).</param>
    /// <param name="toShoulder">The place from the shoulder (m).</param>
    public static float OpenBack<TProbe>(float gap, float toShoulder, ref TProbe probe)
        where TProbe : struct, IBackProbe
    {
        // The place itself is asked however near the shoulder the player holds it.
        float most = MathF.Min(
            MathF.Min(gap - SnapGap, BackMost),
            MathF.Max(0f, toShoulder - BackClear)
        );
        for (int k = 0; k * BackStep <= most + 1e-4f; k++)
        {
            if (probe.OpenAt(k * BackStep))
                return k * BackStep;
        }
        return -1f;
    }

    /// <summary>How far short of its place, toward the holder's shoulder, an item the equip left in the map is put at its
    /// attach: the first open spot from where it lies, <paramref name="lies"/> metres back, on to the shoulder's
    /// <see cref="BackClear"/>; -1 for none. The spots nearer its place are deeper in what it is in. Left there, the
    /// map pushed the welded spike out with 1300-1800 N·s a tick through the hand into the body (#393).</summary>
    /// <param name="lies">The item short of its place along the line to the shoulder (m).</param>
    /// <param name="toShoulder">The place from the shoulder (m).</param>
    public static float OutOfTheMap<TProbe>(float lies, float toShoulder, ref TProbe probe)
        where TProbe : struct, IBackProbe
    {
        float most = MathF.Max(0f, toShoulder - BackClear);
        for (
            int k = (int)MathF.Ceiling(MathF.Max(0f, lies) / BackStep - 1e-4f);
            k * BackStep <= most + 1e-4f;
            k++
        )
        {
            if (probe.OpenAt(k * BackStep))
                return k * BackStep;
        }
        return -1f;
    }

    /// <summary>The world holds the item off its controller and the hand stays with it: the arm reaches no further
    /// (<see cref="HeldBackReach"/>) and the ghost hand shows the controller. A welded item, and a pack on its
    /// <paramref name="strap"/>, which rides <paramref name="free"/> but hangs from that hand all the same (#257).</summary>
    public static bool ArmHeldBack(bool itemBlocked, bool free, bool strap) =>
        itemBlocked && (!free || strap);

    /// <summary>A <paramref name="localPack"/> the game welds at an equip passes its holder's body from that attach,
    /// where the equip has just turned its colliders on: with the hand carrying it (<paramref name="handCarries"/>) the
    /// free carry takes it over a tick later, in its holder's legs (an equip while the arms blend back after a
    /// get-up, #257). Not with the hand out of tracking, when the game goes on holding it, nor on a
    /// <paramref name="handBack"/> (a fall, a pass-out): the game holds that one as in flat play. Any other item the
    /// game welds waits (<see cref="PassesBodyFree"/>).</summary>
    public static bool PassesBodyAtAttach(bool localPack, bool handCarries, bool handBack) =>
        localPack && handCarries && !handBack;

    /// <summary>A free item starts passing its holder's body once its equip has settled, or at once when it comes
    /// <paramref name="fromGameWeld"/>: that weld is made after the colliders are back on (CharacterItems.cs:626-637), and
    /// a pack whose hand came back inside the settle rode free in its holder's legs until it ended (#257).</summary>
    /// <param name="strapPack">A pack on its strap passes it from the equip's first tick: the Jetpack's held collider sits
    /// under a mesh the game turns on an Update later (Backpack.cs:42), out of the equip's own list, so it was solid in its
    /// holder's head and torso while the equip still ran, and threw the body (#317).</param>
    public static bool PassesBodyFree(
        bool equipSettled,
        bool fromGameWeld,
        bool strapPack = false
    ) => equipSettled || fromGameWeld || strapPack;

    /// <summary>The local pack on its strap (<paramref name="localStrap"/>) rides free on the game's own hold: its
    /// holding hand is out of tracking while the arms are still driven (<paramref name="armsCarry"/>). The game's
    /// two-hand weld would tie the other, tracked arm to 50 kg held where the game holds it; around such a weld the hip
    /// went 0.44 m at 2 m/s (vr.594b, #257). With the arms let go (a fall, a pass-out, an emote, a stale pose) no arm
    /// pulls on that weld and the pack goes back to it; any other item keeps its one-hand weld, which follows the
    /// game's arm.</summary>
    public static bool RidesGameHold(bool localStrap, bool armsCarry, bool handTracked) =>
        localStrap && armsCarry && !handTracked;

    /// <summary>With no hand-carried pose left (the arms let go, the pose stale), a <paramref name="free"/> item
    /// goes back to a weld only if it is the very item the carry had free (<paramref name="carried"/>). A gate left
    /// released by the last item must not weld or hand back the next one: its equip runs four ticks with its
    /// colliders off (CharacterItems.cs:583-633), a body pass set then is dropped and never redone, and a hand-back
    /// there adds a pair of joints the equip's own attach doubles (#257, the #230 class).</summary>
    public static bool GoesBackToAWeld(bool free, bool carried) => free && carried;

    /// <summary>A worn rocket's ride (lit or firing, Avatar RocketRide) takes the held item to the game's own two-hand
    /// hold once the tracked arms are fully let go (<paramref name="armWeight"/> 0), whatever holds it then: the one-hand
    /// weld, no joint (a rejoin declined under the release) or the free carry. Not under half-driven arms (the #230
    /// class), and once: <paramref name="onGameWeld"/> once the game's weld is on (#250).</summary>
    public static bool RideGoesToGameHold(float armWeight, bool onGameWeld) =>
        armWeight <= 0f && !onGameWeld;

    /// <summary>The game's equip seats the body before it welds: every ragdoll part on its animated pose, velocities
    /// zeroed (CharacterItems.cs:604-607, :617-623), so AttachItem's teleport of both hands onto the grips (:643-646)
    /// moves them only as far as the animation is off. A worn rocket's hand-back (<paramref name="ride"/>) does the same
    /// in the fuse, and only with the arms fully let go (<paramref name="armWeight"/> 0: half-driven arms bend the saved
    /// targets toward the controllers); never in the burn (<paramref name="firing"/>), where it would zero the flight's
    /// velocity, and never on a body out of control (<paramref name="controlled"/>: down, falling or ragdolled), which a
    /// snap would stop mid-fall (the #230 class, #250).</summary>
    public static bool SeatsBodyOnGameHold(
        bool ride,
        float armWeight,
        bool firing,
        bool controlled
    ) => ride && armWeight <= 0f && !firing && controlled;

    /// <summary>How far along its line from the hip the game holds an item whose way meets terrain
    /// <paramref name="hit"/> m along a cast begun 0.2 m behind the hip (<c>GetItemHoldPos</c> with
    /// <c>pushOffTerrain</c>, CharacterItems.cs:707-717), metres from the hip; negative puts it behind the hip. Read
    /// here so the cast can use a cached mask: the game's own builds one per call (:711).</summary>
    public static float GameHoldReach(float hit) => MathF.Max(hit, 0.2f) - 0.4f;

    /// <summary>Farthest (m) the arm reaches past its ragdoll hand while the weld keeps an item the world holds back
    /// (<see cref="HeldBackReach"/>).</summary>
    public const float HeldBackPress = 0.05f;

    /// <summary>A character's <paramref name="body"/> stops the <paramref name="holder"/>'s held item as a wall does:
    /// any body but the holder's own, which the item passes, and the one riding with the holder, always in the way of
    /// its hands (#119).</summary>
    public static bool BodyHoldsItemBack(
        object body,
        object holder,
        object carried,
        object carrier
    ) =>
        body != null
        && !ReferenceEquals(body, holder)
        && !ReferenceEquals(body, carried)
        && !ReferenceEquals(body, carrier);

    /// <summary>
    /// Where the arm reaches while the world holds its welded item back: <paramref name="target"/> (the controller's
    /// hand bone), but never more than <see cref="HeldBackPress"/> past the ragdoll <paramref name="hand"/>. The arm's
    /// muscles push on the hip by half of each pull (Bodypart.cs:193-205), so reaching for a controller the item
    /// cannot get to pushed the body off the item's contact: a torch kept on the scout cannon lifted the body onto it
    /// (#116, vr.87). The item stays in the hand as in vanilla; the ghost hand shows the controller.
    /// </summary>
    public static Vector3 HeldBackReach(Vector3 hand, Vector3 target)
    {
        var d = target - hand;
        float len = d.Length();
        return len > HeldBackPress ? hand + d * (HeldBackPress / len) : target;
    }

    /// <summary>Velocity a free item keeps after <see cref="SnapGap"/> put it on its place. A target that moved more than
    /// SnapGap in this tick jumped (a snap turn, a recentre, a peer's pose jump): kept as velocity, it would fly the item
    /// the whole jump past its place for a step, so it is dropped. A hand's own motion stays, at the chase's limit.</summary>
    public static Vector3 SnapVelocity(Vector3 handVelocity, float dt)
    {
        if ((handVelocity * dt).LengthSquared() > SnapGap * SnapGap)
            return Vector3.Zero;
        float speed = handVelocity.Length();
        return speed > MaxSpeed ? handVelocity * (MaxSpeed / speed) : handVelocity;
    }

    public static Vector3 Velocity(Vector3 position, Vector3 target, Vector3 handVelocity, float dt)
    {
        var v = handVelocity + (target - position) * Gain(dt);
        float speed = v.Length();
        return speed > MaxSpeed ? v * (MaxSpeed / speed) : v;
    }

    /// <summary>Angular velocity (rad/s, world axis) that turns <paramref name="rotation"/> onto
    /// <paramref name="target"/>.</summary>
    public static Vector3 Spin(Quaternion rotation, Quaternion target, float dt)
    {
        var delta = Quaternion.Normalize(target * Quaternion.Inverse(rotation));
        if (delta.W < 0f)
            delta = new Quaternion(-delta.X, -delta.Y, -delta.Z, -delta.W);
        float sin = MathF.Sqrt(delta.X * delta.X + delta.Y * delta.Y + delta.Z * delta.Z);
        if (sin < 1e-6f)
            return Vector3.Zero;
        float angle = 2f * MathF.Atan2(sin, delta.W);
        var axis = new Vector3(delta.X, delta.Y, delta.Z) / sin;
        return axis * MathF.Min(angle * Gain(dt), MaxSpin);
    }

    /// <summary>
    /// A hand-carried item's per-tick drag, applied to its motion against the body (<paramref name="bodyVelocity"/>)
    /// only. Vanilla drags the held item like a free body (velocity times <paramref name="drag"/>) and balances that
    /// with the walk's own push on it; the two cancel only while the body walks unhindered. Against a wall, a slope
    /// or the walk's ramp the push alone (5 kg at about 27 m/s^2) shoved the welded hand 0.3 m off its controller.
    /// </summary>
    public static Vector3 BodyDrag(Vector3 velocity, Vector3 bodyVelocity, float drag) =>
        bodyVelocity + (velocity - bodyVelocity) * drag;

    /// <summary>Never more than the whole gap in one tick.</summary>
    private static float Gain(float dt) => dt > 0f ? MathF.Min(1f / Tau, 1f / dt) : 1f / Tau;
}
