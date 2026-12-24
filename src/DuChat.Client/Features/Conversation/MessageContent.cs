using Microsoft.UI.Xaml.Documents;
using System.Text.RegularExpressions;

namespace DuChat.Client;

public sealed partial class MainPage
{
    private static string Summary(JsonObject m) => m.Flag("deleted") ? T("MessageDeleted")
        : m.Str("text") != "" ? m.Str("text") : m["attachment"].Str("mime") == "audio/wav" ? T("VoiceNote") : m["attachment"].Str("name");
    private static string MessagePath(JsonObject m) => $"rooms/{m.Str("roomId")}/messages/{m.Seq()}";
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
        string length = size >= 1L << 30 ? $"{size / 1073741824d:0.##} GiB"
            : size >= 1 << 20 ? $"{size / 1048576d:0.##} MiB" : $"{Math.Ceiling(size / 1024d)} KiB";
        var lines = Stack(2, Label(name, 14, Link, true), Label(length, 12, Soft));
        var card = Row(1, icon, lines);
        card.ColumnSpacing = 10;
        return card;
    }
}
