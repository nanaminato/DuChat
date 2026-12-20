using Windows.System;

namespace DuChat.Client;

public sealed partial class MainPage
{
    private string folder = "", filter = "";
    private StackPanel list = null!, tabs = null!;
    private TextBox search = null!;
    private bool archive;
    private Button? composeMessage;

    private static bool Matches(JsonObject room, JsonObject? folder)
    {
        if (folder == null) return true;
        bool Contains(string key) => folder[key] is JsonArray list && list.Any(n => n?.ToString() == room.Id());
        var kind = folder.Str("kind");
        return !Contains("exclude") && (Contains("include") || kind == "all" || kind == room.Str("type") ||
            (kind == "group" && room.Str("type") == "topic") || (kind == "unread" && (room.Num("unread") > 0 || room.Flag("markedUnread"))));
    }

    private void BuildRail()
    {
        Rail.Children.Clear();
        search = Input(T("Search"), filter);
        search.MinHeight = 0;
        search.Height = Wide ? 35 : 41;
        search.FontSize = Wide ? 13 : 15;
        search.Background = Paint("00000000");
        foreach (var key in new[] { "TextControlBackgroundFocused", "TextControlBackgroundPointerOver",
                     "TextControlBorderBrushFocused", "TextControlBorderBrushPointerOver" })
            search.Resources[key] = Paint("00000000");
        search.Padding = new(14, 4, 3, 4);
        search.CornerRadius = new(21);
        bool scoped = searchRoom != "";
        var calendar = Icon("\uE787", T("ByDate"), () => Calendar(searchDay ?? DateTime.Today), Link, size: Wide ? 34 : 41);
        calendar.Visibility = scoped && chatActions ? Visibility.Visible : Visibility.Collapsed;
        var cancel = Icon("\uE711", T("Cancel"), () => { EndSearch(); return Task.CompletedTask; }, Soft, size: Wide ? 34 : 41);
        cancel.Visibility = globalSearch ? Visibility.Visible : Visibility.Collapsed;
        var field = Box(Row(0, search, calendar, cancel), Field, 22);
        field.VerticalAlignment = VerticalAlignment.Center;
        field.BorderThickness = new(1);
        field.BorderBrush = Paint(globalSearch ? Line : Field);
        search.GotFocus += (_, _) => { field.Background = Paint(Paper); field.BorderBrush = Paint(Line); };
        search.LostFocus += (_, _) => { field.Background = Paint(Field); field.BorderBrush = Paint(Field); };
        var menu = scoped ? Icon("\uE72B", T("Back"), () => { EndSearch(); return Task.CompletedTask; })
            : Icon("\uE700", T("Menu"), Menu,
            friends.Rows().Any(f => f.Str("state") == "incoming") ? Link : Soft, size: Wide ? 40 : 44);
        var top = Row(1, menu, field);
        top.ColumnSpacing = 6;
        top.Margin = new(6, 6, 11, 6);
        var owner = search;
        BindSearch(owner, cancel);
        search.KeyDown += async (_, e) =>
        {
            if (e.Key == VirtualKey.Enter && category is not ("group" or "channel") && (filter != "" || searchDay != null || category != "")) { e.Handled = true; await Run(() => InlineResults(list, filter, 0)); }
        };
        tabs = Across(2);
        var strip = new ScrollViewer
        {
            Content = tabs,
            HorizontalScrollMode = ScrollMode.Enabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollMode = ScrollMode.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        searchCategories = Icon("\uE712", T("More"), SearchCategories, size: 32);
        searchCategories.Visibility = Visibility.Collapsed;
        var header = Stack(0, top, Row(0, strip, searchCategories));
        if (ScopedChat is { } target) header.Children.Add(SearchScope(target));
        list = Stack(0);
        var body = new Grid();
        body.Children.Add(Scroll(list));
        emptySearch = new Grid { Visibility = Visibility.Collapsed };
        body.Children.Add(emptySearch);
        composeMessage = null;
        if (!Wide)
        {
            composeMessage = Icon("\uE70F", T("NewMessage"), () => ContactPicker(true), "FFFFFF", Accent, 56);
            composeMessage.HorizontalAlignment = HorizontalAlignment.Right;
            composeMessage.VerticalAlignment = VerticalAlignment.Bottom;
            composeMessage.Margin = new(0, 0, 16, 16);
            body.Children.Add(composeMessage);
        }
        Rail.Children.Add(Column(1, header, body));
        Status();
        DrawList();
    }

    private void DrawList()
    {
        if (!signedIn) return;
        if (composeMessage != null)
        {
            bool show = !globalSearch && searchRoom == "" && !archive;
            composeMessage.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            list.Margin = new(0, 0, 0, show ? 84 : 0);
        }
        emptySearch.Visibility = Visibility.Collapsed;
        emptySearch.Children.Clear();
        railActivity.Clear();
        tabs.Children.Clear();
        list.Children.Clear();
        if (globalSearch || searchRoom != "")
        {
            DrawSearch();
            return;
        }
        if (searchCategories != null) searchCategories.Visibility = Visibility.Collapsed;
        var folders = settings["folders"].Rows().ToList();
        if (folder != "" && folder != "*" && !folders.Any(f => f.Str("name") == folder)) folder = "";
        var rule = ActiveFolder();
        void Tab(string key, string title, bool archived = false)
        {
            bool on = archive == archived && folder == key;
            var label = Label(title, 14, on ? Link : Soft, on);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            var strip = Box(new Grid { Height = 3 }, on ? Accent : "00000000", 2);
            var button = Tap(Stack(7, label, strip), () =>
            {
                archive = archived; folder = key; DrawList(); return Task.CompletedTask;
            }, 10, 0);
            tabs.Children.Add(button);
        }
        tabs.Visibility = archive || folder != "" || folders.Count > 0 || prefs.Flag("showTabs")
            ? Visibility.Visible : Visibility.Collapsed;
        tabs.Margin = tabs.Visibility == Visibility.Visible ? new(4, 5, 0, 0) : new(0);
        Tab("", T("AllChats"));
        Tab("*", T("Unread"));
        foreach (var f in folders) Tab(f.Str("name"), f.Str("name"));
        Tab("", T("Archived"), true);
        var visible = Chats.Where(r => r.Flag("archived") == archive && Matches(r, rule)).OrderByDescending(r => r.Flag("pinned"));
        foreach (var room in visible)
        {
            bool on = selected == room.Id() && Wide;
            var primary = on ? "FFFFFF" : Ink;
            var subtle = on ? "EEFFFFFF" : Soft;
            var preview = room.Flag("previewDeleted") ? T("DeletedMessage") : room.Flag("lastVoice") ? T("VoiceNote") : room.Str("preview");
            bool hasDraft = drafts.TryGetValue(room.Id(), out var draft) && draft != "" && !on;
            if (hasDraft) preview = T("Draft") + draft;
            else if (room.Str("lastSender") is { Length: > 0 } sender && preview.Length > 0) preview = sender + " · " + preview;
            var kind = room.Str("type") switch { "group" => "\uE716", "channel" => "\uE789", _ => "" };
            var title = Label(Title(room), Wide ? 13 : 15, primary, true);
            var prefix = Across(0);
            if (kind.Length > 0) prefix.Children.Add(Glyph(kind, primary, 13));
            var stamp = DateTimeOffset.TryParse(room.Str("lastSent"), out var sent)
                ? sent.LocalDateTime.ToString(sent.LocalDateTime.Date == DateTime.Today ? "HH:mm" : "yyyy/M/d", Culture) : "";
            var status = Across(4);
            if (!hasDraft && room.Flag("lastOutgoing") && room.Str("type") == "direct" && !room.Flag("previewDeleted"))
            {
                status.Children.Add(Glyph("\uE73E", on ? "FFFFFF" : Link, 13));
                if (room.Num("peerRead") >= room.Num("latest"))
                {
                    var read = Glyph("\uE73E", on ? "FFFFFF" : Link, 13);
                    read.Margin = new(-12, 0, 0, 0);
                    status.Children.Add(read);
                }
            }
            status.Children.Add(Label(stamp, 12, subtle));
            var top = Row(1, prefix, title, status);
            if (kind.Length == 0) prefix.Visibility = Visibility.Collapsed;
            top.ColumnSpacing = 4;
            var badges = Across(5);
            if (room.Flag("muted")) badges.Children.Add(Glyph("\uE74F", subtle, 13));
            var n = room.Num("unread");
            if (n > 0) badges.Children.Add(Box(Label(n.ToString(), 12, on ? Accent : "FFFFFF", true),
                on ? "FFFFFF" : room.Flag("muted") ? Soft : Accent, 13, 7, 1));
            else if (room.Flag("markedUnread")) badges.Children.Add(Box(new Grid { Width = 12, Height = 12 }, on ? "FFFFFF" : Accent, 6));
            else if (room.Flag("pinned")) badges.Children.Add(Glyph("\uE718", subtle, 14));
            var bottom = Row(0, ActivityLine(room, preview.Length == 0 ? Kind(room) : preview.Replace('\n', ' '), Wide ? 13 : 14, hasDraft ? Danger : subtle, on), badges);
            bottom.ColumnSpacing = 6;
            var lines = Stack(Wide ? 3 : 4, top, bottom);
            lines.VerticalAlignment = VerticalAlignment.Center;
            var row = Row(1, Avatar(room, Wide ? 46 : 52), lines);
            row.ColumnSpacing = Wide ? 12 : 14;
            var entry = Tap(row, () => Open(room.Id()), Wide ? 9 : 12, 8, on ? Accent : "00000000", 0);
            entry.RightTapped += (_, e) => { e.Handled = true; _ = RoomMenu(room, e.GetPosition(Safe)); };
            entry.Holding += (_, e) =>
            {
                if (e.HoldingState == Microsoft.UI.Input.HoldingState.Started)
                {
                    e.Handled = true;
                    _ = RoomMenu(room, e.GetPosition(Safe));
                }
            };
            BindQuickAction(entry, room);
            list.Children.Add(entry);
        }
        searchRevision++;
        if (!archive && folder == "" && Chats.Any(r => r.Flag("archived")))
        {
            var archived = Chats.Where(r => r.Flag("archived")).ToArray();
            list.Children.Insert(0, MenuItem("\uE7B8", T("Archived"), () => FilterChats("", true), archived.Length.ToString()));
        }
        if (list.Children.Count == 0)
        {
            var empty = Label(T("NoChatsHere"), 14, Soft);
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            empty.Margin = new(0, 54, 0, 12);
            list.Children.Add(empty);
            if (!archive && folder == "")
            {
                var link = Tap(Label(T("Contacts"), 14, Link, true), Contacts, 16, 10);
                link.HorizontalAlignment = HorizontalAlignment.Center;
                list.Children.Add(link);
            }
        }
    }
}
