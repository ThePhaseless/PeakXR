using System.Collections.Generic;
using PeakXR.Core;
using PeakXR.UI.Passport;
using UnityEngine;
using NVector3 = System.Numerics.Vector3;

namespace PeakXR.Avatar;

/// <summary>
/// Hold profile (handedness, grip preset), shape and grip points of a held item. The profile comes from
/// <see cref="ItemHoldTable"/>: known names first, else traits read from the item's components and size, so new
/// items from future game versions still get a sensible profile. Profiles and shapes are cached per item id; the grip
/// fit (close-in shifts, left hold, second-grip line) per item id and drawn scale; grip transforms and the forearm
/// guards' results per instance, so each driver keeps its own.
/// </summary>
internal sealed class ItemHoldInfo
{
    public HoldProfile Profile;
    public bool Edible;

    /// <summary>A launcher that fires along its own +Z barrel (the shooters HandAim.TryBarrel aims): two hands lay
    /// it along the two-hand axis (<see cref="GripMath.TwoHandAim"/>).</summary>
    public bool Aimed;

    /// <summary>Its use goes along its own +Z, as HandAim.TryBarrel casts it: an <see cref="Aimed"/> launcher's barrel
    /// or a piton's blade. The hold turns that axis onto the hand's aim (<c>Interaction.AimHoldAlignment</c>).</summary>
    public bool Barrel;

    /// <summary>The side a person turns to their eyes to look at the item (a face, a dial, a cover), in the item's
    /// frame (Core <see cref="ItemFront"/>, docs/research/item-fronts.csv); false for an item whose use fixes how it
    /// is held, one with no such side, or one the table does not know.</summary>
    public bool HasFront;
    public Vector3 Front;

    /// <summary>A pack (any <see cref="Backpack"/>): it hangs from the fist by its top (Core <see cref="PackStrap"/>,
    /// <see cref="PackTop"/>), in either hand, the left the plain mirror; it has no second grip and no front turn, and
    /// <see cref="Front"/> only aims it outward.</summary>
    internal bool Strap;

    private Vector3 strapTop;

    /// <summary>A pack's collider corners in its item frame (<see cref="PackFeet"/>); null for any other item.</summary>
    internal Vector3[] StrapFeet;

    /// <summary>The drawn meshes' bounds in the item's own frame (the grips' preview hands are inactive by then,
    /// HandVisual.cs:9). Zero size when the item draws nothing.</summary>
    public Vector3 BoundsMin;
    public Vector3 BoundsMax;

    /// <summary>Item children named <c>Hand_R</c>/<c>Hand_L</c>: where vanilla puts the hands
    /// (<c>CharacterItems.GetItemPosRight</c>, CharacterItems.cs:879). The game's own grips, for the game baselines;
    /// the hold uses the effective ones (<see cref="GripLocal"/>, <see cref="SecondGripLocal"/>). The transforms are
    /// never moved: vanilla peers read them (CharacterItems.cs:859-907).</summary>
    public Transform GripRight;
    public Transform GripLeft;

    /// <summary>
    /// World position of the secondary hand's grip on the bound item: the effective <c>Hand_L</c> for a right-primary
    /// hold, where the left hold puts it for a left-primary one (<see cref="HoldLocal"/>), where it is drawn
    /// (<see cref="HeldItemScale.ToVisual"/>). False without a second grip (<see cref="HasSecondGrip"/>).
    /// </summary>
    public bool SecondGrip(bool primaryLeft, out Vector3 world)
    {
        world = default;
        if (!HasSecondGrip)
            return false;
        world = HeldItemScale.ToVisual(
            item,
            item.transform.TransformPoint(
                HoldLocal(SecondGripLocal, primaryLeft, primaryGrip: false)
            )
        );
        return true;
    }

    /// <summary>
    /// World ends of the segment the secondary hand may close on (<see cref="SecondLine"/>), mapped as
    /// <see cref="SecondGrip"/> maps its point: through this hold and where the item is drawn. Both ends are the same
    /// point on an item with a single grip. False without a second grip.
    /// </summary>
    public bool SecondLineWorld(bool primaryLeft, out Vector3 a, out Vector3 b)
    {
        if (!SecondLine(out a, out b))
            return false;
        a = HeldItemScale.ToVisual(
            item,
            item.transform.TransformPoint(HoldLocal(a, primaryLeft, primaryGrip: false))
        );
        b = HeldItemScale.ToVisual(
            item,
            item.transform.TransformPoint(HoldLocal(b, primaryLeft, primaryGrip: false))
        );
        return true;
    }

    /// <summary>The item offers its <c>Hand_L</c> as a second grip: vanilla never joins a left hand to a
    /// <c>rightHandOnly</c> item (CharacterItems.cs:641-651), and the dagger's <c>Hand_L</c> sits 0.5 m off it.</summary>
    internal bool HasSecondGrip =>
        item != null && GripLeft != null && !item.rightHandOnly && !Strap;

    /// <summary>The second grip in the item frame for a right-primary hold at game size: <c>Hand_L</c> plus its
    /// close-in shift, else the effective primary grip.</summary>
    internal Vector3 SecondGripLocal =>
        HasSecondGrip ? GripLeft.localPosition + LeftGripShift : GripLocal;

    /// <summary>
    /// The segment of the item frame (right-primary hold, game size) the second hand may close on: the walked
    /// second-grip line on a stick or pole, else both ends at <see cref="SecondGripLocal"/>. False without a second
    /// grip.
    /// </summary>
    internal bool SecondLine(out Vector3 a, out Vector3 b)
    {
        a = b = default;
        if (!HasSecondGrip)
            return false;
        ref readonly var f = ref Left();
        if (f.HasLine)
        {
            a = f.LineA;
            b = f.LineB;
        }
        else
            a = b = GripLeft.localPosition + f.LeftGripShift;
        return true;
    }

    /// <summary>
    /// A grip point of the item as the game authored it for a right-primary hold (<c>Hand_R</c> for the holding hand,
    /// <c>Hand_L</c> for the second) where this hold has it: reflected across the item's left-hold plane and shifted
    /// back onto the item for a left-primary hold (<see cref="LeftHold"/>).
    /// </summary>
    public Vector3 HoldLocal(Vector3 gameLocal, bool primaryLeft, bool primaryGrip)
    {
        if (!primaryLeft || item == null)
            return gameLocal;
        // The strap hold's left hand is the plain mirror across x = 0 (PackStrap).
        if (Strap)
            return new Vector3(-gameLocal.x, gameLocal.y, gameLocal.z);
        ref readonly var left = ref Left();
        return LeftHold.Reflect(gameLocal.N(), left.Mirror).U()
            + (primaryGrip ? left.Shift : left.SecondShift);
    }

    /// <summary>How far this hold's fist (the holding hand's with <paramref name="primaryGrip"/>, else the second
    /// hand's: the controller origin with that hand's bone on the effective grip) is from the item's colliders,
    /// metres; NaN without that grip, an enabled collider or the fit. Self-test vr.244.</summary>
    internal float HoldGap(bool primaryLeft, bool primaryGrip)
    {
        var grip = primaryGrip ? GripRight : GripLeft;
        var rig = HandRig.Built(!primaryGrip);
        if (item == null || grip == null || rig == null || (!primaryGrip && !HasSecondGrip))
            return float.NaN;
        if (!FitReady || HeldItemScale.Scaled(item))
            return float.NaN;
        var fist = Fist(
            rig,
            primaryGrip ? GripLocal : SecondGripLocal,
            Quaternion.Inverse(item.transform.rotation) * grip.rotation
        );
        float gap = Gap(HoldLocal(fist, primaryLeft, primaryGrip), out _);
        return float.IsInfinity(gap) ? float.NaN : gap;
    }

