#if !__WASM__
using DuChat.Personal;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;

namespace DuChat.Client;

public sealed partial class MainPage
{
    private StackPanel? localPeerList, localTimeline;
    private ScrollViewer? localChat;
    private TextBlock? localStatus;
    private TextBox? localInput;
    private bool localSending;
    private string timelineKey = "";

    private void SelectDevice(string id)
    {
        _ = Close();
        localPeer = id;
        DrawPersonal();
    }
    private void DrawPersonal()
    {
        if (personal is not { } node) return;
        bool list = Wide || localPeer == "";
        Sidebar.Width = new(Wide ? Math.Clamp(ActualWidth * .305, 305, 366) : list ? ActualWidth : 0);
        Rail.Visibility = list ? Visibility.Visible : Visibility.Collapsed;
        Conversation.Visibility = Wide || !list ? Visibility.Visible : Visibility.Collapsed;
        Sheet.Width = Math.Min(ActualWidth, Sheet.HorizontalAlignment == HorizontalAlignment.Left ? 340 : 440);
        Rail.Children.Clear();
        Chat.Children.Clear();
        var top = Row(1, Icon("\uE700", T("Menu"), LocalMenu), Label(T("PersonalMode"), 19, Ink, true),
            Icon("\uE710", T("PairDevice"), PairDevices, Palette.Link));
        top.ColumnSpacing = 5;
        top.Margin = new(10, 10, 10, 6);
        var status = Row(1, Glyph("\uE968", Palette.Link, 18), Label(node.Name, 14, Ink, true),
            Label(T("ThisDevice"), 12, Soft));
        status.ColumnSpacing = 10;
        var me = Box(status, Field, 14, 12, 12);
        me.Margin = new(14, 0, 14, 4);
        localPeerList = Stack(2);
        var bottom = Option("\uE8AB", T("StandardMode"), StandardMode);
        bottom.Margin = new(10, 6, 10, 8);
        Rail.Children.Add(Column(3, top, me, Head(T("MyDevices")), Scroll(localPeerList), bottom));
        DrawDeviceList();
        timelineKey = "";
        localInput = null;
        localTimeline = null;
        localChat = null;
        var current = node.Peers().FirstOrDefault(p => p.Id == localPeer);
        if (current == null)
        {
            var empty = Stack(12, Initial("DuChat", 62, "\uE772"), Label(T("PersonalMode"), 22, Ink, true),
                Label(T("NoServer"), 14, Soft, wrap: true), Primary(T("PairDevice"), PairDevices));
            var card = Box(empty, Paper, 24, 26, 24);
            card.HorizontalAlignment = HorizontalAlignment.Center;
            card.VerticalAlignment = VerticalAlignment.Center;
            card.MaxWidth = 360;
            Chat.Children.Add(card);
            return;
        }
        string peer = current.Id;
        localStatus = Label("", 13, Soft);
        var bar = Row(2, Icon("\uE72B", T("Back"), () => { SelectDevice(""); return Task.CompletedTask; }),
            Initial(current.Name, 42), Stack(1, Label(current.Name, 17, Ink, true), localStatus),
            Icon("\uE712", T("More"), () => DeviceInfo(peer)));
        bar.ColumnSpacing = 10;
        localTimeline = Stack(8);
        localTimeline.Margin = new(Wide ? 26 : 10, 12, Wide ? 26 : 10, 10);
        localChat = Scroll(localTimeline);
        var field = localInput = Input(T("Message"), personalDrafts.GetValueOrDefault(peer, ""), 4000);
        field.AcceptsReturn = true;
        field.Background = Paint(Paper);
        field.MaxHeight = 130;
        field.TextWrapping = TextWrapping.Wrap;
        field.TextChanged += (_, _) => { if (field == localInput) personalDrafts[peer] = field.Text; };
        field.KeyDown += async (_, e) =>
        {
            if (e.Key == VirtualKey.Enter && !OperatingSystem.IsAndroid() &&
               !Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down))
            {
                e.Handled = true;
                await Run(SendLocal);
            }
        };
        var row = Row(1, Icon("\uE723", T("Attach"), () => PickLocal(peer)), field,
            Icon("\uE77F", T("Clipboard"), () => PasteLocal(field)), Icon("\uE724", T("Send"), SendLocal, "FFFFFF", Accent, 42));
        var composer = Box(row, Paper, 23, 5, 5);
        double margin = Wide ? 24 : 9;
        composer.Margin = new(margin, 4, margin, margin);
        var pane = Column(1, Box(bar, Paper, 0, 8, 10), localChat, composer);
#if !__ANDROID__
        pane.AllowDrop = true;
        pane.DragOver += (_, args) =>
        {
            if (args.DataView.Contains(StandardDataFormats.StorageItems)) args.AcceptedOperation = DataPackageOperation.Copy;
        };
        pane.Drop += async (_, args) =>
        {
            var deferral = args.GetDeferral();
            try { await Run(() => OfferItems(node, peer, args.DataView)); }
            finally { deferral.Complete(); }
        };
#endif
        Chat.Children.Add(pane);
        UpdateLocalChat();
    }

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
    private Task LocalActions(Entry m)
    {
        var box = Show(m.Time.ToLocalTime().ToString("g", Culture));
        box.Children.Add(Label(m.Text, 15, wrap: true));
        box.Children.Add(Option("\uE8C8", T("Copy"), async () =>
        {
            var data = new DataPackage();
            data.SetText(m.Text);
            Clipboard.SetContent(data);
            await Close();
        }));
        box.Children.Add(Option("\uE734", m.Saved ? T("Unsave") : T("Bookmark"), async () =>
        {
            if (personal != null) await personal.Bookmark(m.Peer, m.Id);
            await Close();
        }));
        return Task.CompletedTask;
    }
