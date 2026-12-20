using Windows.System;
namespace DuChat.Client;

public sealed partial class MainPage
{
    private StackPanel list = null!, tabs = null!;
    private TextBlock connection = null!;
    private bool archive;
    private void Status()
    {
        connection.Text = !api.Online ? T("Connecting") : "DuChat";
    }
    private static string Title(JsonObject r) => r.Str("type") == "saved" ? T("SavedMessages") : r.Str("title");
    private static string Kind(JsonObject r) => r.Str("type") switch
    {
        "direct" => "@" + r.Str("avatarName"),
        "topic" => T("Topic"),
        "group" => T("Group"),
        "channel" => T("Channel"),
        _ => T("OnlyYou")
    };
    private Border Avatar(JsonObject room, int size)
    {
        var avatar = Initial(Title(room), size, room.Str("type") switch
        {
            "saved" => "\uE734",
            "topic" => "\uE8F2",
            _ => null
        });
        if (room.Str("avatarVersion") != "" && room.Str("avatarName") != "")
            _ = Picture(avatar, "avatars/" + Escape(room.Str("avatarName")) + "?v=" + Escape(room.Str("avatarVersion")));
        return avatar;
    }

    private void BuildRail()
    {
        Rail.Children.Clear();
        connection = Label("DuChat", 21, Ink, true);
        var top = Row(1, Icon("\uE700", T("Menu"), Menu), connection,
            Icon("\uE77B", T("ContactsShortcut"), Contacts, friends.Rows().Any(f => f.Str("state") == "incoming") ? Danger : Soft),
            Icon("\uE70F", T("NewChat"), NewChat, Link));
        top.ColumnSpacing = 6;
        var search = Input(T("SearchChatsAndMessages"), filter);
        search.CornerRadius = new(22);
        search.TextChanged += (_, _) => { filter = search.Text.Trim(); DrawList(); };
        search.KeyDown += async (_, e) =>
        {
            if (e.Key == VirtualKey.Enter && filter != "") { e.Handled = true; await Run(() => Search("", filter)); }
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
        var header = Stack(9, top, search, strip);
        header.Margin = new(12, 10, 12, 0);
        list = Stack(0);
        Rail.Children.Add(Column(2, header, Box(new Grid { Height = 1 }, Line), Scroll(list)));
        Status();
        DrawList();
    }

    private void DrawList()
    {
        if (!signedIn) return;
        tabs.Children.Clear();
        list.Children.Clear();
        var folders = settings["folders"].Rows().ToList();
        if (folder != "" && folder != "*" && !folders.Any(f => f.Str("name") == folder)) folder = "";
        JsonObject? rule = folder == "*" ? Obj(("kind", "unread")) : folders.FirstOrDefault(f => f.Str("name") == folder);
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
        Tab("", T("AllChats"));
        Tab("*", T("Unread"));
        foreach (var f in folders) Tab(f.Str("name"), f.Str("name"));
        Tab("", T("Archived"), true);
        if (filter != "") list.Children.Add(Option("\uE721", T("SearchMessages"), () => Search("", filter), filter));
        var visible = rooms.Rows().Where(r => (filter.Length > 0
            ? (Title(r) + " " + r.Str("avatarName") + " " + r.Str("preview")).Contains(filter, StringComparison.OrdinalIgnoreCase)
            : r.Flag("archived") == archive && Matches(r, rule))).OrderByDescending(r => r.Flag("pinned"));
        foreach (var room in visible)
        {
            bool on = selected == room.Id() && Wide;
            var primary = on ? "FFFFFF" : Ink;
            var subtle = on ? "EEFFFFFF" : Soft;
            var preview = room.Flag("previewDeleted") ? T("DeletedMessage") : room.Str("preview");
            if (drafts.TryGetValue(room.Id(), out var draft) && draft != "") preview = T("Draft") + draft;
            var top = Row(0, Label(Title(room), 16, primary, true), Label(room.Stamp("lastSent"), 12, subtle));
            top.ColumnSpacing = 6;
            var badges = Across(5);
            if (room.Flag("muted")) badges.Children.Add(Glyph("\uE74F", subtle, 13));
            var n = room.Num("unread");
            if (n > 0) badges.Children.Add(Box(Label(n > 99 ? "99+" : n.ToString(), 12, on ? Accent : "FFFFFF", true),
                on ? "FFFFFF" : room.Flag("muted") ? Soft : Accent, 13, 7, 1));
            else if (room.Flag("pinned")) badges.Children.Add(Glyph("\uE718", subtle, 14));
            var bottom = Row(0, Label(preview.Length == 0 ? Kind(room) : preview.Replace('\n', ' '), 14, subtle), badges);
            bottom.ColumnSpacing = 6;
            var lines = Stack(4, top, bottom);
            lines.VerticalAlignment = VerticalAlignment.Center;
            var row = Row(1, Avatar(room, 50), lines);
            row.ColumnSpacing = 12;
            var entry = Tap(row, () => Open(room.Id()), 15, 11, on ? Accent : "00000000", 0);
            entry.RightTapped += (_, e) => { e.Handled = true; _ = Details(room); };
            list.Children.Add(entry);
        }
        if (list.Children.Count == 0)
        {
            var empty = Stack(12, Glyph("\uE8F2", Soft, 34), Label(T("NoChatsHere"), 16, Soft),
                Primary(T("NewChat"), NewChat));
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            empty.Margin = new(0, 60, 0, 0);
            list.Children.Add(empty);
        }
    }

    private Task Menu()
    {
        var box = Show("DuChat", true);
        var profile = settings["profile"];
        var name = profile.Str("displayName") == "" ? user : profile.Str("displayName");
        var intro = Row(1, Avatar(Obj(("title", name), ("avatarName", user), ("avatarVersion", profile.Str("avatarVersion"))), 54),
            Stack(3, Label(name, 18, Ink, true), Label("@" + user, 14, Soft)));
        intro.ColumnSpacing = 14;
        box.Children.Add(Tap(intro, Profile));
#if !__WASM__
        box.Children.Add(Option("\uE772", T("PersonalMode"), StartPersonal, T("NoServer")));
#endif
        box.Children.Add(Option("\uE710", T("NewChat"), NewChat));
        box.Children.Add(Option("\uE716", T("Contacts"), Contacts));
        box.Children.Add(Option("\uE789", T("BrowseChannels"), Channels));
        box.Children.Add(Option("\uE734", T("SavedMessages"), () => Create("saved", Obj())));
        box.Children.Add(Option("\uE8B7", T("ChatFolders"), Folders));
        box.Children.Add(Option("\uE790", T("AppearanceAndLanguage"), Appearance, LanguageName));
        box.Children.Add(Option("\uE713", T("Settings"), Settings));
        box.Children.Add(Option("\uE72C", T("Sync"), async () => { await Close(); await Refresh(true); await Drain(); }, api.Origin.Authority));
        return Task.CompletedTask;
    }
    private Task NewChat()
    {
        var box = Show(T("NewChat"));
        var peer = Input(T("PeerUsername"), "", 32);
        box.Children.Add(peer);
        box.Children.Add(Primary(T("SendMessage"), () => Direct(peer.Text)));
        box.Children.Add(Option("\uE716", T("NewGroup"), () => NewSpace("group")));
        box.Children.Add(Option("\uE789", T("NewChannel"), () => NewSpace("channel")));
        box.Children.Add(Option("\uE8FA", T("BrowseChannels"), Channels));
        box.Children.Add(Head(T("ContactsShortcut")));
        foreach (var f in friends.Rows().Where(f => f.Str("state") == "friend"))
            box.Children.Add(Option("\uE77B", Display(f), () => Direct(f.Str("username"))));
        return Task.CompletedTask;
    }
    private Task Direct(string name) => Create("rooms", Obj(("type", "direct"), ("members", Strings([name.Trim()]))));
    private async Task Create(string path, JsonObject data)
    {
        var result = await api.Call(path, data);
        await Close();
        folder = filter = "";
        archive = false;
        await Refresh();
        BuildRail();
        await Open(result.Id());
    }
    private Task NewSpace(string type, string parent = "")
    {
        var box = Show(type switch { "channel" => T("CreateChannel"), "group" => T("CreateGroup"), _ => T("NewTopic") });
        var title = Input(T("Title"));
        var members = Input(T("UsernamesSeparatedByCommas"), "", 2400);
        box.Children.Add(title);
        if (type == "group") box.Children.Add(members);
        box.Children.Add(Primary(T("Create"), () =>
        {
            var body = Obj(("title", title.Text.Trim()));
            if (type == "group")
            {
                body["type"] = type;
                body["members"] = Strings(members.Text.Split([',', '，', ' ', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
            }
            return Create(type switch { "channel" => "channels", "group" => "rooms", _ => "rooms/" + parent + "/topics" }, body);
        }));
        return Task.CompletedTask;
    }
    private async Task Search(string room, string term = "", int offset = 0)
    {
        var panel = Show(room == "" ? T("SearchAll") : T("SearchInChat"));
        var input = Input(T("Keyword"), term);
        panel.Children.Add(Row(0, input, Icon("\uE721", T("Search"), () => Search(room, input.Text), Link)));
        input.KeyDown += async (_, e) => { if (e.Key == VirtualKey.Enter) await Run(() => Search(room, input.Text)); };
        if (term.Trim() == "") return;
        JsonNode hits;
        try { hits = await api.Call("search?q=" + Escape(term) + "&offset=" + offset + (room != "" ? "&room=" + room : "")); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            panel.Children.Add(Head(T("SearchOffline")));
            var rows = snapshots.Where(p => room == "" || p.Key == room).SelectMany(p => p.Value.Rows())
                .Where(m => !m.Flag("deleted") && Summary(m).Contains(term, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(m => m.Str("sentAt")).Skip(offset).Take(50);
            hits = new JsonArray(rows.Select(m => m.DeepClone()).ToArray());
        }
        if (offset > 0) panel.Children.Add(Option("\uE70E", T("Previous"), () => Search(room, term, offset - 50)));
        foreach (var hit in hits.Rows())
        {
            var chat = rooms.Rows().FirstOrDefault(r => r.Id() == hit.Str("roomId"));
            if (chat != null) panel.Children.Add(Option("\uE8BD", Title(chat) + " · " + hit.Str("sender"), () => Open(chat.Id(), hit.Seq()), Summary(hit)));
        }
        if (!hits.Rows().Any()) panel.Children.Add(Head(T("NoMatches")));
        if (hits.Rows().Count() == 50) panel.Children.Add(Option("\uE70D", T("NextPage"), () => Search(room, term, offset + 50)));
    }
}
