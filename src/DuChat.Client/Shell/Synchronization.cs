namespace DuChat.Client;

public sealed partial class MainPage
{
    private bool updating, pending, reload;
    private readonly DispatcherTimer pulse = new() { Interval = TimeSpan.FromSeconds(12) };
    private DateTime last = DateTime.MinValue;

    private async void OnPulse(object? sender, object args)
    {
        if (!signedIn) return;
        if (!api.Online) _ = Connect(api);
        if (!api.Online || DateTime.UtcNow - last > TimeSpan.FromMinutes(1)) Signal("resume");
        else if (extended && (Room.Str("type") == "direct" || rooms.Rows().Any(r => r.Str("muteUntil") != "")))
            Signal("readChanged");
        await Run(Drain);
    }

    private void StartSynchronization(ChatApi source)
    {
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
        if (offlineStart)
        {
            var me = await source.Call("me");
            if (source != api || !signedIn) return;
            if (me.Id() != accountId) throw new RequestError(401, "");
            if (me.Num("storageVersion") != 2) throw new InvalidDataException(T("UpdateServer"));
            offlineStart = false;
            full = true;
        }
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
        var stale = await snapshots.Purge(next);
        if (source == api && signedIn) await SaveOfflineIndex();
        if (source != api || !signedIn) return;
        last = DateTime.UtcNow;
        DrawList();
        Status();
        foreach (var id in stale)
        {
            if (id == selected && threadPath == "") continue;
            await snapshots.Fetch(source, id, "", () => source == api && signedIn, cachedOnly: true);
            if (source != api || !signedIn) return;
        }
        if (selected == "") return;
        if (Room == null) { await Open(""); return; }
        if (Room.Num("clearedTo") > before.Num("clearedTo") || Room.Flag("removed") && !before.Flag("removed"))
        {
            ClearPictures();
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
        if (full || stale.Contains(selected) || threadPath != "" || Room.Str("type") == "channel" || Room.Num("revision") != before.Num("revision") || Room.Num("latest") != before.Num("latest") ||
            Room.Num("pinnedMessage") != before.Num("pinnedMessage") || Room.Str("title") != before.Str("title"))
        {
            if (threadPath != "" || jump == 0 || stale.Contains(selected)) await Fetch();
            else DrawHeader();
        }
        else await Mark();
    }

    private async Task Change(string path, JsonNode data, string method = "POST")
    {
        await api.Call(path, data, method);
        await Close();
        await Refresh(true);
        if (jump != 0) await Fetch();
    }

    private async Task SyncNow()
    {
        await Close();
        await Refresh(true);
        await Drain();
    }
}
