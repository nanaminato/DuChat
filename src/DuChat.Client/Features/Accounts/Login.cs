namespace DuChat.Client;

public sealed partial class MainPage
{
    private Action? refreshLogin;

    private void Login(bool register = false, string? serverValue = null, string loginValue = "", string passwordValue = "", string inviteValue = "")
    {
        ApplyScale();
        ApplyTheme();
        Shell.Visibility = Visibility.Collapsed;
        Access.Visibility = Visibility.Visible;
        Access.Background = Paint(Field);
        Access.Children.Clear();
        var address = Input(T("ServerAddress"), serverValue ?? Server, 240);
        var name = Input(T("Username"), loginValue, 32);
        var password = Secret(T("Password10Characters"));
        var invite = Secret(T("InviteCode"));
        password.Password = passwordValue;
        invite.Password = inviteValue;
        Action refresh = () => Login(register, address.Text, name.Text, password.Password, invite.Password);
        refreshLogin = refresh;
        var logo = new Image { Width = 78, Height = 78, Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri("ms-appx:///Assets/duchat.png")) };
        var title = Label("DuChat", 30, Ink, true);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        var body = Stack(12, logo, title);
#if !__WASM__
        var review = Icon("\uE72E", T("ServerCertificate"), () => ReviewCertificate(ChatApi.ParseServer(address.Text)), Link);
        body.Children.Add(Row(0, address, review));
#endif
        body.Children.Add(name);
        body.Children.Add(password);
        if (register) body.Children.Add(invite);
        var submit = Primary(register ? T("CreateAccount") : T("SignIn"), async () =>
        {
            var origin = ChatApi.ParseServer(address.Text);
            if (!origin.IsLoopback && origin.Scheme != "https")
                throw new InvalidDataException(T("UseHTTPSForRemoteServers"));
#if !__WASM__
            if (LanProfile.Supports(origin) && !await CheckLoginCertificate(origin)) return;
            if (!ReferenceEquals(refreshLogin, refresh) || origin != ChatApi.ParseServer(address.Text)) return;
#endif
            if (api != null) await api.DisposeAsync();
            api = await ChatApi.Open(origin);
            var data = Obj(("name", name.Text.Trim()), ("password", password.Password));
            if (register)
            {
                data["invite"] = invite.Password;
                await api.Call("register", data);
                data.Remove("invite");
                invite.Password = "";
            }
            await api.Call("login", data);
            password.Password = "";
            prefs["server"] = origin.ToString().TrimEnd('/');
            await Device.Save("preferences", prefs.ToJsonString());
            await Enter();
        });
        body.Children.Add(submit);
        body.Children.Add(Tap(Label(register ? T("AlreadyRegisteredSignIn") : T("RegisterWithInviteCode"), 14, Link),
            () => { Login(!register, address.Text, name.Text); return Task.CompletedTask; }));
        var options = Row(0, Tap(Across(8, Glyph("\uE774", Link, 16), Label(LanguageName, 14, Link)), ChooseLanguage),
            Tap(Across(8, Glyph("\uE790", Link, 16), Label(T("Theme"), 14, Link)), Appearance));
        body.Children.Add(options);
#if !__WASM__
        body.Children.Add(Option("\uE772", T("PersonalMode"), StartPersonal, T("NoServer")));
#endif
        if (accounts.Count > 0) body.Children.Add(Option("\uE77B", T("SwitchAccount"), AccountList));
        var card = Box(body, Paper, 26, 28, 32);
        card.MaxWidth = 396;
        card.Margin = new(14, 24, 14, 24);
        var scroll = Scroll(card);
        scroll.VerticalAlignment = VerticalAlignment.Center;
        Access.Children.Add(scroll);
    }
}
