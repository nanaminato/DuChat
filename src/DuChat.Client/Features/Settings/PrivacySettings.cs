namespace DuChat.Client;

public sealed partial class MainPage
{
    private Task Privacy() => PrivacyPage(Settings);

    private Task PrivacyPage(Func<Task> back)
    {
        var box = SettingsPage(T("PrivacyAndSecurity"), back);
        GroupLabel(box, T("PrivacyAndSecurity"));
#if !__WASM__
        if (LanProfile.Supports(api.Origin))
            box.Children.Add(MenuItem("\uE72E", T("ServerCertificate"), () => ReviewCertificate(api.Origin), api.Origin.Authority));
#endif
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
}
