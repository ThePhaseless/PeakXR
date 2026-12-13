using System.Collections.Generic;
using PeakXR.Core;
using UnityEngine;

namespace PeakXR.Avatar;

/// <summary>
/// The body an arm must keep out of, read from the character's own ragdoll capsules on Hip, Mid, Torso and Head
/// (#199). Every rig collider is a <c>RigCreatorCollider</c> with a <see cref="CapsuleCollider"/> on the same object
/// (RigCreatorCollider.cs:69-73), sitting directly under its own bodypart (RigCreatorCollider.cs:49 registers with
/// <c>transform.parent</c>'s <see cref="Bodypart"/>). Bodyparts nest (RigCreator.cs:157: the arms hang under Torso,
/// the legs under Hip), so only a part's direct children are read: a recursive search would take the arm's own
/// capsules as torso and put every arm inside it. <c>Bodypart.colliders</c> (Bodypart.cs:41) holds the same list but
/// is internal. <see cref="Every"/> gives every part's rig capsules, at their rigidbodies' pose, to the pivot's piece
/// sweep (#196). The colliders are found once; <see cref="Collect"/> and <see cref="Every"/> allocate nothing.
/// </summary>
internal sealed class BodyShapes
{
    internal static readonly BodypartType[] TorsoParts =
    {
        BodypartType.Hip,
        BodypartType.Mid,
        BodypartType.Torso,
    };

    private static readonly BodypartType[] ArmParts =
    {
        BodypartType.Arm_L,
        BodypartType.Elbow_L,
        BodypartType.Arm_R,
        BodypartType.Elbow_R,
    };

    private readonly Character owner;
    private CapsuleCollider[] torso;
    private CapsuleCollider head;
    private int hipCount;
    private int midCount;
    private int torsoCount;
    private int headCount;
    private CapsuleCollider[] every;
    private BodypartType[] everyParts;

    internal BodyShapes(Character owner) => this.owner = owner;

    /// <summary>The largest world radius of the arms' own rig capsules (<c>Arm_*</c>, <c>Elbow_*</c>), 0 when none
    /// was found or before the first <see cref="Collect"/>, and that capsule's <see cref="Collider.contactOffset"/>.
    /// The arm stays out of the torso by this much, not the bone's centre line by <see cref="ArmSwivel.ClearMargin"/>
    /// (#199).</summary>
    internal float ArmRadius { get; private set; }

    /// <inheritdoc cref="ArmRadius"/>
    internal float ArmOffset { get; private set; }

    /// <summary>The largest <see cref="Collider.contactOffset"/> of the torso capsules: physics kept the arm
    /// off the body by both offsets past the radii while they collided.</summary>
    internal float BodyOffset { get; private set; }

    /// <summary>How far an arm bone's centre line keeps from the body's shapes, metres.</summary>
    internal float ArmMargin => BodyClearance.ArmMargin(ArmRadius, ArmOffset, BodyOffset);

    /// <summary>Rig capsules found directly under <paramref name="part"/> (0 for any other part, or before the first
    /// <see cref="Collect"/>): one or two each, many more means the rule took a nested limb.</summary>
    internal int Count(BodypartType part) =>
        part switch
        {
            BodypartType.Hip => hipCount,
            BodypartType.Mid => midCount,
            BodypartType.Torso => torsoCount,
            BodypartType.Head => headCount,
            _ => 0,
        };

    /// <summary>
    /// Writes the body's shapes into <paramref name="into"/> (world space, the bodyparts' current pose) and returns
    /// how many: the torso capsules first, then the head's largest with <see cref="BodyShape.ClearsLine"/> set. With
    /// <paramref name="eye"/> the head's radius reaches at least the eye, since the scout's face sits well ahead of
    /// its head capsule's axis.
    /// </summary>
    internal int Collect(BodyShape[] into, Vector3? eye)
    {
        if (torso == null && !Build())
            return 0;
        int n = 0;
        for (int i = 0; i < torso.Length && n < into.Length; i++)
        {
            if (Usable(torso[i]))
                into[n++] = Shape(torso[i], null, false);
        }
        if (Usable(head) && n < into.Length)
            into[n++] = Shape(head, eye, true);
        return n;
    }

    /// <summary>Writes every usable rig capsule of every bodypart (<c>CharacterRagdoll.partList</c>,
    /// CharacterRagdoll.cs:12) into <paramref name="into"/> at its real radius (no eye reach), its part into
    /// <paramref name="parts"/> at the same index, and returns how many: 0 before the ragdoll is ready. The pivot's
    /// piece sweep casts each one, since a limb reaches a wall before the head (#196). Each capsule is placed at its
    /// rigidbody's pose (<see cref="Collider.attachedRigidbody"/>, the bodypart's own Rigidbody, RigCreator.cs:96-100),
    /// where PhysX casts against, not at its transform: inside the pivot (the <c>Character.SetRotation</c> postfix,
    /// CharacterRagdoll.cs:166, :201-205) the game has turned the rig root, every bodypart's parent, to the look about
    /// the root's own place (Character.cs:1583-1586), and turns it back and resets the parts' transforms only after the
    /// animation (CharacterRagdoll.cs:177-181, Bodypart.cs:138-141), so the transforms stood 8-12 m off the body. A
    /// capsule with no rigidbody is skipped. Any other reader of rig transforms inside the pivot needs the same
    /// rebase.</summary>
    internal int Every(BodyShape[] into, BodypartType[] parts)
    {
        if (every == null && !BuildEvery())
            return 0;
        int n = 0;
        for (int i = 0; i < every.Length && n < into.Length && n < parts.Length; i++)
        {
            if (!Usable(every[i]))
                continue;
            var rig = every[i].attachedRigidbody;
            if (rig == null)
                continue;
            var t = rig.transform;
            into[n] = Shape(every[i], null, false)
                .Carried(t.position.N(), t.rotation.N(), rig.position.N(), rig.rotation.N());
            parts[n++] = everyParts[i];
        }
        return n;
    }

