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
            try { await Enter(); }
            catch (RequestError ex) when (ex.Status == 401) { await Reset(); }
        }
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
        snapshots = await HistoryCache.Load(scope);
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
        StartSynchronization(api);
        await FollowTarget();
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
        pictures.Clear();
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
