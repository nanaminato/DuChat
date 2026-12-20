namespace DuChat.Client;

public sealed partial class MainPage
{
    private string AccountName => settings["profile"].Str("displayName") is { Length: > 0 } name ? name : user;
    private Border AccountAvatar(int size) => Avatar(Obj(("title", AccountName), ("avatarName", user),
        ("avatarVersion", settings["profile"].Str("avatarVersion"))), size);

    private Task Menu()
    {
        ResetPopup();
        choosingLanguage = renderingAppearance = false;
        sheetBack = null;
        settingsSheet = false;
        settingsHome = null;
        drawer = true;
        Sheet.Children.Clear();
        Sheet.HorizontalAlignment = HorizontalAlignment.Left;
        Sheet.Background = Paint(Paper);
        Scrim.Background = Paint("80000000");
        ResizeSheet();
        var avatar = AccountAvatar(48);
        avatar.HorizontalAlignment = HorizontalAlignment.Left;
        avatar.Margin = new(0, 0, 0, 11);
        var profile = Stack(1, avatar, Label(AccountName, 14, Ink, true), Label("@" + user, 13, Link));
        var account = Tap(profile, MyProfile, 23, 15, radius: 0);
        var rows = Stack(0, extended ? Row(0, account, Icon("\uE70D", T("SwitchAccount"), AccountList)) : account, Divider(),
            MenuItem("\uE77B", T("MyProfile"), MyProfile), Divider(),
            MenuItem("\uE716", T("NewGroup"), () => NewSpace("group")),
            MenuItem("\uE789", T("NewChannel"), () => NewSpace("channel")),
            MenuItem("\uE8FA", T("Contacts"), Contacts, friends.Rows().Count(f => f.Str("state") == "incoming") is > 0 and var n ? n.ToString() : ""),
            MenuItem("\uE774", T("BrowseChannels"), Channels),
            MenuItem("\uE734", T("SavedMessages"), OpenSaved),
            MenuItem("\uE713", T("Settings"), Settings));
        var toggle = new ToggleSwitch { IsOn = Dark, OnContent = "", OffContent = "", MinWidth = 0, Width = 48 };
        async Task Night()
        {
            prefs["mode"] = Dark ? "light" : "dark";
            ApplyTheme();
            await Menu();
            await Device.Save("preferences", prefs.ToJsonString());
        }
        toggle.Toggled += async (_, _) => { if (toggle.IsOn != Dark) await Run(Night); };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(toggle, T("NightMode"));
        var night = Row(0, MenuItem("\uE708", T("NightMode"), Night), toggle);
        night.Margin = new(0, 0, 14, 0);
        rows.Children.Add(night);
        rows.Children.Add(Divider());
        if (extended) rows.Children.Add(MenuItem("\uE717", T("Calls"), Calls));
        rows.Children.Add(MenuItem("\uE7B8", T("Archived"), () => FilterChats("", true)));
        rows.Children.Add(MenuItem("\uE8B7", T("Unread"), () => FilterChats("*", false)));
#if !__WASM__
        rows.Children.Add(MenuItem("\uE772", T("PersonalMode"), StartPersonal));
#endif
        var about = Stack(1, Label("DuChat", 13, Soft, true), Label(api.Origin.Authority, 12, Soft));
        about.Margin = new(23, 10, 12, 13);
        sheetScroll = Scroll(rows);
        Sheet.Children.Add(Column(0, sheetScroll, about));
        Overlay.Visibility = Visibility.Visible;
        return Task.CompletedTask;
    }

    private async Task FilterChats(string key, bool archived)
    {
        await Close();
        globalSearch = false;
        category = "";
        archive = archived;
        folder = key;
        filter = "";
        BuildRail();
    }
}