    /// <summary>The bound item's grip fit is measured (or needs none) for its current drawn scale; until then the
    /// hold uses the game grips and the plain mirror.</summary>
    internal bool FitReady => item != null && Left().Ready;

    /// <summary>Every left-hold plane put the left forearm deeper than the guard limit, so the gap rules' choice
    /// stands (self-test vr.504).</summary>
    internal bool LeftPlanesOut => item != null && Left().PlanesOut;

    /// <summary>The left hold's forearm depth on its plane as the fit's straight forearm reads it (self-test vr.504,
    /// beside the drawn arm's); NaN unmeasured.</summary>
    internal float LeftPlaneDepth => item != null && Left().Ready ? Left().PlaneDepth : float.NaN;

    /// <summary>The close-in shift of <c>Hand_R</c> in the item frame (<see cref="GripFit"/>); zero for most
    /// items.</summary>
    internal Vector3 RightShift => item != null ? Left().RightShift : Vector3.zero;

    private Vector3 LeftGripShift => item != null ? Left().LeftGripShift : Vector3.zero;

    /// <summary>The bound item's front and back differ, so its left hold keeps the side facing the player (self-test
    /// notes).</summary>
    internal bool LeftHasFront => item != null && Left().Front;

    /// <summary>What the bound item's named left plane breaks (its far end, the forearm limit), or null (vr.504).</summary>
    internal string LeftNamedProblem => item != null ? Left().NamedProblem : null;

    /// <summary>The left hold's plane shows the player the same side of the item as the right hold, within a right
    /// angle (<see cref="MirrorPlane.KeepsFront"/>): false for the half turn and a plane leaning like it.</summary>
    internal bool LeftKeepsFront => item == null || Left().Mirror.KeepsFront;

    /// <summary>The plane the bound item's left hold mirrors across (self-test notes).</summary>
    internal LeftPlane LeftPlaneUsed => item != null ? Left().Plane : LeftPlane.Origin;

    /// <summary>The bound item's far end means nothing in the left hold: it has no long axis, or the hold turns it round
    /// across a plane the item is even about, where that end looks the same as the other (self-test vr.244 skips its
    /// far-end check then).</summary>
    internal bool LeftTurnsEnd
    {
        get
        {
            if (item == null || GripRight == null)
                return false;
            if (!Left().LongAxis)
                return true;
            ref readonly var left = ref Left();
            var grip = GripLocal.N();
            return LeftHold.TurnsEnd(
                left.Mirror,
                grip,
                HeldItemShape.FarEnd(BoundsMin.N(), BoundsMax.N(), grip)
            );
        }
    }

    /// <summary>The holding hand's grip in the item frame for this hold: the pivot the item is drawn smaller
    /// about.</summary>
    public Vector3 HoldPivot(bool primaryLeft) =>
        HoldLocal(GripLocal, primaryLeft, primaryGrip: true);

    /// <summary>The item-frame pose that follows the plain mirror of the right hold for a left-primary hold
    /// (<see cref="LeftHold.Correction"/>).</summary>
    public void LeftCorrection(out Vector3 pos, out Quaternion rot)
    {
        ref readonly var left = ref Left();
        LeftHold.Correction(left.Mirror, left.Shift.N(), out var p, out var r);
        pos = p.U();
        rot = r.U();
    }

    /// <summary>The grip the holding hand takes (the effective <c>Hand_R</c>: the game's plus its close-in shift,
    /// else <c>Hand_L</c>; a pack's top, <see cref="PackTop"/>; mirrored for the left hand), in the item frame: the
    /// pivot the item is drawn smaller about.</summary>
    public Vector3 GripLocal =>
        Strap ? strapTop
        : GripRight != null ? GripRight.localPosition + RightShift
        : GripLeft != null ? GripLeft.localPosition + LeftGripShift
        : Vector3.zero;

    /// <summary>The holding grip's rotation in the item frame, as CharacterItems.GetItemRotRight reads it
    /// (CharacterItems.cs:879-894); identity without a grip. Shifts never turn it.</summary>
    internal Quaternion GripRotLocal
    {
        get
        {
            var grip = GripRight != null ? GripRight : GripLeft;
            return item != null && grip != null
                ? Quaternion.Inverse(item.transform.rotation) * grip.rotation
                : Quaternion.identity;
        }
    }

    /// <summary>The item's thinnest side, metres: what the fingers close round.</summary>
    public float Thickness
    {
        get
        {
            var s = BoundsMax - BoundsMin;
            return Mathf.Min(s.x, Mathf.Min(s.y, s.z));
        }
    }

    private struct Entry
    {
        public HoldProfile Profile;
        public bool Edible;
        public bool Aimed;
        public bool Barrel;
        public bool HasFront;
        public Vector3 Front;
        public bool Strap;
        public Vector3 Top;
        public Vector3[] Feet;
        public Vector3 Min;
        public Vector3 Max;
    }

    /// <summary>The grips of an item id at one drawn scale, measured once its colliders are on.</summary>
    private struct Fit
    {
        public bool Ready;

        /// <summary>Close-in shifts of <c>Hand_R</c> and <c>Hand_L</c> (<see cref="GripFit"/>), item frame.</summary>
        public Vector3 RightShift;
        public Vector3 LeftGripShift;

        /// <summary>The second-grip line (right-primary item frame, game size), when the walk found one.</summary>
        public bool HasLine;
        public Vector3 LineA;
        public Vector3 LineB;

        /// <summary>Every left-hold plane was deeper than the guard limit.</summary>
        public bool PlanesOut;

        /// <summary>The kept plane's left forearm depth as the fit's straight forearm reads it, metres.</summary>
        public float PlaneDepth;

        public LeftPlane Plane;
        public Vector3 Centre;

        /// <summary>The plane of a <see cref="LeftPlane.Named"/> fit (Core <see cref="ItemMirror"/>).</summary>
        public MirrorPlane Named;

        /// <summary>What a named plane breaks that the collider rules keep (its far end, the forearm limit), or null.</summary>
        public string NamedProblem;

        /// <summary>The plane the left hold mirrors across: the axis plane, or the named one.</summary>
        public readonly MirrorPlane Mirror =>
            Plane == LeftPlane.Named ? Named : MirrorPlane.Of(Plane, Centre.N());
        public Vector3 Shift;
        public Vector3 SecondShift;

        /// <summary>The item has a far end (<see cref="LeftHold.HasLongAxis"/>).</summary>
        public bool LongAxis;

        /// <summary>The item's front and back differ (<see cref="LeftHold.HasFront"/>).</summary>
        public bool Front;
    }

    private static readonly Fit Unmeasured;

    private static readonly Dictionary<ushort, Entry> byId = new();

    /// <summary>Fits keyed by item id, drawn scale and grip pose (<see cref="FitKey"/>): the local player's own item is
    /// drawn at <c>Interaction.HeldItemScale</c>, a peer's view of it at game size, and an item's own animation can move
    /// its <c>Hand_R</c>.</summary>
    private static readonly Dictionary<(int, int, int, int), Fit> fits = new();

