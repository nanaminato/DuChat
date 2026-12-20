namespace DuChat.Client;

public sealed partial class MainPage
{
    private static string Display(JsonObject f) => (f.Str("displayName") + "  @" + f.Str("username")).Trim();

    private async Task Details(JsonObject room)
    {
        var id = room.Id();
        var box = selected == id ? Panel(InfoTitle(room)) : Show(InfoTitle(room), dense: true);
        var source = api;
        var identity = Stack(0);
        box.Children.Add(identity);
        DrawIdentity(identity, room, null);
        JsonNode? info = roomInfo ? await source.Call($"rooms/{id}/info") : null;
        if (!signedIn || source != api) return;
        if (info != null)
        {
            if (info.Flag("blocked") && dismissedContacts.Add(id) && selected == id) DrawHeader();
            DrawIdentity(identity, room, info);
        }
        AddSharedItems(box, room, info);
        switch (room.Str("type"))
        {
            case "direct":
                ContactActions(box, room, info);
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
                var owner = extended ? room.Flag("channelOwner") : (await api.Call("channels")).Rows().Any(c => c.Id() == id && c.Flag("owner"));
                if (room.Num("channelRights") > 0 || owner)
                    box.Children.Add(Option("\uE713", T("ChannelSettings"), () => ManageChannel(room, owner)));
                if (!owner)
                    box.Children.Add(Option("\uE7E8", T("Unsubscribe"), () => Subscription(id, false)));
                break;
        }
    }

    private async Task Members(JsonObject room)
    {
        var box = Show(T("GroupMembers"), back: () => Details(room));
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
                var panel = Show("@" + who, back: () => Members(room));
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

    private Task ManagePhoto(JsonObject room)
    {
        var box = Show(T("UploadAvatar"), back: () => Details(room));
        var source = api;
        async Task Save(byte[]? data)
        {
            if (source != api || !signedIn) return;
            await Change($"rooms/{room.Id()}/avatar", Obj(("picture", data == null ? null : Convert.ToBase64String(data))), "PUT");
            if (api == source && Room is { } current && current.Id() == room.Id()) await Details(current);
        }
        box.Children.Add(Option("\uE91B", T("UploadAvatar"), async () =>
        {
            var page = sheetScroll;
            if (await Pick(true) is not { } file || page != sheetScroll) return;
            using var encoded = SkiaSharp.SKData.CreateCopy(file.Data);
            using var codec = SkiaSharp.SKCodec.Create(encoded);
            if (codec == null || (long)codec.Info.Width * codec.Info.Height > 32000000 ||
                codec.EncodedFormat is not (SkiaSharp.SKEncodedImageFormat.Png or SkiaSharp.SKEncodedImageFormat.Jpeg or SkiaSharp.SKEncodedImageFormat.Webp))
                throw new InvalidDataException(T("InvalidAvatar"));
            await Save(file.Data);
        }, "PNG / JPEG / WebP · 1 MiB"));
        if (room.Str("avatarVersion") != "")
            box.Children.Add(Option("\uE74D", T("ClearAvatar"), () => Ask(T("ClearAvatar") + "?", () => Save(null)), danger: true));
        return Task.CompletedTask;
    }
}
