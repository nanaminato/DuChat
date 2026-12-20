namespace DuChat.Client;

public sealed partial class MainPage
{
    private static readonly (string Key, string Glyph, string Label)[] MediaKinds =
    [
        ("media", "\uE91B", "SharedPhotos"), ("files", "\uE8A5", "SharedFiles"),
        ("links", "\uE71B", "SharedLinks"), ("voice", "\uE720", "VoiceNote"), ("video", "\uE714", "Video")
    ];

    private Task Library(JsonObject room, string kind, string title, string origin = "", int offset = 0)
    {
        var box = Panel(title, kind == "saved" ? () => SavedSources(room) : () => Details(room));
        if (kind != "saved")
        {
            var strip = new Grid();
            foreach (var (key, symbol, label) in MediaKinds)
            {
                if (key == "voice" && !dialogTools || key == "video" && !extended) continue;
                var tab = Icon(symbol, T(label), () => Library(room, key, T(label)), kind == key ? Link : Soft, size: 44);
                tab.HorizontalAlignment = HorizontalAlignment.Center;
                var line = new Grid { Height = 3, Background = Paint(kind == key ? Accent : "00000000") };
                var item = Stack(0, tab, line);
                strip.ColumnDefinitions.Add(new ColumnDefinition());
                Grid.SetColumn(item, strip.Children.Count);
                strip.Children.Add(item);
            }
            strip.Margin = new(4, 0, 4, 7);
            box.Children.Add(strip);
        }
        return Results(box, room.Id(), "", offset, n => Library(room, kind, title, origin, n), kind, origin);
    }

    private async Task SavedSources(JsonObject room)
    {
        var panel = Panel(T("ByChat"), () => Details(room));
        var source = api;
        var items = await source.Call("saved/sources");
        if (source != api) return;
        foreach (var item in items.Rows())
        {
            string id = item.Str("roomId");
            var chat = Chats.FirstOrDefault(r => r.Id() == id);
            string name = id == "" ? T("Notes") : chat == null ? T("UnavailableChat") : Title(chat);
            var icon = chat == null ? Initial(name, 38, "\uE734") : Avatar(chat, 38);
            var line = Row(1, icon, Label(name, 14, Ink, true), Label(item.Num("count").ToString(), 13, Link));
            line.ColumnSpacing = 12;
            panel.Children.Add(Tap(line, () => Library(room, "saved", name, id), 15, 9, radius: 0));
        }
        if (!items.Rows().Any()) panel.Children.Add(Head(T("NoMessagesYet")));
    }

    private async Task SaveMessage(JsonObject msg)
    {
        var id = SavedRoom?.Id() ?? (await api.Call("saved", Obj())).Id();
        await Forward(msg, id);
        Toast(T("SavedMessages"));
    }
}