    /// <summary>Self-test vr.504: fits measured, their total and longest time, milliseconds. A fit runs on the frame an
    /// item is first held at a grip pose, so it must stay short (#254).</summary>
    internal static int FitCount;
    internal static float FitMilliseconds;
    internal static float FitMillisecondsMax;

    /// <summary>How far, in cells, the grip moves from the last key's cell before the key changes.</summary>
    private const float FitGripHold = 1.5f;
    private static readonly HashSet<int> slideLogged = new();
    private static readonly List<MeshFilter> filters = new();
    private static readonly List<SkinnedMeshRenderer> skins = new();

    private Item item;

    private static readonly NVector3[] probes = new NVector3[LeftHold.ProbeCount];
    private static readonly float[] probeGaps = new float[LeftHold.ProbeCount];
    private static readonly float[] reflectedGaps = new float[LeftHold.ProbeCount];
    private static readonly NVector3[] armRight = new NVector3[HoldGuard.ForearmSamples];
    private static readonly NVector3[] armScratch = new NVector3[HoldGuard.ForearmSamples];
    private static readonly NVector3[] armControl = new NVector3[HoldGuard.ForearmSamples];

    // shortcut: a peer's game-size view of an item uses the plane chosen for game size, not the holder's drawn one;
    // upgrade only if a two-player check shows a visible mismatch.
    private (int, int, int, int) FitKey(out float s)
    {
        s = HeldItemScale.Factor(item);
        int idScale = item.itemID * 64 + Mathf.Clamp(Mathf.RoundToInt(s / 0.05f), 1, 63);
        // The grip's pose in 2 cm cells: the ritual dagger's idle clip holds Hand_R 0.05 m off the prefab's pose (#254).
        var grip = GripRight != null ? GripRight.localPosition : Vector3.zero;
        int id = item.GetInstanceID();
        if (keyStates.Count > 512)
            keyStates.Clear();
        keyStates.TryGetValue(id, out var st);
        if (st.Frame != Time.frameCount)
        {
            st.Still =
                (grip - st.Grip).sqrMagnitude < FitGripStill * FitGripStill ? st.Still + 1 : 0;
            st.Grip = grip;
            st.Frame = Time.frameCount;
        }
        var g = grip / FitGripStep;
        // The item instance keeps its key (every holder of it reads one fit) while it is in use (a stab in progress),
        // while its grip is still moving (a clip blending in), and while the grip stays within FitGripHold cells.
        bool keep =
            st.Key.Item1 == idScale
            && (
                item.isUsingPrimary
                || item.isUsingSecondary
                || item.castProgress > 0f
                || st.Still < FitStillFrames
                || (
                    Mathf.Abs(g.x - st.Key.Item2) <= FitGripHold
                    && Mathf.Abs(g.y - st.Key.Item3) <= FitGripHold
                    && Mathf.Abs(g.z - st.Key.Item4) <= FitGripHold
                )
            );
        if (!keep)
            st.Key = (idScale, Mathf.RoundToInt(g.x), Mathf.RoundToInt(g.y), Mathf.RoundToInt(g.z));
        keyStates[id] = st;
        return st.Key;
    }

    /// <summary>Self-test vr.504: forgets every fit, so the sweep measures and times each item's fit itself.</summary>
    internal static void ForgetFits()
    {
        fits.Clear();
        keyStates.Clear();
    }

    /// <summary>Per item instance: the key its fit is read under and how long its grip has held still.</summary>
    private struct KeyState
    {
        public (int, int, int, int) Key;
        public Vector3 Grip;
        public int Still;
        public int Frame;
    }

    private static readonly Dictionary<int, KeyState> keyStates = new();

    /// <summary>A grip that moves less than this in a frame is still, metres.</summary>
    private const float FitGripStill = 0.002f;

    /// <summary>Frames the grip must hold still before the key moves to its new cell: a clip blending in is fitted at
    /// its rest, not on the way.</summary>
    private const int FitStillFrames = 3;

    /// <summary>How finely the fit cache tells grip poses apart, metres.</summary>
    private const float FitGripStep = 0.02f;

    /// <summary>The bound item's fit at its current drawn scale: measured on the first call that may (Item.SetState
    /// makes the colliders solid while held, Item.cs:779; never on a scaled or shrunk copy), then cached; the game
    /// grips and the plain mirror until then.</summary>
    // shortcut: the fit uses the wrist offsets of the moment it is measured, so a later Avatar wrist tweak reaches only
    // items measured after it; add the offsets to the key if testers tweak wrists mid-session.
    private ref readonly Fit Left()
    {
        var key = FitKey(out float s);
        if (fits.TryGetValue(key, out fit))
            return ref fit;
        if (!CanFit())
            return ref Unmeasured;
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        fit = MeasureFit(s);
        float ms =
            (System.Diagnostics.Stopwatch.GetTimestamp() - t0)
            * 1000f
            / System.Diagnostics.Stopwatch.Frequency;
        FitCount++;
        FitMillisecondsMax = Mathf.Max(FitMillisecondsMax, ms);
        FitMilliseconds += ms;
        fits[key] = fit;
        Plugin.Log.LogDebug(
            $"[avatar] left hold {item.name} x{s:0.00}: mirror {fit.Plane}, shift {fit.Shift.magnitude:0.000} m, second {fit.SecondShift.magnitude:0.000} m; grip shift R {fit.RightShift.magnitude:0.000} m L {fit.LeftGripShift.magnitude:0.000} m; line {Vector3.Distance(fit.LineA, fit.LineB):0.000} m"
        );
        return ref fit;
    }

    // A field, not a local: the method above returns it by ref.
#pragma warning disable S1450
    private Fit fit;
#pragma warning restore S1450

    /// <summary>Both rigs exist and the item stands at game size with a solid collider on.</summary>
    private bool CanFit() =>
        HandRig.Built(false) != null
        && HandRig.Built(true) != null
        && !HeldPassport.Shrunk(item)
        && Measurable();

    /// <summary>The item's colliders are at game size (<see cref="HeldItemScale.Scaled"/>) and one is solid.</summary>
    private bool Measurable()
    {
        if (HeldItemScale.Scaled(item) || item.colliders == null)
            return false;
        foreach (var col in item.colliders)
        {
            if (Solid(col))
                return true;
        }
        return false;
    }

    /// <summary>A collider the self-test judge measures against (SelfTestRunner.ItemSolidGap): on, active, not a
    /// trigger.</summary>
    private static bool Solid(Collider col) =>
        col != null && col.enabled && !col.isTrigger && col.gameObject.activeInHierarchy;

