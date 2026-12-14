using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// The strap hold of a pack in one hand (#257): the pack hangs from the fist by its top, upright, its front turned
/// outward, the way a bag is carried by its handle. One rule for the real held pack and every stand-in, so they agree.
/// Right-hand pose; the left hand takes its plain mirror (<see cref="GripMath.MirrorX"/>), since packs are even across
/// their x = 0 to within 0 to 0.027 m (measured, docs/research/item-left-holds.csv, <c>mirror_asym_p95</c>).
/// </summary>
public static class PackStrap
{
    /// <summary>How far under the hand bone the pack's top hangs, metres: the strap inside a closed fist.</summary>
    public const float StrapDrop = 0.03f;

    private static readonly Vector3 DefaultFront = new(0f, 0f, -1f);

    /// <summary>
    /// The item pose in the right controller's frame: item +Y on controller +Y, the horizontal part of
    /// <paramref name="front"/> (item frame; (0, 0, -1) when it has none) on controller +X, and <paramref name="top"/>
    /// (item frame) <see cref="StrapDrop"/> under <paramref name="bonePos"/> (the hand bone in the controller frame).
    /// </summary>
    public static void InController(
        Vector3 bonePos,
        Vector3 top,
        Vector3 front,
        out Vector3 pos,
        out Quaternion rot
    )
    {
        float fx = front.X,
            fz = front.Z;
        if (fx * fx + fz * fz < 1e-8f)
        {
            fx = DefaultFront.X;
            fz = DefaultFront.Z;
        }
        // A yaw about +Y adds to the heading atan2(x, z); +X sits at heading 90 degrees.
        rot = Quaternion.Normalize(
            Quaternion.CreateFromAxisAngle(Vector3.UnitY, (MathF.PI / 2f) - MathF.Atan2(fx, fz))
        );
        pos = bonePos - new Vector3(0f, StrapDrop, 0f) - UnityQuat.Rotate(rot, top);
    }

    /// <summary>
    /// How far the strap pose is lifted so the pack hangs clear of the ground: the lift so far, raised for one corner
    /// of the pack's colliders. A hand held low puts the hanging pack's place in the ground, where no carry can bring
    /// it: the Backpack then lay 0.09 m and 24.5 degrees off its hold with its colliders 0.22 m under the ground at
    /// their place (vr.594). The game's own hold stays out of terrain too (CharacterItems.cs:707-717). Each corner
    /// is probed straight down from <paramref name="top"/>, the height of the pack's highest corner, so only ground
    /// the pack stands over counts, never a wall it is held against or a roof above it; <paramref name="hit"/> is how
    /// far down that probe met the ground (negative: nothing down to the corner). The pose moves straight up by the
    /// deepest corner's depth and no further, so the strap leaves the fist by no more than the ground takes.
    /// </summary>
    public static float GroundLift(float lift, float top, float cornerY, float hit) =>
        hit < 0f ? lift : MathF.Max(lift, top - hit - cornerY);

    /// <summary>
    /// The <paramref name="lift"/> the strap allows: only until the pack's top (<paramref name="topY"/>, at the
    /// unlifted pose) reaches the height of the fist that holds it (<paramref name="fistY"/>). A strap pulls and
    /// never pushes, so a hand in a ditch or under a ledge cannot send the pack up through its own arm; past the cap
    /// the pack's place stays in the ground and the world holds the pack back, as it does any item. The top hangs
    /// <see cref="StrapDrop"/> under the fist, so the cap is that slack as the hand's tilt leaves it.
    /// </summary>
    public static float CappedLift(float lift, float fistY, float topY) =>
        MathF.Min(lift, MathF.Max(0f, fistY - topY));

    /// <summary>The strap's point in the item frame for the hand that holds it: <paramref name="top"/> in the right
    /// hand, its reflection across x = 0 in the <paramref name="left"/>, whose pose is the right one mirrored
    /// (<see cref="GripMath.MirrorX"/>). A swing or a lift measured about the unreflected top slid the strap about
    /// 2 cm off the left fist on a pack that is not even across x.</summary>
    public static Vector3 StrapOf(bool left, Vector3 top) =>
        left ? new Vector3(-top.X, top.Y, top.Z) : top;

