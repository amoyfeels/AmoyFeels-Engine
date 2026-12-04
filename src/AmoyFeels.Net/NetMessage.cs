using Brutal.RakNetApi;

namespace AmoyFeels.Net;

/// <summary>A user payload received from a peer.</summary>
public struct NetMessage
{
    /// <summary>The payload bytes exactly as sent (the internal framing marker is stripped).</summary>
    public byte[] Data;

    /// <summary>
    /// The sender. On <see cref="NetServer"/> this is a stable per-peer index assigned on
    /// first contact (usable with <see cref="NetServer.Send"/>); on <see cref="NetClient"/>
    /// it is always 0 (the server is the client's only peer).
    /// </summary>
    public int PeerIndex;
}

/// <summary>
/// Internal wire framing. RakNet reserves message IDs below
/// <see cref="DefaultMessageIDTypes.UserPacketEnum"/> for its own traffic, so every user
/// payload is prefixed with that marker byte and receiving side strips it again.
/// </summary>
internal static class Wire
{
    public static readonly byte UserMarker = (byte)DefaultMessageIDTypes.UserPacketEnum;

    /// <summary>Prefixes <paramref name="payload"/> with the user marker for sending.</summary>
    public static byte[] Frame(ReadOnlySpan<byte> payload)
    {
        var framed = new byte[payload.Length + 1];
        framed[0] = UserMarker;
        payload.CopyTo(framed.AsSpan(1));
        return framed;
    }
}
