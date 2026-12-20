namespace DuChat.Client;

public sealed partial class MainPage
{
    private Task Settings()
    {
        var searchButton = Icon("\uE721", T("Search"), SettingsList);
        var box = Show(T("Settings"), dense: true, tools: [searchButton, Icon("\uE712", T("More"), Advanced)]);
        var info = Stack(2, Label(AccountName, 17, Ink, true), Label("@" + user, 14, Link),
            Label(api.Origin.Authority, 13, Soft));
        var profile = Row(1, AccountAvatar(72), info, Icon("\uED14", T("ProfileQR"), AccountCode, Link));
        profile.ColumnSpacing = 16;
        box.Children.Add(Tap(profile, Profile, 22, 10, radius: 0));
        box.Children.Add(Divider(7));
        AddSettings(box, "");
        if (!OperatingSystem.IsAndroid() && FrameArea.ActualWidth >= 760) ScaleOptions(box);
        return Task.CompletedTask;
    }

    private async Task AccountCode()
    {
        var panel = Show(T("ProfileQR"), back: Settings);
        string handle = "@" + user;
        using var matrix = QRCoder.QRCodeGenerator.GenerateQrCode(handle, QRCoder.QRCodeGenerator.ECCLevel.M);
        using var qr = new QRCoder.PngByteQRCode(matrix);
        using var stream = new MemoryStream(qr.GetGraphic(10));
        var bitmap = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage();
        await bitmap.SetSourceAsync(stream.AsRandomAccessStream());
        var image = new Image { Source = bitmap, Width = 216, Height = 216 };
        panel.Children.Add(Box(image, "FFFFFF", 12, 4, 4));
        var name = Label(handle, 17, Link, true);
        name.HorizontalAlignment = HorizontalAlignment.Center;
        panel.Children.Add(name);
        panel.Children.Add(Primary(T("Copy"), () =>
        {
            var data = new Windows.ApplicationModel.DataTransfer.DataPackage();
            data.SetText(handle);
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(data);
            return Settings();
        }));
    }

    private void ScaleOptions(StackPanel box)
    {
        box.Children.Add(Divider(7));
        var value = Label(Zoom + "%", 14, Link);
        var slider = new Slider { Minimum = 100, Maximum = 150, StepFrequency = 5, Value = Zoom };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(slider, T("Scale"));
        var line = Row(0, slider, value);
        line.ColumnSpacing = 10;
        line.Margin = new(22, 0, 22, 6);
        var reset = MenuItem("\uE772", T("Scale"), () => { slider.Value = 100; return Task.CompletedTask; }, T("ResetZoom"));
        box.Children.Add(reset);
        box.Children.Add(line);
        var delay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(320) };
        slider.ValueChanged += (_, e) =>
        {
            value.Text = (int)e.NewValue + "%";
            delay.Stop();
            delay.Start();
        };
        delay.Tick += (_, _) =>
        {
            delay.Stop();
            prefs["zoom"] = (int)slider.Value;
            Layout();
            var viewer = sheetScroll;
            if (slider.IsLoaded && viewer != null)
                DispatcherQueue.TryEnqueue(() => viewer.ChangeView(null, viewer.ScrollableHeight, null, true));
            _ = Run(() => Device.Save("preferences", prefs.ToJsonString()));
        };
    }

    private Task SettingsList()
    {
        var box = Show(T("Settings"), back: Settings, dense: true);
        var query = Input(T("Search"));
        query.Margin = new(16, 10, 16, 8);
        var results = Stack(0);
        box.Children.Add(query);
        box.Children.Add(results);
        AddSettings(results, "");
        query.TextChanged += (_, _) => { results.Children.Clear(); AddSettings(results, query.Text.Trim()); };
        query.Loaded += (_, _) => query.Focus(FocusState.Programmatic);
        return Task.CompletedTask;
    }

    private void AddSettings(StackPanel box, string query)
    {
        void Add(string icon, string text, Func<Task> action, string? hint = null)
        {
            if (text.Contains(query, StringComparison.OrdinalIgnoreCase))
                box.Children.Add(MenuItem(icon, text, action, hint));
        }
        Add("\uE77B", T("MyAccount"), Profile);
        Add("\uEA8F", T("AlertsSounds"), Notifications);
        Add("\uE72E", T("PrivacyAndSecurity"), Privacy);
        Add("\uE8BD", T("ChatSettings"), Appearance);
        Add("\uE8B7", T("ChatFolders"), Folders);
        Add("\uE713", T("Advanced"), Advanced);
        Add("\uE772", T("Devices"), Devices);
        Add("\uE774", T("Language"), ChooseLanguage, LanguageName);
        if (!OperatingSystem.IsAndroid()) Add("\uE765", T("Keyboard"), KeyboardHelp);
        if (query.Length > 0)
        {
            Add("\uE790", T("Theme"), Appearance);
            Add("\uE716", T("QuickActions"), QuickActionSettings);
            if (chatActions) Add("\uE7B8", T("ArchiveSettings"), ArchiveSettings);
            Add("\uE91B", T("ChatBackground"), Appearance);
            Add("\uE7B8", T("Archived"), () => FilterChats("", true));
            Add("\uE72C", T("Sync"), SyncNow);
        }
        if (box.Children.Count == 0) box.Children.Add(Head(T("NoMatches")));
    }

    private async Task SyncNow()
    {
        await Close();
        await Refresh(true);
        await Drain();
    }

    private Task Advanced()
    {
        var box = Show(T("Advanced"), back: Settings);
        box.Children.Add(Option("\uE72C", T("Sync"), SyncNow, api.Origin.Authority));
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
        var box = Show(T("MyProfile"), back: Settings);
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
        var box = Show(T("PrivacyAndSecurity"), back: Settings);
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
        var box = Show(T("BlockedAccounts"), back: Privacy);
        var name = Input(T("BlockedUsername"), "", 32);
        box.Children.Add(Row(0, name, Icon("\uE710", T("Block"), () => Block(name.Text, true))));
        foreach (var entry in (await api.Call("settings/blocks")).Rows())
            box.Children.Add(Option("\uE711", Display(entry), () => Block(entry.Str("username"), false), T("Unblock")));
    }
    private async Task Devices()
    {
        var box = Show(T("Devices"), back: Settings);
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
        var box = Show(T("Folders"), back: Settings);
        box.Children.Add(Option("\uE710", T("NewFolder"), () => EditFolder(null)));
        foreach (var item in settings["folders"].Rows())
            box.Children.Add(Option("\uE8B7", item.Str("name"), () => EditFolder(item)));
        return Task.CompletedTask;
    }
    private Task EditFolder(JsonObject? item, string? initialRoom = null)
    {
        var box = Show(T("EditFolder"), back: Folders);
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
        foreach (var r in Chats)
        {
            bool In(string key) => item?[key] is JsonArray ids && ids.Any(id => id?.ToString() == r.Id());
            var include = Check(T("Include"), In("include") || r.Id() == initialRoom);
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
        var box = Show(T("Notifications"), back: Settings);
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
            Toast(Title(room) + " · " + (!config.Flag("preview") ? T("NewMessage") : room.Flag("lastVoice") ? T("VoiceNote") : room.Str("preview")));
            if (config.Flag("sound") && !room.Flag("lastSilent")) Device.Notify();
            break;
        }
    }
}
