using System;
using System.Numerics;

namespace PeakXR.Core
{
    /// <summary>
    /// Placement math for the VR rig's tracking origin. Yaw follows Unity's convention: positive turns
    /// right when seen from above, and yaw 90 maps forward (+Z) to right (+X).
    /// </summary>
    public static class RigMath
    {
        const float Deg2Rad = MathF.PI / 180f;

        /// <summary>Rotates <paramref name="v"/> about +Y by <paramref name="yawDeg"/> degrees. A pure rotation, so a
        /// non-finite angle passes NaN through, as in <see cref="YawMath.Rotate"/>.</summary>
        public static Vector3 RotateYaw(float yawDeg, Vector3 v)
        {
            float r = yawDeg * Deg2Rad;
            float c = MathF.Cos(r);
            float s = MathF.Sin(r);
            return new Vector3(v.X * c + v.Z * s, v.Y, -v.X * s + v.Z * c);
        }

        /// <summary>
        /// World position of the tracking origin so that a head standing on the calibrated spot
        /// (<paramref name="centerXZ"/> in tracking space) at <paramref name="eyeHeight"/> lands exactly on
        /// <paramref name="eyeAnchor"/>, with the tracking space turned by <paramref name="yawDeg"/> and scaled by
        /// <paramref name="scale"/> world units per tracked metre (<see cref="WorldScale.RigScale"/>).
        /// </summary>
        public static Vector3 OriginPosition(
            Vector3 eyeAnchor,
            float yawDeg,
            Vector2 centerXZ,
            float eyeHeight,
            float scale = 1f
        ) =>
            eyeAnchor
            - scale
                * (
                    RotateYaw(yawDeg, new Vector3(centerXZ.X, 0f, centerXZ.Y))
                    + new Vector3(0f, eyeHeight, 0f)
                );

        /// <summary>Rig yaw that makes the headset's current heading match the body's heading.</summary>
        public static float RecenterYaw(float bodyYawDeg, float hmdLocalYawDeg) =>
            LookMath.WrapDegrees(bodyYawDeg - hmdLocalYawDeg);

        /// <summary>
        /// Tracking-space eye height to map onto the avatar's eyes. With a floor-level tracking space the
        /// measured height goes through <see cref="HeightCalibration"/> (plausibility check and seated
        /// defaults). A device-relative space starts at the head, so its Y is used as is (NaN counts as 0).
        /// </summary>
        public static float EyeHeight(
            bool floorTracking,
            HeightMode mode,
            float hmdTrackingY,
            bool worn = false
        )
        {
            if (!floorTracking)
                return float.IsNaN(hmdTrackingY) ? 0f : hmdTrackingY;
            const float reference = HeightCalibration.DefaultStandingEyeHeight;
            return reference - HeightCalibration.YOffset(mode, hmdTrackingY, reference, worn);
        }

        /// <summary>
        /// <c>VRRig.HeightOffset</c> from a recenter: metres added to tracking-space Y so the measured eye
        /// height (see <see cref="EyeHeight"/>) lands on the avatar's standing eye height.
        /// </summary>
        public static float HeightOffset(
            bool floorTracking,
            HeightMode mode,
            float hmdTrackingY,
            bool worn = false
        ) =>
            HeightCalibration.DefaultStandingEyeHeight
            - EyeHeight(floorTracking, mode, hmdTrackingY, worn);

        /// <summary>Tracking-space Y that maps onto the avatar's eyes for a given height offset.</summary>
        public static float TrackedEyeHeight(float heightOffset) =>
            HeightCalibration.DefaultStandingEyeHeight - heightOffset;

        /// <summary>
        /// Where the avatar's eyes sit relative to its torso, in the body's facing frame (yaw
        /// <paramref name="facingYawDeg"/>): X metres forward, Y metres up. Sideways is dropped (the eyes are centred).
        /// </summary>
        public static Vector2 EyeOffset(Vector3 eye, Vector3 center, float facingYawDeg)
        {
            Vector3 local = RotateYaw(-facingYawDeg, eye - center);
            return new Vector2(local.Z, local.Y);
        }

