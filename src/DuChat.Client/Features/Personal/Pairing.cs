#if !__WASM__
using DuChat.Personal;
using QRCoder;
using Microsoft.UI.Xaml.Media.Imaging;

namespace DuChat.Client;

public sealed partial class MainPage
{
    private static string MyAddresses(PersonalNode node)
    {
        var addresses = LocalNetwork.Addresses();
        return addresses.Length == 0 ? T("NoLan") : string.Join("\n", addresses.Select(a => $"{a}:{node.Port}"));
    }

    private async Task Dial(string address, string? expected = null)
    {
        if (personal is not { } node) return;
        node.AllowPairing();
        try { await node.Connect(address, expected); }
        catch (Exception) { Toast(T("ConnectionHelp")); return; }
        var peer = node.Peers().FirstOrDefault(p => p.Address == address || p.Id == expected);
        if (peer is { Online: true }) SelectDevice(peer.Id);
        else if (peer?.Code != null && !peer.Trusted) { pairingId = peer.Id; await ShowPair(peer); }
    }

    private Task ShowPair(PeerView peer)
    {
        if (personal is not { } node || peer.Code == null) return Task.CompletedTask;
        var box = Show(T("VerifyPair"));
        box.Children.Add(Label(peer.Name, 20, Ink, true));
        box.Children.Add(Label(peer.Address, 14, Soft));
        var code = Label(peer.Code, 21, Palette.Link, true);
        code.HorizontalAlignment = HorizontalAlignment.Center;
        box.Children.Add(Box(code, Field, 16, 8, 20));
        box.Children.Add(Label(T("CompareCode"), 14, Soft, wrap: true));
        if (!peer.Waiting)
            box.Children.Add(Primary(T("CodesMatch"), async () =>
            {
                await node.Confirm(peer.Id, peer.Code);
                if (!node.Peers().Any(p => p.Id == peer.Id && p.Online)) await ShowPair(peer with { Waiting = true });
                else if (pairingId == null) await Close();
            }));
        else box.Children.Add(Head(T("WaitForPeer")));
        box.Children.Add(Option("\uE711", T("Decline"), async () =>
        {
            node.Disconnect(peer.Id);
            pairingId = null;
            await Close();
        }, danger: true));
        return Task.CompletedTask;
    }

    private Task PairDevices()
    {
        if (personal is not { } node) return Task.CompletedTask;
        node.AllowPairing();
        var box = Show(T("PairDevice"));
        box.Children.Add(Label(T("PairInstructions"), 14, Soft, wrap: true));
        box.Children.Add(Head(node.Name));
        var ips = LocalNetwork.Addresses();
        if (ips.Length == 0) box.Children.Add(Label(T("NoLan"), 13, Soft));
        foreach (var ip in ips)
        {
            string address = $"{ip}:{node.Port}";
            box.Children.Add(Option("\uE8A7", address, () => DisplayQr(node, address), T("ShowQR")));
        }
        box.Children.Add(Head(T("Address")));
        var input = Input("192.168.1.10:" + LocalNetwork.DefaultPort, "", 80);
        box.Children.Add(Row(0, input, Icon("\uE72A", T("Connect"), () => Dial(input.Text.Trim()), Palette.Link)));
        box.Children.Add(Head(T("Nearby")));
        discoveryList = Stack(4);
        box.Children.Add(discoveryList);
        NearbyDevices();
        box.Children.Add(Option("\uE711", T("EndPair"), async () => { node.AllowPairing(false); await Close(); }));
        return Task.CompletedTask;
    }

    private void NearbyDevices()
    {
        if (personal is not { } node || discoveryList == null) return;
        lastDiscovery = DateTime.UtcNow;
        discoveryList.Children.Clear();
        if (!node.Pairing)
        {
            discoveryList.Children.Add(Primary(T("PairDevice"), PairDevices));
            return;
        }
        foreach (var device in node.Discoveries())
            discoveryList.Children.Add(Option("\uE772", device.Name, () => Dial(device.Address, device.Id), device.Address));
        if (discoveryList.Children.Count == 0) discoveryList.Children.Add(Label(T("DiscoveryHint"), 13, Soft, wrap: true));
    }

    private async Task DisplayQr(PersonalNode node, string address)
    {
        node.AllowPairing();
        var box = Show(T("PairDevice"));
        var link = $"duchat://pair?address={address}&id={node.Id}";
        using var data = QRCodeGenerator.GenerateQrCode(link, QRCodeGenerator.ECCLevel.M);
        using var qr = new PngByteQRCode(data);
        using var stream = new MemoryStream(qr.GetGraphic(6));
        var bitmap = new BitmapImage();
        await bitmap.SetSourceAsync(stream.AsRandomAccessStream());
        box.Children.Add(new Image { Source = bitmap, Width = 252, Height = 252 });
        box.Children.Add(Label(address, 17, Ink, true));
        box.Children.Add(Label(T("QRHint"), 14, Soft, wrap: true));
        box.Children.Add(Option("\uE72B", T("Back"), PairDevices));
    }

#if __ANDROID__
    internal void ReceiveInvitation()
    {
        string? link=Droid.MainActivity.Invitation;
        Droid.MainActivity.Invitation=null;
        if(link==null || !Uri.TryCreate(link,UriKind.Absolute,out var uri) || uri.Query.Length>130) return;
        string[] fields=uri.Query.TrimStart('?').Split('&');
        var address=fields.FirstOrDefault(s=>s.StartsWith("address="))?[8..];
        var id=fields.FirstOrDefault(s=>s.StartsWith("id="))?[3..];
        if (address==null || id?.Length!=64 || !id.All(Uri.IsHexDigit)) return;
        _=Ask(T("PairDevice")+" · "+address+"?",async () =>
        {
            _=LocalNetwork.Parse(address);
            await StartPersonal();
            await Dial(address,id);
        });
    }
#endif
}
#endif
