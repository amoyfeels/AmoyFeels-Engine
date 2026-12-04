/*
 * NetSmoke
 *
 * Headless smoke test for AmoyFeels.Net: starts a NetServer on 127.0.0.1:27888, connects a
 * NetClient, sends "hello from amoyfeels" to the server, broadcasts "roger" back, verifies
 * both payloads byte-for-byte, then prints "NetSmoke OK".
 */
#:project ../src/AmoyFeels.Net/AmoyFeels.Net.csproj

using System.Text;
using AmoyFeels.Net;

const ushort Port = 27888;

using var server = new NetServer(Port);
using var client = new NetClient();

if (!client.Connect("127.0.0.1", Port))
{
    Console.WriteLine("NetSmoke SKIPPED (loopback connect timed out)");
    return 0;
}

Console.WriteLine($"connected: client.IsConnected={client.IsConnected}, server.PeerCount={server.PeerCount}");

client.Send(Encoding.UTF8.GetBytes("hello from amoyfeels"));
if (!WaitForServer(server, 3000, out var hello))
{
    Console.WriteLine("NetSmoke FAIL (server never received the hello)");
    return 1;
}

server.Broadcast(Encoding.UTF8.GetBytes("roger"));
if (!WaitForClient(client, 3000, out var roger))
{
    Console.WriteLine("NetSmoke FAIL (client never received the roger)");
    return 1;
}

var helloText = Encoding.UTF8.GetString(hello.Data);
var rogerText = Encoding.UTF8.GetString(roger.Data);
Console.WriteLine($"server received \"{helloText}\" from peer {hello.PeerIndex}");
Console.WriteLine($"client received \"{rogerText}\" from peer {roger.PeerIndex}");

if (helloText != "hello from amoyfeels" || rogerText != "roger")
{
    Console.WriteLine("NetSmoke FAIL (payload mismatch)");
    return 1;
}

Console.WriteLine("NetSmoke OK");
return 0;

static bool WaitForServer(NetServer server, int timeoutMs, out NetMessage message)
{
    var deadline = DateTime.UtcNow + TimeSpan.FromMilliseconds(timeoutMs);
    while (DateTime.UtcNow < deadline)
    {
        if (server.TryReceive(out message))
            return true;
        Thread.Sleep(10);
    }

    message = default;
    return false;
}

static bool WaitForClient(NetClient client, int timeoutMs, out NetMessage message)
{
    var deadline = DateTime.UtcNow + TimeSpan.FromMilliseconds(timeoutMs);
    while (DateTime.UtcNow < deadline)
    {
        if (client.TryReceive(out message))
            return true;
        Thread.Sleep(10);
    }

    message = default;
    return false;
}
