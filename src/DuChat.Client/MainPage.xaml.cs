using Windows.System;

namespace DuChat.Client;

public sealed partial class MainPage : Page
{
    private ChatApi api = null!;
    private bool signedIn, updating, pending, reload, active = true;
    private string user = "", scope = "", folder = "", filter = "", selected = "";
    private JsonNode rooms = new JsonArray(), settings = Obj(), friends = new JsonArray();
    private JsonObject prefs = Obj();
    private JsonObject? Room => rooms.Rows().FirstOrDefault(r => r.Id() == selected);
    private bool Wide => ActualWidth >= 760;
    private readonly DispatcherTimer pulse = new() { Interval = TimeSpan.FromSeconds(12) };
    private DateTime last = DateTime.MinValue;

    internal bool Active
    {
        get => active;
        set
        {
            active = value;
            if (value && signedIn) Signal("resume");
        }
    }

    public MainPage()
    {
        InitializeComponent();
        Notice.FontFamily = Face;
        Scrim.Click += (_, _) => _ = Close();
        SizeChanged += (_, _) => Layout();
        Wallpaper.SizeChanged += (_, _) => DrawWallpaper();
        ActualThemeChanged += (_, _) =>
        {
            if (prefs.Str("mode") != "" || Dark == (ActualTheme == ElementTheme.Dark)) return;
            ApplyTheme();
            if (!signedIn) refreshLogin?.Invoke();
            if (choosingLanguage) _ = ChooseLanguage();
            else if (renderingAppearance) _ = Appearance();
        };
        KeyDown += (_, e) => { if (e.Key == VirtualKey.Escape) e.Handled = Back(); };
        pulse.Tick += async (_, _) =>
        {
            if (!signedIn) return;
            if (!api.Online) _ = Connect(api);
            if (!api.Online || DateTime.UtcNow - last > TimeSpan.FromMinutes(1)) Signal("resume");
            await Run(Drain);
        };
        Loaded += Boot;
    }

    private async void Boot(object sender, RoutedEventArgs args)
    {
        Loaded -= Boot;
        Access.Visibility = Visibility.Visible;
        Access.Children.Add(new ProgressRing { IsActive = true, Width = 34, Height = 34 });
        await Run(async () =>
        {
            await Device.Initialize();
            prefs = Parse(await Device.Read("preferences"));
            ApplyTheme();
#if !__WASM__
            if (await Device.Read("personal-mode") == "1")
            {
                await StartPersonal();
                if (personal != null) return;
            }
#endif
            await ResumeStandard();
        });
#if !__WASM__
        if (personal != null) return;
#endif
        if (!signedIn) Login();
#if __ANDROID__
        ReceiveInvitation();
#endif
    }

