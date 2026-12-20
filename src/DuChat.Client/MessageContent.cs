using Microsoft.UI.Xaml.Documents;
using System.Text.RegularExpressions;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace DuChat.Client;

public sealed partial class MainPage
{
    // Keep displayed links identical to the message. Do not request previews or follow custom schemes.
    private static readonly Regex Website = new(@"https?://[^\s<>""“”‘’，。！？、]+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200));

    private static TextBlock LinkText(string text, int size, string color)
    {
        var block = Label(text, size, color, wrap: true);
        int start = 0;
        foreach (Match match in Website.Matches(text))
        {
            var value = match.Value.TrimEnd('.', ',', '!', '?', ';', ':', ')', ']', '}', '）');
            if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http")
                || uri.Host.Length == 0 || uri.UserInfo.Length > 0) continue;
            if (start == 0) block.Text = "";
            if (match.Index != start) block.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = text[start..match.Index] });
            var link = new Hyperlink { NavigateUri = uri, Foreground = Paint(Link) };
            link.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = value });
            block.Inlines.Add(link);
            start = match.Index + value.Length;
        }
        if (start > 0 && start < text.Length) block.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = text[start..] });
        return block;
    }

    private static Grid QuotePreview(string title, string text)
    {
        var bar = Box(new Grid { Width = 3 }, Link, 2);
        var preview = Row(1, bar, Stack(1, Label(title, 13, Link, true), Label(text.Replace('\n',' '), 13, Ink)));
        preview.ColumnSpacing = 8;
        return preview;
    }

    private string Author(JsonObject msg)
    {
        string name = msg.Str("sender");
        if (name == user) return AccountName;
        if (Room.Str("type") == "direct" && Room is { } chat) return Title(chat);
        return name;
    }

    private static Grid FileCard(string name, long size)
    {
        var icon = Box(Glyph("\uE896", "FFFFFF", 19), Accent, 21, 10, 10);
        icon.Width = icon.Height = 40;
        var lines = Stack(2, Label(name, 14, Link, true), Label(Math.Ceiling(size / 1024d) + " KB", 12, Soft));
        var card = Row(1, icon, lines);
        card.ColumnSpacing = 10;
        return card;
    }

#if !__ANDROID__
    private bool AcceptAttachment => signedIn && CanSend && input != null && editing == 0 && !sending &&
        attachment == null && Conversation.Visibility == Visibility.Visible &&
        Overlay.Visibility != Visibility.Visible && Viewer.Visibility != Visibility.Visible;

#if __WASM__
    private void ReceiveBrowserFile(double position, string name)
    {
        if (!AcceptAttachment || name.Length == 0) return;
        if (position < 0)
        {
            if (input?.FocusState == FocusState.Unfocused) return;
        }
        else if (position * UiWidth < Sidebar.Width.Value || position * UiWidth > Sidebar.Width.Value + ChatWidth)
            return;
        var receiver = api;
        var key = DraftKey;
        _ = Run(async () =>
        {
            var file = await BrowserFiles.Read();
            if (receiver != api || key != DraftKey || !AcceptAttachment) return;
            if (file.Length == 0) { Toast(T("FileSize")); return; }
            attachment = (name, Convert.FromBase64String(file));
            Composer();
            input?.Focus(FocusState.Programmatic);
        });
    }
#else
    private async Task PrepareFile(DataPackageView data)
    {
        var target = DraftKey;
        var origin = api;
        if (!AcceptAttachment || !data.Contains(StandardDataFormats.StorageItems)) return;
        var items = await data.GetStorageItemsAsync();
        if (items.Count != 1 || items[0] is not StorageFile file) { Toast(T("FileSize")); return; }
        var chosenFile = await ReadAttachment(file, false);
        if (api != origin || target != DraftKey || !AcceptAttachment) return;
        attachment = chosenFile;
        Composer();
        input?.Focus(FocusState.Programmatic);
    }

    private void AttachmentDrop(Grid area)
    {
        area.AllowDrop = true;
        area.DragOver += (_, args) =>
        {
            if (AcceptAttachment && args.DataView.Contains(StandardDataFormats.StorageItems))
                args.AcceptedOperation = DataPackageOperation.Copy;
        };
        area.Drop += async (_, args) =>
        {
            var deferral = args.GetDeferral();
            try { await Run(() => PrepareFile(args.DataView)); }
            finally { deferral.Complete(); }
        };
    }
#endif
#endif
}
