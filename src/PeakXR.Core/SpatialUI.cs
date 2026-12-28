using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// Placement and sizing for game UI that lives in the world instead of on a screen (Unity convention: Y up,
/// yaw 0 = +Z). Text keeps a constant angular size, so it reads the same at the hand and 30 m away.
/// </summary>
public static class SpatialMath
{
    /// <summary>Comfortable focus range for a label at an interact target, in metres from the eye (a target
    /// nearer than <see cref="TargetNear"/> keeps its label in front of it).</summary>
    public const float TargetNear = 0.4f;
    public const float TargetFar = 2f;

    /// <summary>
    /// Up hint for a label that looks straight at the eye along <paramref name="sight"/> (eye to label): world up, so
    /// the text never rolls and faces the eye in pitch too (no squashing when looked down at). Within a few degrees
    /// of vertical world up no longer fixes the roll, so the head's up does: the text stays upright in the view.
    /// </summary>
    public static Vector3 FaceUp(Vector3 sight, Vector3 headUp)
    {
        float n = sight.Length();
        return n > 1e-6f && MathF.Abs(sight.Y / n) < 0.995f ? Vector3.UnitY : headUp;
    }

    /// <summary>Metres per canvas pixel that make one pixel subtend <paramref name="degreesPerPixel"/>.</summary>
    public static float MetersPerPixel(float distance, float degreesPerPixel) =>
        MathF.Max(distance, 0f) * MathF.Tan(degreesPerPixel * UnityQuat.Deg2Rad);

    /// <summary>Width in metres of something that spans <paramref name="degrees"/> at <paramref name="distance"/>.</summary>
    public static float SpanMeters(float distance, float degrees) =>
        2f * MathF.Max(distance, 0f) * MathF.Tan(degrees * 0.5f * UnityQuat.Deg2Rad);

    /// <summary>Angle of one canvas pixel at <paramref name="metersPerPixel"/> seen from <paramref name="distance"/>.</summary>
    public static float DegreesPerPixel(float metersPerPixel, float distance) =>
        distance > 0f ? MathF.Atan(metersPerPixel / distance) / UnityQuat.Deg2Rad : 0f;

    /// <summary>Gap between the target's silhouette and the label's lower edge, in degrees.</summary>
    public const float LabelGapDegrees = 1.5f;

    /// <summary>Most a silhouette lifts a label, in degrees: a target you are up against fills half the view, and
    /// a label above all of it would leave the view; past this it overlaps the target's top instead.</summary>
    public const float MaxSilhouetteDegrees = 15f;

    /// <summary>Most a held item in the way lifts a target label above the target, in degrees.</summary>
    public const float MaxLiftDegrees = 40f;

    /// <summary>Most a hand pushes a readout beside it aside, in degrees (a hand at the face).</summary>
    public const float MaxHandClearDegrees = 30f;

    private const float LiftStepDegrees = 0.5f;

    /// <inheritdoc cref="TargetLabel(Vector3, Vector3, float, float, Vector3, float)"/>
    public static Vector3 TargetLabel(
        Vector3 center,
        Vector3 eye,
        float radius,
        float halfHeightDegrees
    ) => TargetLabel(center, eye, radius, halfHeightDegrees, default, 0f);

