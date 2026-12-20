namespace DuChat.Client;

public sealed partial class MainPage
{
    private Task Settings()
    {
        var box = Show(T("Settings"));
        box.Children.Add(Option("\uE77B", T("MyProfile"), Profile, "@" + user));
        box.Children.Add(Option("\uE790", T("AppearanceAndLanguage"), Appearance));
        box.Children.Add(Option("\uE8B7", T("ChatFolders"), Folders));
        box.Children.Add(Option("\uE7F4", T("Notifications"), Notifications));
        box.Children.Add(Option("\uE72E", T("PrivacyAndSecurity"), Privacy));
        box.Children.Add(Option("\uE772", T("Devices"), Devices));
        box.Children.Add(Option("\uE8AB", T("LogOut"), () => Ask(outbox.Count == 0 ? T("SignOut")
            : T("DiscardPendingMessagesAndLogOut"), async () =>
        {
            await api.Call("logout", Obj());
            await Reset();
        }), danger: true));
        return Task.CompletedTask;
    }
    private Task Profile()
    {
        var p = settings["profile"];
        var box = Show(T("MyProfile"));
        var name = Input(T("DisplayName"), p.Str("displayName"), 60);
        var bio = Input(T("Bio"), p.Str("bio"), 240);
        bio.TextWrapping = TextWrapping.Wrap;
        box.Children.Add(Avatar(Obj(("title", user), ("avatarName", user), ("avatarVersion", p.Str("avatarVersion"))), 80));
        box.Children.Add(Option("\uEB9F", T("UploadAvatar"), async () =>
        {
            if (await Pick(true) is not { } file) return;
            await api.Upload(file.Name, file.Data);
            await Refresh(true);
            await Profile();
        }, "JPEG / PNG / WebP · 1 MiB"));
        if (p.Str("avatarVersion") != "") box.Children.Add(Option("\uE74D", T("ClearAvatar"), () => Change("settings/avatar/remove", Obj())));
        box.Children.Add(name);
        box.Children.Add(bio);
        box.Children.Add(Primary(T("Save"), () => Change("settings/profile", Obj(("displayName", name.Text), ("bio", bio.Text)))));
        box.Children.Add(Head(T("LoginName")));
        var account = Input(T("Username"), user, 32);
        box.Children.Add(account);
        box.Children.Add(Option("\uE70F", T("ChangeUsername"),
            () => Ask(T("ChangeUsernameTo") + account.Text + "?", () => Change("settings/username", Obj(("username", account.Text.Trim()))))));
        return Task.CompletedTask;
    }

    private Task Privacy()
    {
        var box = Show(T("PrivacyAndSecurity"));
        var invites = Check(T("AllowGroupInvites"), settings["privacy"].Flag("groupInvites"));
        box.Children.Add(invites);
        box.Children.Add(Primary(T("Save"), () => Change("settings/privacy", Obj(("groupInvites", invites.IsChecked == true)))));
        box.Children.Add(Option("\uE8D0", T("BlockedAccounts"), Blocks));
        box.Children.Add(Head(T("ChangingYourPasswordLogsOutOtherDevices")));
        var current = Secret(T("CurrentPassword"));
        var next = Secret(T("NewPassword10Characters"));
        box.Children.Add(current);
        box.Children.Add(next);
        box.Children.Add(Primary(T("ChangePassword"), () => Change("settings/password", Obj(("current", current.Password), ("newPassword", next.Password)))));
        return Task.CompletedTask;
    }
    private Task Block(string name, bool value) => Ask((value ? T("BlockPrefix") : T("UnblockPrefix")) + name + "?",
        () => Change("settings/blocks", Obj(("username", name.Trim()), ("blocked", value))));
    private async Task Blocks()
    {
        var box = Show(T("BlockedAccounts"));
        var name = Input(T("BlockedUsername"), "", 32);
        box.Children.Add(Row(0, name, Icon("\uE710", T("Block"), () => Block(name.Text, true))));
        foreach (var entry in (await api.Call("settings/blocks")).Rows())
            box.Children.Add(Option("\uE711", Display(entry), () => Block(entry.Str("username"), false), T("Unblock")));
    }
    private async Task Devices()
    {
        var box = Show(T("Devices"));
        box.Children.Add(Option("\uE8AB", T("SignOutOtherDevices"), () => Ask(T("RevokeAllOtherSessions"),
            () => Change("settings/devices/revoke-others", Obj())), danger: true));
        foreach (var entry in (await api.Call("settings/devices")).Rows())
        {
            var current = entry.Flag("current");
            box.Children.Add(Option(current ? "\uE73E" : "\uE772", entry.Str("agent"), () => current ? Task.CompletedTask :
                Ask(T("RevokeThisDevice"), () => Change("settings/devices/revoke", Obj(("id", entry.Id())))),
                (current ? T("Current") : T("Revoke")) + " · " + entry.Stamp("created")));
        }
    }