    /// <summary>
    /// Fits the hold to the item's colliders (the drawn meshes are not readable at runtime; the colliders of most
    /// items are their own convex meshes), at game size, from local values only (the accessors read this fit):
    /// 1. on the few items whose game grip is clearly wrong (<see cref="GripFit"/>), each grip moved toward the item;
    /// 2. the left hold on those effective grips, fitted to the real fists: the plane by <see cref="LeftHold.Choose"/>
    ///    with each plane's left forearm depth at the drawn factor held to the guard's limit, then the shifts that
    ///    put the left fist and the second hand's fist back as near the item as in the right hold;
    /// 3. a second-grip line on a stick or pole: <c>Hand_L</c> slid along it while the fist stays on the item.
    /// </summary>
    private Fit MeasureFit(float s)
    {
        var result = new Fit { Ready = true, PlaneDepth = float.NaN };
        if (GripRight == null)
            return result;
        var rightRig = HandRig.Built(false);
        var leftRig = HandRig.Built(true);
        var itemInv = Quaternion.Inverse(item.transform.rotation);
        var gameR = GripRight.localPosition;
        var rotR = itemInv * GripRight.rotation;
        bool second = HasSecondGrip;
        var gameL = second ? GripLeft.localPosition : gameR;
        var rotL = second ? itemInv * GripLeft.rotation : rotR;

        if (GripFit.CloseIn(item.name))
        {
            result.RightShift = CloseIn(
                rightRig,
                gameR,
                rotR,
                s,
                GripFit.ForearmCap(GameDepth(rightRig, gameR, rotR, s))
            );
            // No forearm cap on the second grip: held to its own game depth it gave back most of the move
            // (ClimbingChalk's second fist 0.036 -> 0.109 m off, ScoutsHonor's 0.022 -> 0.075, vr.504), and the
            // left-primary hold never uses this grip (it mirrors Hand_R).
            if (second)
                result.LeftGripShift = CloseIn(leftRig, gameL, rotL, s, float.NaN);
        }
        var gripR = gameR + result.RightShift;
        var gripL = gameL + result.LeftGripShift;

        var size = BoundsMax - BoundsMin;
        float longest = Mathf.Max(size.x, Mathf.Max(size.y, size.z));
        var centre = ((BoundsMin + BoundsMax) * 0.5f).N();
        var fistR = Fist(rightRig, gripR, rotR);
        float rightGap = Gap(fistR, out _);
        // The plain mirror is judged at the drawn size the player sees, where vr.504 judges it (#254: the dagger's
        // left fist read on the blade at game size and 0.029 m off it drawn, against the right's 0.008).
        float rightDrawn = DrawnGap(fistR, gripR, s);
        float plainDrawn = DrawnGap(
            LeftHold.Reflect(fistR.N(), LeftPlane.Origin, centre).U(),
            LeftHold.Reflect(gripR.N(), LeftPlane.Origin, centre).U(),
            s
        );

        LeftHold.Probes(BoundsMin.N(), BoundsMax.N(), probes);
        for (int i = 0; i < probes.Length; i++)
            probeGaps[i] = Gap(probes[i].U(), out _);
        // The far end along the longest side, away from the grip: a plane that turns it round is out (vr.244: the
        // colliders read the checkpoint flag nearly as even across x as across z, and the x plane put its pole's far
        // end behind the fist).
        // Only an item with a long axis has a far end to keep: a ball or a plush as wide as it is tall has none (vr.244:
        // the CactusBall's "far end" swung round across x and nothing a player sees changed).
        var grip = gripR.N();
        // The items whose colliders pick the wrong plane, by name (Core ItemMirror, #254).
        bool listed = ItemMirror.TryGet(item.name, out var namedPlane);
        var end = HeldItemShape.FarEnd(BoundsMin.N(), BoundsMax.N(), grip);
        result.LongAxis = LeftHold.HasLongAxis(size.N());
        float asymZ = Asym(LeftPlane.CentreZ);
        // An item whose front and back differ keeps the side the right hold shows the player: no half turn (vr.244:
        // BingBong showed the back of its head in the left hand). The front table knows the ones whose front is only
        // in the texture (docs/research/item-fronts.csv).
        result.Front = LeftHold.HasFront(asymZ) || HasFront;

        // Each plane's left forearm, drawn: the right one (its bone on the effective Hand_R) reflected and shifted as
        // the left hold moves the item (LeftHold.Correction), shrunk about that plane's pivot. The limit is the one the
        // right hand's own front turn keeps, from the game's right hold at the same size.
        HoldGuard.ForearmPoints(grip, (rotR * rightRig.ForearmInBone).N(), armRight);
        float limit = HoldGuard.Limit(GameDepth(rightRig, gameR, rotR, s));
        var shiftO = ShiftFor(fistR, rightGap, LeftPlane.Origin);
        var shiftX = ShiftFor(fistR, rightGap, LeftPlane.CentreX);
        var shiftZ = ShiftFor(fistR, rightGap, LeftPlane.CentreZ);
        float depthO = PlaneDepth(LeftPlane.Origin, shiftO);
        float depthX = PlaneDepth(LeftPlane.CentreX, shiftX);
        float depthZ = PlaneDepth(LeftPlane.CentreZ, shiftZ);
        result.Plane = LeftHold.Choose(
            rightDrawn,
            plainDrawn,
            Asym(LeftPlane.Origin),
            Asym(LeftPlane.CentreX),
            asymZ,
            // A barrel or a blade along +Z (a launcher, the piton) never takes the half turn: it would point back.
            Barrel || result.Front,
            result.LongAxis && LeftHold.TurnsEnd(LeftPlane.Origin, centre, grip, end),
            result.LongAxis && LeftHold.TurnsEnd(LeftPlane.CentreX, centre, grip, end),
            result.LongAxis && LeftHold.TurnsEnd(LeftPlane.CentreZ, centre, grip, end),
            limit,
            depthO,
            depthX,
            depthZ,
            out result.PlanesOut
        );
        if (listed)
        {
            (result.Plane, result.Named, result.PlanesOut) = (LeftPlane.Named, namedPlane, false);
            result.Shift = ShiftAcross(fistR, rightGap, namedPlane);
            result.PlaneDepth = DepthAcross(namedPlane, result.Shift);
        }
        result.Centre = centre.U();
        if (!listed)
            (result.Shift, result.PlaneDepth) =
                result.Plane == LeftPlane.CentreX ? (shiftX, depthX)
                : result.Plane == LeftPlane.CentreZ ? (shiftZ, depthZ)
                : (shiftO, depthO);
        // A mirror that puts the item into the left forearm past the limit (the knights on their mirrored plane, #254):
        // the hold moves off the forearm, the plane kept, as far as the fist may go (Core LeftHold.Clear).
        if (result.PlaneDepth > limit)
        {
            var mirror = result.Mirror;
            var armMid = mirror.Reflect(armRight[HoldGuard.ForearmSamples / 2]) + result.Shift.N();
            var off = armMid - centre;
            if (off.LengthSquared() > 1e-8f)
            {
                var cleared = LeftHold.Clear(
                    result.Shift.N(),
                    NVector3.Normalize(off),
                    v => DepthAcross(mirror, v.U()),
                    v =>
                        DrawnGap(
                            mirror.Reflect(fistR.N()).U() + v.U(),
                            mirror.Reflect(grip).U() + v.U(),
                            s
                        ),
                    rightDrawn,
                    limit,
                    out bool met
                );
                Plugin.Log.LogInfo(
                    System.FormattableString.Invariant(
                        $"[avatar] left hold {item.name} x{s:0.00}: {result.Plane} reaches {result.PlaneDepth:0.000} m into the forearm (limit {limit:0.000}); {(met ? $"moved {(cleared - result.Shift.N()).Length():0.000} m off it" : $"no move up to {LeftHold.ClearMax:0.00} m keeps the fist on the item")}"
                    )
                );
                if (met)
                    (result.Shift, result.PlaneDepth) = (
                        cleared.U(),
                        DepthAcross(mirror, cleared.U())
                    );
            }
        }
        // A named plane skips the rules the collider planes pass (Choose's far end and depth): check them, so a game update
        // that moves an item's grip or mesh off its listed plane shows (vr.504 fails on it, #254).
        if (listed)
        {
            bool turns = result.LongAxis && LeftHold.TurnsEnd(namedPlane, grip, end);
            bool deep = result.PlaneDepth > limit;
            if (turns || deep)
            {
                result.NamedProblem = System.FormattableString.Invariant(
                    $"{(turns ? "turns its far end round" : "")}{(turns && deep ? ", " : "")}{(deep ? $"reaches {result.PlaneDepth:0.000} m into the forearm (limit {limit:0.000})" : "")}"
                );
                Plugin.Log.LogInfo(
                    $"[avatar] left hold {item.name} x{s:0.00}: its named plane {result.NamedProblem}"
                );
            }
        }
        // A plane shallower than the kept one was barred by the gap rules (a far end turned round, a front, a barrel).
        if (result.PlanesOut)
            Plugin.Log.LogInfo(
                $"[avatar] left hold {item.name} x{s:0.00}: every allowed plane deeper than the limit {limit:0.000} (Origin {depthO:0.000}, CentreX {depthX:0.000}, CentreZ {depthZ:0.000}); kept {result.Plane}, the least deep allowed"
            );
        var fistL = second ? Fist(leftRig, gripL, rotL) : fistR;
        if (second)
            result.SecondShift = ShiftAcross(fistL, Gap(fistL, out _), result.Mirror);

        if (
            !Aimed
            && second
            && ItemHoldTable.AcceptsSecondHand(Profile.Handedness, !item.rightHandOnly)
        )
            WalkLine(ref result, size, gripR, gripL, fistR, fistL);
        return result;

        float Asym(LeftPlane plane) => AsymOf(MirrorPlane.Of(plane, centre));

        float AsymOf(MirrorPlane plane)
        {
            for (int i = 0; i < probes.Length; i++)
                reflectedGaps[i] = Gap(plane.Reflect(probes[i]).U(), out _);
            return LeftHold.Asymmetry(probeGaps, reflectedGaps, longest);
        }

        Vector3 ShiftFor(Vector3 rightFist, float gap, LeftPlane plane) =>
            ShiftAcross(rightFist, gap, MirrorPlane.Of(plane, centre));

        Vector3 ShiftAcross(Vector3 rightFist, float gap, MirrorPlane plane)
        {
            var leftFist = plane.Reflect(rightFist.N()).U();
            Gap(leftFist, out var closest);
            return LeftHold.Shift(gap, leftFist.N(), closest.N()).U();
        }

        float PlaneDepth(LeftPlane plane, Vector3 shift) =>
            DepthAcross(MirrorPlane.Of(plane, centre), shift);

        float DepthAcross(MirrorPlane plane, Vector3 shift)
        {
            var sh = shift.N();
            for (int i = 0; i < armRight.Length; i++)
                armScratch[i] = plane.Reflect(armRight[i]) + sh;
            return DepthAt(armScratch, plane.Reflect(grip).U() + shift, s);
        }
    }