    /// <summary>
    /// Where the centre of an interact target's label goes: just above the target's silhouette as the eye sees it
    /// (its bounding sphere of <paramref name="radius"/>, 0.05..1 m, counted up to
    /// <see cref="MaxSilhouetteDegrees"/>), so the text never crosses the object or the hand reaching into it, at
    /// the depth of the object's front (never further than the target), kept within
    /// <see cref="TargetNear"/>..<see cref="TargetFar"/>. <paramref name="halfHeightDegrees"/> is the angle from
    /// the label's centre down to its lower edge, so the edge, not the centre, clears the silhouette. A sphere at
    /// <paramref name="avoid"/> (the item in your hand: food over a fire) lifts the label further until it clears
    /// that too, up to <see cref="MaxLiftDegrees"/>.
    /// </summary>
    public static Vector3 TargetLabel(
        Vector3 center,
        Vector3 eye,
        float radius,
        float halfHeightDegrees,
        Vector3 avoid,
        float avoidRadius
    )
    {
        float r = Math.Clamp(radius, 0.05f, 1f);
        var to = center - eye;
        float dist = to.Length();
        if (dist < 1e-3f)
            return center + Vector3.UnitY * (r + 0.05f);
        var dir = to / dist;
        // "Up" as the eye sees it: world up square to the sight line; looking straight down, away from you.
        var up = Vector3.UnitY - Vector3.Dot(Vector3.UnitY, dir) * dir;
        if (up.LengthSquared() < 1e-6f)
            up = Vector3.UnitZ - Vector3.Dot(Vector3.UnitZ, dir) * dir;
        up = Vector3.Normalize(up);
        float clear = (LabelGapDegrees + MathF.Max(0f, halfHeightDegrees)) * UnityQuat.Deg2Rad;
        float angle = Silhouette(r, dist) + clear;
        if (avoidRadius > 0f)
        {
            var toAvoid = avoid - eye;
            float avoidDist = toAvoid.Length();
            if (avoidDist > 1e-3f)
            {
                var avoidDir = toAvoid / avoidDist;
                float need = Silhouette(avoidRadius, avoidDist) + clear;
                float limit = MaxLiftDegrees * UnityQuat.Deg2Rad;
                float step = LiftStepDegrees * UnityQuat.Deg2Rad;
                while (angle < limit && Between(Tilt(dir, up, angle), avoidDir) < need)
                    angle += step;
            }
        }
        float d = MathF.Min(Math.Clamp(dist - r, TargetNear, TargetFar), dist);
        return eye + Tilt(dir, up, angle) * d;
    }

    /// <summary>
    /// A readout beside a hand, as the eye sees it: pushed to the hand's outer side (the
    /// viewer's right of a right hand) until its near edge clears the hand's silhouette, so it never lands on the
    /// hand mesh, then raised <paramref name="rowDegrees"/> for its row, at the hand's depth.
    /// <paramref name="halfWidthDegrees"/> is half the readout's angular width.
    /// </summary>
    public static Vector3 BesideHand(
        Vector3 eye,
        Vector3 hand,
        float handRadius,
        bool right,
        float halfWidthDegrees,
        float rowDegrees
    )
    {
        var to = hand - eye;
        float dist = to.Length();
        if (dist < 1e-3f)
            return hand + (right ? Vector3.UnitX : -Vector3.UnitX) * (handRadius + 0.05f);
        var dir = to / dist;
        var side = Vector3.Cross(Vector3.UnitY, dir);
        // Hand straight below the eye: any side will do.
        side = side.LengthSquared() < 1e-6f ? Vector3.UnitX : Vector3.Normalize(side);
        var up = Vector3.Cross(dir, side);
        float h =
            MathF.Min(
                MathF.Asin(MathF.Min(1f, MathF.Max(0f, handRadius) / dist)),
                MaxHandClearDegrees * UnityQuat.Deg2Rad
            )
            + (LabelGapDegrees + MathF.Max(0f, halfWidthDegrees)) * UnityQuat.Deg2Rad;
        var flat = Tilt(dir, right ? side : -side, h);
        return eye + Tilt(flat, up, rowDegrees * UnityQuat.Deg2Rad) * dist;
    }

    /// <summary>Angular radius of a sphere seen from <paramref name="dist"/>, capped at
    /// <see cref="MaxSilhouetteDegrees"/>.</summary>
    private static float Silhouette(float radius, float dist) =>
        MathF.Min(
            MathF.Asin(MathF.Min(1f, radius / dist)),
            MaxSilhouetteDegrees * UnityQuat.Deg2Rad
        );