    /// <summary>
    /// How far the pack at <paramref name="rot"/> leans off plumb, radians, and the level <paramref name="axis"/> a
    /// turn about which brings its up onto the world's. A pack held by its top strap hangs like a bag: the hand's tilt
    /// swings it out (the strap pose puts its up on the controller's), and where the ground is then in its way it
    /// swings back toward plumb about the strap (<see cref="Swing"/>, <see cref="SwingSolve"/>). 0 with no axis for a
    /// pack already plumb, or upside down, where no way round is the shorter.
    /// </summary>
    public static float ToPlumb(Quaternion rot, out Vector3 axis)
    {
        var up = UnityQuat.Rotate(rot, Vector3.UnitY);
        axis = Vector3.Cross(up, Vector3.UnitY);
        float sin = axis.Length();
        if (sin < 1e-4f)
        {
            axis = Vector3.Zero;
            return 0f;
        }
        axis /= sin;
        return MathF.Atan2(sin, up.Y);
    }

    /// <summary>The strap pose <paramref name="pos"/>, <paramref name="rot"/> swung by <paramref name="angle"/>
    /// (radians) about <paramref name="axis"/> (<see cref="ToPlumb"/>) through its strap, the item-frame
    /// <paramref name="top"/>, which stays where it is: under the fist. World space, so either hand's pose swings
    /// alike.</summary>
    public static void Swing(
        Vector3 pos,
        Quaternion rot,
        Vector3 top,
        Vector3 axis,
        float angle,
        out Vector3 swungPos,
        out Quaternion swungRot
    )
    {
        var strap = pos + UnityQuat.Rotate(rot, top);
        swungRot = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(axis, angle) * rot);
        swungPos = strap - UnityQuat.Rotate(swungRot, top);
    }

    /// <summary>How deep a pack's deepest collider corner lies under the ground at a pose, metres (0: clear). The
    /// driver probes the map; a test gives a plane.</summary>
    public interface IGroundProbe
    {
        float Depth(Vector3 pos, Quaternion rot);
    }

    /// <summary>A pack past the strap's cap lies at most this deep (m): it is laid over about its strap until it does
    /// (<see cref="OutOfGround{TProbe}"/>). The deepest the self-test lets a held pack's colliders read (vr.594).</summary>
    public const float RestDepth = 0.02f;

    /// <summary>A dropped pack's bottom starts this far over the ground under it (m).</summary>
    public const float DropClear = 0.05f;

    /// <summary>
    /// Where a pack let go from a carry spawns (#257): the game spawns a slot's item upright (DropItemFromSlotRPC,
    /// CharacterItems.cs:358, Quaternion.identity), so its root is put where the upright pack's centre
    /// (<paramref name="centre"/>, item frame) lands on the centre it was drawn at (<paramref name="drawnPos"/>,
    /// <paramref name="drawnRot"/>), and raised until its bottom (<paramref name="lowestY"/>, item frame) is
    /// <see cref="DropClear"/> over <paramref name="groundY"/> (negative infinity: no ground found). At a laid pose's
    /// root the upright pack filled another place, in the ground or the body.
    /// </summary>
    public static Vector3 DropRoot(
        Vector3 drawnPos,
        Quaternion drawnRot,
        Vector3 centre,
        float lowestY,
        float groundY
    )
    {
        var root = drawnPos + UnityQuat.Rotate(drawnRot, centre) - centre;
        root.Y = MathF.Max(root.Y, groundY + DropClear - lowestY);
        return root;
    }

    /// <summary>
    /// Takes a strap pose <paramref name="pos"/>, <paramref name="rot"/> out of the ground (#257): swung about the
    /// strap, its item-frame <paramref name="top"/>, toward plumb by the least angle that clears every corner
    /// (<see cref="SwingSolve"/>), then lifted by what is left, no further than the top reaching
    /// <paramref name="fistY"/> (<see cref="CappedLift"/>). Past that cap the place would stay in the ground, out of
    /// reach: it is laid over about the strap instead, either way along the swing's axis (searched both ways, the
    /// start not probed again), by the least angle that leaves no corner deeper than <see cref="RestDepth"/>. The
    /// strap stays where it is, so the pack never rises over the fist, and in a ditch too deep for that the angle of
    /// least depth stands. The held pack and a stand-in take the same pose, so they agree. Each search costs at most
    /// <see cref="SwingSolve.RayBudget"/> raycasts, the two lays only past the cap. <paramref name="swing"/> is toward
    /// plumb, radians, with the lay (negative: laid away from plumb). <paramref name="asked"/> is what the swing left
    /// for the lift, before its cap.
    /// </summary>
    public static void OutOfGround<TProbe>(
        ref TProbe probe,
        int corners,
        Vector3 top,
        float fistY,
        ref Vector3 pos,
        ref Quaternion rot,
        ref GroundMemory memory,
        float now,
        out float swing,
        out float lift,
        out float asked
    )
        where TProbe : struct, IGroundProbe
    {
        var hang = rot;
        var strap = pos + UnityQuat.Rotate(rot, top);
        Solve(
            ref probe,
            corners,
            top,
            fistY,
            ref pos,
            ref rot,
            ref memory,
            out swing,
            out lift,
            out asked
        );
        // The ground's turn of the pose (swing and lay together), in the hand's frame so the hand's own turn passes
        // at once, moves no faster than MaxGroundTurn: a lay that changes in a tick eases over and the 50 kg pack is
        // never thrown across its strap. Never into the ground, though: an eased pose deeper than RestDepth (a hand
        // dropped onto the ground, which only a full lay clears) gives way to the solved one. The strap stays at the
        // fist, raised by the lift.
        var turn = Quaternion.Normalize(UnityQuat.Mul(Quaternion.Inverse(hang), rot));
        var raised = strap + new Vector3(0f, lift, 0f);
        if (memory.HasTurn)
        {
            var eased = RotateTowards(
                memory.Turn,
                turn,
                MaxGroundTurn * Rad * MathF.Max(0f, now - memory.At)
            );
            if (!eased.Equals(turn))
            {
                var easedRot = Quaternion.Normalize(UnityQuat.Mul(hang, eased));
                var easedPos = raised - UnityQuat.Rotate(easedRot, top);
                if (probe.Depth(easedPos, easedRot) <= RestDepth)
                {
                    turn = eased;
                    rot = easedRot;
                    pos = easedPos;
                }
            }
        }
        memory.HasTurn = true;
        memory.Turn = turn;
        memory.At = now;
    }

    /// <summary>The ground's turn of a strap pose (<see cref="OutOfGround{TProbe}"/>) is at most this many degrees a
    /// second.</summary>
    public const float MaxGroundTurn = 270f;

    /// <summary>The other lay side is taken only when it leaves the pack at least this much less deep (m): two sides
    /// that both rest never trade places on tracking jitter.</summary>
    public const float SideMargin = 0.02f;

    /// <summary>A laid pack stands up again only once it would lie at least this much less than <see cref="RestDepth"/> deep
    /// (m): between the two poses lie 50 degrees, and a few millimetres of hand or ground swung it there and back
    /// (#317).</summary>
    public const float StandMargin = 0.01f;

    const float Rad = MathF.PI / 180f;

    /// <summary>What <see cref="OutOfGround{TProbe}"/> keeps between solves of one pack: the side it was laid to and
    /// the ground's last turn of the pose in the hand's frame, with when. It belongs to the pack, not the object drawn,
    /// so the Held pack and its Worn stand-in share it; a new pack, a warp or the end of the carry start from
    /// <c>default</c>.</summary>
    public struct GroundMemory : IEquatable<GroundMemory>
    {
        internal bool HasSide;
        internal Vector3 SideAxis;
        internal bool HasTurn;
        internal Quaternion Turn;
        internal float At;

        /// <summary>The last solve laid the pack over, past the strap's cap.</summary>
        public readonly bool Laid => HasSide;

        /// <summary>The pose is held by something else now (the game's weld): the ground's next turn eases from
        /// <paramref name="current"/>, the pack's rotation, for a hand whose strap pose is <paramref name="hang"/>,
        /// instead of jumping to the solved place when the carry takes it (vr.594b).</summary>
        public void Seed(Quaternion hang, Quaternion current, float now)
        {
            HasTurn = true;
            Turn = Quaternion.Normalize(UnityQuat.Mul(Quaternion.Inverse(hang), current));
            At = now;
        }

        public readonly bool Equals(GroundMemory other) =>
            HasSide == other.HasSide
            && SideAxis.Equals(other.SideAxis)
            && HasTurn == other.HasTurn
            && Turn.Equals(other.Turn)
            && At.Equals(other.At);

        public override readonly bool Equals(object obj) => obj is GroundMemory m && Equals(m);

        public override readonly int GetHashCode() =>
            HashCode.Combine(HasSide, SideAxis, HasTurn, Turn, At);

        public static bool operator ==(GroundMemory a, GroundMemory b) => a.Equals(b);

        public static bool operator !=(GroundMemory a, GroundMemory b) => !a.Equals(b);
    }

    /// <summary><paramref name="from"/> turned toward <paramref name="to"/> by at most <paramref name="max"/>
    /// radians.</summary>
    static Quaternion RotateTowards(Quaternion from, Quaternion to, float max)
    {
        float angle = 2f * MathF.Acos(Math.Clamp(MathF.Abs(Quaternion.Dot(from, to)), 0f, 1f));
        return angle <= max || angle < 1e-6f
            ? to
            : Quaternion.Normalize(Quaternion.Slerp(from, to, max / angle));
    }

    static void Solve<TProbe>(
        ref TProbe probe,
        int corners,
        Vector3 top,
        float fistY,
        ref Vector3 pos,
        ref Quaternion rot,
        ref GroundMemory memory,
        out float swing,
        out float lift,
        out float asked
    )
        where TProbe : struct, IGroundProbe
    {
        var solve = new SwingSolve(ToPlumb(rot, out var axis), corners);
        while (!solve.Done)
        {
            Swing(pos, rot, top, axis, solve.Angle, out var tryPos, out var tryRot);
            solve.Feed(probe.Depth(tryPos, tryRot));
        }
        if (solve.Best > 0f)
            Swing(pos, rot, top, axis, solve.Best, out pos, out rot);
        swing = solve.Best;
        asked = solve.BestDepth;
        lift = CappedLift(asked, fistY, (pos + UnityQuat.Rotate(rot, top)).Y);
        pos.Y += lift;
        float rest = memory.HasSide ? RestDepth - StandMargin : RestDepth;
        if (asked - lift <= rest)
        {
            memory.HasSide = false;
            return;
        }
        // Both ways over, to lying level each way: which side the slope lets the pack down on depends on how the hand
        // faces it. The better wins: within RestDepth by the least angle, else the least depth.
        float lean = ToPlumb(rot, out var toPlumb);
        var axisOver = lean > 1e-4f ? -toPlumb : LevelAxis(rot);
        float deep = asked - lift;
        var away = Lay(
            ref probe,
            corners,
            top,
            pos,
            rot,
            axisOver,
            (MathF.PI * 0.5f) - lean,
            deep,
            rest
        );
        var back = Lay(
            ref probe,
            corners,
            top,
            pos,
            rot,
            -axisOver,
            (MathF.PI * 0.5f) + lean,
            deep,
            rest
        );
        bool takeBack;
        if (memory.HasSide)
        {
            // The side laid to last, by its world axis (the lean's sign flips the axes near plumb), until the other
            // leaves the pack SideMargin less deep.
            bool keptBack = Vector3.Dot(-axisOver, memory.SideAxis) > 0f;
            var kept = keptBack ? back : away;
            var other = keptBack ? away : back;
            takeBack = other.BestDepth <= kept.BestDepth - SideMargin ? !keptBack : keptBack;
        }
        else
        {
            bool awayRests = away.BestDepth <= RestDepth;
            bool backRests = back.BestDepth <= RestDepth;
            takeBack =
                backRests && awayRests ? back.Best < away.Best
                : backRests || awayRests ? backRests
                : back.BestDepth < away.BestDepth;
        }
        memory.HasSide = true;
        memory.SideAxis = takeBack ? -axisOver : axisOver;
        var best = takeBack ? back : away;
        if (best.Best > 0f)
            Swing(pos, rot, top, takeBack ? -axisOver : axisOver, best.Best, out pos, out rot);
        swing += takeBack ? best.Best : -best.Best;
    }

    /// <summary>The least lay about <paramref name="axis"/>, up to <paramref name="range"/> radians, that leaves no
    /// corner deeper than <paramref name="rest"/>; the start, already <paramref name="deep"/>, is not probed.</summary>
    static SwingSolve Lay<TProbe>(
        ref TProbe probe,
        int corners,
        Vector3 top,
        Vector3 pos,
        Quaternion rot,
        Vector3 axis,
        float range,
        float deep,
        float rest
    )
        where TProbe : struct, IGroundProbe
    {
        var over = new SwingSolve(range, corners, rest);
        over.Known(deep);
        while (!over.Done)
        {
            Swing(pos, rot, top, axis, over.Angle, out var tryPos, out var tryRot);
            over.Feed(probe.Depth(tryPos, tryRot));
        }
        return over;
    }

    /// <summary>A level axis to lay a plumb pack over about: its own x, flattened.</summary>
    static Vector3 LevelAxis(Quaternion rot)
    {
        var x = UnityQuat.Rotate(rot, Vector3.UnitX);
        x.Y = 0f;
        return x.LengthSquared() > 1e-8f ? Vector3.Normalize(x) : Vector3.UnitX;
    }

    /// <summary>
    /// The search for the least swing toward plumb that brings every corner of the pack out of the ground. The ground
    /// is whatever lies under the pack at each angle, so the caller probes: it reads <see cref="Angle"/>, measures how
    /// deep the deepest corner lies there and <see cref="Feed"/>s that, until <see cref="Done"/>. A pack clear as it
    /// hangs costs one probe. Else up to <see cref="Steps"/> even steps to plumb find the first clear angle and up to
    /// <see cref="Halvings"/> halvings close in on where the ground lets go, erring on the clear side, within
    /// <see cref="RayBudget"/> raycasts whatever the pack's collider count. When no angle
    /// clears (level ground under a low hand, where a plumb pack reaches lower than a tilted one), the angle of
    /// least depth stands and <see cref="BestDepth"/> is left to the lift (<see cref="CappedLift"/>).
    /// </summary>
    public struct SwingSolve
    {
        /// <summary>Even steps from the hanging pose to plumb.</summary>
        public const int Steps = 4;

        /// <summary>Halvings between the last step in the ground and the first clear: a 50 degree lean is solved
        /// to 0.8 degrees, 1.4 cm at the far end of a pack.</summary>
        public const int Halvings = 4;

        /// <summary>The most raycasts one solve may cost: each probe casts once a collider corner, so a pack with
        /// more colliders is probed at fewer angles. One collider (8 corners) gets the whole search, 9 probes of 8;
        /// two get 4 of 16; three, 3 of 24 (the hanging pose, half way and plumb).</summary>
        public const int RayBudget = (1 + Steps + Halvings) * 8;

        /// <summary>A corner this deep (m) counts as clear.</summary>
        public const float Clear = 0.001f;

        private readonly float toPlumb;
        private readonly float clear;
        private readonly int steps;
        private int probesLeft;
        private float inGround;
        private int step;
        private int halved;
        private bool found;

        /// <param name="toPlumb"><see cref="ToPlumb"/> of the hanging pose.</param>
        /// <param name="corners">How many collider corners each probe casts for (<see cref="RayBudget"/>).</param>
        public SwingSolve(float toPlumb, int corners)
            : this(toPlumb, corners, Clear) { }

        /// <param name="toPlumb">The furthest swing to search, radians.</param>
        /// <param name="corners">How many collider corners each probe casts for (<see cref="RayBudget"/>).</param>
        /// <param name="clear">A corner this deep (m) counts as out of the ground.</param>
        public SwingSolve(float toPlumb, int corners, float clear)
        {
            this.clear = clear;
            probesLeft = Math.Clamp(RayBudget / Math.Max(corners, 1), 1, 1 + Steps + Halvings);
            steps = Math.Min(Steps, probesLeft - 1);
            this.toPlumb = MathF.Max(toPlumb, 0f);
            inGround = 0f;
            step = 0;
            halved = 0;
            found = false;
            Angle = 0f;
            Best = 0f;
            BestDepth = float.PositiveInfinity;
            Done = false;
        }

        /// <summary>The swing to probe next, radians.</summary>
        public float Angle { get; private set; }

        public bool Done { get; private set; }

        /// <summary>The swing to use, radians, once <see cref="Done"/>.</summary>
        public float Best { get; private set; }

        /// <summary>How deep the deepest corner lies at <see cref="Best"/>, metres.</summary>
        public float BestDepth { get; private set; }

        /// <summary>How deep the deepest corner lies under the ground at <see cref="Angle"/>, metres (0: clear).</summary>
        /// <summary>Feeds the depth at the first angle (0) when the caller already knows it: costs no probe, and the
        /// next <see cref="Angle"/> is the first step.</summary>
        public void Known(float depth)
        {
            probesLeft++;
            Feed(depth);
        }

        public void Feed(float depth)
        {
            if (Done)
                return;
            probesLeft--;
            bool isClear = depth <= clear;
            if (found)
            {
                if (isClear)
                {
                    Best = Angle;
                    BestDepth = depth;
                }
                else
                    inGround = Angle;
                Done = ++halved >= Halvings || probesLeft <= 0;
            }
            else if (isClear)
            {
                Best = Angle;
                BestDepth = depth;
                found = true;
                Done = step == 0 || probesLeft <= 0;
            }
            else
            {
                if (depth < BestDepth)
                {
                    Best = Angle;
                    BestDepth = depth;
                }
                inGround = Angle;
                step++;
                Done = step > steps || toPlumb < 1e-4f;
                if (!Done)
                    Angle = toPlumb * step / steps;
                return;
            }
            if (!Done)
                Angle = 0.5f * (inGround + Best);
        }
    }

    /// <summary>
    /// The last strap pose taken out of the ground (<see cref="SwingSolve"/>, <see cref="CappedLift"/>), kept for the
    /// asks that follow it in the same physics tick: the pose is asked for two or three times a tick (the item's
    /// frame, the carry, an equip), and a pack in the ground costs up to <see cref="SwingSolve.RayBudget"/> raycasts to solve. An ask is given the kept
    /// answer only for the same frame and physics tick (two ticks can share a frame, and frames pass with no tick,
    /// so both are read), the same pack, and the very pose and fist height it was solved from: an ask from another
    /// hand pose is never handed the old place.
    /// </summary>
    public sealed class Solved
    {
        private bool kept;
        private int frame;
        private float tick;
        private object pack;
        private Vector3 askPos;
        private Quaternion askRot;
        private float askFistY;

        /// <summary>The pose out of the ground.</summary>
        public Vector3 Pos { get; private set; }
        public Quaternion Rot { get; private set; }

        /// <summary>How far it was swung toward plumb, in the caller's unit, and lifted, metres.</summary>
        public float Swing { get; private set; }
        public float Lift { get; private set; }

        /// <summary>What the swing left for the lift, before its cap, metres.</summary>
        public float Asked { get; private set; }

        public bool Holds(
            int frame,
            float tick,
            object pack,
            Vector3 pos,
            Quaternion rot,
            float fistY
        ) =>
            kept
            && this.frame == frame
            && this.tick.Equals(tick)
            && ReferenceEquals(this.pack, pack)
            && askPos.Equals(pos)
            && askRot.Equals(rot)
            && askFistY.Equals(fistY);

        public void Keep(
            int frame,
            float tick,
            object pack,
            Vector3 pos,
            Quaternion rot,
            float fistY,
            Vector3 solvedPos,
            Quaternion solvedRot,
            float swing,
            float lift,
            float asked
        )
        {
            kept = true;
            this.frame = frame;
            this.tick = tick;
            this.pack = pack;
            askPos = pos;
            askRot = rot;
            askFistY = fistY;
            Pos = solvedPos;
            Rot = solvedRot;
            Swing = swing;
            Lift = lift;
            Asked = asked;
        }
    }
}
