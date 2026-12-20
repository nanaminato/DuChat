namespace DuChat.Client;

public sealed partial class MainPage
{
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

    private Task Profile() => EditProfile(Settings);

    private Task EditProfile(Func<Task> back, string? draftName = null, string? draftBio = null, string? draftLogin = null)
    {
        var p = settings["profile"];
        var box = SettingsPage(T("MyAccount"), back);
        var name = Input(T("DisplayName"), draftName ?? p.Str("displayName"), 60);
        var account = Input(T("Username"), draftLogin ?? user, 32);
        var bio = Input(T("Bio"), draftBio ?? p.Str("bio"), 240);
        bio.TextWrapping = TextWrapping.Wrap;
        var hero = Row(1, AccountAvatar(68), Stack(3, Label(AccountName, 17, Ink, true), Label("@" + user, 14, Link)),
            Icon("\uED14", T("ProfileQR"), () => HandleCode(user, () => EditProfile(back)), Link));
        hero.ColumnSpacing = 16;
        hero.Margin = new(21, 14, 15, 13);
        box.Children.Add(hero);
        box.Children.Add(Divider(7));
        box.Children.Add(Option("\uEB9F", T("UploadAvatar"), async () =>
        {
            var source = api;
            var page = sheetScroll;
            if (await PickAvatar() is not { } file) return;
            await source.Upload(file.Name, file.Data);
            if (source != api || !signedIn) return;
            await Refresh(true);
            if (source == api && signedIn && page == sheetScroll) await EditProfile(back, name.Text, bio.Text, account.Text);
        }, T("AvatarHint")));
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
        FormField(box, account);
        box.Children.Add(Option("\uE70F", T("ChangeUsername"),
            () => Ask(T("ChangeUsernameTo") + account.Text + "?", () => Change("settings/username", Obj(("username", account.Text.Trim()))))));
        return Task.CompletedTask;
    }
}