    /// <summary><paramref name="dir"/> turned <paramref name="radians"/> toward the perpendicular
    /// <paramref name="toward"/>.</summary>
    private static Vector3 Tilt(Vector3 dir, Vector3 toward, float radians) =>
        dir * MathF.Cos(radians) + toward * MathF.Sin(radians);

    private static float Between(Vector3 a, Vector3 b) =>
        MathF.Acos(Math.Clamp(Vector3.Dot(a, b), -1f, 1f));

    /// <summary>
    /// Offset of slot <paramref name="index"/> of <paramref name="count"/> on an arc of <paramref name="radius"/>
    /// centred on <paramref name="yawDeg"/> (the direction toward the viewer). Slots run left to right as the
    /// viewer sees them.
    /// </summary>
    public static Vector3 ArcSlot(
        int index,
        int count,
        float yawDeg,
        float radius,
        float spacingDeg
    )
    {
        float a = (yawDeg - (index - (count - 1) * 0.5f) * spacingDeg) * UnityQuat.Deg2Rad;
        return new Vector3(MathF.Sin(a) * radius, 0f, MathF.Cos(a) * radius);
    }
}

/// <summary>
/// Fires once when stamina drops low or a new affliction appears, so the wrist can pulse and the controller tick
/// while the player's eyes are on the wall. A growing affliction does not fire again; low stamina re-arms only
/// after a real recovery.
/// </summary>
public sealed class StatusAlert
{
    public float LowStamina = 0.2f;
    public float Rearm = 0.4f;

    /// <summary>A status becomes present above this (statuses run 0..1 per segment)...</summary>
    public float Present = 0.02f;

    /// <summary>...and absent again only below this, so one hovering at the edge alerts once.</summary>
    public float Absent = 0.005f;
    public float Cooldown = 1f;
    public float PulseSeconds = 0.6f;

    /// <summary>Index of a status that never alerts (one that comes and goes with routine actions), or -1.</summary>
    public int Ignore = -1;

    private bool[] present = Array.Empty<bool>();
    private bool primed,
        low,
        pending,
        pendingFelt;
    private float sinceAlert = float.MaxValue,
        pulseTime = float.MaxValue;

    /// <summary>0..1 bump that follows each alert for <see cref="PulseSeconds"/>.</summary>
    public float Pulse { get; private set; }

    /// <summary>The alert that fired this frame came from a real alert (low stamina, a new status), not only a
    /// <see cref="Kick"/>: only that one is felt on the wrist.</summary>
    public bool Felt { get; private set; }

    /// <summary>True on the frame an alert fires. <paramref name="statuses"/> is read, never kept.</summary>
    public bool Update(float stamina, float[] statuses, float dt)
    {
        int n = statuses?.Length ?? 0;
        if (present.Length != n)
        {
            present = new bool[n];
            primed = false;
        }

        bool fire = false;
        if (primed)
        {
            if (!low && stamina < LowStamina)
                fire = true;
            for (int i = 0; i < n; i++)
            {
                if (i != Ignore && !present[i] && statuses[i] > Present)
                    fire = true;
            }
        }
        if (stamina < LowStamina)
            low = true;
        else if (stamina > Rearm)
            low = false;
        for (int i = 0; i < n; i++)
        {
            if (statuses[i] > Present)
                present[i] = true;
            else if (statuses[i] < Absent)
                present[i] = false;
        }
        primed = true;

        sinceAlert += dt;
        pulseTime += dt;
        // An alert inside the cooldown waits for it to end instead of being lost.
        pending |= fire;
        pendingFelt |= fire;
        fire = pending && sinceAlert >= Cooldown;
        Felt = fire && pendingFelt;
        if (fire)
        {
            pending = false;
            pendingFelt = false;
            sinceAlert = 0f;
            pulseTime = 0f;
        }

        float t = PulseSeconds > 0f ? pulseTime / PulseSeconds : 1f;
        Pulse = t < 1f ? MathF.Sin(t * MathF.PI) : 0f;
        return fire;
    }

