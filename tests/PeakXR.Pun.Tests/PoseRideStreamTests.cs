using System.Collections.Generic;
using System.Reflection;
using PeakXR.Net;
using Photon.Pun;

namespace PeakXR.Pun.Tests;

/// <summary>
/// The pose ride rule (<see cref="RideStream"/>) run against the installed PUN <see cref="PhotonStream"/>:
/// the streams are built the way PUN builds them for a Character view, and the game's reader is mirrored
/// item for item, so a PUN or game update that changes either shows up here.
/// </summary>
public class PoseRideStreamTests
{
    static readonly MethodInfo SetWriteStream = typeof(PhotonStream).GetMethod(
        "SetWriteStream",
        BindingFlags.NonPublic | BindingFlags.Instance,
        null,
        [typeof(List<object>), typeof(int)],
        null
    );

    static readonly FieldInfo CurrentItemField = typeof(PhotonStream).GetField(
        "currentItem",
        BindingFlags.NonPublic | BindingFlags.Instance
    );

    static readonly byte[] Syncer = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18];
    static readonly byte[] Pose = [42, 43, 44, 45, 46, 47, 48, 49, 50, 51, 52];

    /// <summary>A write stream as PhotonNetwork.OnSerializeWrite builds it (PhotonNetwork.cs:3050-3054): 3 header slots.</summary>
    static PhotonStream WriteStream()
    {
        var s = new PhotonStream(true, null);
        SetWriteStream.Invoke(s, [new List<object>(), 0]);
        s.SendNext(null);
        s.SendNext(null);
        s.SendNext(null);
        return s;
    }

    /// <summary>CharacterSyncer's write when it has data (PhotonBinaryStreamSerializer.cs:27-41): a bool and a byte[].</summary>
    static PhotonStream VanillaCharacterUpdate()
    {
        var s = WriteStream();
        s.SendNext(true);
        s.SendNext(Syncer);
        return s;
    }

    /// <summary>The receiving side, as PhotonNetwork.OnSerializeRead sets it up (PhotonNetwork.cs:3136).</summary>
    static PhotonStream ReadStream(object[] items) => ReadStream(items, 3);

    static PhotonStream ReadStream(object[] items, int pos)
    {
        var s = new PhotonStream(false, null);
        s.SetReadStream(items, pos);
        return s;
    }

    /// <summary>The game's reader, mirrored from PhotonBinaryStreamSerializer.cs:44-48.</summary>
    static byte[] ReadSyncer(PhotonStream s) =>
        (bool)s.ReceiveNext() ? (byte[])s.ReceiveNext() : null;

    static int CurrentItem(PhotonStream s) => (int)CurrentItemField.GetValue(s);

    static object[] WithRide(object ride)
    {
        var s = VanillaCharacterUpdate();
        s.SendNext(ride);
        return s.ToArray();
    }

    [Fact]
    public void VanillaReader_ReadsTheSameSyncerBytes_AndLeavesThePoseUnread()
    {
        var w = VanillaCharacterUpdate();
        Assert.True(RideStream.CanAppend(w));
        w.SendNext(Pose);

        var r = ReadStream(w.ToArray());
        Assert.Equal(Syncer, ReadSyncer(r));
        Assert.Equal(5, CurrentItem(r));
        Assert.Equal(6, r.Count);
        Assert.Same(Pose, RideStream.Trailing(r, CurrentItem(r)));
    }

    [Fact]
    public void NoRide_NoTrailing()
    {
        var r = ReadStream(VanillaCharacterUpdate().ToArray());
        Assert.Equal(Syncer, ReadSyncer(r));
        Assert.Null(RideStream.Trailing(r, CurrentItem(r)));
    }

    [Fact]
    public void ReaderStoppedEarly_IsNotMisread()
    {
        var items = WithRide(Pose);

        // The reader read only the bool: the syncer bytes and the pose are both unread.
        var r = ReadStream(items);
        r.ReceiveNext();
        Assert.Equal(4, CurrentItem(r));
        Assert.Null(RideStream.Trailing(r, CurrentItem(r)));

        // Nothing read past the header.
        Assert.Null(RideStream.Trailing(ReadStream(items), 3));
    }

    [Fact]
    public void TrailingNotBytes_IsIgnored()
    {
        foreach (var other in new object[] { 7, "pose", true, null })
        {
            var r = ReadStream(WithRide(other));
            ReadSyncer(r);
            Assert.Null(RideStream.Trailing(r, CurrentItem(r)));
        }
    }

    [Fact]
    public void CanAppend_OnlyOnVanillasExactShape()
    {
        // CharacterSyncer with nothing to send writes only false (PhotonBinaryStreamSerializer.cs:43).
        var idle = WriteStream();
        idle.SendNext(false);
        Assert.False(RideStream.CanAppend(idle));

        var vanilla = VanillaCharacterUpdate();
        Assert.True(RideStream.CanAppend(vanilla));

        vanilla.SendNext(Pose);
        Assert.False(RideStream.CanAppend(vanilla));

        Assert.False(RideStream.CanAppend(ReadStream(WithRide(Pose))));
    }

    [Fact]
    public void PeekDoesNotAdvance()
    {
        var r = ReadStream(WithRide(Pose));
        ReadSyncer(r);
        Assert.Same(Pose, RideStream.Trailing(r, CurrentItem(r)));
        Assert.Same(Pose, RideStream.Trailing(r, CurrentItem(r)));
        Assert.Equal(5, CurrentItem(r));
        Assert.Same(Pose, r.ReceiveNext());
    }

    [Fact]
    public void PatchTargetsExist()
    {
        var args = new[] { typeof(PhotonStream), typeof(PhotonMessageInfo) };
        const BindingFlags PublicInstance = BindingFlags.Public | BindingFlags.Instance;
        Assert.NotNull(
            typeof(PhotonView).GetMethod("SerializeView", PublicInstance, null, args, null)
        );
        Assert.NotNull(
            typeof(PhotonView).GetMethod("DeserializeView", PublicInstance, null, args, null)
        );
        // RenderPatches.EffectSpawns.
        Assert.NotNull(
            typeof(PhotonView).GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance)
        );
        Assert.Equal(typeof(int), CurrentItemField?.FieldType);
        Assert.NotNull(SetWriteStream);
    }
}
