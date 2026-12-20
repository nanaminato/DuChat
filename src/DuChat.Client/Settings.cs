namespace DuChat.Client;

public sealed partial class MainPage
{
    private bool CanScale => !OperatingSystem.IsAndroid() && FrameArea.ActualWidth >= 760;
    private bool homeHadScale;
    private Task Settings()
    {
        var box = settingsHome = SettingsPage(T("Settings"), null,
            Icon("\uE721", T("Search"), SettingsList), Icon("\uE712", T("AccountMenu"), AccountMenu));
        var info = Stack(2, Label(AccountName, 17, Ink, true), Label("@" + user, 14, Link),
            Label(api.Origin.Authority, 13, Soft));
        var identity = Row(1, AccountAvatar(72), info);
        identity.ColumnSpacing = 17;
        var code = Icon("\uED14", T("ProfileQR"), AccountCode, Link);
        code.Margin = new(0, 0, 13, 0);
        box.Children.Add(Row(0, Tap(identity, Profile, 22, 11, radius: 0), code));
        box.Children.Add(Divider(7));
        AddSettings(box, "");
        homeHadScale = CanScale;
        if (homeHadScale) ScaleOptions(box);
        box.Children.Add(Divider(7));
        box.Children.Add(MenuItem("\uE765", T("ShortcutsGestures"), () => KeyboardHelp(Settings)));
        box.Children.Add(MenuItem("\uE946", T("AboutApp"), AboutApp));
        return Task.CompletedTask;
    }

    private Task AccountMenu()
    {
        if (settingsHome == null) return Settings();
        var layer = new Grid();
        var backdrop = new Border { Background = Paint("17000000") };
        var box = Stack(0);
        box.Padding = new(0, 4, 0, 4);
        var popup = Box(box, Paper, 9);
        popup.BorderBrush = Paint(Line);
        popup.BorderThickness = new(1);
        popup.Width = Math.Min(242, UiWidth - 20);
        popup.VerticalAlignment = VerticalAlignment.Top;
        popup.HorizontalAlignment = HorizontalAlignment.Right;
        popup.Margin = new(0, 44, 12, 0);
        layer.Children.Add(backdrop);
        layer.Children.Add(popup);
        Sheet.Children.Add(layer);
        Task Dismiss()
        {
            Sheet.Children.Remove(layer);
            sheetBack = null;
            return Task.CompletedTask;
        }
        backdrop.Tapped += (_, e) => { e.Handled = true; _ = Dismiss(); };
        sheetBack = Dismiss;
        box.Children.Add(MenuItem("\uE70F", T("EditProfile"), Profile));
        box.Children.Add(MenuItem("\uED14", T("ProfileQR"), AccountCode));
        box.Children.Add(MenuItem("\uE772", T("Devices"), Devices));
        box.Children.Add(Divider());
        box.Children.Add(MenuItem("\uE8AB", T("LogOut"), ConfirmLogout, danger: true));
        return Task.CompletedTask;
    }

    private Task ConfirmLogout() => Ask(outbox.Count == 0 ? T("SignOut") : T("DiscardPendingMessagesAndLogOut"), async () =>
    {
        await api.Call("logout", Obj());
        await Reset();
    });

    private Task AboutApp()
    {
        var box = Show(T("AboutApp"), back: Settings);
        var version = typeof(App).Assembly.GetName().Version?.ToString(3);
        box.Children.Add(Label("DuChat  " + version, 19, Ink, true));
        box.Children.Add(Label("Uno Platform 7 · " + (OperatingSystem.IsAndroid() ? "Android" :
            OperatingSystem.IsBrowser() ? "Web" : "Windows"), 14, Soft));
        box.Children.Add(Divider());
        box.Children.Add(Label(api.Origin.Authority, 14, Link));
        box.Children.Add(Label(T("FileSize"), 14, Soft, wrap: true));
        return Task.CompletedTask;
    }

    private Task AccountCode() => HandleCode(user, Settings);

