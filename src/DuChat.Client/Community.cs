namespace DuChat.Client;

public sealed partial class MainPage
{
    private static string Display(JsonObject f) => (f.Str("displayName") + "  @" + f.Str("username")).Trim();
    private async Task Contacts()
    {
        var box = Show(T("好友与申请", "Contacts"));
        var name = Input(T("输入要添加的账号", "Username"), "", 32);
        box.Children.Add(Row(0, name, Icon("\uE8FA", T("发送申请", "Add contact"), async () =>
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
            box.Children.Add(Head(state switch { "incoming" => T("收到的申请", "Requests"), "outgoing" => T("等待通过", "Pending"), _ => T("我的好友", "My contacts") }));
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
                    box.Children.Add(Row(0, Label(Display(item)), Icon("\uE73E", T("通过", "Accept"), () => Respond(true), Link),
                        Icon("\uE711", T("拒绝", "Decline"), () => Respond(false), Danger)));
                }
            }
        }
    }

    private async Task Details(JsonObject room)
    {
        var box = Show(Title(room));
        var id = room.Id();
        box.Children.Add(Head(Kind(room)));
        box.Children.Add(Option("\uE721", T("搜索消息", "Search messages"), () => Search(id)));
        void Preference(string key, string glyph, string off, string on)
        {
            bool value = room.Flag(key);
            box.Children.Add(Option(glyph, value ? on : off, () => Change($"rooms/{id}/preference", Obj(("key", key), ("value", !value)))));
        }
        Preference("pinned", "\uE718", T("置顶会话", "Pin chat"), T("取消置顶", "Unpin"));
        Preference("muted", "\uE7ED", T("消息免打扰", "Mute"), T("开启提醒", "Unmute"));
        Preference("archived", "\uE7B8", T("归档", "Archive"), T("移出归档", "Unarchive"));
        switch (room.Str("type"))
        {
            case "direct":
                var name = room.Str("avatarName");
                box.Children.Add(Option("\uE8FA", T("添加好友", "Add contact"), () => Change("friends", Obj(("username", name)))));
                box.Children.Add(Option("\uE8D0", T("屏蔽用户", "Block"), () => Block(name, true), danger: true));
                break;
            case "topic":
                box.Children.Add(Option("\uE716", T("返回群聊", "Parent group"), () => Open(room.Str("parentId"))));
                goto case "group";
            case "group":
                box.Children.Add(Option("\uE716", T("成员与权限", "Members"), () => Members(room)));
                if (room.Str("type") == "group")
                {
                    box.Children.Add(Option("\uE710", T("创建话题", "Create topic"), () => NewSpace("topic", id)));
                    foreach (var topic in rooms.Rows().Where(r => r.Str("parentId") == id))
                        box.Children.Add(Option("\uE8F2", Title(topic), () => Open(topic.Id())));
                }
                break;
            case "channel":
                var group = (await api.Call("channels/" + id + "/discussion")).Str("groupId");
                if (group != "" && rooms.Rows().All(r => r.Id() != group))
                    box.Children.Add(Option("\uE716", T("申请加入讨论组", "Request to join discussion"), async () =>
                    {
                        await api.Call("channels/" + id + "/discussion/join", Obj());
                        await Close();
                        Toast(T("已提交入群申请", "Request sent"));
                    }));
                if (group != "" && rooms.Rows().Any(r => r.Id() == group))
                    box.Children.Add(Option("\uE716", T("打开讨论组", "Discussion group"), () => Open(group)));
                var owner = (await api.Call("channels")).Rows().Any(c => c.Id() == id && c.Flag("owner"));
                if (room.Num("channelRights") > 0 || owner)
                    box.Children.Add(Option("\uE713", T("管理频道", "Channel settings"), () => ManageChannel(room, owner)));
                if (!owner)
                    box.Children.Add(Option("\uE7E8", T("取消订阅", "Unsubscribe"), () => Subscription(id, false)));
                break;
        }
    }

