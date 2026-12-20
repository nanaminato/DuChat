namespace DuChat.Client;

public sealed partial class MainPage
{
    private Task Settings()
    {
        var box = Show(T("设置", "Settings"));
        box.Children.Add(Option("\uE77B", T("个人资料", "My profile"), Profile, "@" + user));
        box.Children.Add(Option("\uE790", T("外观与语言", "Appearance and language"), Appearance));
        box.Children.Add(Option("\uE8B7", T("聊天文件夹", "Chat folders"), Folders));
        box.Children.Add(Option("\uE7F4", T("消息通知", "Notifications"), Notifications));
        box.Children.Add(Option("\uE72E", T("隐私与安全", "Privacy and security"), Privacy));
        box.Children.Add(Option("\uE772", T("已登录设备", "Devices"), Devices));
        box.Children.Add(Option("\uE8AB", T("退出登录", "Log out"), () => Ask(outbox.Count == 0 ? T("退出当前账号？", "Sign out?")
            : T("退出会清除未发送的消息，确认退出？", "Discard pending messages and log out?"), async () =>
        {
            await api.Call("logout", Obj());
            await Reset();
        }), danger: true));
        return Task.CompletedTask;
    }
    private Task Profile()
    {
        var p = settings["profile"];
        var box = Show(T("个人资料", "My profile"));
        var name = Input(T("显示名称", "Display name"), p.Str("displayName"), 60);
        var bio = Input(T("简介", "Bio"), p.Str("bio"), 240);
        bio.TextWrapping = TextWrapping.Wrap;
        box.Children.Add(Avatar(Obj(("title", user), ("avatarName", user), ("avatarVersion", p.Str("avatarVersion"))), 80));
        box.Children.Add(Option("\uEB9F", T("上传头像", "Upload avatar"), async () =>
        {
            if (await Pick(true) is not { } file) return;
            await api.Upload(file.Name, file.Data);
            await Refresh(true);
            await Profile();
        }, "JPEG / PNG / WebP · 1 MiB"));
        if (p.Str("avatarVersion") != "") box.Children.Add(Option("\uE74D", T("移除头像", "Clear avatar"), () => Change("settings/avatar/remove", Obj())));
        box.Children.Add(name);
        box.Children.Add(bio);
        box.Children.Add(Primary(T("保存", "Save"), () => Change("settings/profile", Obj(("displayName", name.Text), ("bio", bio.Text)))));
        box.Children.Add(Head(T("登录账号", "Username")));
        var account = Input(T("账号", "Username"), user, 32);
        box.Children.Add(account);
        box.Children.Add(Option("\uE70F", T("修改账号", "Change username"),
            () => Ask(T("更改登录账号为 ", "Change username to ") + account.Text + "?", () => Change("settings/username", Obj(("username", account.Text.Trim()))))));
        return Task.CompletedTask;
    }

    private Task Appearance()
    {
        var box = Show(T("外观与语言", "Appearance and language"));
        async Task Save(string key, JsonNode value)
        {
            prefs[key] = value;
            await Device.Save("preferences", prefs.ToJsonString());
            ApplyTheme();
            await Appearance();
        }
        foreach (var mode in new[] { ("", "系统", "System"), ("light", "浅色", "Light"), ("dark", "深色", "Dark") })
            box.Children.Add(Option(prefs.Str("mode") == mode.Item1 ? "\uE73E" : "\uE793", T(mode.Item2, mode.Item3), () => Save("mode", mode.Item1)));
        box.Children.Add(Option("\uE774", T("English", "简体中文"), () => Save("english", !English)));
        void Colors(string key, params string[] colors)
        {
            var row = Across(10);
            foreach (var color in colors)
                row.Children.Add(Icon(prefs.Str(key) == color ? "\uE73E" : "\uE790", color, () => Save(key, color), key == "wall" ? "354D62" : "FFFFFF", color));
            box.Children.Add(row);
        }
        box.Children.Add(Head(T("主题色", "Accent")));
        Colors("accent", "2996D4", "147F7A", "785ACA", "C14E68", "3770BC");
        box.Children.Add(Option("\uE91B", prefs.Flag("plain") ? T("显示背景图案", "Show pattern") : T("使用纯色背景", "Plain background"),
            () => Save("plain", !prefs.Flag("plain"))));
        box.Children.Add(Head(T("浅色聊天背景", "Light chat background")));
        Colors("wall", "DCECF3", "DFEDDE", "EFE9DD", "EBE4F7", "F1E2E6");
        return Task.CompletedTask;
    }

