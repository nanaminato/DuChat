namespace DuChat.Client;

public sealed partial class MainPage
{
    private async Task Fetch(bool older = false)
    {
        var room = Room;
        if (room == null) return;
        int version = ++request;
        bool firstPage = locateUnread && !older && room.Num("latest") - unreadAfter > 50;
        string query = firstPage ? "?after=" + unreadAfter : older && messages.Count > 0 ? "?before=" + messages[0].Seq() : jump > 0 ? "?before=" + (jump + 1) : "";
        JsonNode result;
        bool offline = false;
        var source = api;
        if (threadPath == "")
        {
            List<JsonObject> page;
            try
            {
                if (offlineStart) throw new HttpRequestException();
                page = await snapshots.Fetch(source, room.Id(), query, () => source == api && version == request && signedIn,
                    window: Math.Max(50, messages.Count));
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                offline = true;
                page = await snapshots.Page(room.Id(), older && messages.Count > 0 ? messages[0].Seq() : jump > 0 ? jump + 1 : long.MaxValue);
                if (version == request) Toast(T("OfflineLocalHistory"));
            }
            result = new JsonArray(page.Select(m => m.DeepClone()).ToArray());
        }
        else result = await source.Call(threadPath + query);
        if (version != request) return;
        var next = (threadPath == "" ? result : result["messages"]).Rows().OrderBy(m => m.Seq()).ToList();
        if (firstPage && next.Count > 0 && next[^1].Seq() < room.Num("latest")) jump = next[^1].Seq();
        if (threadPath != "") thread = result;
        if (older) next.AddRange(messages);
        else if (query != "" && messages.Count > 0 && next.Count == 50 && messages[^1].Seq() >= next[0].Seq())
            next.InsertRange(0, messages.TakeWhile(m => m.Seq() < next[0].Seq()));
        if (!offline && room.Str("type") == "channel" && thread == null && result.Rows().Any())
        {
            var ids = (older ? result.Rows() : next.TakeLast(50)).Select(m => m.Seq());
            var data = await api.Call("channels/" + selected + "/comments?posts=" + string.Join(",", ids));
            if (version != request) return;
            foreach (var c in data.Rows()) counts[c.Num("post")] = c;
        }
        if (thread != null && thread.Str("groupId") != renderedTarget) { input = null; reply = editing = 0; }
        bool redraw = older || messages.Count == 0 || !next.SequenceEqual(messages, JsonNodeComparer.Instance);
        if (redraw)
        {
            foreach (var deleted in next.Where(m => m.Flag("deleted")))
            {
                var path = MessagePath(deleted) + "/attachment";
                originals.Remove(path);
                pictures.Remove(path);
                originals.Remove(MessagePath(deleted) + "/thumbnail");
                pictures.Remove(MessagePath(deleted) + "/thumbnail");
            }
        }
        messages = next;
        chosen.RemoveWhere(seq => !next.Any(m => m.Seq() == seq && !m.Flag("deleted")));
        DrawHeader();
        if (redraw || room.Str("type") == "channel") DrawMessages(older);
        if (CanSend != writable || input == null) Composer();
        if (!offline) await Mark();
    }

    private sealed class JsonNodeComparer : IEqualityComparer<JsonObject>
    {
        public static readonly JsonNodeComparer Instance = new();
        public bool Equals(JsonObject? x, JsonObject? y) => JsonNode.DeepEquals(x, y);
        public int GetHashCode(JsonObject obj) => obj.Seq().GetHashCode();
    }

    private bool marking;

    private async Task Mark()
    {
        if (marking) return;
        marking = true;
        try { await MarkVisible(); }
        finally { marking = false; }
    }

    private async Task MarkVisible()
    {
        if (offlineStart || !active || locateUnread || jump != 0 || Room == null || !Wide && (searchRoom != "" || globalSearch) || history.ScrollableHeight - history.VerticalOffset > 100) return;
        if (messages.Count == 0)
        {
            if (Room.Flag("markedUnread") && Room.Num("latest") == 0)
                await api.Call("rooms/" + selected + "/read", Obj(("sequence", 0)));
            return;
        }
        var seq = messages[^1].Seq();
        if (thread != null)
        {
            var data = thread;
            if (seq <= data.Num("readSequence")) return;
            await api.Call(threadPath + "/read", Obj(("sequence", seq)));
            data["readSequence"] = seq;
        }
        else if (Room.Num("read") < seq || Room.Flag("markedUnread")) await api.Call("rooms/" + selected + "/read", Obj(("sequence", seq)));
    }

    private async Task LoadLater()
    {
        if (messages.Count == 0 || Room == null || thread != null) return;
        long after = messages[^1].Seq();
        int version = ++request;
        var source = api;
        var next = await snapshots.Fetch(source, selected, "?after=" + after, () => source == api && request == version && signedIn);
        if (request != version || Room == null) return;
        var chunk = next.OrderBy(m => m.Seq()).ToList();
        if (chunk.Count == 0) { await Open(selected, latest: true); return; }
        if (Room.Str("type") == "channel")
        {
            var ids = string.Join(",", chunk.Select(m => m.Seq()));
            var data = await api.Call($"channels/{selected}/comments?posts={ids}");
            if (request != version) return;
            foreach (var c in data.Rows()) counts[c.Num("post")] = c;
        }
        messages.AddRange(chunk);
        jump = messages[^1].Seq() < Room.Num("latest") ? messages[^1].Seq() : 0;
        DrawHeader();
        DrawMessages(appending: true);
    }
}
