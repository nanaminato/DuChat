namespace DuChat.Client;

public sealed partial class MainPage
{
    private Task Advanced()
    {
        var box = SettingsPage(T("Advanced"), Settings);
        GroupLabel(box, T("ConnectionType"));
        box.Children.Add(MenuItem("\uE774", api.Origin.Authority, SyncNow, T("Sync")));
        box.Children.Add(Divider(7));
        GroupLabel(box, T("Storage"));
        box.Children.Add(MenuItem("\uE950", T("ManageCache"), CacheSettings));
        box.Children.Add(MenuItem("\uE772", T("Devices"), () => Sessions(Advanced)));
        box.Children.Add(Divider(7));
        GroupLabel(box, T("AutoMedia"));
        var labels = T("NotificationLabels").Split(',');
        foreach (var (key, title) in new[] { ("direct", labels[0]), ("group", labels[1]), ("channel", labels[2]) })
            LocalSwitch(box, "manualPhoto." + key, title, true, UpdateImages);
        HelpText(box, T(prefs.Flag("powerSave") ? "PowerHint" : "AutoMediaHint"));
        box.Children.Add(MenuItem("\uE83F", T("BatterySettings"), () => PowerOptions(Advanced)));
        box.Children.Add(Divider(7));
        box.Children.Add(MenuItem("\uE8AB", T("LogOut"), ConfirmLogout, danger: true));
        return Task.CompletedTask;
    }

    private void UpdateImages()
    {
        if (Room != null) DrawMessages();
    }

    private bool AutoPhoto(JsonObject room)
    {
        string kind = room.Str("type") switch { "direct" or "saved" => "direct", "channel" => "channel", _ => "group" };
        return !prefs.Flag("powerSave") && !prefs.Flag("manualPhoto." + kind);
    }

    private int cacheVersion;
    private Task CacheSettings()
    {
        var box = SettingsPage(T("ManageCache"), Advanced);
        GroupLabel(box, T("Storage"));
        ValueRow(box, T("MediaCache"), pictures.Count.ToString());
        if (!OperatingSystem.IsBrowser()) ValueRow(box, T("OfflineHistory"), snapshots.Sum(s => s.Value.Rows().Count()).ToString());
        HelpText(box, T("CacheHelp"));
        box.Children.Add(MenuItem("\uE74D", T("ClearCache"), () => Ask(T("ClearCache") + "?", async () =>
        {
            var account = scope;
            if (!OperatingSystem.IsBrowser()) await Device.Save("history" + account, "");
            if (scope != account || !signedIn) return;
            cacheVersion++;
            snapshots.Clear();
            pictures.Clear();
            await CacheSettings();
        }), danger: true));
        box.Children.Add(Divider(7));
        ValueRow(box, T("RecentSearch"), recents.Count.ToString());
        box.Children.Add(MenuItem("\uE711", T("ClearRecent"), async () =>
        {
            await Device.Save("recents" + scope, "");
            recents.Clear();
            if (globalSearch) DrawList();
            await CacheSettings();
        }));
        return Task.CompletedTask;
    }

    private Task PowerSettings() => PowerOptions(Settings);

    private Task PowerOptions(Func<Task> back)
    {
        var box = SettingsPage(T("BatterySettings"), back);
        SwitchRow(box, T("PowerSaver"), prefs.Flag("powerSave"), async value =>
        {
            prefs["powerSave"] = value;
            try { await StorePrefs(); }
            catch { prefs["powerSave"] = !value; throw; }
            UpdateImages();
            if (box.IsLoaded) await PowerOptions(back);
        }, "\uE83F");
        HelpText(box, T("PowerHint"));
        if (!prefs.Flag("powerSave"))
        {
            GroupLabel(box, T("Animations"));
            LocalSwitch(box, "reduceMotion", T("Animations"), true);
            LocalSwitch(box, "instantScroll", T("SmoothScroll"), true);
        }
        return Task.CompletedTask;
    }

    private int VoiceVolume => prefs["voiceVolume"] == null ? 100 : Math.Clamp((int)prefs.Num("voiceVolume"), 0, 100);

    private byte[] PlaybackSamples(byte[] data)
    {
        int percent = VoiceVolume;
        if (percent == 100) return data;
        var copy = (byte[])data.Clone();
        for (int i = VoiceClip.Header; i < copy.Length; i += 2)
        {
            var sample = copy.AsSpan(i, 2);
            short value = System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(sample);
            System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(sample, (short)(value * percent / 100));
        }
        return copy;
    }

    private Task AudioSettings()
    {
        var box = SettingsPage(T("AudioSettings"), Settings);
        GroupLabel(box, T("Speaker"));
#if !__ANDROID__ && !__WASM__
        AudioSelector(box, false);
#endif
        var level = Label(VoiceVolume + "%", 14, Link);
        var line = Row(0, Label(T("Volume"), 14, Ink, wrap: true), level);
        FormField(box, line);
        var volume = new Slider { Minimum = 0, Maximum = 100, StepFrequency = 5, Value = VoiceVolume };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(volume, T("Volume"));
        FormField(box, volume);
        var delay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        volume.ValueChanged += (_, args) =>
        {
            prefs["voiceVolume"] = (int)args.NewValue;
            level.Text = (int)args.NewValue + "%";
            delay.Stop();
            delay.Start();
        };
        delay.Tick += (_, _) => { delay.Stop(); _ = Run(StorePrefs); };
        HelpText(box, T("AudioHint"));
        GroupLabel(box, T("MicInput"));
#if !__ANDROID__ && !__WASM__
        AudioSelector(box, true);
#else
        ValueRow(box, T("MicInput"), T("SystemDevice"));
#endif
        HelpText(box, T("VoiceHint"));
        if (extended)
        {
            box.Children.Add(Divider(7));
            box.Children.Add(MenuItem("\uE717", T("Calls"), Calls));
            HelpText(box, T("CallHelp"));
        }
        return Task.CompletedTask;
    }

#if !__ANDROID__ && !__WASM__
    private void AudioSelector(StackPanel box, bool inputDevice)
    {
        var key = inputDevice ? "micDevice" : "speakerDevice";
        var devices = VoiceCapture.Devices(inputDevice);
        var selectedName = prefs.Str(key);
        var select = new ComboBox { FontFamily = Face, HorizontalAlignment = HorizontalAlignment.Stretch };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(select, T(inputDevice ? "MicInput" : "Speaker"));
        select.Items.Add(T("SystemDevice"));
        foreach (var item in devices) select.Items.Add(item.Name);
        select.SelectedIndex = devices.FindIndex(device => device.Name == selectedName) + 1;
        select.SelectionChanged += (_, _) =>
        {
            if (select.SelectedIndex < 0) return;
            prefs[key] = select.SelectedIndex == 0 ? "" : devices[select.SelectedIndex - 1].Name;
            _ = Run(StorePrefs);
        };
        FormField(box, select);
    }
#endif
}