#if !__ANDROID__
    private async Task OfferItems(PersonalNode node, string peer, DataPackageView data)
    {
        if (!data.Contains(StandardDataFormats.StorageItems)) return;
        var files = (await data.GetStorageItemsAsync()).OfType<Windows.Storage.StorageFile>().ToArray();
        if (files.Length == 0 || files.Length > 8) { Toast(T("InvalidEntry")); return; }
        Toast(T("Hashing"));
        foreach (var file in files)
        {
            if (personal != node) return;
            await Task.Run(() => node.Offer(peer, file.Name, LocalFiles.Open(file.Path)));
        }
    }
#endif
    private async Task PasteLocal(TextBox field)
    {
        var data = Clipboard.GetContent();
#if !__ANDROID__
        if (data.Contains(StandardDataFormats.StorageItems) && personal is { } node)
        {
            var peer = localPeer;
            await Ask(T("SendClipboardFiles"), () => OfferItems(node, peer, data));
            return;
        }
#endif
        if (data.Contains(StandardDataFormats.Text))
        {
            var text = await data.GetTextAsync();
            if (text.Length + field.Text.Length > 4000) { Toast(T("InvalidEntry")); return; }
            field.Text += text;
            field.SelectionStart = field.Text.Length;
            field.Focus(FocusState.Programmatic);
        }
    }
    private async Task SendLocal()
    {
        if (localSending || localInput is not { } field || personal is not { } node) return;
        string text = field.Text;
        if (string.IsNullOrWhiteSpace(text)) return;
        localSending = true;
        try
        {
            await node.SendText(localPeer, text);
            if (field == localInput && field.Text == text) field.Text = "";
            field.Focus(FocusState.Programmatic);
            UpdateLocalChat();
        }
        finally { localSending = false; }
    }

    private async Task PickLocal(string peer)
    {
        if (personal is not { } node) return;
#if __ANDROID__
        var file=await Droid.MainActivity.Foreground!.LocalSource();
#else
        var file = await LocalFiles.Source();
#endif
        if (file == null) return;
        Toast(T("Hashing"));
        try { await Task.Run(() => node.Offer(peer, file.Value.Name, file.Value.Data)); }
        catch (InvalidDataException) { Toast(T("NeedLocalFile")); }
    }
    private async Task ReceiveFile(TransferView file)
    {
        if (personal is not { } node) return;
#if __ANDROID__
        var target=await Droid.MainActivity.Foreground!.LocalDestination(file.Name);
        if(target==null) return;
#else
        var target = LocalFiles.Destination(file.Name);
#endif
        await node.Accept(file.Peer, file.Id, target);
    }

    private static string SizeText(long size) => size >= 1073741824 ? $"{size / 1073741824d:0.00} GiB"
        : size >= 1048576 ? $"{size / 1048576d:0.0} MiB" : size >= 1024 ? $"{size / 1024d:0.0} KiB" : $"{size} B";

    private void UpdateLocalChat()
    {
        if (personal is not { } node || localTimeline == null || localChat == null) return;
        var p = node.Peers().FirstOrDefault(x => x.Id == localPeer);
        if (p == null) return;
        localStatus!.Text = p.Online ? T("DirectSecure") : T("QueuedOffline");
        var history = node.History(localPeer);
        var files = node.Transfers(localPeer);
        var view = localChat;
        var atBottom = view.ScrollableHeight - view.VerticalOffset < 70;
        var key = string.Join(",", history.Select(m => m.Id + m.Pending + m.Saved));
        var box = localTimeline.Children;
        if (key != timelineKey || box.Count < history.Length)
        {
            box.Clear();
            timelineKey = key;
            foreach (var m in history)
            {
                var content = Stack(3, Label(m.Text, 16, Ink, wrap: true));
                if (m.Size >= 0) content.Children.Add(Label(SizeText(m.Size) + " · " + T("Verified"), 13, Palette.Link));
                var line = Label((m.Saved ? "★ " : "") + m.Time.ToLocalTime().ToString("g", Culture) +
                    (m.Pending ? " · " + T("Pending") : m.Sent ? " ✓" : ""), 11, m.Sent ? Palette.Colors.Receipt : Soft);
                line.HorizontalAlignment = HorizontalAlignment.Right;
                content.Children.Add(line);
                var bubble = Tap(content, () => LocalActions(m), 13, 8, m.Sent ? Palette.Colors.Outgoing : Paper, 16);
                bubble.HorizontalAlignment = m.Sent ? HorizontalAlignment.Right : HorizontalAlignment.Left;
                bubble.MaxWidth = Math.Clamp((ActualWidth - Sidebar.Width.Value) * .8, 155, 540);
                box.Add(bubble);
            }
        }
        while (box.Count > history.Length) box.RemoveAt(box.Count - 1);
        foreach (var item in files)
        {
            var label = !p.Online ? T("Offline") : item.Accepted ? SizeText(item.Done) :
                item.Sent ? T("WaitForPeer") : T("ReceiveFile");
            var card = Stack(7, Label(item.Name, 16, Ink, true, true), Label(label + " · " + SizeText(item.Length), 13, Soft, wrap: true));
            if (item.Accepted) card.Children.Add(new ProgressBar { Value = 100d * item.Done / Math.Max(1, item.Length), Foreground = Paint(Accent) });
            if (!item.Sent && !item.Accepted)
                card.Children.Add(Primary(OperatingSystem.IsAndroid() ? T("Save") : T("SaveDownloads"), () => ReceiveFile(item)));
            card.Children.Add(Tap(Label(T("Cancel"), 14, Danger), () => node.Cancel(item.Peer, item.Id)));
            var panel = Box(card, Paper, 16, 14, 9);
            panel.Width = Math.Clamp(ActualWidth - Sidebar.Width.Value - 36, 170, 340);
            panel.HorizontalAlignment = item.Sent ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            box.Add(panel);
        }
        if (box.Count == 0)
        {
            var hint = Box(Label(T("NoMessagesYet"), 13, "FFFFFF"), "9955788B", 20, 12, 5);
            hint.HorizontalAlignment = HorizontalAlignment.Center;
            box.Add(hint);
        }
        if (atBottom) DispatcherQueue.TryEnqueue(() =>
        {
            if (localChat != view) return;
            view.UpdateLayout();
            view.ChangeView(null, view.ScrollableHeight, null, true);
        });
    }
}
#endif