    /// <summary>
    /// The second-grip line (Core <see cref="TwoHandPose.LineExtent"/>): <c>Hand_L</c> slid along the stick's long
    /// axis, or on a two-hand pole along the line through both grips, while the left fist stays as near the item as
    /// the game grip's and on its own side of the main fist. The longer walk wins when it reaches
    /// <see cref="TwoHandPose.LineMinLength"/>.
    /// </summary>
    private void WalkLine(
        ref Fit result,
        Vector3 size,
        Vector3 gripR,
        Vector3 gripL,
        Vector3 fistR,
        Vector3 fistL
    )
    {
        float gap0 = Gap(fistL, out _);
        // No measurable collider (only concave meshes): every step would read as on the item.
        if (float.IsInfinity(gap0))
            return;
        float bestLength = 0f,
            bestLo = 0f,
            bestHi = 0f;
        var bestDir = Vector3.zero;
        var stick = HoldSweep.StickAxis(size.N()).U();
        if (stick != Vector3.zero)
            Walk(stick);
        var span = gripL - gripR;
        if (Profile.Grip == GripPreset.TwoHandPole && span.magnitude >= TwoHandPose.MinSpacing)
            Walk(span.normalized);
        if (bestLength < TwoHandPose.LineMinLength)
            return;
        result.HasLine = true;
        result.LineA = gripL + bestLo * bestDir;
        result.LineB = gripL + bestHi * bestDir;

        void Walk(Vector3 u)
        {
            float along0 = Vector3.Dot(fistL - fistR, u);
            // The fist moves with the bone: the rotation stays the game's.
            TwoHandPose.LineExtent(
                t =>
                {
                    var f = fistL + t * u;
                    return TwoHandPose.LineFistOk(Gap(f, out _), gap0)
                        && TwoHandPose.LineClearOfMain(Vector3.Dot(f - fistR, u), along0);
                },
                out float lo,
                out float hi
            );
            if (hi - lo > bestLength)
            {
                bestLength = hi - lo;
                bestLo = lo;
                bestHi = hi;
                bestDir = u;
            }
        }
    }

    /// <summary>The close-in move of one grip (<see cref="GripFit.CloseInShift"/>): along the fist-to-nearest-collider
    /// direction, as far as the wrist keeps its clearance and that hand's forearm, drawn at <paramref name="s"/>,
    /// is no deeper than <paramref name="cap"/> (<see cref="GripFit.ForearmCap"/>; NaN for no cap).</summary>
    private Vector3 CloseIn(HandRig rig, Vector3 grip, Quaternion rot, float s, float cap)
    {
        var fist = Fist(rig, grip, rot);
        float fistGap = Gap(fist, out var closest);
        var dir = closest - fist;
        if (float.IsInfinity(fistGap) || dir.sqrMagnitude < 1e-10f)
            return Vector3.zero;
        dir.Normalize();
        float wristMin = Mathf.Min(Gap(grip, out _), GripFit.WristClear);
        var towardElbow = (rot * rig.ForearmInBone).N();
        float move = GripFit.CloseInShift(
            fistGap,
            m =>
            {
                var g = grip + m * dir;
                if (!(Gap(g, out _) >= wristMin))
                    return false;
                HoldGuard.ForearmPoints(g.N(), towardElbow, armScratch);
                // Negated: a NaN cap or depth (nothing to measure) refuses nothing.
                return !(DepthAt(armScratch, g, s) > cap);
            }
        );
        return move * dir;
    }

    /// <summary>The forearm depth of the game's own hold drawn at <paramref name="s"/>: <paramref name="rig"/>'s bone
    /// on its game grip (<paramref name="grip"/>, <paramref name="rot"/>), shrunk about it; for the right hand
    /// vr.504's baseline.</summary>
    private float GameDepth(HandRig rig, Vector3 grip, Quaternion rot, float s)
    {
        HoldGuard.ForearmPoints(grip.N(), (rot * rig.ForearmInBone).N(), armScratch);
        return DepthAt(armScratch, grip, s);
    }

    /// <summary>The game's right hold's drawn forearm depth (<see cref="GameDepth"/>) on the bound item; NaN without
    /// <c>Hand_R</c> or a rig.</summary>
    private float GameDrawnDepth(float s) =>
        GripRight != null && HandRig.Built(false) != null
            ? GameDepth(
                HandRig.Built(false),
                GripRight.localPosition,
                Quaternion.Inverse(item.transform.rotation) * GripRight.rotation,
                s
            )
            : float.NaN;

