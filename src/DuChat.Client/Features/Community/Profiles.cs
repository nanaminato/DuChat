using Windows.ApplicationModel.DataTransfer;

namespace DuChat.Client;

public sealed partial class MainPage
{
    private static string InfoTitle(JsonObject room) => room.Str("type") switch
    {
        "direct" => T("UserInfo"),
        "group" => T("GroupInfo"),
        "channel" => T("ChannelInfo"),
        "saved" => T("SavedMessages"),
        _ => T("Details")
    };

    private FrameworkElement ProfilePhoto(Border image, string name, string version, string? roomId = null)
    {
        if (version == "" || name == "") return image;
        var preview = Tap(image, () => PreviewAvatar(name, version, roomId), 0, 0, radius: image.Width / 2);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(preview, T("ViewAvatar"));
        ToolTipService.SetToolTip(preview, T("ViewAvatar"));
        return preview;
    }

    private Task SenderProfile(JsonObject room, string name)
    {
        if (name == user) return MyProfile();
        if (room.Str("type") is not ("group" or "topic")) return Details(room);
        var direct = rooms.Rows().FirstOrDefault(r => r.Str("type") == "direct" && r.Str("avatarName") == name);
        if (direct != null) return Details(direct);
        var box = Show(T("UserInfo"), dense: true);
        var contact = friends.Rows().FirstOrDefault(f => f.Str("username") == name);
        var title = contact.Str("displayName") is { Length: > 0 } display ? display : name;
        var hero = Row(1, Initial(title, 64), Label(title, 17, Ink, true, true));
        hero.ColumnSpacing = 16;
        hero.Margin = new(20, 16, 18, 16);
        box.Children.Add(hero);
        box.Children.Add(Divider(7));
        ProfileFields(box, name, "", () => SenderProfile(room, name));
        box.Children.Add(MenuItem("\uE8BD", T("SendMessage"), () => Direct(name)));
        if (contact == null)
            box.Children.Add(MenuItem("\uE8FA", T("AddContact"), () => Change("friends", Obj(("username", name)))));
        return Task.CompletedTask;
    }

    private Task MyProfile()
    {
        Task Edit() => EditProfile(MyProfile);
        var box = Show(T("MyProfile"), dense: true, tools: [Icon("\uE70F", T("EditProfile"), Edit)]);
        var avatar = ProfilePhoto(AccountAvatar(88), user, settings["profile"].Str("avatarVersion"));
        avatar.HorizontalAlignment = HorizontalAlignment.Center;
        var title = Label(AccountName, 19, Ink, true, true);
        title.TextAlignment = TextAlignment.Center;
        var status = Label(api.Online ? T("Online") : api.Origin.Authority, 13, api.Online ? Link : Soft);
        status.HorizontalAlignment = HorizontalAlignment.Center;
        var top = Stack(6, avatar, title, status);
        top.Margin = new(18, 16, 18, 12);
        box.Children.Add(top);
        box.Children.Add(Divider(7));
        ProfileFields(box, user, settings["profile"].Str("bio"), MyProfile);
        box.Children.Add(Divider(7));
        box.Children.Add(MenuItem("\uE70F", T("EditProfile"), Edit));
        box.Children.Add(MenuItem("\uE713", T("PrivacyAndSecurity"), () => PrivacyPage(MyProfile)));
        return Task.CompletedTask;
    }

    private Button CopyField(string icon, string caption, string value)
    {
        var body = Stack(2, Label(value, 14, Ink, wrap: true), Label(caption, 13, Soft));
        var row = Row(1, Glyph(icon, Ink, 18), body);
        row.ColumnSpacing = 17;
        var button = Tap(row, () =>
        {
            var data = new DataPackage();
            data.SetText(value);
            Clipboard.SetContent(data);
            Toast(T("Copied"));
            return Task.CompletedTask;
        }, 21, 9, radius: 0);
        ToolTipService.SetToolTip(button, T("Copy"));
        return button;
    }

