#if !__WASM__
using DuChat.Personal;

namespace DuChat.Client;

public sealed partial class MainPage
{
    private PersonalNode? personal;
    private string localPeer = "";
    private readonly Dictionary<string, string> personalDrafts = [];
    private readonly DispatcherTimer localTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private StackPanel? discoveryList;
    private int lastVersion;
    private bool startingPersonal;
    private FileStream? profileLock;
    private string? pairingId;
    private DateTime lastDiscovery;

    internal async Task StopPersonal()
    {
        if (personal is not { } node) return;
        personal = null;
        localTimer.Stop();
        try { await node.DisposeAsync(); }
        finally { profileLock?.Dispose(); profileLock = null; }
    }

    private async Task StartPersonal()
    {
        if (startingPersonal || personal != null) return;
        startingPersonal = true;
        try
        {
#if __ANDROID__
            if (Droid.MainActivity.Foreground == null || !await Droid.MainActivity.Foreground.LocalAccess())
            {
                Toast(T("AllowLan"));
                return;
            }
#endif
            try { profileLock = Device.LockPersonal(); }
            catch (IOException) { Toast(T("AlreadyPersonal")); return; }
            var key = await Device.Read("lan-certificate", strict: true);
            if (key == "")
            {
                key = Convert.ToBase64String(await Task.Run(Identity.Create));
                await Device.Save("lan-certificate", key);
            }
            var data = LocalHistory.Unpack(await Device.Read("lan-journal", strict: true));
            string model = OperatingSystem.IsWindows() ? Environment.MachineName : "Android";
            var node = await Task.Run(() => new PersonalNode(Convert.FromBase64String(key), model, data,
                value => Device.Save("lan-journal", LocalHistory.Pack(value))));
            try { await Device.Save("personal-mode", "1"); }
            catch { await node.DisposeAsync(); throw; }
            pulse.Stop();
            ResetNavigation();
            signedIn = false;
            ApplyScale();
            var previous = api;
            api = null!;
            if (previous != null) _ = previous.DisposeAsync();
            ClearChat();
            selected = "";
            pictures.Clear();
            refreshLogin = null;
            Access.Children.Clear();
            Access.Visibility = Visibility.Collapsed;
            Shell.Visibility = Visibility.Visible;
            await Close();
            personal = node;
            DrawWallpaper();
            var ui = DispatcherQueue;
            node.FailedTransfer += () => ui.TryEnqueue(() =>
            {
                if (personal == node) Toast(T("TransferFailed"));
            });
            localPeer = "";
            pairingId = null;
            lastVersion = -1;
            localTimer.Tick -= RefreshPersonal;
            localTimer.Tick += RefreshPersonal;
            localTimer.Start();
            DrawPersonal();
#if __ANDROID__
            ReceiveInvitation();
#endif
        }
        finally
        {
            if (personal == null) { profileLock?.Dispose(); profileLock = null; }
            startingPersonal = false;
        }
    }

    private Task StandardMode() => personal?.Transfers().Length > 0
        ? Ask(T("StopTransfers"), LeavePersonal) : LeavePersonal();

    private async Task LeavePersonal()
    {
        if (personal is not { } node) return;
        await Device.Save("personal-mode", "");
        await Close();
        localTimer.Stop();
        personal = null;
        localPeer = "";
        localPeerList = localTimeline = null;
        localChat = null;
        personalDrafts.Clear();
        Rail.Children.Clear();
        Chat.Children.Clear();
        try { await node.DisposeAsync(); }
        finally { profileLock?.Dispose(); profileLock = null; }
        Layout();
        Login();
        await ResumeStandard();
    }

    private void RefreshPersonal(object? sender, object args)
    {
        if (personal is not { } node) return;
        if (discoveryList != null && DateTime.UtcNow - lastDiscovery > TimeSpan.FromSeconds(2)) NearbyDevices();
        if (lastVersion == node.Version) return;
        lastVersion = node.Version;
        var peers = node.Peers();
        var pairing = peers.FirstOrDefault(p => p.Code != null && !p.Trusted);
        if (pairing != null && pairing.Id != pairingId)
        {
            pairingId = pairing.Id;
            _ = ShowPair(pairing);
        }
        if (pairingId != null && peers.All(p => p.Id != pairingId || p.Online))
        {
            if (peers.Any(p => p.Id == pairingId && p.Online))
            {
                SelectDevice(pairingId);
                Toast(T("Paired"));
            }
            else { _ = Close(); Toast(T("PairClosed")); }
            pairingId = null;
        }
        if (localPeer != "" && peers.All(p => p.Id != localPeer)) SelectDevice("");
        DrawDeviceList();
        UpdateLocalChat();
    }

    private Task LocalMenu()
    {
        if (personal is not { } node) return Task.CompletedTask;
        var box = Show(T("PersonalMode"), true);
        box.Children.Add(Head(T("ThisDevice")));
        var name = Input(T("Name"), node.Name, 48);
        box.Children.Add(Row(0, name, Icon("\uE73E", T("Save"), async () =>
        {
            await node.Rename(name.Text);
            await Close();
            DrawPersonal();
        }, Palette.Link)));
        box.Children.Add(Label(MyAddresses(node), 13, Soft, wrap: true));
        box.Children.Add(Option("\uE710", T("PairDevice"), PairDevices));
        box.Children.Add(Option("\uE790", T("AppearanceAndLanguage"), Appearance, LanguageName));
        box.Children.Add(Option("\uE8AB", T("StandardMode"), StandardMode));
        box.Children.Add(Head(T("Storage")));
        box.Children.Add(Label(T("PersonalStorage"), 13, Soft, wrap: true));
        return Task.CompletedTask;
    }
}
#endif