    private async Task Members(JsonObject room)
    {
        var box = Show(T("群成员", "Group members"));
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
            var person = Input(T("邀请成员账号", "Username to invite"), "", 32);
            box.Children.Add(Row(0, person, Icon("\uE8FA", T("邀请", "Invite"), () => Update(person.Text, "invite"), Link)));
            if (await api.Call(path + "discussion-requests") is JsonArray requests && requests.Count > 0)
            {
                box.Children.Add(Head(T("入群申请", "Join requests")));
                foreach (var request in requests)
                {
                    string who = request!.ToString();
                    box.Children.Add(Row(0, Label(who), Icon("\uE73E", T("通过", "Approve"), () => Update(who, "approve_join"), Link),
                        Icon("\uE711", T("拒绝", "Decline"), () => Update(who, "decline_join"), Danger)));
                }
            }
        }
        foreach (var m in (await api.Call(path + "members")).Rows())
        {
            var who = m.Str("name");
            string role = m.Flag("owner") ? T("群主", "Owner") : m.Flag("administrator") ? T("管理员", "Admin") : "";
            if (m.Flag("silenced")) role += "  " + T("已禁言", "Muted");
            box.Children.Add(Option("\uE77B", m.Str("displayName") + "  " + role, () =>
            {
                var panel = Show("@" + who);
                if (user != who) panel.Children.Add(Option("\uE8BD", T("私聊", "Message"), () => Direct(who)));
                void Action(string operation, string title, bool critical = false) =>
                    panel.Children.Add(Option("\uE8D7", title, () => critical ? Ask(title + " @" + who + "?", () => Update(who, operation)) : Update(who, operation), danger: critical));
                if (user != who && !m.Flag("owner") && room.Str("type") == "group" && (owner || room.Flag("canModerate") && !m.Flag("administrator")))
                {
                    if (owner)
                    {
                        if (m.Flag("administrator")) Action("demote", T("撤销管理员", "Remove admin"));
                        else Action("promote", T("设为管理员", "Make admin"));
                        Action("transfer", T("转让群主", "Transfer ownership"), true);
                    }
                    if (m.Flag("silenced")) Action("unsilence", T("解除禁言", "Unmute"));
                    else Action("silence", T("禁言", "Mute member"));
                    Action("remove", T("移出群聊", "Remove member"), true);
                }
                return Task.CompletedTask;
            }, "@" + who));
        }
    }

    private Task Subscription(string id, bool join) => Change("channels/" + id + "/subscription", Obj(("subscribed", join)));
    private async Task Channels()
    {
        var box = Show(T("频道", "Channels"));
        foreach (var ch in (await api.Call("channels")).Rows())
        {
            var joined = ch.Flag("subscribed");
            box.Children.Add(Option(joined ? "\uE789" : "\uE710", Title(ch), async () =>
            {
                if (!joined) await Subscription(ch.Id(), true);
                await Open(ch.Id());
            }, joined ? T("已订阅", "Subscribed") : T("订阅", "Subscribe")));
        }
        box.Children.Add(Option("\uE710", T("新建频道", "New channel"), () => NewSpace("channel")));
    }
    private Task ManageChannel(JsonObject room, bool owner)
    {
        string root = "channels/" + room.Id();
        var box = Show(T("管理频道", "Manage channel"));
        if (Right(room, 16))
        {
            var title = Input(T("名称", "Title"), Title(room));
            var sign = Check(T("署名发布", "Sign posts"), room.Flag("signPosts"));
            box.Children.Add(title);
            box.Children.Add(sign);
            box.Children.Add(Primary(T("保存资料", "Save profile"), () => Change(root + "/profile", Obj(("title", title.Text), ("signPosts", sign.IsChecked == true)), "PUT")));
        }
        if (Right(room, 64)) box.Children.Add(Option("\uE716", T("关联讨论组", "Discussion group"), async () =>
        {
            var groups = Show(T("关联讨论组", "Discussion group"));
            var link = await api.Call(root + "/discussion");
            Task LinkGroup(string? id) => Change(root + "/discussion", Obj(("groupId", id)), "PUT");
            groups.Children.Add(Option("\uE711", T("解除关联", "Unlink"), () => LinkGroup(null)));
            foreach (var group in rooms.Rows().Where(r => r.Str("type") == "group" && r.Flag("canManage")))
                groups.Children.Add(Option(group.Id() == link.Str("groupId") ? "\uE73E" : "\uE716", Title(group), () => LinkGroup(group.Id())));
        }));
        if (Right(room, 32))
        {
            var name = Input(T("订阅者账号", "Subscriber username"), "", 32);
            box.Children.Add(name);
            box.Children.Add(Option("\uE77B", T("移除订阅者", "Remove subscriber"),
                () => Ask(T("移除 ", "Remove ") + name.Text + "?", () => Change(root + "/subscribers/" + Escape(name.Text), Obj(), "DELETE")), danger: true));
        }
        if (owner)
        {
            box.Children.Add(Option("\uE77B", T("管理员权限", "Administrators"), () => Admins(root)));
            box.Children.Add(Option("\uE81C", T("管理日志", "Audit log"), () => Audit(root)));
            var transfer = Input(T("新所有者账号", "New owner"), "", 32);
            box.Children.Add(transfer);
            box.Children.Add(Option("\uE8AB", T("转让所有权", "Transfer ownership"), () => Ask(T("转让给 ", "Transfer to ") + transfer.Text + "?",
                () => Change(root + "/ownership", Obj(("username", transfer.Text.Trim())), "PUT")), danger: true));
            box.Children.Add(Option("\uE74D", T("删除频道", "Delete channel"), () => Ask(T("永久删除频道？", "Permanently delete channel?"),
                () => Change(root, Obj(), "DELETE")), danger: true));
        }
        return Task.CompletedTask;
    }
    private async Task Admins(string root)
    {
        var box = Show(T("管理员", "Administrators"));
        Task Edit(string account, long rights)
        {
            var form = Show(T("编辑权限", "Edit rights"));
            var name = Input(T("账号", "Username"), account, 32);
            form.Children.Add(name);
            var labels = T("发布,编辑,删除,置顶,资料,订阅者,讨论", "Publish,Edit,Delete,Pin,Profile,Subscribers,Discussions").Split(',');
            var checks = labels.Select((text, i) => Check(text, (rights & (1 << i)) != 0)).ToArray();
            foreach (var c in checks) form.Children.Add(c);
            form.Children.Add(Primary(T("保存", "Save"), () => Change(root + "/admins/" + Escape(name.Text),
                Obj(("rights", checks.Select((c, i) => c.IsChecked == true ? 1 << i : 0).Sum())), "PUT")));
            form.Children.Add(Head(T("取消所有勾选将撤销管理员权限", "Clear all to remove administrator")));
            return Task.CompletedTask;
        }
        box.Children.Add(Option("\uE710", T("添加管理员", "New administrator"), () => Edit("", 0)));
        foreach (var a in (await api.Call(root + "/admins")).Rows())
            box.Children.Add(Option("\uE77B", a.Str("name"), () => Edit(a.Str("name"), a.Num("rights"))));
    }
    private async Task Audit(string root, long before = 0)
    {
        var box = Show(T("管理日志", "Audit log"));
        var rows = (await api.Call(root + "/audit" + (before == 0 ? "" : "?before=" + before))).Rows().ToList();
        foreach (var row in rows)
        {
            box.Children.Add(Head(row.Stamp("createdAt") + "  " + row.Str("actor")));
            box.Children.Add(Label(row.Str("action") + "  " + row.Str("detail"), 14, wrap: true));
        }
        if (rows.Count == 50) box.Children.Add(Option("\uE70D", T("更早", "Earlier"), () => Audit(root, rows[^1].Num("id"))));
    }
}
