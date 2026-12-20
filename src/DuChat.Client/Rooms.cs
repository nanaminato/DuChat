using Windows.System;
namespace DuChat.Client;

public sealed partial class MainPage
{
    private StackPanel list = null!, tabs = null!;
    private TextBlock connection = null!;
    private bool archive;
    private void Status()
    {
        connection.Text = !api.Online ? T("正在连接…", "Connecting…") : "DuChat";
    }
    private static string Title(JsonObject r) => r.Str("type") == "saved" ? T("个人收藏", "Saved messages") : r.Str("title");
    private static string Kind(JsonObject r) => r.Str("type") switch
    {
        "direct" => "@" + r.Str("avatarName"),
        "topic" => T("群话题", "Topic"),
        "group" => T("群聊", "Group"),
        "channel" => T("频道", "Channel"),
        _ => T("仅自己可见", "Only you")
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
        var top = Row(1, Icon("\uE700", T("菜单", "Menu"), Menu), connection,
            Icon("\uE77B", T("好友", "Contacts"), Contacts, friends.Rows().Any(f => f.Str("state") == "incoming") ? Danger : Soft),
            Icon("\uE70F", T("新建会话", "New chat"), NewChat, Link));
        top.ColumnSpacing = 6;
        var search = Input(T("搜索会话和消息", "Search chats and messages"), filter);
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
        Tab("", T("全部", "All chats"));
        Tab("*", T("未读", "Unread"));
        foreach (var f in folders) Tab(f.Str("name"), f.Str("name"));
        Tab("", T("归档", "Archived"), true);
        if (filter != "") list.Children.Add(Option("\uE721", T("搜索消息", "Search messages"), () => Search("", filter), filter));
        var visible = rooms.Rows().Where(r => (filter.Length > 0
            ? (Title(r) + " " + r.Str("avatarName") + " " + r.Str("preview")).Contains(filter, StringComparison.OrdinalIgnoreCase)
            : r.Flag("archived") == archive && Matches(r, rule))).OrderByDescending(r => r.Flag("pinned"));
        foreach (var room in visible)
        {
            bool on = selected == room.Id() && Wide;
            var primary = on ? "FFFFFF" : Ink;
            var subtle = on ? "E0F4FF" : Soft;
            var preview = room.Flag("previewDeleted") ? T("消息已删除", "Deleted message") : room.Str("preview");
            if (drafts.TryGetValue(room.Id(), out var draft) && draft != "") preview = T("草稿  ", "Draft  ") + draft;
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
            var empty = Stack(12, Glyph("\uE8F2", Soft, 34), Label(T("暂无会话", "No chats here"), 16, Soft),
                Primary(T("新建会话", "New chat"), NewChat));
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
        box.Children.Add(Option("\uE710", T("新建会话", "New chat"), NewChat));
        box.Children.Add(Option("\uE716", T("好友与申请", "Contacts"), Contacts));
        box.Children.Add(Option("\uE789", T("浏览频道", "Browse channels"), Channels));
        box.Children.Add(Option("\uE734", T("个人收藏", "Saved messages"), () => Create("saved", Obj())));
        box.Children.Add(Option("\uE8B7", T("聊天文件夹", "Chat folders"), Folders));
        box.Children.Add(Option("\uE713", T("设置", "Settings"), Settings));
        box.Children.Add(Option("\uE72C", T("同步", "Sync"), async () => { await Close(); await Refresh(true); await Drain(); }, api.Origin.Authority));
        return Task.CompletedTask;
    }
    private Task NewChat()
    {
        var box = Show(T("新建会话", "New chat"));
        var peer = Input(T("对方账号", "Username"), "", 32);
        box.Children.Add(peer);
        box.Children.Add(Primary(T("发消息", "Send message"), () => Direct(peer.Text)));
        box.Children.Add(Option("\uE716", T("新建群组", "New group"), () => NewSpace("group")));
        box.Children.Add(Option("\uE789", T("新建频道", "New channel"), () => NewSpace("channel")));
        box.Children.Add(Option("\uE8FA", T("浏览频道", "Browse channels"), Channels));
        box.Children.Add(Head(T("好友", "Contacts")));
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
        var box = Show(type switch { "channel" => T("创建频道", "New channel"), "group" => T("创建群聊", "New group"), _ => T("创建话题", "New topic") });
        var title = Input(T("名称", "Title"));
        var members = Input(T("成员账号，用逗号分隔", "Usernames, separated by commas"), "", 2400);
        box.Children.Add(title);
        if (type == "group") box.Children.Add(members);
        box.Children.Add(Primary(T("创建", "Create"), () =>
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
        var panel = Show(room == "" ? T("搜索全部消息", "Search messages") : T("在会话内搜索", "Search in chat"));
        var input = Input(T("关键词", "Keyword"), term);
        panel.Children.Add(Row(0, input, Icon("\uE721", T("搜索", "Search"), () => Search(room, input.Text), Link)));
        input.KeyDown += async (_, e) => { if (e.Key == VirtualKey.Enter) await Run(() => Search(room, input.Text)); };
        if (term.Trim() == "") return;
        JsonNode hits;
        try { hits = await api.Call("search?q=" + Escape(term) + "&offset=" + offset + (room != "" ? "&room=" + room : "")); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            panel.Children.Add(Head(T("离线 · 仅搜索本机记录", "Offline · Local history")));
            var rows = snapshots.Where(p => room == "" || p.Key == room).SelectMany(p => p.Value.Rows())
                .Where(m => !m.Flag("deleted") && Summary(m).Contains(term, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(m => m.Str("sentAt")).Skip(offset).Take(50);
            hits = new JsonArray(rows.Select(m => m.DeepClone()).ToArray());
        }
        if (offset > 0) panel.Children.Add(Option("\uE70E", T("上一页", "Previous"), () => Search(room, term, offset - 50)));
        foreach (var hit in hits.Rows())
        {
            var chat = rooms.Rows().FirstOrDefault(r => r.Id() == hit.Str("roomId"));
            if (chat != null) panel.Children.Add(Option("\uE8BD", Title(chat) + " · " + hit.Str("sender"), () => Open(chat.Id(), hit.Seq()), Summary(hit)));
        }
        if (!hits.Rows().Any()) panel.Children.Add(Head(T("没有匹配的消息", "No matches")));
        if (hits.Rows().Count() == 50) panel.Children.Add(Option("\uE70D", T("下一页", "More"), () => Search(room, term, offset + 50)));
    }
}
