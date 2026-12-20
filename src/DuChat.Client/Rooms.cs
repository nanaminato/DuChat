using Windows.System;
namespace DuChat.Client;

public sealed partial class MainPage
{
    private StackPanel list = null!, tabs = null!;
    private TextBox search = null!;
    private bool archive;
    private Button? composeMessage;
    private IEnumerable<JsonObject> Chats => rooms.Rows().Where(r => r.Str("type") != "saved" &&
        (r.Str("type") != "direct" || r.Num("latest") > 0 || !string.IsNullOrWhiteSpace(drafts.GetValueOrDefault(r.Id()))));
    private JsonObject? SavedRoom => rooms.Rows().FirstOrDefault(r => r.Str("type") == "saved");

    private Task OpenSaved() => SavedRoom is { } saved ? Open(saved.Id()) : Create("saved", Obj());

    private void Status()
    {
        search.PlaceholderText = api.Online ? T("Search") : T("Connecting");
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
        search = Input(T("Search"), filter);
        search.MinHeight = 0;
        search.Height = Wide ? 35 : 41;
        search.FontSize = Wide ? 13 : 15;
        search.Background = Paint("00000000");
        search.Padding = new(14, 4, 3, 4);
        search.CornerRadius = new(21);
        bool scoped = searchRoom != "";
        var calendar = Icon("\uE787", T("ByDate"), () => Calendar(searchDay ?? DateTime.Today), Link, size: Wide ? 34 : 41);
        calendar.Visibility = scoped && chatActions ? Visibility.Visible : Visibility.Collapsed;
        var cancel = Icon("\uE711", T("Cancel"), () => { EndSearch(); return Task.CompletedTask; }, Soft, size: Wide ? 34 : 41);
        cancel.Visibility = globalSearch ? Visibility.Visible : Visibility.Collapsed;
        var field = Box(Row(0, search, calendar, cancel), Field, 22);
        field.VerticalAlignment = VerticalAlignment.Center;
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

    private string AccountName => settings["profile"].Str("displayName") is { Length: > 0 } name ? name : user;
    private Border AccountAvatar(int size) => Avatar(Obj(("title", AccountName), ("avatarName", user),
        ("avatarVersion", settings["profile"].Str("avatarVersion"))), size);

    private static Grid Divider(double height = 1) => new()
    {
        Height = height, Background = Paint(height == 1 ? Line : Field), Margin = new(0, 6, 0, 6)
    };

    private Button MenuItem(string glyph, string text, Func<Task> action, string? hint = null, bool danger = false)
    {
        var color = danger ? Danger : Ink;
        var end = Label(hint ?? "", 13, Link);
        end.MaxWidth = 116;
        UIElement icon = glyph == "\uE734" ? new Microsoft.UI.Xaml.Shapes.Polygon
        {
            Points = new PointCollection { new(3, 1), new(15, 1), new(15, 17), new(9, 13), new(3, 17) },
            Stroke = Paint(color), StrokeThickness = 1.3, Width = 18, Height = 19,
            VerticalAlignment = VerticalAlignment.Center
        } : Glyph(glyph, color, 18);
        var row = Row(1, icon, Label(text, 14, color, wrap: true), end);
        row.ColumnSpacing = 17;
        var button = Tap(row, action, 21, 6, radius: 0);
        button.MinHeight = Wide ? 40 : 48;
        return button;
    }

    private Task Menu()
    {
        ResetPopup();
        choosingLanguage = renderingAppearance = false;
        sheetBack = null;
        settingsSheet = false;
        settingsHome = null;
        drawer = true;
        Sheet.Children.Clear();
        Sheet.HorizontalAlignment = HorizontalAlignment.Left;
        Sheet.Background = Paint(Paper);
        Scrim.Background = Paint("80000000");
        ResizeSheet();
        var avatar = AccountAvatar(48);
        avatar.HorizontalAlignment = HorizontalAlignment.Left;
        avatar.Margin = new(0, 0, 0, 11);
        var profile = Stack(1, avatar, Label(AccountName, 14, Ink, true), Label("@" + user, 13, Link));
        var rows = Stack(0, Tap(profile, MyProfile, 23, 15, radius: 0), Divider(),
            MenuItem("\uE77B", T("MyProfile"), MyProfile), Divider(),
            MenuItem("\uE716", T("NewGroup"), () => NewSpace("group")),
            MenuItem("\uE789", T("NewChannel"), () => NewSpace("channel")),
            MenuItem("\uE8FA", T("Contacts"), Contacts, friends.Rows().Count(f => f.Str("state") == "incoming") is > 0 and var n ? n.ToString() : ""),
            MenuItem("\uE774", T("BrowseChannels"), Channels),
            MenuItem("\uE734", T("SavedMessages"), OpenSaved),
            MenuItem("\uE713", T("Settings"), Settings));
        var toggle = new ToggleSwitch { IsOn = Dark, OnContent = "", OffContent = "", MinWidth = 0, Width = 48 };
        async Task Night()
        {
            prefs["mode"] = Dark ? "light" : "dark";
            ApplyTheme();
            await Menu();
            await Device.Save("preferences", prefs.ToJsonString());
        }
        toggle.Toggled += async (_, _) => { if (toggle.IsOn != Dark) await Run(Night); };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(toggle, T("NightMode"));
        var night = Row(0, MenuItem("\uE708", T("NightMode"), Night), toggle);
        night.Margin = new(0, 0, 14, 0);
        rows.Children.Add(night);
        rows.Children.Add(Divider());
        rows.Children.Add(MenuItem("\uE7B8", T("Archived"), () => FilterChats("", true)));
        rows.Children.Add(MenuItem("\uE8B7", T("Unread"), () => FilterChats("*", false)));
#if !__WASM__
        rows.Children.Add(MenuItem("\uE772", T("PersonalMode"), StartPersonal));
#endif
        var about = Stack(1, Label("DuChat", 13, Soft, true), Label(api.Origin.Authority, 12, Soft));
        about.Margin = new(23, 10, 12, 13);
        sheetScroll = Scroll(rows);
        Sheet.Children.Add(Column(0, sheetScroll, about));
        Overlay.Visibility = Visibility.Visible;
        return Task.CompletedTask;
    }

    private async Task FilterChats(string key, bool archived)
    {
        await Close();
        globalSearch = false;
        category = "";
        archive = archived;
        folder = key;
        filter = "";
        BuildRail();
    }

    private Task Direct(string name)
    {
        var existing = rooms.Rows().FirstOrDefault(r => r.Str("type") == "direct" &&
            r.Str("avatarName").Equals(name, StringComparison.OrdinalIgnoreCase));
        return existing != null ? OpenResult(existing.Id()) : Create("rooms", Obj(("type", "direct"), ("members", Strings([name]))));
    }

    private async Task Create(string path, JsonObject data)
    {
        var source = api;
        var result = await source.Call(path, data);
        if (source != api || !signedIn) return;
        await Close();
        globalSearch = false;
        category = "";
        folder = filter = "";
        archive = false;
        await Refresh();
        if (source != api || !signedIn) return;
        BuildRail();
        await Open(result.Id());
    }
    private Task NewSpace(string type, string parent = "", Func<Task>? back = null)
    {
        var box = Show(type switch { "channel" => T("CreateChannel"), "group" => T("CreateGroup"), _ => T("NewTopic") }, back: back);
        var title = Input(T("Title"));
        var members = Input(T("UsernamesSeparatedByCommas"), "", 2400);
        box.Children.Add(title);
        string[] Members() => members.Text.Split([',', '，', ' ', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(name => name.TrimStart('@').ToLowerInvariant()).Distinct().ToArray();
        if (type == "group") box.Children.Add(members);
        var create = Primary(T("Create"), () =>
        {
            var body = Obj(("title", title.Text.Trim()));
            if (type == "group")
            {
                body["type"] = type;
                body["members"] = Strings(Members());
            }
            return Create(type switch { "channel" => "channels", "group" => "rooms", _ => "rooms/" + parent + "/topics" }, body);
        });
        if (type == "group")
        {
            foreach (var person in MatchingContacts("").Where(p => p.Str("state") == "friend"))
            {
                var name = person.Str("username");
                var check = Check(Display(person), false);
                check.Click += (_, _) =>
                {
                    var selectedNames = Members().Where(n => n != name);
                    members.Text = string.Join(", ", check.IsChecked == true ? selectedNames.Append(name) : selectedNames);
                };
                members.TextChanged += (_, _) => check.IsChecked = Members().Contains(name);
                box.Children.Add(check);
            }
        }
        box.Children.Add(create);
        return Task.CompletedTask;
    }
}