    private Task Privacy()
    {
        var box = Show(T("隐私与安全", "Privacy and security"));
        var invites = Check(T("允许其他人邀请我加入群组", "Allow group invites"), settings["privacy"].Flag("groupInvites"));
        box.Children.Add(invites);
        box.Children.Add(Primary(T("保存", "Save"), () => Change("settings/privacy", Obj(("groupInvites", invites.IsChecked == true)))));
        box.Children.Add(Option("\uE8D0", T("屏蔽名单", "Blocked accounts"), Blocks));
        box.Children.Add(Head(T("修改密码后其他设备将退出", "Changing your password logs out other devices")));
        var current = Secret(T("当前密码", "Current password"));
        var next = Secret(T("新密码，至少 10 位", "New password, 10+ characters"));
        box.Children.Add(current);
        box.Children.Add(next);
        box.Children.Add(Primary(T("修改密码", "Change password"), () => Change("settings/password", Obj(("current", current.Password), ("newPassword", next.Password)))));
        return Task.CompletedTask;
    }
    private Task Block(string name, bool value) => Ask((value ? T("屏蔽 ", "Block ") : T("取消屏蔽 ", "Unblock ")) + name + "?",
        () => Change("settings/blocks", Obj(("username", name.Trim()), ("blocked", value))));
    private async Task Blocks()
    {
        var box = Show(T("屏蔽名单", "Blocked accounts"));
        var name = Input(T("屏蔽账号", "Username"), "", 32);
        box.Children.Add(Row(0, name, Icon("\uE710", T("屏蔽", "Block"), () => Block(name.Text, true))));
        foreach (var entry in (await api.Call("settings/blocks")).Rows())
            box.Children.Add(Option("\uE711", Display(entry), () => Block(entry.Str("username"), false), T("取消屏蔽", "Unblock")));
    }
    private async Task Devices()
    {
        var box = Show(T("已登录设备", "Devices"));
        box.Children.Add(Option("\uE8AB", T("退出其他设备", "Sign out other devices"), () => Ask(T("退出其他所有设备？", "Revoke all other sessions?"),
            () => Change("settings/devices/revoke-others", Obj())), danger: true));
        foreach (var entry in (await api.Call("settings/devices")).Rows())
        {
            var current = entry.Flag("current");
            box.Children.Add(Option(current ? "\uE73E" : "\uE772", entry.Str("agent"), () => current ? Task.CompletedTask :
                Ask(T("撤销这个设备的登录？", "Revoke this device?"), () => Change("settings/devices/revoke", Obj(("id", entry.Id())))),
                (current ? T("当前设备", "Current") : T("点击撤销", "Revoke")) + " · " + entry.Stamp("created")));
        }
    }

    private Task Folders()
    {
        var box = Show(T("聊天文件夹", "Folders"));
        box.Children.Add(Option("\uE710", T("新建文件夹", "New folder"), () => EditFolder(null)));
        foreach (var item in settings["folders"].Rows())
            box.Children.Add(Option("\uE8B7", item.Str("name"), () => EditFolder(item)));
        return Task.CompletedTask;
    }
    private Task EditFolder(JsonObject? item)
    {
        var box = Show(T("编辑文件夹", "Edit folder"));
        var name = Input(T("名称", "Name"), item.Str("name"), 30);
        box.Children.Add(name);
        string[] kinds = ["all", "unread", "direct", "group", "channel"];
        var select = new ComboBox { FontFamily = Face, HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var label in T("全部,未读,私聊,群组,频道", "All,Unread,Direct,Groups,Channels").Split(',')) select.Items.Add(label);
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
        box.Children.Add(Primary(T("保存", "Save"), () => Save(false)));
        if (item != null) box.Children.Add(Option("\uE74D", T("删除文件夹", "Remove folder"), () => Ask(T("删除文件夹？", "Remove folder?"), () => Save(true)), danger: true));
        box.Children.Add(Head(T("自定义范围", "Exceptions")));
        foreach (var r in rooms.Rows())
        {
            bool In(string key) => item?[key] is JsonArray ids && ids.Any(id => id?.ToString() == r.Id());
            var include = Check(T("加入", "Include"), In("include"));
            var exclude = Check(T("排除", "Exclude"), In("exclude"));
            exclude.Checked += (_, _) => include.IsChecked = false;
            include.Checked += (_, _) => exclude.IsChecked = false;
            entries[r.Id()] = (include, exclude);
            box.Children.Add(Row(0, Label(Title(r)), include, exclude));
        }
        return Task.CompletedTask;
    }

    private async Task Notifications()
    {
        var box = Show(T("消息通知", "Notifications"));
        string[] keys = ["direct", "groups", "channels", "preview", "sound"];
        var labels = T("私聊,群消息,频道,显示消息预览,声音", "Direct messages,Groups,Channels,Preview,Sound").Split(',');
        var checks = keys.Select((k, i) => Check(labels[i], settings["notifications"].Flag(k))).ToArray();
        foreach (var check in checks) box.Children.Add(check);
        box.Children.Add(Primary(T("保存", "Save"), () =>
        {
            var data = Obj();
            for (int i = 0; i < keys.Length; i++) data[keys[i]] = checks[i].IsChecked == true;
            return Change("settings/notifications", data);
        }));
#if __WASM__
        var info=await api.Call("settings/push");
        bool enabled=info.Flag("subscribed");
        box.Children.Add(Option("\uE7F4",enabled ? T("关闭网页推送","Disable Web Push") : T("开启网页推送","Enable Web Push"),async () =>
        {
            var sub=await Device.Push(enabled ? "" : info.Str("publicKey"));
            if(!enabled && sub=="") { Toast(T("请允许浏览器通知","Allow notifications first")); return; }
            var data=Parse(sub);
            data["language"]=English ? "en":"zh";
            await Change(enabled ? "settings/push/remove":"settings/push",data);
        }));
#elif __ANDROID__
        bool enabled=await Device.Read("push")==scope;
        box.Children.Add(Option("\uE7F4",enabled ? T("关闭安卓推送","Disable Android push") : T("开启安卓推送","Enable Android push"),async () =>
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
            Toast(Title(room) + " · " + (config.Flag("preview") ? room.Str("preview") : T("新消息", "New message")));
            if (config.Flag("sound")) Device.Notify();
            break;
        }
    }
}