    private void ProfileFields(StackPanel box, string name, string bio, Func<Task> back)
    {
        if (bio != "") box.Children.Add(CopyField("\uE946", T("Bio"), bio));
        var qr = Icon("\uED14", T("ProfileQR"), () => HandleCode(name, back), Link);
        qr.Margin = new(0, 0, 14, 0);
        box.Children.Add(Row(0, CopyField("\uE910", T("Handle"), "@" + name), qr));
    }

    private void DrawIdentity(StackPanel box, JsonObject room, JsonNode? info)
    {
        box.Children.Clear();
        var type = room.Str("type");
        var caption = type switch
        {
            "direct" when room.Flag("online") || room.Str("lastSeen") != "" => PeerStatus(room),
            "direct" => friends.Rows().Any(f => f.Str("username") == room.Str("avatarName") && f.Str("state") == "friend")
                ? T("Contact") : T("DirectMessage"),
            "group" or "channel" when info != null => Kind(room) + " · " + info.Num("members") + " " + T("MemberCount"),
            _ => Kind(room)
        };
        var identity = Stack(4, Label(Title(room), 17, Ink, true, true), Label(caption, 13, Soft, wrap: true));
        identity.VerticalAlignment = VerticalAlignment.Center;
        var photo = type is "group" or "channel"
            ? ProfilePhoto(Avatar(room, 72), Title(room), room.Str("avatarVersion"), room.Id())
            : ProfilePhoto(Avatar(room, 72), room.Str("avatarName"), room.Str("avatarVersion"));
        var hero = Row(1, photo, identity);
        hero.ColumnSpacing = 16;
        hero.Margin = new(20, 16, 16, 14);
        box.Children.Add(hero);
        if (extended && (type == "group" && room.Flag("canManage") || type == "channel" && Right(room, 16)))
            box.Children.Add(MenuItem("\uE722", T("UploadAvatar"), () => ManagePhoto(room)));
        box.Children.Add(Divider(7));
        if (type == "channel" && room.Str("description") is { Length: > 0 } about)
            box.Children.Add(CopyField("\uE946", T("Bio"), about));
        if (type == "direct") ProfileFields(box, room.Str("avatarName"), info.Str("bio"), () => Details(room));
        if (type != "saved")
        {
            SwitchRow(box, T("Notifications"), !room.Flag("muted"), async enabled =>
            {
                var source = api;
                await source.Call($"rooms/{room.Id()}/preference", Obj(("key", "muted"), ("value", !enabled)));
                if (source == api && signedIn) await Refresh();
            }, "\uEA8F");
        }
        if (selected != room.Id()) box.Children.Add(MenuItem("\uE8BD", T("SendMessage"), () => Open(room.Id())));
        box.Children.Add(MenuItem("\uE721", T("SearchMessages"), () => Search(room.Id())));
    }

    private void AddSharedItems(StackPanel box, JsonObject room, JsonNode? info)
    {
        if (!messageLibrary || selected != room.Id()) return;
        int before = box.Children.Count;
        if (room.Str("type") == "saved")
            box.Children.Add(MenuItem("\uE8B7", T("ByChat"), () => SavedSources(room)));
        else if (SavedRoom is { } saved)
            box.Children.Add(MenuItem("\uE734", T("SavedFromChat"), () => Library(saved, "saved", Title(room), room.Id())));
        foreach (var (key, icon, label) in MediaKinds)
        {
            if (key == "voice" && !dialogTools || key == "video" && !extended) continue;
            if (info != null && info.Num(key) == 0) continue;
            box.Children.Add(MenuItem(icon, T(label), () => Library(room, key, T(label)), info?.Num(key).ToString()));
        }
        if (info?["commonGroups"] is JsonArray groups && groups.Count > 0)
        {
            var ids = groups.Select(node => node!.ToString()).ToHashSet();
            box.Children.Add(MenuItem("\uE716", T("CommonGroups"), () =>
            {
                var pane = Panel(T("CommonGroups"), () => Details(room));
                foreach (var group in Chats.Where(g => g.Str("type") == "group" && ids.Contains(g.Id())))
                {
                    var row = Row(1, Avatar(group, 42), Label(Title(group), 14, Ink, true, true));
                    row.ColumnSpacing = 14;
                    pane.Children.Add(Tap(row, () => Open(group.Id()), 16, 8, radius: 0));
                }
                return Task.CompletedTask;
            }, ids.Count.ToString()));
        }
        if (box.Children.Count > before) box.Children.Insert(before, Divider(7));
    }

