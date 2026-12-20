namespace DuChat.Client;

public sealed partial class MainPage
{
    private readonly HashSet<string> dismissedContacts = [];
    private HistoryCache snapshots = new();
    private long jump, post, reply, editing, unreadAfter = -1;
    private bool locateUnread;
    private int request;
    private string threadPath = "";
    private JsonNode? thread;
    private List<JsonObject> messages = [];
    private Dictionary<long, JsonObject> counts = [];
    private string Destination => thread?.Str("groupId") ?? selected;
    private bool CanSend => thread == null ? Room.Flag("canPost") : thread.Flag("canComment") && !thread.Flag("closed");

    private void ClearChat()
    {
        StopTyping();
        StopAudio();
        originals.Clear();
        headerActivity = null;
        request++;
        selecting = false;
        chosen.Clear();
        forwardIds.Clear();
        jump = reply = editing = post = 0;
        unreadAfter = -1;
        locateUnread = false;
        thread = null;
        threadPath = "";
        input = null;
        emojiPanel = null;
        attachment = null;
        messages = [];
        counts = [];
    }

    private async Task Open(string id, long at = 0, bool latest = false)
    {
        await Close();
        CloseViewer();
        if (globalSearch && at == 0 || searchRoom != "" && (!Wide || id != searchRoom || at == 0)) EndSearch();
        bool followInfo = selected != id && Inspector.Visibility == Visibility.Visible && UiWidth >= 1020;
        if (selected != id)
        {
            inspectorBack = null;
            Inspector.Visibility = Visibility.Collapsed;
            Inspector.Children.Clear();
        }
        ClearChat();
        selected = id;
        DrawWallpaper();
        if (at == 0) returnSearch = null;
        jump = at;
        if (!latest && at == 0 && Room.Num("unread") > 0)
        {
            unreadAfter = Room.Num("read");
            locateUnread = true;
        }
        Layout();
        DrawList();
        DrawRoom();
        if (Room == null) return;
        if (followInfo && Room is { } target) _ = Run(() => Details(target));
        var expected = request;
        try { await Fetch(); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            if (expected + 1 != request || selected != id) return;
            messages = snapshots.Messages(id).Where(m => at == 0 || m.Seq() <= at).ToList();
            DrawMessages();
            Toast(T("OfflineLocalHistory"));
        }
    }

    private async Task Comments(JsonObject room, long seq)
    {
        await Close();
        string path = room.Str("type") == "channel" ? $"channels/{room.Id()}/posts/{seq}/comments"
            : $"rooms/{room.Id()}/discussions/{seq}/comments";
        var source = api;
        var result = await source.Call(path);
        if (api != source || selected != room.Id()) return;
        ClearChat();
        post = seq;
        threadPath = path;
        thread = result;
        messages = result["messages"].Rows().OrderBy(m => m.Seq()).ToList();
        DrawRoom();
        await Mark();
    }

    private void PurgeHistory()
    {
        if (snapshots.Purge(rooms)) _ = Run(snapshots.Save);
    }
}