    private async Task ResumeStandard()
    {
        JsonObject session = Parse(await Device.Read("session"));
        api = new ChatApi(ChatApi.ParseServer(Server), session.Str("server") == ChatApi.ParseServer(Server).ToString() ? session.Str("cookie") : "");
        if (OperatingSystem.IsBrowser() || api.Session != "")
        {
            try { await Enter(); }
            catch (RequestError ex) when (ex.Status == 401) { await Reset(); }
        }
    }
    // Persist the last 50 messages in each of the 24 most recently visited native chats.
    private JsonObject snapshots = Obj();
    private void Remember(string id, List<JsonObject> data)
    {
        if (OperatingSystem.IsBrowser()) return;
        snapshots.Remove(id);
        snapshots[id] = new JsonArray(data.TakeLast(50).Select(m => m.DeepClone()).ToArray());
        while (snapshots.Count > 24) snapshots.Remove(snapshots.First().Key);
        _ = Run(() => Device.Save("history" + scope, snapshots.ToJsonString()));
    }
    private void PurgeHistory()
    {
        var allowed = rooms.Rows().Select(r => r.Id()).ToHashSet();
        var stale = snapshots.Select(p => p.Key).Where(id => !allowed.Contains(id)).ToArray();
        if (stale.Length == 0) return;
        foreach (var id in stale) snapshots.Remove(id);
        _ = Run(() => Device.Save("history" + scope, snapshots.ToJsonString()));
    }
    private string Server => !OperatingSystem.IsBrowser() && prefs.Str("server") != "" ? prefs.Str("server") : Device.Origin;
    private static JsonObject Parse(string value) => value.Length == 0 ? Obj() : JsonNode.Parse(value)!.AsObject();
    private void ApplyTheme()
    {
        SelectLanguage(prefs);
        RequestedTheme = prefs.Str("mode") switch
        {
            "dark" => ElementTheme.Dark,
            "light" => ElementTheme.Light,
            _ => ElementTheme.Default
        };
        Configure(prefs, RequestedTheme == ElementTheme.Dark ||
            (RequestedTheme == ElementTheme.Default && ActualTheme == ElementTheme.Dark));
#if __ANDROID__
        Droid.MainActivity.Foreground?.ApplyBars();
#endif
        Safe.Background = Rail.Background = Paint(Paper);
        Rail.BorderBrush = Paint(Line);
        Conversation.Background = Paint(Wall);
        DrawWallpaper();
#if !__WASM__
        if (personal != null) { DrawPersonal(); return; }
#endif
        if (!signedIn) return;
        var draft = input?.Text;
        double? offset = Room != null && history != null && history.ScrollableHeight - history.VerticalOffset > 70
            ? history.VerticalOffset : null;
        BuildRail();
        DrawRoom();
        if (input != null && draft != null) input.Text = draft;
        if (offset.HasValue && history != null)
        {
            var view = history;
            DispatcherQueue.TryEnqueue(() => { if (view == history) view.ChangeView(null, offset.Value, null, true); });
        }
    }
    private void Login(bool register = false, string? serverValue = null, string loginValue = "", string passwordValue = "", string inviteValue = "")
    {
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
        refreshLogin = () => Login(register, address.Text, name.Text, password.Password, invite.Password);
        var logo = new Image { Width = 78, Height = 78, Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri("ms-appx:///Assets/duchat.png")) };
        var title = Label("DuChat", 30, Ink, true);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        var body = Stack(12, logo, title);
        if (!OperatingSystem.IsBrowser()) body.Children.Add(address);
        body.Children.Add(name);
        body.Children.Add(password);
        if (register) body.Children.Add(invite);
        var submit = Primary(register ? T("CreateAccount") : T("SignIn"), async () =>
        {
            var origin = ChatApi.ParseServer(address.Text);
            if (!origin.IsLoopback && origin.Scheme != "https")
                throw new InvalidDataException(T("UseHTTPSForRemoteServers"));
            if (api != null) await api.DisposeAsync();
            api = new ChatApi(origin);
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
            () => { Login(!register); return Task.CompletedTask; }));
        var options = Row(0, Tap(Across(8, Glyph("\uE774", Link, 16), Label(LanguageName, 14, Link)), ChooseLanguage),
            Tap(Across(8, Glyph("\uE790", Link, 16), Label(T("Theme"), 14, Link)), Appearance));
        body.Children.Add(options);
#if !__WASM__
        body.Children.Add(Option("\uE772", T("PersonalMode"), StartPersonal, T("NoServer")));
#endif
        var card = Box(body, Paper, 26, 28, 32);
        card.MaxWidth = 396;
        card.Margin = new(14, 24, 14, 24);
        var scroll = Scroll(card);
        scroll.VerticalAlignment = VerticalAlignment.Center;
        Access.Children.Add(scroll);
    }

    private async Task Enter()
    {
        var me = await api.Call("me");
        user = me.Str("name");
        api.BindAccount(me.Id());
        scope = Device.Scope(api.Origin + "/" + (me.Id() == "" ? user : me.Id()));
        var session = Obj(("scope", scope), ("server", api.Origin.ToString()), ("cookie", api.Session));
        await Device.Save("session", session.ToJsonString());
        outbox = Parse(await Device.Read(scope));
        snapshots = Parse(await Device.Read("history" + scope));
        settings = await api.Call("settings");
        rooms = await api.Call("rooms");
        friends = await api.Call("friends");
        PurgeHistory();
        signedIn = true;
        refreshLogin = null;
        await Close();
        Access.Children.Clear();
        Access.Visibility = Visibility.Collapsed;
        Shell.Visibility = Visibility.Visible;
        BuildRail();
        DrawRoom();
        var source = api;
        var ui = DispatcherQueue;
        source.Changed += kind => ui.TryEnqueue(() => { if (api == source && signedIn) Signal(kind); });
        pulse.Start();
        _ = Connect(source);
        _ = Run(Drain);
        await FollowTarget();
    }

    internal void HandleTarget()
    {
        if (signedIn) _ = Run(FollowTarget);
    }

    private async Task FollowTarget()
    {
        if (Device.Target.Length > 0)
        {
            var query = Device.Target.TrimStart('?').Split('&');
            string Get(string key) => query.FirstOrDefault(x => x.StartsWith(key + "="))?.Split('=').Last() ?? "";
            Device.Target = "";
            if (Guid.TryParse(Get("room"), out var target) && rooms.Rows().Any(r => r.Id() == target.ToString()))
            {
                long.TryParse(Get("message"), out var seq);
                await Open(target.ToString(), seq);
                if (long.TryParse(Get("comments"), out var post)) await Comments(Room!, post);
            }
        }
    }

    private async Task Reset()
    {
        signedIn = false;
        pulse.Stop();
        await Close();
        var old = api;
        api = new ChatApi(ChatApi.ParseServer(Server));
        _ = old.DisposeAsync();
        selected = folder = filter = user = "";
        rooms = friends = new JsonArray();
        settings = outbox = snapshots = Obj();
        archive = false;
        ClearChat();
        drafts.Clear();
        pictures.Clear();
        Rail.Children.Clear();
        Chat.Children.Clear();
        Login();
        await Device.Save("session", "");
        if (scope != "")
        {
            await Device.Save(scope, "");
            await Device.Save("history" + scope, "");
            await Device.Save("push", "");
        }
        scope = "";
    }

    private async Task Connect(ChatApi source)
    {
        try { await source.Connect(); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
        if (source == api && signedIn) Status();
    }

    // Coalesce SignalR bursts and reconcile after reconnect, including changes from other devices.
    private async void Signal(string kind)
    {
        pending = true;
        reload |= kind != "readChanged" && kind != "roomChanged";
        if (updating) return;
        updating = true;
        try
        {
            do
            {
                await Task.Delay(140);
                if (!signedIn) return;
                bool full = reload;
                pending = reload = false;
                await Run(() => Refresh(full));
            } while (pending);
        }
        finally { updating = false; }
    }
    private async Task Refresh(bool full = false)
    {
        var source = api;
        var next = await source.Call("rooms");
        var config = full ? await source.Call("settings") : settings;
        var contacts = full ? await source.Call("friends") : friends;
        if (source != api || !signedIn) return;
        var before = Room;
        if (full) { settings = config; friends = contacts; user = settings.Str("username"); }
        NotifyChanges(rooms, next);
        rooms = next;
        PurgeHistory();
        last = DateTime.UtcNow;
        DrawList();
        Status();
        if (selected == "") return;
        if (Room == null) { await Open(""); return; }
        if (full || threadPath != "" || Room.Str("type") == "channel" || Room.Num("revision") != before.Num("revision") || Room.Num("latest") != before.Num("latest") ||
            Room.Num("pinnedMessage") != before.Num("pinnedMessage") || Room.Str("title") != before.Str("title"))
        {
            if (threadPath != "" || jump == 0) await Fetch();
            else DrawHeader();
        }
        else await Mark();
    }

    private void DrawWallpaper()
    {
        Wallpaper.Children.Clear();
        if (prefs.Flag("plain")) return;
        string[] icons = ["\uE724", "\uE789", "\uE734", "\uE722", "\uE8BD", "\uE706", "\uE73D", "\uE77B", "\uE899", "\uE90A", "\uE8B2", "\uE7C1"];
        var random = new Random(71);
        double spacing = Math.Max(87, Math.Sqrt(Wallpaper.ActualWidth * Wallpaper.ActualHeight / 150));
        for (double y = 18, row = 0; y < Wallpaper.ActualHeight - 30; y += spacing * .9, row++)
            for (double x = 18 + (row % 2) * spacing * .48; x < Wallpaper.ActualWidth - 40; x += spacing)
            {
                var shape = Glyph(icons[random.Next(icons.Length)], Palette.Colors.Pattern, random.Next(17, 29));
                shape.Opacity = Dark ? .09 : .095;
                shape.RenderTransformOrigin = new Windows.Foundation.Point(.5, .5);
                shape.RenderTransform = new RotateTransform { Angle = random.Next(-36, 37) };
                Canvas.SetLeft(shape, x + random.Next(-8, 9));
                Canvas.SetTop(shape, y + random.Next(-8, 9));
                Wallpaper.Children.Add(shape);
            }
    }
    private void Layout()
    {
#if !__WASM__
        if (personal != null) { DrawPersonal(); return; }
#endif
        Sidebar.Width = new(Wide ? Math.Clamp(ActualWidth * .305, 305, 366) : selected == "" ? ActualWidth : 0);
        Rail.Visibility = Wide || selected == "" ? Visibility.Visible : Visibility.Collapsed;
        Conversation.Visibility = Wide || selected != "" ? Visibility.Visible : Visibility.Collapsed;
        Sheet.Width = Math.Min(ActualWidth, Sheet.HorizontalAlignment == HorizontalAlignment.Left ? 340 : 440);
        if (signedIn && (wasWide != Wide || Math.Abs(oldWidth - ActualWidth) > 35))
        {
            wasWide = Wide;
            oldWidth = ActualWidth;
            DrawRoom();
        }
    }
    private bool wasWide;
    private double oldWidth;
    internal bool Back()
    {
        if (Overlay.Visibility == Visibility.Visible) { _ = Close(); return true; }
#if !__WASM__
        if (personal != null)
        {
            if (localPeer == "") return false;
            SelectDevice("");
            return true;
        }
#endif
        if (selected != "") { _ = Run(() => Open(threadPath != "" || jump > 0 ? selected : "")); return true; }
        if (signedIn && (filter != "" || folder != "")) { folder = filter = ""; BuildRail(); return true; }
        return false;
    }
}