    private Task Folders()
    {
        var box = Show(T("Folders"));
        box.Children.Add(Option("\uE710", T("NewFolder"), () => EditFolder(null)));
        foreach (var item in settings["folders"].Rows())
            box.Children.Add(Option("\uE8B7", item.Str("name"), () => EditFolder(item)));
        return Task.CompletedTask;
    }
    private Task EditFolder(JsonObject? item)
    {
        var box = Show(T("EditFolder"));
        var name = Input(T("Name"), item.Str("name"), 30);
        box.Children.Add(name);
        string[] kinds = ["all", "unread", "direct", "group", "channel"];
        var select = new ComboBox { FontFamily = Face, HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var label in T("FolderKinds").Split(',')) select.Items.Add(label);
        select.SelectedIndex = Math.Max(0, Array.IndexOf(kinds, item.Str("kind")));
        box.Children.Add(select);
        var entries = new Dictionary<string, (CheckBox include, CheckBox exclude)>();
        Task Save(bool remove)
        {
            var array = (JsonArray)settings["folders"]!.DeepClone();
            int index = settings["folders"].Rows().ToList().FindIndex(f => f.Str("name") == item.Str("name"));
            if (index >= 0) array.RemoveAt(index);
            if (!remove)
            {
                var updated = Obj(("name", name.Text.Trim()), ("kind", kinds[select.SelectedIndex]),
                    ("include", Strings(entries.Where(x => x.Value.include.IsChecked == true).Select(x => x.Key))),
                    ("exclude", Strings(entries.Where(x => x.Value.exclude.IsChecked == true).Select(x => x.Key))));
                array.Insert(index < 0 ? array.Count : index, updated);
            }
            folder = "";
            return Change("settings/folders", array);
        }
        box.Children.Add(Primary(T("Save"), () => Save(false)));
        if (item != null) box.Children.Add(Option("\uE74D", T("RemoveFolder"), () => Ask(T("ConfirmRemoveFolder"), () => Save(true)), danger: true));
        box.Children.Add(Head(T("Exceptions")));
        foreach (var r in rooms.Rows())
        {
            bool In(string key) => item?[key] is JsonArray ids && ids.Any(id => id?.ToString() == r.Id());
            var include = Check(T("Include"), In("include"));
            var exclude = Check(T("Exclude"), In("exclude"));
            exclude.Checked += (_, _) => include.IsChecked = false;
            include.Checked += (_, _) => exclude.IsChecked = false;
            entries[r.Id()] = (include, exclude);
            box.Children.Add(Row(0, Label(Title(r)), include, exclude));
        }
        return Task.CompletedTask;
    }

    private async Task Notifications()
    {
        var box = Show(T("Notifications"));
        string[] keys = ["direct", "groups", "channels", "preview", "sound"];
        var labels = T("NotificationLabels").Split(',');
        var checks = keys.Select((k, i) => Check(labels[i], settings["notifications"].Flag(k))).ToArray();
        foreach (var check in checks) box.Children.Add(check);
        box.Children.Add(Primary(T("Save"), () =>
        {
            var data = Obj();
            for (int i = 0; i < keys.Length; i++) data[keys[i]] = checks[i].IsChecked == true;
            return Change("settings/notifications", data);
        }));
#if __WASM__
        var info=await api.Call("settings/push");
        bool enabled=info.Flag("subscribed");
        box.Children.Add(Option("\uE7F4",enabled ? T("DisableWebPush") : T("EnableWebPush"),async () =>
        {
            var sub=await Device.Push(enabled ? "" : info.Str("publicKey"));
            if(!enabled && sub=="") { Toast(T("AllowNotificationsFirst")); return; }
            var data=Parse(sub);
            data["language"]=TextCatalog.PushLanguage;
            await Change(enabled ? "settings/push/remove":"settings/push",data);
        }));
#elif __ANDROID__
        bool enabled=await Device.Read("push")==scope;
        box.Children.Add(Option("\uE7F4",enabled ? T("DisableAndroidPush") : T("EnableAndroidPush"),async () =>
        {
            await Droid.PushService.Configure(api,scope,!enabled);
            await Close();
        }));
#else
        await Task.CompletedTask;
#endif
    }
    private void NotifyChanges(JsonNode previous, JsonNode next)
    {
        var config = settings["notifications"];
        foreach (var room in next.Rows())
        {
            var key = room.Str("type") switch { "direct" => "direct", "channel" => "channels", _ => "groups" };
            if (room.Flag("muted") || !config.Flag(key) || room.Num("unread") == 0 || (active && selected == room.Id())) continue;
            var old = previous.Rows().FirstOrDefault(r => r.Id() == room.Id());
            if (room.Num("latest") <= old.Num("latest")) continue;
            Toast(Title(room) + " · " + (config.Flag("preview") ? room.Str("preview") : T("NewMessage")));
            if (config.Flag("sound")) Device.Notify();
            break;
        }
    }
}