        /// <summary>
        /// Eye point: <paramref name="offset"/> (see <see cref="EyeOffset"/>) in front of and above the torso along
        /// <paramref name="yawDeg"/>: the body's own heading for the local stance (its neck, <see cref="BodyStance.BodyNeck"/>),
        /// the rig heading for a watched player's eyes. The local first-person goal has no forward term: the room
        /// anchor carries it (<see cref="ZeroDebtAnchor"/>), so a turn moves no goal.
        /// </summary>
        public static Vector3 EyeAnchor(Vector3 center, float yawDeg, Vector2 offset) =>
            center + RotateYaw(yawDeg, new Vector3(0f, offset.Y, offset.X));

        /// <summary>
        /// The room anchor (tracking-space x, z) of a zero-debt placement: the origin placed on <paramref name="goal"/>
        /// (<see cref="OriginPosition"/>) puts the player's neck (<paramref name="head"/> turned on
        /// <paramref name="neckOffset"/> by <paramref name="headRot"/>, both in tracking space) level on
        /// <paramref name="bodyNeck"/>, so D0 is zero at the body's own heading whatever way the headset faces.
        /// </summary>
        /// <param name="yawDeg">The rig's yaw.</param>
        /// <param name="bodyNeck">The body's neck point S (world).</param>
        public static Vector2 ZeroDebtAnchor(
            Vector3 head,
            Quaternion headRot,
            float yawDeg,
            Vector3 goal,
            Vector3 bodyNeck,
            Vector3 neckOffset,
            float scale
        )
        {
            var neck = HeadNeck.Point(head, headRot, neckOffset, 1f);
            var room = RotateYaw(-yawDeg, bodyNeck - goal) / scale;
            return new Vector2(neck.X - room.X, neck.Z - room.Z);
        }

        /// <summary>
        /// A level world vector as tracking-space (x, z) metres: what the room anchor moves by so a goal that moved by
        /// <paramref name="world"/> leaves the view where it was (the own-travel absorb, a rigid shift).
        /// </summary>
        public static Vector2 RoomDelta(Vector3 world, float yawDeg, float scale)
        {
            var t = RotateYaw(-yawDeg, world) / scale;
            return new Vector2(t.X, t.Z);
        }

        /// <summary>
        /// The view's artificial step (I1): where this frame's origin puts the tracked <paramref name="head"/> less
        /// where last frame's put the same head. The head's own motion cancels; a turn about the head and a walk the
        /// room anchor absorbed are zero; anything else moving the origin shows whole.
        /// </summary>
        public static Vector3 ArtificialStep(
            Vector3 head,
            Vector3 origin,
            float yawDeg,
            float scale,
            Vector3 lastOrigin,
            float lastYawDeg,
            float lastScale
        ) =>
            origin
            + scale * RotateYaw(yawDeg, head)
            - (lastOrigin + lastScale * RotateYaw(lastYawDeg, head));

        /// <summary>
        /// Rate (1/s) at which a latched view offset glides away: only while the player moves (<paramref name="moveInput"/>
        /// 0..1, stick or room-scale walking), where their own motion masks it. Standing still it is 0: a drift nobody
        /// asked for is vection.
        /// </summary>
        public static float MaskedBleedRate(float moveInput, float rate) =>
            moveInput > 0.1f ? rate * MathF.Min(moveInput, 1f) : 0f;

        /// <summary>Clear space around a watched character's head and torso centres that the eye never enters.</summary>
        public const float HeadClearance = 0.35f;
        public const float TorsoClearance = 0.55f;

        /// <summary>Ground further below the eye than this (or none) leaves a detached view floating over a void.</summary>
        public const float FloorCueDrop = 8f;

