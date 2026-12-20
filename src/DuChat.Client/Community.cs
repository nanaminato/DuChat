namespace DuChat.Client;

public sealed partial class MainPage
{
    private static string Display(JsonObject f) => (f.Str("displayName") + "  @" + f.Str("username")).Trim();
    private async Task Contacts()
    {
        var box = Show(T("Contacts"));
        var name = Input(T("ContactUsername"), "", 32);
        box.Children.Add(Row(0, name, Icon("\uE8FA", T("SendRequest"), async () =>
        {
            await api.Call("friends", Obj(("username", name.Text.Trim())));
            await Contacts();
        }, Link)));
        var source = api;
        var next = await source.Call("friends");
        if (source != api) return;
        friends = next;
        foreach (string state in new[] { "incoming", "outgoing", "friend" })
        {
            var items = next.Rows().Where(f => f.Str("state") == state).ToList();
            if (items.Count == 0) continue;
            box.Children.Add(Head(state switch { "incoming" => T("Requests"), "outgoing" => T("AwaitingApproval"), _ => T("MyContacts") }));
            foreach (var item in items)
            {
                if (state != "incoming") box.Children.Add(Option("\uE77B", Display(item), () => Direct(item.Str("username"))));
                else
                {
                    async Task Respond(bool accept)
                    {
                        await api.Call($"friends/{item.Id()}/respond", Obj(("accepted", accept)));
                        await Contacts();
                    }
                    box.Children.Add(Row(0, Label(Display(item)), Icon("\uE73E", T("Accept"), () => Respond(true), Link),
                        Icon("\uE711", T("Decline"), () => Respond(false), Danger)));
                }
            }
        }
    }

    private async Task Details(JsonObject room)
    {
        var id = room.Id();
        var box = selected == id ? Panel(T("Details")) : Show(T("Details"), dense: true);
        var profile = Row(1, Avatar(room, 68), Stack(3, Label(Title(room), 16, Ink, true, true), Label(Kind(room), 13, Soft)));
        profile.ColumnSpacing = 15;
        profile.Margin = new(18, 18, 18, 12);
        box.Children.Add(profile);
        box.Children.Add(Divider(7));
        box.Children.Add(MenuItem("\uE721", T("SearchMessages"), () => Search(id)));
        if (messageLibrary && selected == id)
        {
            if (room.Str("type") == "saved")
                box.Children.Add(MenuItem("\uE8B7", T("ByChat"), () => SavedSources(room)));
            else if (SavedRoom is { } saved)
                box.Children.Add(MenuItem("\uE734", T("SavedFromChat"), () => Library(saved, "saved", Title(room), id)));
            box.Children.Add(MenuItem("\uE91B", T("SharedPhotos"), () => Library(room, "media", T("SharedPhotos"))));
            box.Children.Add(MenuItem("\uE8A5", T("SharedFiles"), () => Library(room, "files", T("SharedFiles"))));
            if (dialogTools) box.Children.Add(MenuItem("\uE720", T("VoiceNote"), () => Library(room, "voice", T("VoiceNote"))));
            box.Children.Add(MenuItem("\uE71B", T("SharedLinks"), () => Library(room, "links", T("SharedLinks"))));
        }
        if (room.Str("type") == "saved") return;
        box.Children.Add(Divider(7));
        RoomPreferences(box, room);
        box.Children.Add(Divider(7));
        switch (room.Str("type"))
        {
            case "direct":
                var name = room.Str("avatarName");
                if (!friends.Rows().Any(f => f.Str("username") == name))
                    box.Children.Add(MenuItem("\uE8FA", T("AddContact"), () => Change("friends", Obj(("username", name)))));
                box.Children.Add(MenuItem("\uE8D0", T("BlockUser"), () => Block(name, true), danger: true));
                break;
            case "topic":
                box.Children.Add(Option("\uE716", T("ParentGroup"), () => Open(room.Str("parentId"))));
                goto case "group";
            case "group":
                box.Children.Add(Option("\uE716", T("Members"), () => Members(room)));
                if (room.Str("type") == "group")
                {
                    box.Children.Add(Option("\uE710", T("CreateTopic"), () => NewSpace("topic", id)));
                    foreach (var topic in rooms.Rows().Where(r => r.Str("parentId") == id))
                        box.Children.Add(Option("\uE8F2", Title(topic), () => Open(topic.Id())));
                }
                break;
            case "channel":
                var group = (await api.Call("channels/" + id + "/discussion")).Str("groupId");
                if (group != "" && rooms.Rows().All(r => r.Id() != group))
                    box.Children.Add(Option("\uE716", T("RequestToJoinDiscussion"), async () =>
                    {
                        await api.Call("channels/" + id + "/discussion/join", Obj());
                        await Close();
                        Toast(T("RequestSent"));
                    }));
                if (group != "" && rooms.Rows().Any(r => r.Id() == group))
                    box.Children.Add(Option("\uE716", T("DiscussionGroup"), () => Open(group)));
                var owner = (await api.Call("channels")).Rows().Any(c => c.Id() == id && c.Flag("owner"));
                if (room.Num("channelRights") > 0 || owner)
                    box.Children.Add(Option("\uE713", T("ChannelSettings"), () => ManageChannel(room, owner)));
                if (!owner)
                    box.Children.Add(Option("\uE7E8", T("Unsubscribe"), () => Subscription(id, false)));
                break;
        }
    }

