using System.Text;
using Brutal.RakNetApi;

namespace AmoyFeels.Net;

/// <summary>
/// A RakNet-based game client: connects to one <see cref="NetServer"/> and exchanges framed
/// user messages. Poll <see cref="TryReceive"/> once per tick. RakNet types stay internal.
/// </summary>
public sealed class NetClient : IDisposable
{
    readonly RakPeerInstance _peer;
    readonly Queue<byte[]> _pending = [];
    AddressOrGUID _server = AddressOrGUID.UnassignedGuid;
    bool _connected;
    bool _attemptFailed;
    bool _disposed;

    /// <summary>Creates the client socket on a free local port.</summary>
    public NetClient()
    {
        _peer = RakNetLibrary.CreateInstance();
        var socket = new SocketDescriptor(0);
        var startup = _peer.Startup(1, new Span<SocketDescriptor>(ref socket));
        if (startup != StartupResult.RaknetStarted)
        {
            _peer.Dispose();
            throw new InvalidOperationException($"NetClient failed to start: {startup}");
        }
    }

    /// <summary>True once the server accepted the connection.</summary>
    public bool IsConnected => _connected;

    /// <summary>
    /// Connects to <paramref name="host"/>:<paramref name="port"/>.
    /// RakNet connects asynchronously: this method starts the attempt and then pumps the
    /// receive queue for up to 5 seconds, waiting for the server's acceptance notification
    /// (RakNet's ID_CONNECTION_REQUEST_ACCEPTED). Returns true once accepted, false on
    /// timeout or an immediate connection-attempt failure. Messages that arrive during the
    /// wait are queued and still delivered by <see cref="TryReceive"/>.
    /// </summary>
    public bool Connect(string host, ushort port)
    {
        unsafe
        {
            var hostBytes = Encoding.ASCII.GetBytes(host);
            var attempt = _peer.Connect(hostBytes, port, default, null);
            if (attempt != ConnectionAttemptResult.ConnectionAttemptStarted)
                return false;
        }

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (DateTime.UtcNow < deadline && !_connected && !_attemptFailed)
        {
            Pump();
            if (!_connected && !_attemptFailed)
                Thread.Sleep(10);
        }

        return _connected;
    }

    /// <summary>
    /// Non-blocking poll. Returns true with the first pending user message
    /// (<see cref="NetMessage.PeerIndex"/> is always 0 — the server), false when none is
    /// queued. RakNet's own traffic (acceptance, failures) is consumed internally.
    /// </summary>
    public bool TryReceive(out NetMessage message)
    {
        if (_pending.Count == 0)
            Pump();

        if (_pending.Count > 0)
        {
            message = new NetMessage { Data = _pending.Dequeue(), PeerIndex = 0 };
            return true;
        }

        message = default;
        return false;
    }

    /// <summary>
    /// Sends a payload to the server. <paramref name="reliable"/> selects RakNet's
    /// ReliableOrdered delivery; false sends Unreliable. Throws if not connected yet.
    /// </summary>
    public void Send(ReadOnlySpan<byte> data, bool reliable = true)
    {
        if (!_connected)
            throw new InvalidOperationException("Not connected: call Connect() and wait for IsConnected first.");

        _peer.Send(
            Wire.Frame(data),
            PacketPriority.HighPriority,
            reliable ? PacketReliability.ReliableOrdered : PacketReliability.Unreliable,
            0,
            _server,
            false);
    }

    /// <summary>Disconnects and releases the RakNet instance.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        _peer.Shutdown(300);
        _peer.Dispose();
    }

    /// <summary>Drains RakNet's queue: user payloads go to the pending queue, internal traffic updates state.</summary>
    private unsafe void Pump()
    {
        for (var packet = _peer.Receive(); packet != null; packet = _peer.Receive())
        {
            if (packet->Data[0] == Wire.UserMarker)
            {
                var payload = new byte[packet->Length - 1];
                new ReadOnlySpan<byte>(packet->Data + 1, payload.Length).CopyTo(payload);
                _pending.Enqueue(payload);
            }
            else
            {
                switch ((DefaultMessageIDTypes)packet->Data[0])
                {
                    case DefaultMessageIDTypes.ConnectionRequestAccepted:
                        _connected = true;
                        _server = AddressOrGUID.From(packet->SystemAddress);
                        break;

                    case DefaultMessageIDTypes.ConnectionAttemptFailed:
                        _attemptFailed = true;
                        break;
                }
            }

            _peer.DeallocatePacket(packet);
        }
    }
}