        /// <summary>
        /// Moves <paramref name="eye"/> out of a watched character's body: the union of a sphere of
        /// <see cref="HeadClearance"/> round <paramref name="head"/> and one of <see cref="TorsoClearance"/> round
        /// <paramref name="torso"/>, pushed square to the torso-head line (along the offset it already has), so a
        /// view that follows someone never has their head or body inside the eyes. Unchanged when already clear.
        /// </summary>
        public static Vector3 ClearOfBody(Vector3 eye, Vector3 head, Vector3 torso)
        {
            var axis = head - torso;
            float len = axis.Length();
            float t =
                len > 1e-4f ? Math.Clamp(Vector3.Dot(eye - torso, axis) / (len * len), 0f, 1f) : 0f;
            var closest = torso + axis * t;
            float fromTorso = t * len;
            float fromHead = (1f - t) * len;
            // Distance from the line at which both spheres are cleared.
            float r = MathF.Max(
                MathF.Sqrt(MathF.Max(0f, TorsoClearance * TorsoClearance - fromTorso * fromTorso)),
                MathF.Sqrt(MathF.Max(0f, HeadClearance * HeadClearance - fromHead * fromHead))
            );
            var off = eye - closest;
            float d = off.Length();
            if (d >= r)
                return eye;
            Vector3 dir;
            if (d > 1e-4f)
                dir = off / d;
            else
            {
                // Dead centre: any direction square to the body.
                var along = len > 1e-4f ? axis / len : Vector3.UnitY;
                dir = Vector3.Cross(along, Vector3.UnitX);
                if (dir.LengthSquared() < 1e-6f)
                    dir = Vector3.Cross(along, Vector3.UnitZ);
                dir = Vector3.Normalize(dir);
            }
            return closest + dir * r;
        }

        /// <summary>A detached view needs a floor cue: no ground within <see cref="FloorCueDrop"/> below the eye
        /// (<paramref name="groundBelow"/> negative when the ray hit nothing).</summary>
        public static bool NeedsFloorCue(float groundBelow) =>
            groundBelow < 0f || groundBelow > FloorCueDrop;

        /// <summary>
        /// Chase-view point <paramref name="distance"/> metres behind <paramref name="target"/> along the rig's
        /// heading and <paramref name="height"/> metres above it. Uses the rig yaw, never the target's, so the
        /// view does not rotate on its own.
        /// </summary>
        public static Vector3 ThirdPersonPoint(
            Vector3 target,
            float yawDeg,
            float distance,
            float height
        ) =>
            target
            + RotateYaw(yawDeg, new Vector3(0f, 0f, -distance))
            + new Vector3(0f, height, 0f);

        /// <summary>
        /// <paramref name="to"/> pulled toward <paramref name="from"/> so it stops <paramref name="margin"/> metres
        /// short of a wall hit <paramref name="hitDistance"/> metres along the line (infinity: no wall). Keeps the
        /// chase view on the watched body's side of rock.
        /// </summary>
        public static Vector3 PullIn(Vector3 from, Vector3 to, float hitDistance, float margin)
        {
            float length = Vector3.Distance(from, to);
            if (!(hitDistance < length) || length < 1e-6f)
                return to;
            return from + (to - from) * (MathF.Max(0f, hitDistance - margin) / length);
        }

        /// <summary>
        /// Whether a still cutscene viewpoint fades and re-places itself at the cutscene camera. A cut (the camera
        /// jumped more than 3 m this frame) re-places at once; a shot that glided more than 3 m away re-places only
        /// after a 3 s dwell, so a camera that keeps moving cannot strobe the view black.
        /// </summary>
        public static bool ReplaceStillView(float frameJump, float drift, float sinceSwitch) =>
            frameJump > 3f || (drift > 3f && sinceSwitch >= 3f);

        /// <summary>
        /// Frame-rate independent exponential follow with separate horizontal and vertical rates
        /// (1/s; 0 = hold, negative = snap), then clamped so neither the level lag nor the vertical lag passes
        /// <paramref name="maxLag"/> metres (negative: no clamp). Each on its own: a crouch's vertical lag pulled
        /// the level view through a 3D clamp (vr.40).
        /// </summary>
        public static Vector3 Follow(
            Vector3 current,
            Vector3 target,
            float dt,
            float horizontalRate,
            float verticalRate,
            float maxLag
        )
        {
            float h = Blend(horizontalRate, dt);
            float v = Blend(verticalRate, dt);
            var p = new Vector3(
                current.X + (target.X - current.X) * h,
                current.Y + (target.Y - current.Y) * v,
                current.Z + (target.Z - current.Z) * h
            );
            if (maxLag < 0f)
                return p;
            float lx = p.X - target.X;
            float lz = p.Z - target.Z;
            float d = MathF.Sqrt(lx * lx + lz * lz);
            if (d > maxLag)
            {
                p.X = target.X + lx * (maxLag / d);
                p.Z = target.Z + lz * (maxLag / d);
            }
            p.Y = target.Y + Math.Clamp(p.Y - target.Y, -maxLag, maxLag);
            return p;
        }

