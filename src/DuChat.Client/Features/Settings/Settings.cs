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
}