    private void ContactActions(StackPanel box, JsonObject room, JsonNode? info)
    {
        var name = room.Str("avatarName");
        var person = friends.Rows().FirstOrDefault(f => f.Str("username") == name);
        var blocked = info.Flag("blocked");
        box.Children.Add(Divider(7));
        async Task Update(string path, JsonNode body, string method = "POST")
        {
            var source = api;
            await Change(path, body, method);
            if (source == api && signedIn && selected == room.Id() && Room is { } current) await Details(current);
        }
        if (!blocked)
        {
            if (person == null)
                box.Children.Add(MenuItem("\uE8FA", T("AddContact"), () => Update("friends", Obj(("username", name)))));
            else if (person.Str("state") == "incoming")
            {
                Task Respond(bool accept) => Update($"friends/{person.Id()}/respond", Obj(("accepted", accept)));
                box.Children.Add(MenuItem("\uE73E", T("Accept"), () => Respond(true)));
                box.Children.Add(MenuItem("\uE711", T("Decline"), () => Respond(false)));
            }
            else if (roomInfo)
            {
                bool pending = person.Str("state") == "outgoing";
                var label = pending ? T("CancelRequest") : T("RemoveContact");
                box.Children.Add(MenuItem("\uE8F8", label, () => Ask(label + " @" + name + "?\n" +
                    (pending ? "" : T("KeepHistory")), () => Update("friends/" + person.Id(), Obj(), "DELETE")), danger: true));
            }
        }
        box.Children.Add(MenuItem("\uE8D0", blocked ? T("Unblock") : T("BlockUser"),
            () => Ask((blocked ? T("UnblockPrefix") : T("BlockPrefix")) + name + "?",
                () => Update("settings/blocks", Obj(("username", name), ("blocked", !blocked)))), danger: !blocked));
    }

    private Task ChatMenu(JsonObject room, Windows.Foundation.Point anchor)
    {
        var panel = ContextActions(Title(room), anchor);
        panel.Children.Add(MenuItem("\uE77B", InfoTitle(room), () => Details(room)));
        if (room.Str("type") != "saved")
        {
            var muted = room.Flag("muted");
            panel.Children.Add(MenuItem(muted ? "\uEA8F" : "\uE7ED", muted ? T("Unmute") : T("Mute"),
                () => extended ? MuteOptions(room) : Change($"rooms/{room.Id()}/preference", Obj(("key", "muted"), ("value", !muted)))));
        }
        else if (messageLibrary) panel.Children.Add(MenuItem("\uE8B7", T("ByChat"), () => SavedSources(room)));
        if (messages.Any(m => !m.Flag("deleted")))
            panel.Children.Add(MenuItem("\uE762", T("SelectMessage"), BeginSelection));
        if (room.Str("type") == "group")
            panel.Children.Add(MenuItem("\uE716", T("Members"), () => Members(room)));
        if (room.Num("pinnedMessage") is > 0 and var pin)
            panel.Children.Add(MenuItem("\uE718", T("PinnedMessage"), () => Open(room.Id(), pin)));
        if (room.Str("type") != "saved")
            panel.Children.Add(MenuItem("\uE8B7", T("ChangeFolder"), () => ChangeFolder(room)));
        if (CanCall(room)) panel.Children.Add(MenuItem("\uE717", T("Calls"), () => CallChoice(room)));
        panel.Children.Add(MenuItem("\uE91B", T("ChatBackground"), () => RoomWallpaper(room)));
        HistoryOptions(panel, room);
        return Task.CompletedTask;
    }
}
