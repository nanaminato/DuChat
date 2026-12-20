#if !__WASM__
using DuChat.Personal;

namespace DuChat.Client;

public sealed partial class MainPage
{
    private void DrawDeviceList()
    {
        if (personal is not { } node || localPeerList == null) return;
        var box = localPeerList.Children;
        box.Clear();
        foreach (var p in node.Peers().OrderByDescending(p => p.Online))
        {
            var chosen = localPeer == p.Id && Wide;
            var files = node.Transfers(p.Id);
            var last = node.History(p.Id).LastOrDefault();
            string caption = p.Code != null ? T("VerifyPair") : files.Length > 0 ? files[0].Name : last?.Text ?? p.Address;
            var detail = Stack(3, Label(p.Name, 16, chosen ? "FFFFFF" : Ink, true),
                Label(caption.Replace('\n', ' '), 13, chosen ? "EEFFFFFF" : Soft));
            var row = Row(1, Initial(p.Name, 46, "\uE772"), detail,
                Label(p.Online ? T("Online") : T("Offline"), 12, chosen ? "FFFFFF" : p.Online ? Palette.Link : Soft));
            row.ColumnSpacing = 10;
            box.Add(Tap(row, async () =>
            {
                if (p.Code != null) { pairingId = p.Id; await ShowPair(p); }
                else SelectDevice(p.Id);
            }, 14, 12, chosen ? Accent : "00000000", 0));
        }
        var button = Option("\uE710", T("PairDevice"), PairDevices);
        button.Margin = new(10, 5, 10, 0);
        box.Add(button);
        if (box.Count == 1)
        {
            var hint = Label(T("PairInstructions"), 14, Soft, wrap: true);
            hint.Margin = new(22, 2, 22, 0);
            box.Add(hint);
        }
    }

    private Task DeviceInfo(string peer)
    {
        if (personal is not { } node || node.Peers().FirstOrDefault(p => p.Id == peer) is not { } p)
            return Task.CompletedTask;
        var box = Show(p.Name);
        box.Children.Add(Head(p.Address));
        box.Children.Add(Label(p.Id, 12, Soft, wrap: true));
        if (!p.Online) box.Children.Add(Option("\uE72C", T("Connect"), async () =>
        {
            await node.Connect(p.Address, p.Id); await Close();
        }));
        box.Children.Add(Option("\uE734", T("SavedMessages"), () =>
        {
            var saved = Show(T("SavedMessages"));
            foreach (var item in node.History(peer).Where(i => i.Saved))
                saved.Children.Add(Option("\uE734", item.Text, () => LocalActions(item)));
            return Task.CompletedTask;
        }));
        box.Children.Add(Option("\uE74D", T("ClearLocal"), () => Ask(T("ClearConfirm"), () => node.Clear(peer))));
        box.Children.Add(Option("\uE8D0", T("Unpair"), () => Ask(T("UnpairConfirm"), async () =>
        {
            await node.Forget(peer);
            personalDrafts.Remove(peer);
            SelectDevice("");
        }), danger: true));
        return Task.CompletedTask;
    }
}
#endif
