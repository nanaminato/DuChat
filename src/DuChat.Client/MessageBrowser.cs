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
        StackPanel? people = null;
        Task lookup = Task.CompletedTask;
        if (globalSearch && category == "" && searchRoom == "" && term != "")
        {
            people = Stack(0);
            results.Children.Add(people);
            lookup = Run(() => LookupPerson(people, term, () => host == list && version == searchRevision && signedIn, true));
        }
        await Results(results, searchRoom, term, offset, n => InlineResults(host, term, n), category, day: searchDay);
        await lookup;
        // Other children are local matches, message hits or an offline notice.
        if (host == list && version == searchRevision && people?.Children.Count == 0 &&
            host.Children.Count == 1 && results.Children.Count == 1)
            results.Children.Add(Head(T("NoResults")));
    }

    private string searchRoom = "";
    private DateTime? searchDay;
    private JsonObject? ScopedChat => rooms.Rows().FirstOrDefault(r => r.Id() == searchRoom);

    private async Task Search(string id, DateTime? day = null)
    {
        if (!rooms.Rows().Any(r => r.Id() == id)) return;
        await Close();
        globalSearch = false;
        category = "";
        searchRoom = id;
        filter = "";
        searchDay = day;
        BuildRail();
        Layout();
        if (day == null) DispatcherQueue.TryEnqueue(() => search.Focus(FocusState.Programmatic));
    }

    private void EndSearch()
    {
        globalSearch = false;
        searchRoom = category = filter = "";
        searchDay = null;
        searchRevision++;
        BuildRail();
        Layout();
    }

    private Grid SearchScope(JsonObject target)
    {
        var name = Label(Title(target), 14, Ink, true);
        var caption = searchDay?.ToString("D", Culture) ?? T("SearchInChat");
        var row = Row(1, Avatar(target, 36), Stack(1, name, Label(caption, 12, Link)), Icon("\uE711", T("Close"), () =>
        {
            if (searchDay == null) EndSearch();
            else { searchDay = null; BuildRail(); }
            return Task.CompletedTask;
        }));
        row.ColumnSpacing = 8;
        row.Margin = new(12, 3, 6, 6);
        return row;
    }

    private Task Calendar(DateTime month, string? jumpRoom = null)
    {
        var box = Show(T(jumpRoom == null ? "ByDate" : "JumpDate"));
        async Task PickDay(DateTime date)
        {
            if (jumpRoom != null) { await Search(jumpRoom, date); return; }
            await Close();
            searchDay = date;
            BuildRail();
        }
        var title = Label(month.ToString("Y", Culture), 16, Ink, true);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        var prev = Icon("\uE76B", T("Previous"), () => Calendar(month.AddMonths(-1), jumpRoom));
        var next = Icon("\uE76C", T("NextPage"), () => Calendar(month.AddMonths(1), jumpRoom));
        var first = new DateTime(month.Year, month.Month, 1);
        prev.IsEnabled = first.Year > 1000;
        next.IsEnabled = first.AddMonths(1) <= DateTime.Today;
        box.Children.Add(Row(1, prev, title, next));
        var grid = new Grid { RowSpacing = 4 };
        for (var i = 0; i < 7; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }
        void Cell(FrameworkElement item, int row, int col)
        {
            Grid.SetRow(item, row);
            Grid.SetColumn(item, col);
            grid.Children.Add(item);
        }
        var weekday = (int)Culture.DateTimeFormat.FirstDayOfWeek;
        for (int i = 0; i < 7; i++)
        {
            var day = Label(Culture.DateTimeFormat.ShortestDayNames[(weekday + i) % 7], 13, Soft);
            day.HorizontalAlignment = HorizontalAlignment.Center;
            Cell(day, 0, i);
        }
        int start = ((int)first.DayOfWeek - weekday + 7) % 7;
        for (int i = 0; i < DateTime.DaysInMonth(first.Year, first.Month); i++)
        {
            var date = first.AddDays(i);
            bool chosen = searchDay == date;
            var day = Label(date.Day.ToString(Culture), 14, chosen ? "FFFFFF" : date == DateTime.Today ? Link : Ink, true);
            day.HorizontalAlignment = HorizontalAlignment.Center;
            var button = Tap(day, () => PickDay(date), 0, 8, chosen ? Accent : "00000000", 22);
            button.IsEnabled = date <= DateTime.Today;
            if (!button.IsEnabled) button.Opacity = .32;
            Cell(button, 1 + (start + i) / 7, (start + i) % 7);
        }
        box.Children.Add(grid);
        box.Children.Add(Primary(T("Today"), () => PickDay(DateTime.Today)));
        return Task.CompletedTask;
    }

    private async Task Results(StackPanel panel, string room, string term, int offset, Func<int, Task> page,
        string kind = "", string origin = "", DateTime? day = null)
    {
        var source = api;
        JsonNode hits;
        string query = "search?q=" + Escape(term) + "&offset=" + offset;
        if (room.Length > 0) query += "&room=" + room;
        if (kind.Length > 0) query += "&kind=" + kind;
        if (origin.Length > 0) query += "&origin=" + origin;
        if (day is { } local)
        {
            // Convert both boundaries separately for days with a DST transition.
            string Utc(DateTime value) => Escape(value.ToUniversalTime().ToString("O", System.Globalization.CultureInfo.InvariantCulture));
            query += "&start=" + Utc(local.Date) + "&end=" + Utc(local.Date.AddDays(1));
        }
        try { hits = await source.Call(query); }
        catch (Exception ex) when (kind == "" && ex is (HttpRequestException or TaskCanceledException))
        {
            if (source != api) return;
            panel.Children.Add(Head(T("SearchOffline")));
            var rows = snapshots.Where(p => room == "" || p.Key == room).SelectMany(p => p.Value.Rows())
                .Where(m => !m.Flag("deleted") && Summary(m).Contains(term, StringComparison.OrdinalIgnoreCase))
                .Where(m => day == null || DateTimeOffset.TryParse(m.Str("sentAt"), out var at) && at.LocalDateTime.Date == day)
                .OrderByDescending(m => m.Str("sentAt")).Skip(offset).Take(50);
            hits = new JsonArray(rows.Select(m => m.DeepClone()).ToArray());
        }
        if (source != api || !signedIn) return;
        if (panel == inlineHits && kind == "" && hits.Rows().Any()) panel.Children.Add(Head(T("SearchMessages")));
        if (offset > 0) panel.Children.Add(MenuItem("\uE70E", T("Previous"), () => page(offset - 50)));
        if (kind == "media")
        {
            var photos = hits.Rows().Where(IsPhoto).ToList();
            AddPhotoGrid(panel, photos, panel == inlineHits);
        }
        else foreach (var hit in hits.Rows())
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
                if (kind is "files" or "voice" or "video")
                {
                    summary.Text = kind == "voice" ? T("VoiceNote") + "  " + Duration((file.Num("size") - VoiceClip.Header) / (VoiceClip.Rate * 2d)) : file.Str("name");
                    var download = kind == "video" ? Icon("\uE768", T("Video"), () => PlayMedia(hit), Link) : Icon("\uE896", T("Download"), () => Download(hit), Link);
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    Grid.SetColumn(download, 2);
                    row.Children.Add(download);
                }
            }
            panel.Children.Add(Tap(row, () => OpenResult(chat.Id(), hit.Seq()), 12, 9, radius: 0));
        }
        if (!hits.Rows().Any() && !(panel == inlineHits && globalSearch && kind == "")) panel.Children.Add(Head(T("NoMatches")));
        if (hits.Rows().Count() == 50) panel.Children.Add(MenuItem("\uE70D", T("NextPage"), () => page(offset + 50)));
    }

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
