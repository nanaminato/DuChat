#if !__WASM__
using DuChat.Personal;
using Windows.ApplicationModel.DataTransfer;

namespace DuChat.Client;

public sealed partial class MainPage
{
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
}
#endif
