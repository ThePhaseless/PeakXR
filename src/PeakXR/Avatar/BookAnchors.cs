using System.Collections.Generic;
using PeakXR.Core;
using UnityEngine;
using NMatrix4x4 = System.Numerics.Matrix4x4;
using NVector3 = System.Numerics.Vector3;

namespace PeakXR.Avatar;

/// <summary>
/// A held book's live grip anchors (plan assumptions 7 and 15): its right outer edge, the left hand's point (that edge's
/// mirror across the left-hold plane, Core <see cref="BookGrip.LeftOf"/>, #221 round 8), the tray and the centre, read
/// from the two cover bones so the right hand stays on the edge the player sees and the left holds the book as its
/// mirror while the book opens. Item frame
/// at game size; for the Guidebook also <c>bookTransform</c>'s own local frame, mapped to the item frame by the rest
/// matrix (<see cref="BookGripEntry.BookRestInItem"/>), so where vanilla or HandBook puts the open book never reaches the
/// item hold. One per <see cref="ItemHoldInfo"/>.
/// <para>At bind the covers' <c>SkinnedMeshRenderer.bones</c> (a new array per call) and <c>sharedMesh.bindposes</c>
/// are read once and the two bone transforms cached; the bind check is asset data, so a book bound while open passes.
/// Reads come from the cached transforms at most once per frame, allocation-free. While
/// <see cref="HeldItemScale.Scaled"/> holds (inside the headset render, parts shrunk about the pivot) the bones are
/// never read: the last read stands when it is of this item, else the static closed points, so every point stays at
/// game size and the shrink's pivot cannot feed back on itself. Bones that fail the check, or are destroyed, give the
/// static closed points.</para>
/// </summary>
internal sealed class BookAnchors
{
    /// <summary>How far each bone's mesh-space rest position may sit from the measured one, metres.</summary>
    private const float BindTolerance = 0.03f;

    /// <summary>The window, unscaled seconds, in which the centre must move <see cref="ArmReach.AnchorStep"/> from its
    /// reference to count as moving, and how long one such move keeps <see cref="Moving"/> on: a per-frame step drops
    /// out near the open's turnarounds and at high refresh rates, and float noise never reaches 2 mm.</summary>
    private const float MovingLatch = 0.2f;

    private static readonly HashSet<ushort> staticLogged = new();

    private Item item;
    private BookGripEntry entry;
    private Transform frame;
    private Transform boneL;
    private Transform boneR;
    private bool bonesOk;
    private NMatrix4x4 rest;
    private NVector3 uBook;
    private NVector3 vBook;

    private Item readItem;
    private int readFrame = -1;
    private Vector3 right;
    private Vector3 left;
    private Vector3 centre;
    private Vector3 tray;
    private Vector3 centreBook;
    private float movedAt = float.NegativeInfinity;
    private Vector3 movedRef;
    private Vector3 movedRefRight;
    private Vector3 movedRefLeft;
    private float movedRefAt;

    /// <summary>The bound book's anchors come from its cover bones now (not the static closed points).</summary>
    public bool Live
    {
        get
        {
            Read();
            return bonesOk && ReferenceEquals(readItem, item) && boneL != null && boneR != null;
        }
    }

    /// <summary>The live open centre or either edge moved more than <see cref="ArmReach.AnchorStep"/> from a reference at
    /// most <see cref="MovingLatch"/> old, within the last <see cref="MovingLatch"/>: the book is opening or closing.
    /// The edges count too: an edge travels about 7 times as far as the centre over an open, and the hold's pivot is
    /// an edge (ItemHoldInfo's guard keeps its share while this holds).</summary>
    public bool Moving
    {
        get
        {
            Read();
            return Time.unscaledTime - movedAt < MovingLatch;
        }
    }

    /// <summary>The frame the book's own points are read in: the item root, or the Guidebook's
    /// <c>bookTransform</c>.</summary>
    public Transform BookFrame => frame;