    /// <summary>Alert at the next <see cref="Update"/> (cooldown still applies): a refusal about stamina raises
    /// the wrist the same way a low-stamina alert does, but unfelt (<see cref="Felt"/> stays false): the refusal
    /// already buzzed that hand once.</summary>
    public void Kick() => pending = true;

    public void Reset()
    {
        primed = false;
        low = false;
        pending = false;
        pendingFelt = false;
        Felt = false;
        sinceAlert = pulseTime = float.MaxValue;
        Pulse = 0f;
    }
}

/// <summary>
/// Where a label for a control sits on a controller, in grip-pose space (<see cref="GripFrame"/>; the tables are
/// written in the controller's own frame, x right, y up out of its top, z forward out of its front, and turned
/// by <see cref="GripFrame.FromHandVector"/>), and which control each game prompt maps to in the PeakXR layout
/// (docs/controls.md).
/// Positions are approximate for common controllers and keep the label off the outer side, clear of the item.
/// The spot table is the fallback: a loaded controller model's own spots win (<see cref="ControllerGhostModel"/>).
/// </summary>
public static class ControllerLabels
{
    /// <summary>Label anchor beside <paramref name="control"/>, mirrored for the left controller.</summary>
    public static Vector3 Offset(VRControl control, bool left)
    {
        Vector3 v;
        switch (control)
        {
            case VRControl.Trigger:
                v = new Vector3(0.05f, -0.025f, 0.05f);
                break;
            case VRControl.Grip:
                v = new Vector3(0.055f, -0.045f, -0.01f);
                break;
            case VRControl.Primary:
                v = new Vector3(0.055f, 0.02f, 0f);
                break;
            case VRControl.Secondary:
                v = new Vector3(0.055f, 0.035f, 0.025f);
                break;
            case VRControl.StickUp:
                v = new Vector3(0f, 0.04f, 0.065f);
                break;
            case VRControl.StickDown:
                v = new Vector3(0f, 0.04f, 0.005f);
                break;
            case VRControl.Menu:
                v = new Vector3(0.04f, 0.02f, -0.03f);
                break;
            default:
                // Stick and stick click: beside the stick.
                v = new Vector3(0.06f, 0.04f, 0.035f);
                break;
        }
        if (left)
            v.X = -v.X;
        return GripFrame.FromHandVector(v);
    }

    /// <summary>
    /// Where <paramref name="control"/> itself is on the controller (a Valve Index, roughly right for others), in
    /// grip-pose space, mirrored for the left controller: the end of a label's leader line.
    /// </summary>
    public static Vector3 Spot(VRControl control, bool left)
    {
        Vector3 v;
        switch (control)
        {
            case VRControl.Trigger:
                v = new Vector3(0f, -0.015f, 0.05f);
                break;
            case VRControl.Grip:
                v = new Vector3(0f, -0.05f, 0.02f);
                break;
            case VRControl.Primary:
                v = new Vector3(0.01f, 0.035f, 0.005f);
                break;
            case VRControl.Secondary:
                v = new Vector3(0.01f, 0.04f, 0.02f);
                break;
            case VRControl.StickUp:
                v = new Vector3(-0.005f, 0.045f, 0.04f);
                break;
            case VRControl.StickDown:
                v = new Vector3(-0.005f, 0.045f, 0.025f);
                break;
            case VRControl.Menu:
                v = new Vector3(0f, 0.03f, -0.01f);
                break;
            default:
                v = new Vector3(-0.005f, 0.045f, 0.032f);
                break;
        }
        if (left)
            v.X = -v.X;
        return GripFrame.FromHandVector(v);
    }

    /// <summary>Where <paramref name="control"/> is on the player's controller model, or the table spot when no
    /// model is loaded or it has no node for the control.</summary>
    public static Vector3 Spot(VRControl control, bool left, ControllerGhostModel model) =>
        model != null && model.TrySpot(control, out var grip) ? grip : Spot(control, left);

