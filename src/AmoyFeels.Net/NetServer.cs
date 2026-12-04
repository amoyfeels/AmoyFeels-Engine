using Brutal.RakNetApi;

namespace AmoyFeels.Net;

/// <summary>
/// A RakNet-based game server: listens on a UDP port, accepts up to 16 peers, and exchanges
/// framed user messages. RakNet types stay internal; only <see cref="NetMessage"/> crosses
/// the boundary. Poll <see cref="TryReceive"/> once per tick — it is non-blocking and drains
/// RakNet's queue, handling connection notifications internally.
/// </summary>
public sealed class NetServer : IDisposable
{
    const int MaxPeers = 16;

    readonly RakPeerInstance _peer;
    readonly Dictionary<string, int> _peerIndex = new();
    readonly List<AddressOrGUID> _peers = [];
    bool _disposed;

    /// <summary>Starts listening on <paramref name="port"/>. Throws if the port is already taken.</summary>
    public NetServer(ushort port)
    {
        _peer = RakNetLibrary.CreateInstance();
        var socket = new SocketDescriptor(port);
        var startup = _peer.Startup((uint)MaxPeers, new Span<SocketDescriptor>(ref socket));
        if (startup != StartupResult.RaknetStarted)
        {
            _peer.Dispose();
            throw new InvalidOperationException($"NetServer failed to start on port {port}: {startup}");
        }

        _peer.SetMaximumIncomingConnections(MaxPeers);
    }

    /// <summary>
    /// Number of currently connected peers (RakNet's own connection count). It is updated
    /// by RakNet's networking thread and can lag a tick behind a just-accepted connection.
    /// </summary>
    public int PeerCount => _peer.NumberOfConnections();

    /// <summary>
    /// Non-blocking poll. Returns true with the first pending user message, or false when
    /// none is queued. Internal RakNet traffic (connections, pings) is consumed here and
    /// never surfaces. A peer's index is assigned when it is first seen and stays stable.
    /// </summary>
    public bool TryReceive(out NetMessage message)
    {
        unsafe
        {
            for (var packet = _peer.Receive(); packet != null; packet = _peer.Receive())
            {
                var isUser = packet->Data[0] == Wire.UserMarker;
                byte[]? payload = null;
                if (isUser)
                {
                    payload = new byte[packet->Length - 1];
                    new ReadOnlySpan<byte>(packet->Data + 1, payload.Length).CopyTo(payload);
                }

                var peerIndex = Register(packet);
                _peer.DeallocatePacket(packet);

                if (payload != null)
                {
                    message = new NetMessage { Data = payload, PeerIndex = peerIndex };
                    return true;
                }
            }
        }

        message = default;
        return false;
    }

    /// <summary>
    /// Sends a payload to one peer. <paramref name="reliable"/> selects RakNet's
    /// ReliableOrdered delivery; false sends Unreliable (duplicates dropped, order not
    /// guaranteed). The peer index comes from <see cref="NetMessage.PeerIndex"/>.
    /// </summary>
    public void Send(int peerIndex, ReadOnlySpan<byte> data, bool reliable = true)
    {
        if (peerIndex < 0 || peerIndex >= _peers.Count)
            throw new ArgumentOutOfRangeException(nameof(peerIndex), peerIndex, "Unknown peer index; the peer must have been seen first.");

        _peer.Send(
            Wire.Frame(data),
            PacketPriority.HighPriority,
            Reliability(reliable),
            0,
            _peers[peerIndex],
            false);
    }

    /// <summary>Sends a payload to every connected peer.</summary>
    public void Broadcast(ReadOnlySpan<byte> data, bool reliable = true)
    {
        _peer.Send(
            Wire.Frame(data),
            PacketPriority.HighPriority,
            Reliability(reliable),
            0,
            AddressOrGUID.UnassignedGuid,
            true);
    }

    /// <summary>Shuts the server down and releases the RakNet instance.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        _peer.Shutdown(300);
        _peer.Dispose();
    }

    private static PacketReliability Reliability(bool reliable) =>
        reliable ? PacketReliability.ReliableOrdered : PacketReliability.Unreliable;

    /// <summary>
    /// Maps a packet's sender to a stable peer index. Prefers the RakNet GUID (valid once
    /// the connection is established); falls back to the socket address before that.
    /// </summary>
    private unsafe int Register(Packet* packet)
    {
        var hasGuid = packet->Guid != RakNetGUID.UNASSIGNED_RAKNET_GUID;
        var key = hasGuid ? "g:" + packet->Guid : "a:" + packet->SystemAddress.ToString(true);
        if (_peerIndex.TryGetValue(key, out var index))
            return index;

        index = _peers.Count;
        _peers.Add(hasGuid ? AddressOrGUID.From(packet->Guid) : AddressOrGUID.From(packet->SystemAddress));
        _peerIndex[key] = index;
        return index;
    }
}
