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
    private bool messageLibrary, chatActions, dialogTools, peopleSearch, roomInfo, spaceProfiles;
    private bool Wide => UiWidth >= 760;
    private readonly DispatcherTimer pulse = new() { Interval = TimeSpan.FromSeconds(12) };
    private DateTime last = DateTime.MinValue;

    internal bool Active
    {
        get => active;
        set
        {
            active = value;
            if (!active) StopTyping();
            if (value && signedIn) Signal("resume");
        }
    }

    public MainPage()
    {
        InitializeComponent();
        Notice.FontFamily = Face;
        Scrim.Tapped += (_, e) => { e.Handled = true; _ = Close(); };
        FrameArea.SizeChanged += (_, _) => Layout();
        Wallpaper.SizeChanged += (_, _) => DrawWallpaper();
        ActualThemeChanged += (_, _) =>
        {
            if (prefs.Str("mode") != "" || Dark == (ActualTheme == ElementTheme.Dark)) return;
            ApplyTheme();
            if (!signedIn) refreshLogin?.Invoke();
            if (choosingLanguage) _ = ChooseLanguage();
            else if (renderingAppearance) _ = Appearance();
        };
        typingTimer.Tick += (_, _) => ExpireTyping();
        EnableRailResize();
        PreviewKeyDown += NavigationKey;
        KeyDown += (_, e) => { if (e.Key == VirtualKey.Escape) e.Handled = Back(); };
        pulse.Tick += async (_, _) =>
        {
            if (!signedIn) return;
            if (!api.Online) _ = Connect(api);
            if (!api.Online || DateTime.UtcNow - last > TimeSpan.FromMinutes(1)) Signal("resume");
            else if (extended && (Room.Str("type") == "direct" || rooms.Rows().Any(r => r.Str("muteUntil") != "")))
                Signal("readChanged");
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
#if __WASM__
            BrowserFiles.Listen(ReceiveBrowserFile);
#endif
            prefs = Parse(await Device.Read("preferences"));
            accounts = Parse(await Device.Read("accounts"));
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
        var allowed = rooms.Rows().ToDictionary(r => r.Id(), r => r.Num("clearedTo"));
        var stale = snapshots.Select(p => p.Key).Where(id => !allowed.ContainsKey(id) ||
            snapshots[id].Rows().Any(m => m.Seq() <= allowed[id])).ToArray();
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
        Rail.BorderBrush = Inspector.BorderBrush = Paint(Line);
        Inspector.Background = Paint(Paper);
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
        if (Inspector.Visibility == Visibility.Visible && Room != null) _ = Run(() => Details(Room));
        if (input != null && draft != null) input.Text = draft;
        if (offset.HasValue && history != null)
        {
            var view = history;
            DispatcherQueue.TryEnqueue(() => { if (view == history) view.ChangeView(null, offset.Value, null, true); });
        }
    }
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
        if (accounts.Count > 0) body.Children.Add(Option("\uE77B", T("SwitchAccount"), AccountList));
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
        messageLibrary = me.Flag("messageLibrary");
        chatActions = me.Flag("chatActions");
        dialogTools = me.Flag("dialogTools");
        peopleSearch = me.Flag("peopleSearch");
        roomInfo = me.Flag("roomInfo");
        spaceProfiles = me.Flag("spaceProfiles");
        extended = me.Flag("extendedChat");
        accountId = me.Id();
        user = me.Str("name");
        api.BindAccount(me.Id());
        scope = Device.Scope(api.Origin + "/" + (me.Id() == "" ? user : me.Id()));
        var session = Obj(("scope", scope), ("server", api.Origin.ToString()), ("cookie", api.Session));
        await Device.Save("session", session.ToJsonString());
        outbox = Parse(await Device.Read(scope));
        snapshots = Parse(await Device.Read("history" + scope));
        settings = await api.Call("settings");
        rooms = await api.Call("rooms");
        recents.Clear();
        recents.AddRange((await Device.Read("recents" + scope)).Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Where(id => Chats.Any(r => r.Id() == id)).Distinct().Take(12));
        friends = await api.Call("friends");
        PurgeHistory();
        roomWalls = Parse(await Device.Read("roomWalls" + scope));
        stickerSet = Parse(await Device.Read("stickers" + scope));
        if (parkedDrafts.Remove(scope, out var restored))
            foreach (var pair in restored) drafts[pair.Key] = pair.Value;
        signedIn = true;
        UpdateUnreadCount();
        await LoadWallpaper();
        DrawWallpaper();
        refreshLogin = null;
        await Close();
        Access.Children.Clear();
        Access.Visibility = Visibility.Collapsed;
        Shell.Visibility = Visibility.Visible;
        Layout();
        BuildRail();
        DrawRoom();
        var source = api;
        var ui = DispatcherQueue;
        source.Typing += (room, name, state) => ui.TryEnqueue(() =>
        {
            if (api == source && signedIn) ReceiveTyping(room, name, state);
        });
        source.Ring += (id, room, media) => ui.TryEnqueue(() =>
        {
            if (api == source && signedIn) IncomingCall(id, room, media);
        });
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

    private async Task Reset(bool switching = false)
    {
        callVersion++;
        CallBanner.Children.Clear();
        if (switching && scope != "") parkedDrafts[scope] = new(drafts);
        if (!switching && accounts.Remove(scope)) await Device.Save("accounts", accounts.ToJsonString());
        cacheVersion++;
        extended = false;
        accountId = "";
        roomWalls = Obj(); stickerSet = Obj(); roomPhoto = null; photoKey = "";
        ResetNavigation();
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
        recentEmoji.Clear();
        pictures.Clear();
        Rail.Children.Clear();
        Chat.Children.Clear();
        Login();
        await Device.Save("session", "");
        if (scope != "" && !switching)
        {
            await Device.Save(scope, "");
            await Device.Save("history" + scope, "");
            await Device.Save("recents" + scope, "");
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
        UpdateUnreadCount();
        if (searchRoom != "" && ScopedChat == null) EndSearch();
        PurgeHistory();
        last = DateTime.UtcNow;
        DrawList();
        Status();
        if (selected == "") return;
        if (Room == null) { await Open(""); return; }
        if (Room.Num("clearedTo") > before.Num("clearedTo") || Room.Flag("removed") && !before.Flag("removed"))
        {
            pictures.Clear();
            cacheVersion++;
            if (Room.Flag("removed")) drafts.Remove(selected);
            await Open(Room.Flag("removed") ? "" : selected);
            return;
        }
        if (Room.Flag("online") != before.Flag("online") || Room.Str("lastSeen") != before.Str("lastSeen") ||
            Room.Flag("muted") != before.Flag("muted"))
        {
            DrawHeader();
            if (Overlay.Visibility != Visibility.Visible && Inspector.Visibility == Visibility.Visible && inspectorBack == null && Room is { } current)
                _ = Run(() => Details(current));
        }
        if (Room.Num("peerRead") != before.Num("peerRead")) DrawMessages();
        if (full || threadPath != "" || Room.Str("type") == "channel" || Room.Num("revision") != before.Num("revision") || Room.Num("latest") != before.Num("latest") ||
            Room.Num("pinnedMessage") != before.Num("pinnedMessage") || Room.Str("title") != before.Str("title"))
        {
            if (threadPath != "" || jump == 0) await Fetch();
            else DrawHeader();
        }
        else await Mark();
    }

    private double UiWidth => double.IsNaN(Safe.Width) ? ActualWidth : Safe.Width;
    private double UiHeight => double.IsNaN(Safe.Height) ? ActualHeight : Safe.Height;
    private int Zoom => prefs.Num("zoom") is >= 80 and <= 150 and var scale ? (int)scale : 100;
    private void ApplyScale()
    {
        var scale = signedIn && FrameArea.ActualWidth >= 760 && !OperatingSystem.IsAndroid() ? Zoom / 100d : 1;
        Safe.Width = FrameArea.ActualWidth / scale;
        Safe.Height = FrameArea.ActualHeight / scale;
        Safe.RenderTransform = scale == 1 ? null : new ScaleTransform { ScaleX = scale, ScaleY = scale };
    }

    private void Layout()
    {
        ApplyScale();
#if !__WASM__
        if (personal != null) { DrawPersonal(); return; }
#endif
        if (UiWidth < 1020 && Inspector.Visibility == Visibility.Visible)
        {
            Inspector.Children.Clear();
            Inspector.Visibility = Visibility.Collapsed;
            inspectorBack = null;
        }
        RailGrip.Visibility = Wide && signedIn ? Visibility.Visible : Visibility.Collapsed;
        bool showRail = selected == "" || searchRoom != "" || globalSearch;
        Sidebar.Width = new(Wide ? RailWidth : showRail ? UiWidth : 0);
        Rail.Visibility = Wide || showRail ? Visibility.Visible : Visibility.Collapsed;
        Conversation.Visibility = Wide || !showRail ? Visibility.Visible : Visibility.Collapsed;
        ResizeSheet();
        if (settingsHome != null && homeHadScale != CanScale) _ = Settings();
        if (Viewer.Visibility == Visibility.Visible) FitPhoto();
        if (signedIn && (wasWide != Wide || Math.Abs(oldWidth - UiWidth) > 35))
        {
            if (wasWide != Wide) BuildRail();
            wasWide = Wide;
            oldWidth = UiWidth;
            DrawRoom();
        }
    }
    private bool wasWide;
    private double oldWidth;
    internal bool Back()
    {
        if (Viewer.Visibility == Visibility.Visible) { HidePhotos(); return true; }
        if (Overlay.Visibility == Visibility.Visible) { _ = Run(sheetBack ?? Close); return true; }
#if !__WASM__
        if (personal != null)
        {
            if (localPeer == "") return false;
            SelectDevice("");
            return true;
        }
#endif
        if (signedIn && CancelNavigation()) return true;
        if (selected != "") { _ = Run(() => Open(threadPath != "" || jump > 0 ? selected : "", latest: jump > 0)); return true; }
        if (signedIn && (archive || filter != "" || folder != "")) { archive = false; folder = filter = ""; BuildRail(); return true; }
        return false;
    }
}