        /// <summary>The game's own limit (m): it moves a body no nearer than this to a warp's target, and nothing for a
        /// shorter way (Character.cs:1954).</summary>
        public const float WarpReach = 0.2f;

        /// <summary>A move stamp older than this (s) is an earlier warp's: <c>warping</c> lasts about 0.65 s after the
        /// stamp, 1.1 s at worst (20 loop steps, the waits and 0.5 s, Character.cs:1948-2013).</summary>
        // shortcut: a warp called sooner than this after the last stamp counts as landed until its own stamp (about 3
        // physics steps), so the view stays on the body and then goes with it; record when warping began if that shows.
        public const float WarpStampFresh = 1.5f;

        /// <summary>
        /// Whether a warp has put the body down, so the view rides the body and not the warp's target (#472). The game
        /// keeps its stand-in (<c>Character.VirtualCenter</c>, Character.cs:258-270) on the target for about 0.6 s after
        /// the move, but the move ends within 0.2 m of it and does nothing for a shorter way (:1954), and the body can
        /// fall meanwhile: a view left there slid back onto the body.
        /// </summary>
        /// <param name="off">How far (m) the drawn body is from the stand-in.</param>
        /// <param name="sinceMove">Seconds since the game last began to move it (<c>timeLastWarped</c>, :1948).</param>
        /// <param name="fixedStep">The physics step (s): the move takes one, and drawing it (interpolation) one more.</param>
        public static bool WarpLanded(float off, float sinceMove, float fixedStep) =>
            off <= WarpReach || (sinceMove >= 2f * fixedStep && sinceMove < WarpStampFresh);

        /// <summary>Vertical follow rate (1/s) of the first-person eye anchor on the ground: the torso is a driven
        /// rigidbody that bobs at step rate (about 2 Hz), which a 20/s follow passes almost whole. Jumps and falls
        /// keep the full rate.</summary>
        public const float GroundedVerticalRate = 5f;

        /// <summary>While PeakXR moves the feet under a still head (<see cref="MovesTheFeet"/>: the stance walk and its
        /// settle, or the pivot), the view's height holds: the walk's stride bob is not the player's (0.045 m within
        /// the far lean). Slow enough to filter a 2 Hz bob, quick enough to reach a new ground height within a couple of
        /// seconds.</summary>
        public const float FollowVerticalRate = 0.5f;

        /// <summary>Seconds after a pivot piece during which the pivot still counts as moving the feet.</summary>
        public const float PieceSeconds = 0.1f;

        /// <summary>Seconds after PeakXR last moved the feet over which the rate eases from <see cref="FollowVerticalRate"/> to
        /// <see cref="GroundedVerticalRate"/>: the ground the walk reached is still owed, and switching at once rose the
        /// view 0.047 m in 0.3 s (run 20, vr.45 t183.74-184.05).</summary>
        public const float WalkEaseSeconds = 1f;

        /// <summary>PeakXR moves the feet: the stance walk walks, or a pivot piece landed within
        /// <see cref="PieceSeconds"/>.</summary>
        /// <param name="sincePiece">Seconds since the last pivot piece.</param>
        public static bool MovesTheFeet(bool walking, float sincePiece) =>
            walking || sincePiece < PieceSeconds;

        /// <summary>Share of the follow's lag clamp that the steady lag on a slope, <c>|rise| / rate</c>, may take while
        /// PeakXR moves the feet: at <see cref="FollowVerticalRate"/> a 0.1 m/s climb lagged 0.2 m, past the 0.1 m clamp,
        /// which then dragged the view (I1 rate clause, vr.396).</summary>
        public const float SlopeLagShare = 0.5f;