    private async Task Members(JsonObject room)
    {
        var box = Show(T("GroupMembers"));
        string path = "rooms/" + room.Id() + "/";
        bool owner = room.Flag("canManage") && room.Str("type") == "group";
        async Task Update(string name, string operation)
        {
            await api.Call(path + "members", Obj(("username", name.Trim()), ("operation", operation)));
            await Refresh();
            if (operation == "transfer") await Close(); else await Members(room);
        }
        if (owner)
        {
            var person = Input(T("UsernameToInvite"), "", 32);
            box.Children.Add(Row(0, person, Icon("\uE8FA", T("Invite"), () => Update(person.Text, "invite"), Link)));
            if (await api.Call(path + "discussion-requests") is JsonArray requests && requests.Count > 0)
            {
                box.Children.Add(Head(T("JoinRequests")));
                foreach (var request in requests)
                {
                    string who = request!.ToString();
                    box.Children.Add(Row(0, Label(who), Icon("\uE73E", T("Approve"), () => Update(who, "approve_join"), Link),
                        Icon("\uE711", T("Decline"), () => Update(who, "decline_join"), Danger)));
                }
            }
        }
        foreach (var m in (await api.Call(path + "members")).Rows())
        {
            var who = m.Str("name");
            string role = m.Flag("owner") ? T("Owner") : m.Flag("administrator") ? T("Admin") : "";
            if (m.Flag("silenced")) role += "  " + T("Muted");
            box.Children.Add(Option("\uE77B", m.Str("displayName") + "  " + role, () =>
            {
                var panel = Show("@" + who);
                if (user != who) panel.Children.Add(Option("\uE8BD", T("DirectMessage"), () => Direct(who)));
                void Action(string operation, string title, bool critical = false) =>
                    panel.Children.Add(Option("\uE8D7", title, () => critical ? Ask(title + " @" + who + "?", () => Update(who, operation)) : Update(who, operation), danger: critical));
                if (user != who && !m.Flag("owner") && room.Str("type") == "group" && (owner || room.Flag("canModerate") && !m.Flag("administrator")))
                {
                    if (owner)
                    {
                        if (m.Flag("administrator")) Action("demote", T("RemoveAdmin"));
                        else Action("promote", T("MakeAdmin"));
                        Action("transfer", T("TransferGroup"), true);
                    }
                    if (m.Flag("silenced")) Action("unsilence", T("UnmuteMember"));
                    else Action("silence", T("MuteMember"));
                    Action("remove", T("RemoveMember"), true);
                }
                return Task.CompletedTask;
            }, "@" + who));
        }
    }

