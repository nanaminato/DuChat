namespace DuChat.Client;

public sealed partial class MainPage
{
    private Task Subscription(string id, bool join) => Change("channels/" + id + "/subscription", Obj(("subscribed", join)));

    private Task ManageChannel(JsonObject room, bool owner)
    {
        string root = "channels/" + room.Id();
        var box = Show(T("ManageChannel"));
        if (Right(room, 16))
        {
            var title = Input(T("ChannelName"), Title(room));
            var about = ChannelDescription(room.Str("description"));
            var sign = Check(T("SignPosts"), room.Flag("signPosts"));
            box.Children.Add(title);
            if (spaceProfiles) box.Children.Add(about);
            box.Children.Add(sign);
            box.Children.Add(Primary(T("SaveProfile"), async () =>
            {
                var data = Obj(("title", title.Text.Trim()), ("signPosts", sign.IsChecked == true));
                if (spaceProfiles) data["description"] = about.Text.Trim();
                await Change(root + "/profile", data, "PUT");
                if (Room is { } current && current.Id() == room.Id()) await Details(current);
            }));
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
