namespace DuChat.Client;

public sealed partial class MainPage
{
    private async Task Channels()
    {
        var query = Input(T("Search"));
        query.Margin = new(14, 0, 14, 12);
        var box = Show(T("BrowseChannels"), dense: true, searchField: query);
        box.MinHeight = 310;
        var page = sheetScroll;
        var source = api;
        var directory = await source.Call("channels");
        if (source != api || page != sheetScroll) return;
        void Render()
        {
            box.Children.Clear();
            box.Children.Add(MenuItem("\uE710", T("NewChannel"), () => NewSpace("channel", back: Channels)));
            DirectoryRows(box, directory, query.Text.Trim(), false);
        }
        query.TextChanged += (_, _) => { if (page == sheetScroll) Render(); };
        Render();
    }

    private async Task ChannelResults(StackPanel target, string term, int version)
    {
        var source = api;
        bool Current() => source == api && signedIn && globalSearch && version == searchRevision && category == "channel";
        if (term != "") await Task.Delay(270);
        if (!Current()) return;
        try
        {
            var directory = await source.Call("channels");
            if (Current()) DirectoryRows(target, directory, term, true);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            if (!Current()) return;
            target.Children.Add(Head(T("SearchOffline")));
            DirectoryRows(target, new JsonArray(), term, true);
        }
    }

    private void DirectoryRows(StackPanel box, JsonNode directory, string term, bool rail)
    {
        bool MatchesTitle(JsonObject item) => Title(item).Contains(term, StringComparison.OrdinalIgnoreCase);
        var joined = Chats.Where(r => r.Str("type") == "channel").ToArray();
        var known = joined.Select(r => r.Id()).ToHashSet();
        var other = directory.Rows().Where(c => !known.Contains(c.Id()) && MatchesTitle(c)).ToArray();
        var joinedMatches = joined.Where(MatchesTitle).ToList();
        if (joinedMatches.Count > 0)
        {
            box.Children.Add(Head(T("JoinedChannels")));
            foreach (var room in joinedMatches)
            {
                box.Children.Add(DirectoryEntry(room, T("Subscribed"), () => rail ? OpenResult(room.Id()) : Open(room.Id())));
            }
        }
        if (other.Length > 0)
        {
            box.Children.Add(Head(T("BrowseChannels")));
            foreach (var item in other)
            {
                string caption = item.Str("description") is { Length: > 0 } about ? about : T("Channel");
                box.Children.Add(DirectoryEntry(item, caption, () => ChannelPreview(item, rail)));
            }
        }
        if (joinedMatches.Count == 0 && other.Length == 0) box.Children.Add(Head(T("NoResults")));
    }

    private Button DirectoryEntry(JsonObject channel, string caption, Func<Task> action)
    {
        var body = Stack(3, Label(Title(channel), 14, Ink, true), Label(caption.Replace('\n', ' '), 13, Soft));
        var line = Row(1, Avatar(channel, 40), body);
        line.ColumnSpacing = 10;
        return Tap(line, action, 12, 8, radius: 0);
    }

    private Task ChannelPreview(JsonObject channel, bool rail)
    {
        var box = Show(T("ChannelInfo"), back: rail ? Close : Channels, dense: true);
        var id = channel.Id();
        var photo = ProfilePhoto(Avatar(channel, 72), Title(channel), channel.Str("avatarVersion"), id);
        var identity = Row(1, photo, Label(Title(channel), 17, Ink, true, true));
        identity.ColumnSpacing = 16;
        identity.Margin = new(20, 16, 18, 12);
        box.Children.Add(identity);
        if (channel.Str("description") is { Length: > 0 } about)
            box.Children.Add(CopyField("\uE946", T("Bio"), about));
        var source = api;
        bool joined = channel.Flag("subscribed");
        FormField(box, Primary(joined ? T("OpenChannel") : T("Subscribe"), async () =>
        {
            if (joined) await Refresh();
            else await Subscription(id, true);
            if (source == api && signedIn && rooms.Rows().Any(r => r.Id() == id)) await OpenResult(id);
        }));
        return Task.CompletedTask;
    }
}
