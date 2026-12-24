namespace DuChat.Client;

public sealed partial class MainPage
{
    private ChatApi api = null!;
    private string user = "", scope = "";
    private JsonNode rooms = new JsonArray(), settings = Obj(), friends = new JsonArray();
    private bool messageLibrary, chatActions, dialogTools, peopleSearch, roomInfo, spaceProfiles;
    private string Server => !OperatingSystem.IsBrowser() && prefs.Str("server") != "" ? prefs.Str("server") : Device.Origin;

    private async Task ResumeStandard()
    {
        JsonObject session = Parse(await Device.Read("session"));
        api = await ChatApi.Open(ChatApi.ParseServer(Server), session.Str("server") == ChatApi.ParseServer(Server).ToString() ? session.Str("cookie") : "");
        if (OperatingSystem.IsBrowser() || api.Session != "")
        {
            try { await Enter(session); }
            catch (RequestError ex) when (ex.Status == 401) { await Reset(); }
        }
    }

    private JsonNode? identity;
    private bool offlineStart;

    private async Task SaveOfflineIndex()
    {
        if (OperatingSystem.IsBrowser() || identity == null) return;
        var data = Obj(("me", identity.DeepClone()), ("settings", settings.DeepClone()),
            ("rooms", rooms.DeepClone()), ("friends", friends.DeepClone()));
        await Device.Save("offline" + scope, data.ToJsonString());
    }

    private async Task Enter(JsonObject? resume = null)
    {
        JsonNode me;
        JsonObject? cached = null;
        try { me = await api.Call("me"); }
        catch (Exception ex) when (!OperatingSystem.IsBrowser() && resume != null &&
            api.Session != "" && ex is HttpRequestException or TaskCanceledException)
        {
            cached = Parse(await Device.Read("offline" + resume.Str("scope")));
            if (cached["me"] is not JsonObject saved || Device.Scope(api.Origin + "/" + saved.Id()) != resume.Str("scope")) throw;
            me = saved;
        }
        messageLibrary = me.Flag("messageLibrary");
        chatActions = me.Flag("chatActions");
        dialogTools = me.Flag("dialogTools");
        peopleSearch = me.Flag("peopleSearch");
        roomInfo = me.Flag("roomInfo");
        spaceProfiles = me.Flag("spaceProfiles");
        extended = me.Flag("extendedChat");
        accountId = me.Id();
        user = me.Str("name");
        if (me.Num("storageVersion") != 2) throw new InvalidDataException(T("UpdateServer"));
        var owner = Device.Scope(api.Origin + "/" + accountId);
        var queue = await Device.Read(owner);
        var legacy = await Device.Read("history" + owner);
        var format = await Device.Read("format" + owner);
        if (legacy.Length != 0 || format != "2" && (format.Length != 0 || queue is not ("" or "{}")))
        {
            bool confirmed = false;
            var prompt = new ContentDialog
            {
                XamlRoot = XamlRoot, RequestedTheme = Dark ? ElementTheme.Dark : ElementTheme.Light
            };
            var cancel = Primary(T("Cancel"), () => { prompt.Hide(); return Task.CompletedTask; });
            var remove = Primary(T("Confirm"), () =>
            {
                confirmed = true;
                prompt.Hide();
                return Task.CompletedTask;
            }, danger: true);
            var actions = Row(0, cancel, remove);
            actions.ColumnSpacing = 12;
            prompt.Content = Stack(14, Label(T("ConfirmTitle") + " · @" + user, 19, Ink, true, true),
                Label(T("ResetHistory"), 15, Ink, wrap: true), actions);
            await prompt.ShowAsync();
            if (!confirmed) { Login(); return; }
            await HistoryCache.Delete(owner);
            await Device.Save(owner, "");
        }
        await Device.Save("format" + owner, "2");
        api.BindAccount(me.Id());
        scope = owner;
        identity = me;
        offlineStart = cached != null;
        var session = Obj(("scope", scope), ("server", api.Origin.ToString()), ("cookie", api.Session));
        await Device.Save("session", session.ToJsonString());
        outbox = Parse(await Device.Read(scope));
        snapshots = new(scope);
        settings = cached?["settings"] ?? await api.Call("settings");
        rooms = cached?["rooms"] ?? await api.Call("rooms");
        recents.Clear();
        recents.AddRange((await Device.Read("recents" + scope)).Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Where(id => Chats.Any(r => r.Id() == id)).Distinct().Take(12));
        friends = cached?["friends"] ?? await api.Call("friends");
        await snapshots.Purge(rooms);
        if (!offlineStart) await SaveOfflineIndex();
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
        StartSynchronization(api);
        if (offlineStart) Toast(T("OfflineLocalHistory"));
        else await FollowTarget();
    }

    private async Task Reset(bool switching = false)
    {
        callVersion++;
        CallBanner.Children.Clear();
        if (switching && scope != "") parkedDrafts[scope] = new(drafts);
        if (!switching && accounts.Remove(scope)) await Device.Save("accounts", accounts.ToJsonString());
        ClearPictures();
        extended = offlineStart = false;
        identity = null;
        accountId = "";
        roomWalls = Obj(); stickerSet = Obj(); roomPhoto = null; photoKey = "";
        ResetNavigation();
        signedIn = false;
        pulse.Stop();
        await Close();
        var old = api;
        api = await ChatApi.Open(ChatApi.ParseServer(Server));
        _ = old.DisposeAsync();
        selected = folder = filter = user = "";
        rooms = friends = new JsonArray();
        settings = outbox = Obj();
        snapshots = new();
        archive = false;
        ClearChat();
        drafts.Clear();
        recentEmoji.Clear();
        Rail.Children.Clear();
        Chat.Children.Clear();
        Login();
        await Device.Save("session", "");
        if (scope != "" && !switching)
        {
            await Device.Save(scope, "");
            await HistoryCache.Delete(scope);
            await Device.Save("recents" + scope, "");
            await Device.Save("push", "");
        }
        scope = "";
    }
}