        /// <summary>The goal rise <see cref="ViewVerticalRate"/> reads. The 1 s average <paramref name="slow"/> keeps a
        /// stride's bob out; the 0.1 s average <paramref name="fast"/> takes over, when it is larger, within
        /// <see cref="PieceSeconds"/> of a pivot piece or while last frame's vertical lag is past
        /// <see cref="SlopeLagShare"/> of the clamp: a snap's pieces or a stride down a bump move the goal 0.1-0.14 m in a
        /// few frames (vr.273, vr.300, vr.396).</summary>
        /// <param name="sincePiece">Seconds since the last pivot piece.</param>
        /// <param name="lastLagY">Last frame's vertical lag (m); NaN when unknown, which fails the lag test.</param>
        /// <param name="maxLag">The follow's lag clamp (m).</param>
        public static float PivotGoalRise(
            float slow,
            float fast,
            float sincePiece,
            float lastLagY,
            float maxLag
        )
        {
            bool quick =
                MovesTheFeet(false, sincePiece)
                || maxLag > 0f && MathF.Abs(lastLagY) > SlopeLagShare * maxLag;
            return quick && MathF.Abs(fast) > MathF.Abs(slow) ? fast : slow;
        }

        /// <summary>The eye anchor's vertical follow rate for the view's own <paramref name="rate"/>.</summary>
        /// <param name="feetMoving"><see cref="MovesTheFeet"/> this frame.</param>
        /// <param name="sinceWalk">Seconds since PeakXR last moved the feet.</param>
        /// <param name="goalRise">The goal's vertical speed (m/s), averaged over about a second so a stride bob stays out.</param>
        /// <param name="maxLag">The follow's lag clamp (m); 0 leaves the slow floor at <see cref="FollowVerticalRate"/>.</param>
        /// <param name="lagY">The vertical lag the follow starts from this frame (m), after the goal's move; NaN when
        /// unknown. Past <see cref="SlopeLagShare"/> of the clamp the rate ramps up linearly to <paramref name="rate"/>
        /// at the clamp, so a ledge step-down cannot drag the view by the clamp: at 0.5/s one took the lag to -0.1199 m
        /// of 0.12 m, and read on last frame's lag a 0.07 m one-frame drop still met the clamp (vr.307).</param>
        public static float ViewVerticalRate(
            float rate,
            bool grounded,
            bool feetMoving,
            float sinceWalk = float.PositiveInfinity,
            float goalRise = 0f,
            float maxLag = 0f,
            float lagY = float.NaN
        )
        {
            if (!grounded)
                return rate;
            if (!float.IsFinite(goalRise))
                goalRise = 0f;
            if (!float.IsFinite(maxLag))
                maxLag = 0f;
            float floor = MathF.Max(
                FollowVerticalRate,
                maxLag > 0f ? MathF.Abs(goalRise) / (SlopeLagShare * maxLag) : 0f
            );
            float computed = feetMoving
                ? MathF.Min(rate, floor)
                : MathF.Min(
                    rate,
                    floor
                        + (GroundedVerticalRate - floor)
                            * MathF.Min(sinceWalk / WalkEaseSeconds, 1f)
                );
            // A ramp, not a switch: a switch at half the clamp pulsed the view.
            float k =
                maxLag > 0f && float.IsFinite(lagY)
                    ? Math.Clamp(
                        (MathF.Abs(lagY) - SlopeLagShare * maxLag)
                            / ((1f - SlopeLagShare) * maxLag),
                        0f,
                        1f
                    )
                    : 0f;
            return computed + (rate - computed) * k;
        }

        // Follow's own rule: 0 holds an axis (a still vertical); negative snaps like ExpSmooth.
        static float Blend(float rate, float dt) => rate == 0f ? 0f : ExpSmooth.Factor(rate, dt);
    }
}

namespace PeakXR.Core
{
    /// <summary>
    /// Level mass centre of a ragdoll: the point the first-person view rides. Under control the game's body parts are
    /// slippery and only pull on each other (drives with equal and opposite reactions) while drag damps each one, so
    /// bending, leaning or swinging the arms cannot move this point; only walking, pushes and slopes do. A single
    /// part does move: bending forward pushes the hips back and carries the torso forward.
    /// </summary>
    public struct MassCentre
    {
        Vector3 _sum;
        float _mass;

        public void Add(Vector3 position, float mass)
        {
            _sum += position * mass;
            _mass += mass;
        }

        /// <summary>The mass centre's X and Z at <paramref name="height"/>; the origin's when nothing was added.</summary>
        public readonly Vector3 Root(float height)
        {
            var c = _mass > 0f ? _sum / _mass : Vector3.Zero;
            return new Vector3(c.X, height, c.Z);
        }
    }
}