    /// <summary>Short button name shown beside a label, as printed on the controller in hand (Index names when
    /// unknown). A Steam Frame's left face buttons are a D-pad and its right Secondary is any of B, X or Y; left
    /// Touch, Reverb, Cosmos and Focus controllers print X and Y (#448).</summary>
    public static string Glyph(VRControl control, bool left = false, string deviceName = null)
    {
        if (control is VRControl.Primary or VRControl.Secondary)
        {
            bool primary = control == VRControl.Primary;
            if (ControllerProfiles.IsSteamFrame(deviceName))
                return left ? (primary ? "D-PAD DN" : "D-PAD UP")
                    : primary ? "A"
                    : "B/X/Y";
            if (left && ControllerProfiles.LeftXY(deviceName))
                return primary ? "X" : "Y";
        }
        return control switch
        {
            VRControl.Trigger => "TRIGGER",
            VRControl.Grip => "GRIP",
            VRControl.Primary => "A",
            VRControl.Secondary => "B",
            VRControl.StickUp => "STICK UP",
            VRControl.StickDown => "STICK DN",
            VRControl.Menu => "MENU",
            _ => "STICK",
        };
    }

    /// <summary>A <see cref="Glyph"/> as a hint's key cap has it: a word is written like one, and
    /// <paramref name="left"/> puts its hand first ("Left trigger", "Left Y"). Null stays null. Allocates.</summary>
    public static string KeyCap(string glyph, bool? left = null)
    {
        string name = glyph switch
        {
            "TRIGGER" => "Trigger",
            "GRIP" => "Grip",
            "STICK" => "Stick",
            "STICK UP" => "Stick up",
            "STICK DN" => "Stick down",
            "MENU" => "Menu",
            "D-PAD UP" => "D-pad up",
            "D-PAD DN" => "D-pad down",
            _ => glyph,
        };
        if (name == null || left == null)
            return name;
        // The letters on a button and the D of a D-pad keep their capital, a word does not.
        if (name.Length > 1 && char.IsLower(name[1]))
            name = char.ToLowerInvariant(name[0]) + name[1..];
        return (left.Value ? "Left " : "Right ") + name;
    }

    /// <summary><see cref="Glyph"/> for a text that tells the player which button to press, or null for a face
    /// button the connected controller has no printed name for: a Vive wand or WMR clicks its pad for them
    /// (<see cref="ControllerLayout.EmulateFaceButtons"/>). No usages (no device yet) gives the plain
    /// <see cref="Glyph"/>, so a caption built before the device wakes never names a pad (#448). Allocates.
    /// </summary>
    public static string PrintedGlyph(
        VRControl control,
        bool left,
        string deviceName,
        System.Collections.Generic.IReadOnlyList<string> usages
    ) =>
        control is VRControl.Primary or VRControl.Secondary
        && usages.Count > 0
        && ControllerLayout.From(usages).EmulateFaceButtons
            ? null
            : Glyph(control, left, deviceName);

    /// <summary>The first binding of <paramref name="action"/> in <see cref="BindingTable.Default"/>.</summary>
    public static bool ForAction(
        VRAction action,
        bool dominantLeft,
        bool itemInLeft,
        out bool left,
        out VRControl control
    ) => ForAction(BindingTable.Default, action, dominantLeft, itemInLeft, out left, out control);

    /// <summary>The first binding of <paramref name="action"/> in <paramref name="table"/>.</summary>
    public static bool ForAction(
        Binding[] table,
        VRAction action,
        bool dominantLeft,
        bool itemInLeft,
        out bool left,
        out VRControl control
    )
    {
        foreach (var b in table)
        {
            if (b.Action != action)
                continue;
            left = BindingTable.ResolveLeft(b.Hand, dominantLeft, itemInLeft);
            control = b.Control;
            return true;
        }
        left = false;
        control = default;
        return false;
    }
}