    /// <summary>The controller origin (the fist) in the item frame with <paramref name="rig"/>'s hand bone on a grip
    /// at <paramref name="grip"/>, <paramref name="rot"/>, as ItemInController puts it before any turn.</summary>
    private static Vector3 Fist(HandRig rig, Vector3 grip, Quaternion rot)
    {
        rig.ControllerToBone(out var lp, out var lr);
        return grip + rot * (Quaternion.Inverse(lr) * -lp);
    }

    /// <summary>How deep the forearm <paramref name="points"/> (item frame, game size) reach into the item drawn
    /// <paramref name="s"/> times smaller about <paramref name="pivot"/>: the forearm radius less the least drawn gap;
    /// NaN with no collider to measure.</summary>
    private float DepthAt(NVector3[] points, Vector3 pivot, float s)
    {
        float least = float.PositiveInfinity;
        for (int i = 0; i < points.Length; i++)
            least = Mathf.Min(least, DrawnGap(points[i].U(), pivot, s));
        return float.IsInfinity(least) ? float.NaN : HoldGuard.ForearmRadius - least;
    }

    /// <summary>An item-frame point (game size) off the item drawn <paramref name="s"/> times smaller about
    /// <paramref name="pivot"/>: the item shrinks and the hand does not, so the point maps out from the pivot and the
    /// gap scales back (as vr.504's DrawnGap).</summary>
    private float DrawnGap(Vector3 local, Vector3 pivot, float s) =>
        Gap(pivot + (local - pivot) / s, out _) * s;

    /// <summary>
    /// How deep a forearm reaches into the item posed at <paramref name="itemPos"/>, <paramref name="itemRot"/> in
    /// the controller frame and drawn <paramref name="s"/> times smaller about <paramref name="pivot"/>: the forearm
    /// <paramref name="ctrlPoints"/> are in the controller frame (Core <see cref="HoldGuard.ForearmPoints"/>). NaN with
    /// no collider.
    /// </summary>
    internal float DrawnDepth(
        Vector3 itemPos,
        Quaternion itemRot,
        NVector3[] ctrlPoints,
        Vector3 pivot,
        float s
    )
    {
        var inv = Quaternion.Inverse(itemRot);
        float least = float.PositiveInfinity;
        for (int i = 0; i < ctrlPoints.Length; i++)
            least = Mathf.Min(least, DrawnGap(inv * (ctrlPoints[i].U() - itemPos), pivot, s));
        return float.IsInfinity(least) ? float.NaN : HoldGuard.ForearmRadius - least;
    }

    /// <summary>One hand's forearm guard results (Core <see cref="HoldGuard"/>) with the inputs they were measured
    /// for; recomputed when the item, its drawn scale, the passport shrink or the wrist offsets change.</summary>
    private struct GuardSlot
    {
        public bool Keyed;
        public ushort Id;
        public int Scale;
        public bool Shrunk;
        public Vector3 Lp;
        public Quaternion Lr;
        public float Limit;
        public bool HasShare;
        public float Share;
        public float ShareDepth;
        public bool HasSlide;
        public Vector3 Aim;
        public float Slide;
        public float SlideDepth;
    }

    private GuardSlot rightGuard;
    private GuardSlot leftGuard;

    private ref GuardSlot Slot(bool left) => ref left ? ref leftGuard : ref rightGuard;

    /// <summary>The guards may measure: the fit is in and the item stands at game size with a solid collider.</summary>
    private bool GuardMeasurable() => Measurable() && Left().Ready;

    /// <summary>True when <paramref name="slot"/> was measured for these inputs; otherwise starts it afresh for them
    /// and returns false.</summary>
    private bool Keep(ref GuardSlot slot, float s, Vector3 lp, Quaternion lr)
    {
        int scale = Mathf.RoundToInt(s * 100f);
        bool shrunk = HeldPassport.Shrunk(item);
        if (
            slot.Keyed
            && slot.Id == item.itemID
            && slot.Scale == scale
            && slot.Shrunk == shrunk
            && (lp - slot.Lp).sqrMagnitude <= 1e-6f
            && Quaternion.Angle(lr, slot.Lr) <= 0.5f
        )
            return true;
        slot = new GuardSlot
        {
            Keyed = true,
            Id = item.itemID,
            Scale = scale,
            Shrunk = shrunk,
            Lp = lp,
            Lr = lr,
            Limit = HoldGuard.Limit(GameDrawnDepth(s)),
        };
        return false;
    }

    /// <summary>
    /// Keeps the largest share of the front turn (from <paramref name="pos0"/>, <paramref name="rot0"/> to the turned
    /// <paramref name="pos"/>, <paramref name="rot"/>, about the fist) whose drawn forearm depth stays within the
    /// guard limit (Core <see cref="HoldGuard.LargestShare"/>). Measured once per item, hand, scale and wrist offsets;
    /// while the item cannot be measured the last share of the same item stands, else the full turn.
    /// </summary>
    internal void LimitFrontTurn(
        HandRig rig,
        float s,
        Vector3 pos0,
        Quaternion rot0,
        ref Vector3 pos,
        ref Quaternion rot
    )
    {
        if (item == null || rig == null)
            return;
        ref var slot = ref Slot(rig.IsLeft);
        if (GuardMeasurable())
        {
            rig.ControllerToBone(out var lp, out var lr);
            if (!Keep(ref slot, s, lp, lr) || !slot.HasShare)
            {
                slot.Share = MeasureShare(rig, s, pos0, rot0, rot, slot.Limit, out slot.ShareDepth);
                slot.HasShare = true;
                // The slide was measured on the turned pose.
                slot.HasSlide = false;
            }
        }
        else if (!(slot.Keyed && slot.Id == item.itemID && slot.HasShare))
            return;
        if (slot.Share >= 1f)
            return;
        HoldGuard.TurnPart(pos0.N(), rot0.N(), rot.N(), slot.Share, out var p, out var r);
        pos = p.U();
        rot = r.U();
    }

    private float MeasureShare(
        HandRig rig,
        float s,
        Vector3 pos0,
        Quaternion rot0,
        Quaternion rot1,
        float limit,
        out float depth
    )
    {
        rig.ControllerToBone(out var lp, out var lr);
        HoldGuard.ForearmPoints(lp.N(), (lr * rig.ForearmInBone).N(), armControl);
        var pivot = HoldPivot(rig.IsLeft);
        var p0 = pos0.N();
        var r0 = rot0.N();
        var r1 = rot1.N();
        float share = HoldGuard.LargestShare(DepthOf, limit);
        depth = DepthOf(share);
        return share;

        float DepthOf(float t)
        {
            HoldGuard.TurnPart(p0, r0, r1, t, out var p, out var r);
            return DrawnDepth(p.U(), r.U(), armControl, pivot, s);
        }
    }

    /// <summary>
    /// Slides a barrel item forward along its own +Z (the aim) by the least distance that brings the drawn forearm
    /// within the guard limit while the fist stays on the item (Core <see cref="HoldGuard.SmallestSlide"/>). Measured
    /// once per item, hand, scale, wrist offsets and aim (2 degrees); while the item cannot be measured the last slide
    /// of the same item stands, else none.
    /// </summary>
    internal void SlideBarrel(
        HandRig rig,
        float s,
        Vector3 aim,
        ref Vector3 pos,
        ref Quaternion rot
    )
    {
        if (item == null || rig == null)
            return;
        ref var slot = ref Slot(rig.IsLeft);
        if (GuardMeasurable())
        {
            rig.ControllerToBone(out var lp, out var lr);
            if (!Keep(ref slot, s, lp, lr) || !slot.HasSlide || Vector3.Angle(aim, slot.Aim) > 2f)
            {
                slot.Slide = MeasureSlide(rig, s, pos, rot, slot.Limit, out slot.SlideDepth);
                slot.Aim = aim;
                slot.HasSlide = true;
            }
        }
        else if (!(slot.Keyed && slot.Id == item.itemID && slot.HasSlide))
            return;
        if (slot.Slide > 0f)
            pos += rot * new Vector3(0f, 0f, slot.Slide);
    }

