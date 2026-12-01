using Photon.Pun;

namespace PeakXR.Net;

/// <summary>
/// Where the pose rides in the local Character's PUN update: one trailing <c>byte[]</c> after the
/// observed components' items. Vanilla readers and older PeakXR builds never read past the last component,
/// so they skip it; the rule here accepts only the exact vanilla shape, so a game or mod change means no ride
/// rather than a misread.
/// PUN, decompiled with ilspycmd, not kept in <c>decomp/</c>: PhotonNetwork.OnSerializeWrite writes 3 header
/// slots before the view (PhotonNetwork.cs:3050-3055), OnSerializeRead starts reading at item 3
/// (PhotonNetwork.cs:3136-3137), and <c>PeekNext</c> reads <c>readData[currentItem]</c> without advancing
/// (PhotonStream.cs:14,82-90). CharacterSyncer writes a bool and a byte[] (PhotonBinaryStreamSerializer.cs:27-41).
/// Any future PeakXR data goes inside the blob, never as a second trailing item.
/// </summary>
internal static class RideStream
{
    /// <summary>3 PUN header slots plus CharacterSyncer's bool and byte[].</summary>
    internal const int CharacterItems = 5;

    /// <summary>
    /// True only on vanilla's exact character update; anything else (a game update added an item or an
    /// observed component, or the syncer had nothing to send) gets no ride.
    /// </summary>
    internal static bool CanAppend(PhotonStream s) => s.IsWriting && s.Count == CharacterItems;

    /// <summary>
    /// The pose: exactly one unread byte[] after what the game read at <paramref name="position"/>; null otherwise,
    /// so a reader that stopped early or a second appender is rejected. Never advances the stream.
    /// </summary>
    internal static byte[] Trailing(PhotonStream s, int position) =>
        !s.IsWriting && s.Count == position + 1 ? s.PeekNext() as byte[] : null;
}