    private async Task HandleCode(string username, Func<Task> back)
    {
        var panel = Show(T("ProfileQR"), back: back);
        string handle = "@" + username;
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
            return back();
        }));
    }

    private void ScaleOptions(StackPanel box)
    {
        box.Children.Add(Divider(7));
        bool auto = !prefs.Flag("manualScale") && Zoom == 100;
        var value = Label(Zoom + "%", 14, Link);
        var slider = new Slider { Minimum = 80, Maximum = 150, StepFrequency = 5, Value = Zoom };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(slider, T("Scale"));
        var delay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(280) };
        bool updatingScale = false;
        var mode = SwitchRow(box, T("DefaultScale"), auto, async enabled =>
        {
            if (updatingScale) return;
            delay.Stop();
            prefs["manualScale"] = !enabled;
            updatingScale = true;
            int restore = (int)prefs.Num("lastScale");
            slider.Value = enabled ? 100 : restore is >= 80 and <= 150 ? restore : 100;
            updatingScale = false;
            prefs["zoom"] = (int)slider.Value;
            Layout();
            await StorePrefs();
        }, "\uE7F8");
        var line = Row(0, slider, value);
        line.ColumnSpacing = 10;
        line.Margin = new(56, 0, 22, 5);
        box.Children.Add(line);
        slider.ValueChanged += (_, e) =>
        {
            value.Text = (int)e.NewValue + "%";
            if (updatingScale) return;
            updatingScale = true;
            mode.IsOn = false;
            updatingScale = false;
            prefs["manualScale"] = true;
            prefs["lastScale"] = (int)e.NewValue;
            delay.Stop();
            delay.Start();
        };
        delay.Tick += (_, _) =>
        {
            delay.Stop();
            prefs["zoom"] = (int)slider.Value;
            Layout();
            if (slider.IsLoaded) DispatcherQueue.TryEnqueue(() => slider.StartBringIntoView());
            _ = Run(StorePrefs);
        };
    }

    private Task SettingsList()
    {
        var box = SettingsPage(T("Settings"), Settings);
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
        Add("\uE767", T("AudioSettings"), AudioSettings);
        Add("\uE83F", T("BatterySettings"), PowerSettings);
        Add("\uE774", T("Language"), ChooseLanguage, LanguageName);
        if (query.Length > 0)
        {
            Add("\uE765", T("ShortcutsGestures"), () => KeyboardHelp(Settings));
            Add("\uE772", T("Devices"), Devices);
            Add("\uE8D0", T("BlockedAccounts"), Blocks);
            Add("\uE72E", T("ChangePassword"), PasswordSettings);
            Add("\uE950", T("ManageCache"), CacheSettings);
            Add("\uE896", T("AutoMedia"), Advanced);
            Add("\uE708", T("AutoNight"), ModeOptions);
            Add("\uED14", T("ProfileQR"), AccountCode);
            Add("\uE946", T("AboutApp"), AboutApp);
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

    private Task Profile() => EditProfile(Settings);

    private Task EditProfile(Func<Task> back)
    {
        var p = settings["profile"];
        var box = SettingsPage(T("MyAccount"), back);
        var name = Input(T("DisplayName"), p.Str("displayName"), 60);
        var bio = Input(T("Bio"), p.Str("bio"), 240);
        bio.TextWrapping = TextWrapping.Wrap;
        var hero = Row(1, AccountAvatar(68), Stack(3, Label(AccountName, 17, Ink, true), Label("@" + user, 14, Link)),
            Icon("\uED14", T("ProfileQR"), () => HandleCode(user, () => EditProfile(back)), Link));
        hero.ColumnSpacing = 16;
        hero.Margin = new(21, 14, 15, 13);
        box.Children.Add(hero);
        box.Children.Add(Divider(7));
        box.Children.Add(Option("\uEB9F", T("UploadAvatar"), async () =>
        {
            if (await Pick(true) is not { } file) return;
            await api.Upload(file.Name, file.Data);
            await Refresh(true);
            await EditProfile(back);
        }, "JPEG / PNG / WebP · 1 MiB"));
        if (p.Str("avatarVersion") != "") box.Children.Add(Option("\uE74D", T("ClearAvatar"), () => Change("settings/avatar/remove", Obj())));
        box.Children.Add(Divider(7));
        GroupLabel(box, T("EditProfile"));
        FormField(box, name);
        FormField(box, bio);
        FormField(box, Primary(T("Save"), async () =>
        {
            var source = api;
            await Change("settings/profile", Obj(("displayName", name.Text), ("bio", bio.Text)));
            if (source == api && signedIn) await back();
        }));
        box.Children.Add(Divider(7));
        GroupLabel(box, T("LoginName"));
        var account = Input(T("Username"), user, 32);
        FormField(box, account);
        box.Children.Add(Option("\uE70F", T("ChangeUsername"),
            () => Ask(T("ChangeUsernameTo") + account.Text + "?", () => Change("settings/username", Obj(("username", account.Text.Trim()))))));
        return Task.CompletedTask;
    }

    private Task Privacy() => PrivacyPage(Settings);

    private Task PrivacyPage(Func<Task> back)
    {
        var box = SettingsPage(T("PrivacyAndSecurity"), back);
        GroupLabel(box, T("PrivacyAndSecurity"));
        box.Children.Add(MenuItem("\uE8D0", T("BlockedAccounts"), Blocks));
        box.Children.Add(MenuItem("\uE72E", T("ChangePassword"), PasswordSettings));
        box.Children.Add(MenuItem("\uE772", T("Devices"), () => Sessions(Privacy)));
        box.Children.Add(Divider(7));
        if (roomInfo)
        {
            GroupLabel(box, T("MyProfile"));
            if (extended)
                SwitchRow(box, T("SharePresence"), settings["privacy"].Flag("sharePresence"),
                    value => SetAccountOption("privacy", "sharePresence", value));
            SwitchRow(box, T("ShareBio"), settings["privacy"].Flag("shareBio"),
                value => SetAccountOption("privacy", "shareBio", value));
            box.Children.Add(Divider(7));
        }
        GroupLabel(box, T("Group"));
        SwitchRow(box, T("AllowGroupInvites"), settings["privacy"].Flag("groupInvites"),
            value => SetAccountOption("privacy", "groupInvites", value));
        return Task.CompletedTask;
    }

    private Task PasswordSettings()
    {
        var box = Show(T("ChangePassword"), back: Privacy, settingsLayout: true);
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
        var box = Show(T("BlockedAccounts"), back: Privacy, settingsLayout: true);
        var name = Input(T("BlockedUsername"), "", 32);
        box.Children.Add(Row(0, name, Icon("\uE710", T("Block"), () => Block(name.Text, true))));
        foreach (var entry in (await api.Call("settings/blocks")).Rows())
            box.Children.Add(Option("\uE711", Display(entry), () => Block(entry.Str("username"), false), T("Unblock")));
    }
    private Task Devices() => Sessions(Settings);

    private async Task Sessions(Func<Task> back)
    {
        var box = SettingsPage(T("Devices"), back);
        var sessions = (await api.Call("settings/devices")).Rows().ToArray();
        GroupLabel(box, T("Current"));
        foreach (var entry in sessions.Where(x => x.Flag("current")))
            box.Children.Add(Option("\uE73E", entry.Str("agent"), () => Task.CompletedTask, entry.Stamp("created")));
        if (sessions.Any(x => !x.Flag("current")))
        {
            box.Children.Add(MenuItem("\uE8AB", T("SignOutOtherDevices"), () => Ask(T("RevokeAllOtherSessions"),
                () => Change("settings/devices/revoke-others", Obj())), danger: true));
            box.Children.Add(Divider(7));
            GroupLabel(box, T("MyDevicesGroup"));
            foreach (var entry in sessions.Where(x => !x.Flag("current")))
                box.Children.Add(Option("\uE772", entry.Str("agent"), () => Ask(T("RevokeThisDevice"),
                    () => Change("settings/devices/revoke", Obj(("id", entry.Id())))), T("Revoke") + " · " + entry.Stamp("created")));
        }
    }

    private Task Folders()
    {
        var box = SettingsPage(T("ChatFolders"), Settings);
        GroupLabel(box, T("ChatFolders"));
        box.Children.Add(Option("\uE710", T("NewFolder"), () => EditFolder(null)));
        foreach (var item in settings["folders"].Rows())
            box.Children.Add(MenuItem("\uE8B7", item.Str("name"), () => EditFolder(item),
                Chats.Count(room => !room.Flag("archived") && Matches(room, item)).ToString()));
        box.Children.Add(Divider(7));
        LocalSwitch(box, "showTabs", T("ShowTabs"), false, DrawList);
        box.Children.Add(MenuItem("\uE7B8", T("Archived"), () => FilterChats("", true)));
        return Task.CompletedTask;
    }
    private Task EditFolder(JsonObject? item, string? initialRoom = null)
    {
        var box = Show(T("EditFolder"), back: Folders, settingsLayout: true);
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
        var box = SettingsPage(T("AlertsSounds"), Settings);
        string[] keys = ["direct", "groups", "channels", "preview", "sound"];
        var labels = T("NotificationLabels").Split(',');
        void AccountSwitch(int i, string icon)
        {
            string key = keys[i];
            SwitchRow(box, labels[i], settings["notifications"].Flag(key),
                enabled => SetAccountOption("notifications", key, enabled), icon);
        }
        GroupLabel(box, T("InAppAlerts"));
        LocalSwitch(box, "hideAlerts", T("ShowAlerts"), true);
        AccountSwitch(4, "\uE767");
        AccountSwitch(3, "\uE890");
        box.Children.Add(Divider(7));
        GroupLabel(box, T("ChatTypes"));
        AccountSwitch(0, "\uE77B");
        AccountSwitch(1, "\uE716");
        AccountSwitch(2, "\uE789");
        if (extended)
        {
            SwitchRow(box, T("ReceiveCalls"), settings["privacy"]?["allowCalls"] == null || settings["privacy"].Flag("allowCalls"),
                enabled => SetAccountOption("privacy", "allowCalls", enabled), "\uE717");
            box.Children.Add(MenuItem("\uE7ED", T("MutedChats"), MutedChats));
        }
        box.Children.Add(Divider(7));
        GroupLabel(box, T("BadgeCount"));
        LocalSwitch(box, "omitMuted", T("CountMuted"), true, UpdateUnreadCount);
        LocalSwitch(box, "countChats", T("CountMessages"), true, UpdateUnreadCount);
        HelpText(box, T("BadgeHelp"));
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
        if (prefs.Flag("hideAlerts")) return;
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