    private float MeasureSlide(
        HandRig rig,
        float s,
        Vector3 pos,
        Quaternion rot,
        float limit,
        out float depth
    )
    {
        rig.ControllerToBone(out var lp, out var lr);
        HoldGuard.ForearmPoints(lp.N(), (lr * rig.ForearmInBone).N(), armControl);
        var pivot = HoldPivot(rig.IsLeft);
        var fist = Quaternion.Inverse(rot) * -pos;
        var forward = rot * Vector3.forward;
        // The fist slides back along the item as the item slides forward: it stays 0.04 m inside the near end.
        float dMax = Mathf.Max(0f, fist.z - BoundsMin.z - 0.04f);
        float slide = HoldGuard.SmallestSlide(DepthOf, GapOf, GapOf(0f), limit, dMax, out bool met);
        depth = DepthOf(slide);
        if (!met && slideLogged.Add(item.itemID * 2 + (rig.IsLeft ? 1 : 0)))
            Plugin.Log.LogInfo(
                $"[avatar] barrel slide {item.name} {(rig.IsLeft ? "left" : "right")}: no slide up to {dMax:0.000} m keeps the forearm within {limit:0.000} m; kept {slide:0.000} m at depth {depth:0.000}"
            );
        return slide;

        float DepthOf(float d) => DrawnDepth(pos + forward * d, rot, armControl, pivot, s);

        float GapOf(float d) => DrawnGap(fist - new Vector3(0f, 0f, d), pivot, s);
    }

    /// <summary>The <paramref name="left"/> hand's guard results on the bound item (self-test vr.504): the share of
    /// the front turn kept, the barrel slide and the model's forearm depth at the guarded pose. False when neither
    /// guard has measured this item.</summary>
    internal bool Guard(bool left, out float share, out float slide, out float modelDepth)
    {
        ref var slot = ref Slot(left);
        bool any =
            item != null
            && slot.Keyed
            && slot.Id == item.itemID
            && (slot.HasShare || slot.HasSlide);
        share = any && slot.HasShare ? slot.Share : 1f;
        slide = any && slot.HasSlide ? slot.Slide : 0f;
        modelDepth =
            !any ? float.NaN
            : slot.HasSlide ? slot.SlideDepth
            : slot.ShareDepth;
        return any;
    }

    /// <summary>Distance from an item-frame point to the item's solid colliders, and the nearest point on them
    /// (Collider.ClosestPoint: the point itself inside one).</summary>
    private float Gap(Vector3 local, out Vector3 closest)
    {
        var t = item.transform;
        var world = t.TransformPoint(local);
        float best = float.PositiveInfinity;
        closest = local;
        foreach (var col in item.colliders)
        {
            // ClosestPoint takes no concave mesh; no item has one (docs/research/item-grab-shapes.md).
            if (!Solid(col) || col is MeshCollider { convex: false })
                continue;
            var q = col.ClosestPoint(world);
            float d = (q - world).sqrMagnitude;
            if (d < best)
            {
                best = d;
                closest = t.InverseTransformPoint(q);
            }
        }
        return Mathf.Sqrt(best);
    }

    /// <summary>Refreshes this cache entry for <paramref name="target"/>; cheap when the item is unchanged. A new item
    /// tries its grip fit at once (AttachToHoldingHand runs right after the game turns its colliders on,
    /// CharacterItems.cs:625-636).</summary>
    public bool Bind(Item target)
    {
        if (target == null)
        {
            item = null;
            Strap = false;
            return false;
        }
        if (target == item)
            return true;

        item = target;
        GripRight = target.transform.Find("Hand_R");
        GripLeft = target.transform.Find("Hand_L");
        if (!byId.TryGetValue(target.itemID, out var entry))
        {
            bool any = LocalBounds(target, out entry.Min, out entry.Max);
            var traits = Traits(target, any, entry.Max - entry.Min, out entry.Edible);
            entry.Aimed = (traits & ItemTraits.Shooter) != 0;
            entry.Barrel = entry.Aimed || target.GetComponent<ClimbingSpikeComponent>() != null;
            entry.Strap = target is Backpack;
            entry.Top = target is Backpack pack ? PackTop(pack) : Vector3.zero;
            entry.Feet = target is Backpack worn ? PackFeet(worn) : null;
            // A pack's front only aims its strap hold outward (PackStrap): it never turns to the eyes.
            entry.HasFront = ItemFront.TryGet(target.name, out var front) && !entry.Strap;
            entry.Front = front.U();
            entry.Profile = ItemHoldTable.Classify(
                target.UIData?.itemName + " " + target.name,
                traits
            );
            byId[target.itemID] = entry;
            Plugin.Log.LogDebug(
                $"[avatar] hold profile {target.name}: {entry.Profile} ({traits}), size {entry.Max - entry.Min}, front {(entry.HasFront ? "" : "none ")}{entry.Front}"
            );
            if (target.rightHandOnly && GripLeft != null)
                Plugin.Log.LogInfo(
                    $"[avatar] grip {target.name}: rightHandOnly, Hand_L is not a grip"
                );
        }
        Profile = entry.Profile;
        Edible = entry.Edible;
        Aimed = entry.Aimed;
        Barrel = entry.Barrel;
        HasFront = entry.HasFront;
        Front = entry.Front;
        Strap = entry.Strap;
        strapTop = entry.Top;
        StrapFeet = entry.Feet;
        BoundsMin = entry.Min;
        BoundsMax = entry.Max;
        _ = FitReady;
        return true;
    }

    /// <summary>Bounds of the active meshes in the item's frame, every corner carried through its own transform: a
    /// mesh turned on its child (a bottle lying in the prefab) keeps its true extents.</summary>
    private static bool LocalBounds(Item item, out Vector3 min, out Vector3 max) =>
        LocalBounds(item.transform, item.gameObject, false, out min, out max);

    /// <summary><see cref="LocalBounds(Item, out Vector3, out Vector3)"/> of the meshes under <paramref name="part"/>,
    /// in <paramref name="itemRoot"/>'s frame, with or without the inactive ones.</summary>
    private static bool LocalBounds(
        Transform itemRoot,
        GameObject part,
        bool inactive,
        out Vector3 min,
        out Vector3 max
    )
    {
        min = Vector3.positiveInfinity;
        max = Vector3.negativeInfinity;
        var toItem = itemRoot.worldToLocalMatrix;
        part.GetComponentsInChildren(inactive, filters);
        foreach (var filter in filters)
        {
            if (filter.sharedMesh != null)
                Add(
                    toItem * filter.transform.localToWorldMatrix,
                    filter.sharedMesh.bounds,
                    ref min,
                    ref max
                );
        }
        part.GetComponentsInChildren(inactive, skins);
        foreach (var skin in skins)
        {
            // Skinned bounds are in the root bone's frame (the renderer's own without one).
            var frame = skin.rootBone != null ? skin.rootBone : skin.transform;
            Add(toItem * frame.localToWorldMatrix, skin.localBounds, ref min, ref max);
        }
        filters.Clear();
        skins.Clear();
        if (min.x <= max.x)
            return true;
        min = max = Vector3.zero;
        return false;
    }

