using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;

namespace DuChat.Personal;

internal sealed record Announcement(string Service, string Id, string Name, int Port, bool Pairing);
public sealed record Nearby(string Id, string Name, string Address, DateTime Seen);

public static class LocalNetwork
{
    public const int DefaultPort = 46752;
    internal const int BeaconPort = 46753;
    internal const string Service = "DuChat-Personal-1";

    public static bool Private(IPAddress ip)
    {
        if (ip.AddressFamily != AddressFamily.InterNetwork) return false;
        byte[] b = ip.GetAddressBytes();
        return b[0] is 10 or 127 || b[0] == 172 && b[1] is >= 16 and <= 31 ||
            b[0] == 192 && b[1] == 168 || b[0] == 169 && b[1] == 254;
    }
    public static IPEndPoint Parse(string address)
    {
        string value = address.Trim();
        if (!value.Contains(':')) value += ":" + DefaultPort;
        if (!IPEndPoint.TryParse(value, out var ep) || ep.Port < 1024 || !Private(ep.Address))
            throw new FormatException("Private IPv4 address required.");
        return ep;
    }
    public static IPAddress[] Addresses()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(a => a.Address)
                .Where(a => Private(a) && !IPAddress.IsLoopback(a)).Distinct().ToArray();
        }
        catch (Exception ex) when (ex is NetworkInformationException or SocketException or PlatformNotSupportedException) { return []; }
    }

    internal static async Task Discover(Func<Announcement> current, Action<Nearby, bool> seen, CancellationToken token)
    {
        using var udp = new UdpClient(AddressFamily.InterNetwork);
        udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        udp.Client.Bind(new IPEndPoint(IPAddress.Any, BeaconPort));
        udp.EnableBroadcast = true;
        async Task Announce()
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(6));
            do
            {
                var data = JsonSerializer.SerializeToUtf8Bytes(current(), WireJson.Default.Announcement);
                try { await udp.SendAsync(data, new IPEndPoint(IPAddress.Broadcast, BeaconPort), token); }
                catch (SocketException) { }
            } while (await timer.WaitForNextTickAsync(token));
        }
        var announcements = Announce();
        try
        {
            while (!token.IsCancellationRequested)
            {
                var packet = await udp.ReceiveAsync(token);
                if (packet.Buffer.Length > 1024 || !Private(packet.RemoteEndPoint.Address)) continue;
                Announcement? info;
                try { info = JsonSerializer.Deserialize(packet.Buffer, WireJson.Default.Announcement); }
                catch (JsonException) { continue; }
                if (info == null || info.Service != Service || info.Port is < 1024 or > 65535 ||
                    !Identity.Valid(info.Id) || info.Name is not { Length: >= 1 and <= 48 }) continue;
                seen(new Nearby(info.Id, info.Name, $"{packet.RemoteEndPoint.Address}:{info.Port}", DateTime.UtcNow), info.Pairing);
            }
        }
        finally { if (token.IsCancellationRequested) await announcements; }
    }
}