    private bool BuildEvery()
    {
        var ragdoll = owner != null ? owner.refs?.ragdoll : null;
        var list = ragdoll != null ? ragdoll.partList : null;
        if (list == null || list.Count == 0)
            return false;
        var cols = new List<CapsuleCollider>();
        var types = new List<BodypartType>();
        foreach (var part in list)
        {
            if (part == null)
                continue;
            Own(part, cols);
            while (types.Count < cols.Count)
                types.Add(part.partType);
        }
        if (cols.Count == 0)
            return false;
        every = cols.ToArray();
        everyParts = types.ToArray();
        return true;
    }

    private static bool Usable(CapsuleCollider col) => col != null && col.enabled && !col.isTrigger;

    internal static BodyShape Shape(CapsuleCollider col, Vector3? eye, bool clearsLine)
    {
        var t = col.transform;
        var s = t.lossyScale;
        s = new Vector3(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z));
        int dir = col.direction;
        float along = s[dir];
        float radial = Mathf.Max(s[(dir + 1) % 3], s[(dir + 2) % 3]);
        float r = col.radius * radial;
        float half = Mathf.Max(0f, col.height * along / 2f - r);
        var c = t.TransformPoint(col.center);
        var axis = Vector3.zero;
        axis[dir] = 1f;
        var ax = t.TransformDirection(axis).normalized;
        var a = c - ax * half;
        var b = c + ax * half;
        if (eye is Vector3 e)
        {
            var ab = b - a;
            float len2 = ab.sqrMagnitude;
            var q = len2 < 1e-12f ? a : a + ab * Mathf.Clamp01(Vector3.Dot(e - a, ab) / len2);
            r = Mathf.Max(r, Vector3.Distance(e, q));
        }
        return new BodyShape(a.N(), b.N(), r, clearsLine);
    }

    private bool Build()
    {
        if (owner == null || owner.refs?.ragdoll == null || owner.refs.ragdoll.partDict.Count == 0)
            return false;
        var parts = owner.refs.ragdoll.partDict;
        var kept = new List<CapsuleCollider>();
        foreach (var type in TorsoParts)
        {
            int before = kept.Count;
            if (parts.TryGetValue(type, out var part) && part != null)
                Own(part, kept);
            int found = kept.Count - before;
            if (type == BodypartType.Hip)
                hipCount = found;
            else if (type == BodypartType.Mid)
                midCount = found;
            else
                torsoCount = found;
        }
        torso = kept.ToArray();
        foreach (var col in torso)
            BodyOffset = Mathf.Max(BodyOffset, col.contactOffset);
        kept.Clear();
        foreach (var type in ArmParts)
        {
            if (parts.TryGetValue(type, out var part) && part != null)
                Own(part, kept);
        }
        foreach (var col in kept)
        {
            var s = col.transform.lossyScale;
            int dir = col.direction;
            float r =
                col.radius * Mathf.Max(Mathf.Abs(s[(dir + 1) % 3]), Mathf.Abs(s[(dir + 2) % 3]));
            if (r > ArmRadius)
            {
                ArmRadius = r;
                ArmOffset = col.contactOffset;
            }
        }
        if (parts.TryGetValue(BodypartType.Head, out var headPart) && headPart != null)
        {
            kept.Clear();
            Own(headPart, kept);
            headCount = kept.Count;
            float best = -1f;
            foreach (var col in kept)
            {
                var s = col.transform.lossyScale;
                float size =
                    col.radius
                    * Mathf.Max(Mathf.Abs(s.x), Mathf.Max(Mathf.Abs(s.y), Mathf.Abs(s.z)));
                if (size > best)
                {
                    best = size;
                    head = col;
                }
            }
        }
        return true;
    }

    /// <summary>The enabled, solid rig capsules that are direct children of <paramref name="part"/>; a child that is
    /// itself a bodypart (a nested limb) is skipped.</summary>
    internal static void Own(Bodypart part, List<CapsuleCollider> into)
    {
        var t = part.transform;
        for (int i = 0; i < t.childCount; i++)
        {
            var child = t.GetChild(i);
            if (
                child.TryGetComponent<RigCreatorCollider>(out _)
                && !child.TryGetComponent<Bodypart>(out _)
                && child.TryGetComponent<CapsuleCollider>(out var col)
                && col.enabled
                && !col.isTrigger
            )
                into.Add(col);
        }
    }
}
