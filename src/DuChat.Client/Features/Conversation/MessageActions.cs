using Windows.ApplicationModel.DataTransfer;

namespace DuChat.Client;

public sealed partial class MainPage
{
    private async Task React(JsonObject msg, string symbol)
    {
        var current = msg["reactions"].Rows().FirstOrDefault(r => r.Flag("mine"));
        string next = current.Str("symbol") == symbol ? "" : symbol;
        var source = api;
        await source.Call(MessagePath(msg) + "/reaction", Obj(("symbol", next)), "PUT");
        if (source != api || selected != msg.Str("roomId")) return;
        await Close();
        await Fetch();
    }

    private Task Actions(JsonObject msg, Windows.Foundation.Point? position = null)
    {
        if (msg.Flag("deleted") || Room is not { } room) return Task.CompletedTask;
        var box = ContextActions(msg.Str("sender") + "  ·  " + msg.Stamp(), position);
        if (messageLibrary && thread == null)
        {
            var bar = Across(3);
            bar.HorizontalAlignment = HorizontalAlignment.Center;
            foreach (var symbol in ReactionSymbols)
            {
                var chosen = msg["reactions"].Rows().Any(r => r.Flag("mine") && r.Str("symbol") == symbol);
                var item = Tap(EmojiMark(symbol, 22, chosen ? "FFFFFF" : Ink), () => React(msg, symbol), 7, 5,
                    chosen ? Accent : "00000000", 21);
                bar.Children.Add(item);
            }
            box.Children.Add(bar);
            box.Children.Add(Divider());
        }
        var path = MessagePath(msg);
        bool channel = thread == null && room.Str("type") == "channel";
        bool own = msg.Str("sender") == user;
        if (CanSend) box.Children.Add(MenuItem("\uE97A", T("Reply"), () => Quote(msg, false)));
        if (msg.Str("text") != "") box.Children.Add(MenuItem("\uE8C8", T("Copy"), async () =>
        {
            var data = new DataPackage();
            data.SetText(msg.Str("text"));
            Clipboard.SetContent(data);
            await Close();
        }));
        if (msg["attachment"] != null) box.Children.Add(MenuItem("\uE896", T("Download"), () => Download(msg)));
        box.Children.Add(MenuItem("\uE72A", T("Forward"), () => ForwardTo(msg)));
        if (room.Str("type") != "saved") box.Children.Add(MenuItem("\uE734", T("Bookmark"), () => SaveMessage(msg)));
        if (thread == null && (channel ? Right(room, 8) : room.Flag("canPost")))
        {
            bool pinned = room.Num("pinnedMessage") == msg.Seq();
            box.Children.Add(MenuItem("\uE718", pinned ? T("Unpin") : T("Pin"), () => Change(path + "/pin", Obj(("value", !pinned)))));
        }
        box.Children.Add(MenuItem("\uE762", T("SelectMessage"), () => SelectMessage(msg)));
        if (channel ? Right(room, 2) : own)
            box.Children.Add(MenuItem("\uE70F", T("Edit"), () => Quote(msg, true)));
        if (channel ? Right(room, 4) : own || room.Flag("canModerate"))
            box.Children.Add(MenuItem("\uE74D", T("Delete"), () => Ask(T("DeleteMessage") + (room.Str("type") == "direct" ? "\n" + T("ForBoth") : ""), () => Change(path + "/delete", Obj())), danger: true));
        return Task.CompletedTask;
    }

    private Task ForwardTo(JsonObject msg) => ChooseDestination(id => Forward(msg, id), () => SaveMessage(msg));

    private Task ChooseDestination(Func<string, Task> forward, Func<Task> save)
    {
        var box = Show(T("ForwardTo"), dense: true);
        var query = Input(T("Search"));
        query.Margin = new(14, 8, 14, 8);
        box.Children.Add(query);
        if (Room.Str("type") != "saved") box.Children.Add(MenuItem("\uE734", T("SavedMessages"), save));
        var targets = Stack(0);
        void Filter()
        {
            targets.Children.Clear();
            foreach (var r in Chats.Where(r => r.Flag("canPost") && Title(r).Contains(query.Text.Trim(), StringComparison.OrdinalIgnoreCase)))
            {
                var line = Row(1, Avatar(r, 36), Label(Title(r), 14, Ink, true));
                line.ColumnSpacing = 12;
                targets.Children.Add(Tap(line, () => forward(r.Id()), 16, 7, radius: 0));
            }
        }
        Filter();
        query.TextChanged += (_, _) => Filter();
        box.Children.Add(targets);
        return Task.CompletedTask;
    }

    private async Task Forward(JsonObject msg, string target)
    {
        await api.Call($"rooms/{target}/forward", Obj(("roomId", msg.Str("roomId")), ("sequence", msg.Seq()), ("clientId", Guid.NewGuid().ToString())));
        await Close();
        Toast(T("Forwarded"));
        await Refresh();
    }
}