    private Task Subscription(string id, bool join) => Change("channels/" + id + "/subscription", Obj(("subscribed", join)));
    private async Task Channels()
    {
        var box = Show(T("Channels"));
        foreach (var ch in (await api.Call("channels")).Rows())
        {
            var joined = ch.Flag("subscribed");
            box.Children.Add(Option(joined ? "\uE789" : "\uE710", Title(ch), async () =>
            {
                if (!joined) await Subscription(ch.Id(), true);
                await Open(ch.Id());
            }, joined ? T("Subscribed") : T("Subscribe")));
        }
        box.Children.Add(Option("\uE710", T("NewChannel"), () => NewSpace("channel")));
    }
    private Task ManageChannel(JsonObject room, bool owner)
    {
        string root = "channels/" + room.Id();
        var box = Show(T("ManageChannel"));
        if (Right(room, 16))
        {
            var title = Input(T("Title"), Title(room));
            var sign = Check(T("SignPosts"), room.Flag("signPosts"));
            box.Children.Add(title);
            box.Children.Add(sign);
            box.Children.Add(Primary(T("SaveProfile"), () => Change(root + "/profile", Obj(("title", title.Text), ("signPosts", sign.IsChecked == true)), "PUT")));
        }
        if (Right(room, 64)) box.Children.Add(Option("\uE716", T("LinkDiscussion"), async () =>
        {
            var groups = Show(T("LinkDiscussion"));
            var link = await api.Call(root + "/discussion");
            Task LinkGroup(string? id) => Change(root + "/discussion", Obj(("groupId", id)), "PUT");
            groups.Children.Add(Option("\uE711", T("Unlink"), () => LinkGroup(null)));
            foreach (var group in rooms.Rows().Where(r => r.Str("type") == "group" && r.Flag("canManage")))
                groups.Children.Add(Option(group.Id() == link.Str("groupId") ? "\uE73E" : "\uE716", Title(group), () => LinkGroup(group.Id())));
        }));
        if (Right(room, 32))
        {
            var name = Input(T("SubscriberUsername"), "", 32);
            box.Children.Add(name);
            box.Children.Add(Option("\uE77B", T("RemoveSubscriber"),
                () => Ask(T("RemovePrefix") + name.Text + "?", () => Change(root + "/subscribers/" + Escape(name.Text), Obj(), "DELETE")), danger: true));
        }
        if (owner)
        {
            box.Children.Add(Option("\uE77B", T("AdminRights"), () => Admins(root)));
            box.Children.Add(Option("\uE81C", T("AuditLog"), () => Audit(root)));
            var transfer = Input(T("NewOwner"), "", 32);
            box.Children.Add(transfer);
            box.Children.Add(Option("\uE8AB", T("TransferOwnership"), () => Ask(T("TransferTo") + transfer.Text + "?",
                () => Change(root + "/ownership", Obj(("username", transfer.Text.Trim())), "PUT")), danger: true));
            box.Children.Add(Option("\uE74D", T("DeleteChannel"), () => Ask(T("PermanentlyDeleteChannel"),
                () => Change(root, Obj(), "DELETE")), danger: true));
        }
        return Task.CompletedTask;
    }
    private async Task Admins(string root)
    {
        var box = Show(T("Administrators"));
        Task Edit(string account, long rights)
        {
            var form = Show(T("EditRights"));
            var name = Input(T("Username"), account, 32);
            form.Children.Add(name);
            var labels = T("RightsLabels").Split(',');
            var checks = labels.Select((text, i) => Check(text, (rights & (1 << i)) != 0)).ToArray();
            foreach (var c in checks) form.Children.Add(c);
            form.Children.Add(Primary(T("Save"), () => Change(root + "/admins/" + Escape(name.Text),
                Obj(("rights", checks.Select((c, i) => c.IsChecked == true ? 1 << i : 0).Sum())), "PUT")));
            form.Children.Add(Head(T("ClearAllToRemoveAdministrator")));
            return Task.CompletedTask;
        }
        box.Children.Add(Option("\uE710", T("NewAdministrator"), () => Edit("", 0)));
        foreach (var a in (await api.Call(root + "/admins")).Rows())
            box.Children.Add(Option("\uE77B", a.Str("name"), () => Edit(a.Str("name"), a.Num("rights"))));
    }
    private async Task Audit(string root, long before = 0)
    {
        var box = Show(T("AuditLog"));
        var rows = (await api.Call(root + "/audit" + (before == 0 ? "" : "?before=" + before))).Rows().ToList();
        foreach (var row in rows)
        {
            box.Children.Add(Head(row.Stamp("createdAt") + "  " + row.Str("actor")));
            box.Children.Add(Label(row.Str("action") + "  " + row.Str("detail"), 14, wrap: true));
        }
        if (rows.Count == 50) box.Children.Add(Option("\uE70D", T("Earlier"), () => Audit(root, rows[^1].Num("id"))));
    }
}