    /// <summary>Binds <paramref name="target"/> with its table <paramref name="book"/> (null: not a book).</summary>
    public void Bind(Item target, BookGripEntry book)
    {
        item = target;
        entry = book;
        frame = null;
        boneL = boneR = null;
        bonesOk = false;
        readItem = null;
        readFrame = -1;
        movedAt = float.NegativeInfinity;
        if (target == null || book == null)
            return;
        rest = book.BookRestInItem;
        if (!NMatrix4x4.Invert(rest, out var inv))
            inv = NMatrix4x4.Identity;
        uBook = NVector3.Normalize(NVector3.TransformNormal(book.U, inv));
        vBook = NVector3.Normalize(NVector3.TransformNormal(book.V, inv));
        frame =
            target is Guidebook g && g.bookTransform != null ? g.bookTransform : target.transform;
        foreach (var skin in target.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            var bones = skin.bones;
            var mesh = skin.sharedMesh;
            if (bones.Length != 2 || mesh == null)
                continue;
            var binds = mesh.bindposes;
            if (
                binds.Length == 2
                && book.BoneL is >= 0 and < 2
                && book.BoneR is >= 0 and < 2
                && book.BoneL != book.BoneR
                && bones[book.BoneL] != null
                && bones[book.BoneR] != null
                && Near(binds[book.BoneL], book.BindL)
                && Near(binds[book.BoneR], book.BindR)
            )
            {
                boneL = bones[book.BoneL];
                boneR = bones[book.BoneR];
                bonesOk = true;
            }
            break;
        }
        if (!bonesOk && staticLogged.Add(target.itemID))
            Plugin.Log.LogInfo($"[avatar] book anchors {target.name}: static");
    }

    /// <summary>A Unity matrix (column vectors) as Core's row-vector <see cref="NMatrix4x4"/>: its transpose.</summary>
    private static NMatrix4x4 Rows(Matrix4x4 m) =>
        new(
            m.m00,
            m.m10,
            m.m20,
            m.m30,
            m.m01,
            m.m11,
            m.m21,
            m.m31,
            m.m02,
            m.m12,
            m.m22,
            m.m32,
            m.m03,
            m.m13,
            m.m23,
            m.m33
        );

    private static bool Near(Matrix4x4 bindpose, NVector3 measured) =>
        (
            bindpose.inverse.GetColumn(3) - new Vector4(measured.X, measured.Y, measured.Z, 1f)
        ).sqrMagnitude
        <= BindTolerance * BindTolerance;

    /// <summary>The live right edge, left hand's point, tray and centre (item frame, game size), or the static closed
    /// points.</summary>
    public void Points(out Vector3 r, out Vector3 l, out Vector3 t, out Vector3 c)
    {
        Read();
        if (ReferenceEquals(readItem, item) && item != null)
        {
            r = right;
            l = left;
            t = tray;
            c = centre;
            return;
        }
        r = entry.ClosedRight.U();
        l = entry.ClosedLeft.U();
        t = entry.ClosedTray.U();
        c = entry.ClosedCentre.U();
    }

    /// <summary>The live centre in the book frame (<see cref="BookFrame"/>, unscaled local units). False while the
    /// anchors are static.</summary>
    public bool CentreInBook(out Vector3 c)
    {
        c = centreBook;
        return Live;
    }

    private void Read()
    {
        if (
            item == null
            || entry == null
            || readFrame == Time.frameCount
            || !bonesOk
            || HeldItemScale.Scaled(item)
        )
            return;
        if (boneL == null || boneR == null || frame == null)
        {
            // Destroyed under the bind: static from here on.
            bonesOk = false;
            readItem = null;
            movedAt = float.NegativeInfinity;
            return;
        }
        readFrame = Time.frameCount;
        var toFrame = frame.worldToLocalMatrix;
        BookGrip.Points(
            entry,
            Rows(toFrame * boneL.localToWorldMatrix),
            Rows(toFrame * boneR.localToWorldMatrix),
            uBook,
            out var r,
            out _,
            out var c
        );
        var t = BookGrip.TrayPoint(c, vBook, entry.TrayDrop);
        var cItem = NVector3.Transform(c, rest).U();
        var rItem = NVector3.Transform(r, rest).U();
        // The left hand's point mirrors the right edge across the item frame's left-hold plane.
        var lItem = BookGrip.LeftOf(rItem.N()).U();
        float now = Time.unscaledTime;
        if (!ReferenceEquals(readItem, item))
        {
            movedRef = cItem;
            movedRefRight = rItem;
            movedRefLeft = lItem;
            movedRefAt = now;
        }
        else
        {
            // A stale reference restarts from the last read, so the first frame of an open already counts: the
            // front-turn share is then kept from the closed book (ItemHoldInfo.Keep), not re-measured a frame in.
            if (now - movedRefAt > MovingLatch)
            {
                movedRef = centre;
                movedRefRight = right;
                movedRefLeft = left;
                movedRefAt = now;
            }
            if (
                ArmReach.AnchorMoved(movedRef.N(), cItem.N())
                || ArmReach.AnchorMoved(movedRefRight.N(), rItem.N())
                || ArmReach.AnchorMoved(movedRefLeft.N(), lItem.N())
            )
            {
                movedAt = now;
                movedRef = cItem;
                movedRefRight = rItem;
                movedRefLeft = lItem;
                movedRefAt = now;
            }
        }
        right = rItem;
        left = lItem;
        tray = NVector3.Transform(t, rest).U();
        centre = cItem;
        centreBook = c.U();
        readItem = item;
    }
}
