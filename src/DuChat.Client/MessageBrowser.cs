using Windows.System;

namespace DuChat.Client;

public sealed partial class MainPage
{
    private async Task InlineResults(StackPanel host, string term, int offset, bool debounce = false)
    {
        int version = ++searchRevision;
        if (inlineHits != null) host.Children.Remove(inlineHits);
        var results = inlineHits = Stack(0);
        host.Children.Add(results);
        if (debounce) await Task.Delay(270);
        if (host != list || version != searchRevision || !signedIn) return;
        results.Children.Add(Head(T("SearchMessages")));
        await Results(results, "", term, offset, n => InlineResults(host, term, n));
    }

    private Task Search(string id)
    {
        var room = rooms.Rows().FirstOrDefault(r => r.Id() == id);
        if (room == null) return Task.CompletedTask;
        var panel = selected == id ? Panel(T("SearchInChat")) : Show(T("SearchInChat"), dense: true);
        var field = Input(T("Search"), "");
        field.Margin = new(12, 12, 12, 4);
        field.CornerRadius = new(21);
        var body = Stack(0);
        panel.Children.Add(field);
        panel.Children.Add(body);
        int serial = 0;
        async Task Find(int page, bool delay)
        {
            int request = ++serial;
            string term = field.Text.Trim();
            body.Children.Clear();
            if (term == "") return;
            if (delay) await Task.Delay(250);
            if (request != serial || !field.IsLoaded) return;
            var found = Stack(0);
            body.Children.Add(found);
            await Results(found, id, term, page, n => Find(n, false));
        }
        field.TextChanged += (_, _) => _ = Run(() => Find(0, true));
        field.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Enter) { e.Handled = true; _ = Run(() => Find(0, false)); }
        };
        field.Loaded += (_, _) => field.Focus(FocusState.Programmatic);
        return Task.CompletedTask;
    }

    private async Task Results(StackPanel panel, string room, string term, int offset, Func<int, Task> page,
        string kind = "", string origin = "")
    {
        var source = api;
        JsonNode hits;
        string query = "search?q=" + Escape(term) + "&offset=" + offset;
        if (room.Length > 0) query += "&room=" + room;
        if (kind.Length > 0) query += "&kind=" + kind;
        if (origin.Length > 0) query += "&origin=" + origin;
        try { hits = await source.Call(query); }
        catch (Exception ex) when (term != "" && ex is (HttpRequestException or TaskCanceledException))
        {
            if (source != api) return;
            panel.Children.Add(Head(T("SearchOffline")));
            var rows = snapshots.Where(p => room == "" || p.Key == room).SelectMany(p => p.Value.Rows())
                .Where(m => !m.Flag("deleted") && Summary(m).Contains(term, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(m => m.Str("sentAt")).Skip(offset).Take(50);
            hits = new JsonArray(rows.Select(m => m.DeepClone()).ToArray());
        }
        if (source != api || !signedIn) return;
        if (offset > 0) panel.Children.Add(MenuItem("\uE70E", T("Previous"), () => page(offset - 50)));
        foreach (var hit in hits.Rows())
        {
            var chat = rooms.Rows().FirstOrDefault(r => r.Id() == hit.Str("roomId"));
            if (chat == null) continue;
            var name = room == "" ? Title(chat) : hit.Str("forwardedFrom") is { Length: > 0 } by ? by : hit.Str("sender");
            var line = Row(0, Label(name, 13, Ink, true), Label(hit.Stamp(), 11, Soft));
            var summary = Label(Summary(hit).Replace('\r', ' ').Replace('\n', ' '), 13, Soft);
            var body = Stack(3, line, summary);
            var row = Row(1, Avatar(chat, 38), body);
            row.ColumnSpacing = 10;
            if (hit["attachment"] is JsonObject file)
            {
                if (kind == "media")
                {
                    var thumbnail = Box(Glyph("\uE91B"), Field, 6);
                    thumbnail.Width = thumbnail.Height = 42;
                    row.Children.RemoveAt(0);
                    row.Children.Insert(0, thumbnail);
                    thumbnail.Loaded += (_, _) => _ = Picture(thumbnail, MessagePath(hit) + "/attachment");
                }
                if (kind is "files" or "media")
                {
                    summary.Text = file.Str("name");
                    var download = Icon("\uE896", T("Download"), () => Download(hit), Link);
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    Grid.SetColumn(download, 2);
                    row.Children.Add(download);
                }
            }
            panel.Children.Add(Tap(row, () => Open(chat.Id(), hit.Seq()), 12, 9, radius: 0));
        }
        if (!hits.Rows().Any()) panel.Children.Add(Head(T("NoMatches")));
        if (hits.Rows().Count() == 50) panel.Children.Add(MenuItem("\uE70D", T("NextPage"), () => page(offset + 50)));
    }

    private Task Library(JsonObject room, string kind, string title, string origin = "", int offset = 0)
    {
        var box = Panel(title, kind == "saved" ? () => SavedSources(room) : () => Details(room));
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