    private static readonly Dictionary<string, Vector3> packTops = new(
        System.StringComparer.Ordinal
    );

    /// <summary>
    /// The top centre of a pack's drawn box in its item frame, where the strap hold hangs it from (Core
    /// <see cref="PackStrap"/>): the box of its <c>heldMesh</c> (Backpack.cs:18, inactive on the ground and on a
    /// prefab, so read with the inactive parts), else of the item's own meshes, else the ground box the data has
    /// (<see cref="ItemDrawnBox"/>). Cached by prefab name, so an instance and its prefab agree (the held pack and the
    /// stand-ins). Mesh bounds are readable without Read/Write. Its x is the pack's mirror plane, x = 0, not the box's
    /// middle: the left hand holds the plain mirror (<see cref="PackStrap.StrapOf"/>), which puts the fist on the
    /// strap point reflected, so a point off the plane lands the left fist twice its offset from the strap. The
    /// Fannypack is even about x = 0 but for its buckle (docs/research/item-left-holds.csv: mirror asymmetry 0.027 m,
    /// vertex centre x 0.007, plane Origin), and its box middle drew the left fist 0.046-0.051 m from the strap against
    /// 0.025 in the right (vr.594); the Backpack and Jetpack measure 0.000 there.
    /// </summary>
    internal static Vector3 PackTop(Backpack pack)
    {
        var key = ItemFront.Key(pack.name);
        if (packTops.TryGetValue(key, out var top))
            return top;
        var root = pack.transform;
        bool any =
            pack.heldMesh != null
                ? LocalBounds(root, pack.heldMesh, true, out var min, out var max)
                : LocalBounds(root, pack.gameObject, false, out min, out max);
        string from = pack.heldMesh != null ? "heldMesh" : "item meshes";
        if (!any && ItemDrawnBox.TryGet(key, out var lo, out var hi))
        {
            // That box keeps the root's scale; the item frame does not.
            var s = root.lossyScale;
            min = new Vector3(lo.X / s.x, lo.Y / s.y, lo.Z / s.z);
            max = new Vector3(hi.X / s.x, hi.Y / s.y, hi.Z / s.z);
            any = true;
            from = "drawn box data";
        }
        top = any ? new Vector3(0f, max.y, (min.z + max.z) * 0.5f) : Vector3.zero;
        packTops[key] = top;
        Plugin.Log.LogDebug(
            $"[avatar] pack strap {key}: top {top} from {(any ? from : "nothing, the origin")}"
        );
        return top;
    }

    private static readonly Dictionary<string, Vector3[]> packFeet = new(
        System.StringComparer.Ordinal
    );

    /// <summary>
    /// The corners of a pack's solid held colliders, each collider's own box, in the item frame: what the strap hold
    /// keeps out of the ground (Core <see cref="PackStrap.GroundLift"/>, #257). The colliders under its
    /// <c>heldMesh</c> (inactive on the ground and on a prefab, so read with the inactive ones), else all of the
    /// item's. Cached by prefab name, as <see cref="PackTop"/>, so the held pack and the stand-ins lift alike.
    /// </summary>
    internal static Vector3[] PackFeet(Backpack pack)
    {
        var key = ItemFront.Key(pack.name);
        if (packFeet.TryGetValue(key, out var feet))
            return feet;
        var corners = new List<Vector3>();
        var toItem = pack.transform.worldToLocalMatrix;
        if (pack.heldMesh != null)
            AddCorners(toItem, pack.heldMesh, corners);
        if (corners.Count == 0)
            AddCorners(toItem, pack.gameObject, corners);
        feet = corners.ToArray();
        packFeet[key] = feet;
        Plugin.Log.LogDebug(
            $"[avatar] pack strap {key}: {feet.Length / 8} held colliders kept out of the ground"
        );
        return feet;
    }

    /// <summary>shortcut: mesh and box colliders only (every pack's are convex meshes), and a box reaches a little
    /// past a rounded hull, so a pack can hang a few cm over the ground; read the hull's own points if that shows.</summary>
    private static void AddCorners(Matrix4x4 toItem, GameObject part, List<Vector3> corners)
    {
        foreach (var col in part.GetComponentsInChildren<Collider>(true))
        {
            Bounds box;
            if (col.isTrigger)
                continue;
            if (col is MeshCollider mesh && mesh.sharedMesh != null)
                box = mesh.sharedMesh.bounds;
            else if (col is BoxCollider b)
                box = new Bounds(b.center, b.size);
            else
                continue;
            var m = toItem * col.transform.localToWorldMatrix;
            var c = box.center;
            var e = box.extents;
            for (int i = 0; i < 8; i++)
                corners.Add(
                    m.MultiplyPoint3x4(
                        new Vector3(
                            c.x + ((i & 1) == 0 ? -e.x : e.x),
                            c.y + ((i & 2) == 0 ? -e.y : e.y),
                            c.z + ((i & 4) == 0 ? -e.z : e.z)
                        )
                    )
                );
        }
    }

    private static void Add(Matrix4x4 m, Bounds b, ref Vector3 min, ref Vector3 max)
    {
        var c = b.center;
        var e = b.extents;
        for (int i = 0; i < 8; i++)
        {
            var corner = new Vector3(
                c.x + ((i & 1) == 0 ? -e.x : e.x),
                c.y + ((i & 2) == 0 ? -e.y : e.y),
                c.z + ((i & 4) == 0 ? -e.z : e.z)
            );
            var p = m.MultiplyPoint3x4(corner);
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
    }

    private static ItemTraits Traits(Item item, bool measured, Vector3 s, out bool edible)
    {
        var traits = ItemTraits.None;
        if (item.rightHandOnly)
            traits |= ItemTraits.RightHandOnly;
        edible =
            item.GetComponent<Action_Consume>() != null
            || item.GetComponent<Action_RestoreHunger>() != null;
        if (edible)
            traits |= ItemTraits.Food;
        // The launchers HandAim.TryBarrel fires along the item's +Z (RopeShooter.cs:15, Action_RaycastDart.cs:14,
        // Peak/Action_RaycastSpawnSomething.cs:8, RescueHook.cs:79, VineShooter).
        if (
            item.GetComponent<RopeShooter>() != null
            || item.GetComponent<VineShooter>() != null
            || item.GetComponent<Action_RaycastDart>() != null
            || item.GetComponent<RescueHook>() != null
            || item.GetComponent<global::Peak.Action_RaycastSpawnSomething>() != null
        )
            traits |= ItemTraits.Shooter;
        if (item is Backpack)
            traits |= ItemTraits.Backpack;

        if (measured)
        {
            float max = Mathf.Max(s.x, Mathf.Max(s.y, s.z));
            float min = Mathf.Min(s.x, Mathf.Min(s.y, s.z));
            if (max >= 0.9f)
                traits |= ItemTraits.Elongated;
            else if (max < 0.15f)
                traits |= ItemTraits.Small;
            if (min < 0.05f && min < 0.25f * max)
                traits |= ItemTraits.Flat;
        }
        return traits;
    }
}
