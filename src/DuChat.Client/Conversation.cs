using Windows.System;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;

namespace DuChat.Client;

public sealed partial class MainPage
{
    private long jump, post, reply, editing;
    private int request;
    private string threadPath = "";
    private JsonNode? thread;
    private List<JsonObject> messages = [];
    private Dictionary<long, JsonObject> counts = [];
    private readonly Dictionary<string, string> drafts = [];
    private Grid header = null!, footer = null!;
    private ScrollViewer history = null!;
    private StackPanel timeline = null!;
    private TextBox? input;
    private string Destination => thread?.Str("groupId") ?? selected;
    private bool CanSend => thread == null ? Room.Flag("canPost") : thread.Flag("canComment") && !thread.Flag("closed");
    private static bool Right(JsonObject room, int bit) => (room.Num("channelRights") & bit) != 0;
    private static string Summary(JsonObject m) => m.Flag("deleted") ? T("MessageDeleted")
        : m.Str("text") != "" ? m.Str("text") : m["attachment"].Str("name");
    private static string MessagePath(JsonObject m) => $"rooms/{m.Str("roomId")}/messages/{m.Seq()}";
    private void ClearChat()
    {
        request++;
        jump = reply = editing = post = 0;
        thread = null;
        threadPath = "";
        input = null;
        attachment = null;
        messages = [];
        counts = [];
    }
    private async Task Open(string id, long at = 0)
    {
        await Close();
        ClearChat();
        selected = id;
        jump = at;
        Layout();
        DrawList();
        DrawRoom();
        if (Room == null) return;
        var expected = request;
        try { await Fetch(); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            if (expected + 1 != request || selected != id) return;
            messages = snapshots[id].Rows().Where(m => at == 0 || m.Seq() <= at).ToList();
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

    private async Task Fetch(bool older = false)
    {
        var room = Room;
        if (room == null) return;
        int version = ++request;
        string query = older && messages.Count > 0 ? "?before=" + messages[0].Seq() : jump > 0 ? "?before=" + (jump + 1) : "";
        var result = await api.Call((threadPath == "" ? $"rooms/{selected}/messages" : threadPath) + query);
        if (version != request) return;
        var next = (threadPath == "" ? result : result["messages"]).Rows().OrderBy(m => m.Seq()).ToList();
        if (threadPath != "") thread = result;
        if (older) next.AddRange(messages);
        else if (messages.Count > 0 && next.Count == 50 && messages[^1].Seq() >= next[0].Seq())
            next.InsertRange(0, messages.TakeWhile(m => m.Seq() < next[0].Seq()));
        if (room.Str("type") == "channel" && thread == null && result.Rows().Any())
        {
            var ids = (older ? result.Rows() : next.TakeLast(50)).Select(m => m.Seq());
            var data = await api.Call("channels/" + selected + "/comments?posts=" + string.Join(",", ids));
            if (version != request) return;
            foreach (var c in data.Rows()) counts[c.Num("post")] = c;
        }
        if (thread != null && thread.Str("groupId") != renderedTarget) { input = null; reply = editing = 0; }
        bool redraw = older || messages.Count == 0 || !next.SequenceEqual(messages, JsonNodeComparer.Instance);
        messages = next;
        if (thread == null && jump == 0 && !older && redraw) Remember(room.Id(), next);
        DrawHeader();
        if (redraw || room.Str("type") == "channel") DrawMessages(older);
        if (CanSend != writable || input == null) Composer();
        await Mark();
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
        if (!active || jump != 0 || messages.Count == 0 || Room == null || history.ScrollableHeight - history.VerticalOffset > 100) return;
        var seq = messages[^1].Seq();
        if (thread != null)
        {
            var data = thread;
            if (seq <= data.Num("readSequence")) return;
            await api.Call(threadPath + "/read", Obj(("sequence", seq)));
            data["readSequence"] = seq;
        }
        else if (Room.Num("read") < seq) await api.Call("rooms/" + selected + "/read", Obj(("sequence", seq)));
    }
    private void DrawRoom()
    {
        if (!signedIn) return;
        Chat.Children.Clear();
        if (Room == null)
        {
            var hint = Box(Label(T("SelectAChatToStartMessaging"), 14, "FFFFFF", true), "80537486", 22, 18, 8);
            hint.VerticalAlignment = VerticalAlignment.Center;
            hint.HorizontalAlignment = HorizontalAlignment.Center;
            Chat.Children.Add(hint);
            return;
        }
        header = new Grid { Background = Paint(Paper) };
        footer = new Grid();
        timeline = Stack(7);
        timeline.Margin = new(Wide ? 28 : 10, 16, Wide ? 28 : 10, 10);
        history = Scroll(timeline);
        history.ViewChanged += async (_, e) => { if (!e.IsIntermediate && history.ScrollableHeight - history.VerticalOffset < 5) await Run(Mark); };
        Chat.Children.Add(Column(1, header, history, footer));
        DrawHeader();
        DrawMessages();
        Composer();
    }
    private void DrawHeader()
    {
        if (Room is not { } room) return;
        header.Children.Clear();
        var back = Icon("\uE72B", T("Back"), () => { Back(); return Task.CompletedTask; });
        if (Wide && thread == null && jump == 0) back.Visibility = Visibility.Collapsed;
        var text = Stack(1, Label(Title(room), 17, Ink, true), Label(thread == null ? Kind(room) :
            CommentCount(thread.Num("count")), 13, Soft));
        var title = Row(1, Avatar(room, 42), text);
        title.ColumnSpacing = 11;
        var bar = Row(1, back, Tap(title, () => Details(room), 5, 0),
            Icon("\uE721", T("Search"), () => Search(selected)),
            Icon("\uE712", T("More"), () => Details(room)));
        bar.Margin = new(Wide ? 14 : 5, 10, 10, 10);
        var lines = Stack(0, bar);
        if (thread != null)
        {
            var actions = Across(6);
            if (room.Str("type") == "channel")
            {
                var path = threadPath;
                bool following = thread.Flag("following"), closed = thread.Flag("closed");
                actions.Children.Add(Tap(Label(following ? T("Unfollow") : T("Follow"), 14, Link), async () =>
                { await api.Call(path + "/follow", Obj(("following", !following)), "PUT"); await Fetch(); }));
                if (Right(room, 64)) actions.Children.Add(Tap(Label(closed ? T("OpenComments") : T("CloseComments"), 14, Link), async () =>
                { await api.Call($"channels/{selected}/posts/{post}/discussion", Obj(("open", closed)), "PUT"); await Fetch(); }));
            }
            actions.Children.Add(Tap(Label(T("OriginalPost"), 14, Link), () => Open(selected, post)));
            lines.Children.Add(actions);
        }
        else if (room.Num("pinnedMessage") is > 0 and var pin)
        {
            var found = messages.Find(m => m.Seq() == pin);
            var link = Row(1, Glyph("\uE718", Link, 16), Label(T("Pinned") + (found == null ? "#" + pin : Summary(found)), 14, Link));
            link.ColumnSpacing = 10;
            lines.Children.Add(Tap(link, () => Open(selected, pin), 20, 7, Field, 0));
        }
        header.Children.Add(lines);
    }
    private void DrawMessages(bool older = false)
    {
        if (Room is not { } room) return;
        double offset = history.VerticalOffset;
        double height = history.ScrollableHeight;
        bool end = height - offset < 90;
        timeline.Children.Clear();
        void Center(UIElement item)
        {
            var label = Box(item, Dark ? "A0334B5C" : "9955788B", 16, 12, 4);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.Margin = new(0, 4, 0, 6);
            timeline.Children.Add(label);
        }
        if (messages.Count >= 50 && messages[0].Seq() > 1 && (thread == null || messages.Count < thread.Num("count")))
            Center(Tap(Label(T("EarlierMessages"), 13, "FFFFFF"), () => Fetch(true), 4, 2));
        string date = "";
        foreach (var msg in messages)
        {
            if (DateTimeOffset.TryParse(msg.Str("sentAt"), out var stamp))
            {
                var day = stamp.LocalDateTime;
                string heading = DateLabel(day);
                if (date != heading) { Center(Label(heading, 12, "FFFFFF", true)); date = heading; }
            }
            timeline.Children.Add(Bubble(room, msg));
        }
        foreach (var item in outbox.Select(k => k.Value).OfType<JsonObject>().Where(m => m.Str("room") == Destination && m.Str("thread") == threadPath))
        {
            var id = item.Id();
            if (messages.Any(m => m.Str("clientId") == id)) continue;
            var note = item.Flag("failed") ? T("FailedRetry") : T("Pending");
            var waiting = Tap(Stack(3, Label(item.Str("text") + item.Str("name"), 15, Ink, wrap: true), Label(note, 12, Danger)),
                () => Pending(item), 14, 8, Paper, 16);
            waiting.MaxWidth = Math.Max(190, (ActualWidth - Sidebar.Width.Value) * .74);
            waiting.HorizontalAlignment = HorizontalAlignment.Right;
            timeline.Children.Add(waiting);
        }
        if (messages.Count == 0 && timeline.Children.Count == 0) Center(Label(T("NoMessagesYet"), 13, "FFFFFF"));
        if (jump > 0) Center(Tap(Label(T("LatestMessages"), 14, "FFFFFF", true), () => Open(selected), 6, 2));
        var view = history;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (view != history) return;
            view.UpdateLayout();
            view.ChangeView(null, older ? Math.Max(0, offset + view.ScrollableHeight - height) : end ? view.ScrollableHeight : offset, null, true);
        });
    }
    private FrameworkElement Bubble(JsonObject room, JsonObject msg)
    {
        bool own = msg.Str("sender") == user;
        var box = Stack(3);
        if (!own && room.Str("type") != "direct") box.Children.Add(Label(msg.Str("sender"), 13, Link, true));
        if (msg.Str("forwardedFrom") != "") box.Children.Add(Label(T("From") + msg.Str("forwardedFrom"), 13, Link));
        if (msg.Num("replyTo") is > 0 and var quote)
        {
            var original = messages.Find(m => m.Seq() == quote);
            box.Children.Add(Tap(Label(original == null ? T("ReplyNumber") + quote : original.Str("sender") + "  " + Summary(original), 13, Link),
                () => Open(msg.Str("roomId"), quote), 7, 4, (Dark ? "40" : "16") + Accent, 6));
        }
        if (msg["attachment"] is JsonObject file && !msg.Flag("deleted"))
        {
            var preview = Stack(4);
            if (file.Str("mime").StartsWith("image/"))
            {
                var picture = Box(new ProgressRing { Width = 24, Height = 24, IsActive = true }, Field, 10);
                picture.Width = Math.Min(224, Math.Max(126, ActualWidth * .5));
                picture.Height = 140;
                preview.Children.Add(picture);
                picture.Loaded += (_, _) => _ = Picture(picture, MessagePath(msg) + "/attachment");
            }
            preview.Children.Add(Label(file.Str("name") + " · " + Math.Ceiling(file.Num("size") / 1024d) + " KB", 13, Link, true, true));
            box.Children.Add(Tap(preview, () => Download(msg), 4, 4));
        }
        if (msg.Str("text") != "" || msg.Flag("deleted"))
            box.Children.Add(Label(msg.Flag("deleted") ? Summary(msg) : msg.Str("text"), 16, msg.Flag("deleted") ? Soft : Ink, wrap: true));
        if (!msg.Flag("deleted") && (msg.Flag("discussionRoot") || (thread == null && counts.ContainsKey(msg.Seq()))))
        {
            var info = counts.GetValueOrDefault(msg.Seq());
            var caption = info == null ? T("Discussion") : CommentCount(info.Num("count")) +
                (info.Num("unread") > 0 ? " · " + info.Num("unread") + T("UnreadSuffix") : "") + (info.Flag("closed") ? T("Closed") : "");
            box.Children.Add(Tap(Label(caption, 13, Link, true), () => Comments(room, msg.Seq()), 2, 4));
        }
        string time = (msg.Flag("edited") ? T("Edited") : "") + msg.Stamp().Split(' ').Last();
        var meta = Across(5, Label(time, 11, own ? Palette.Colors.Receipt : Soft));
        if (own) meta.Children.Add(Glyph("\uE73E", Palette.Colors.Receipt, 12));

        meta.HorizontalAlignment = HorizontalAlignment.Right;
        box.Children.Add(meta);
        string color = own ? Palette.Colors.Outgoing : Paper;
        var b = Tap(box, () => Actions(msg), 13, 7, msg.Seq() == jump ? Dark ? "55492B" : "FFF0B7" : color, 17);
        b.CornerRadius = own ? new(17, 17, 4, 17) : new(17, 17, 17, 4);
        b.MaxWidth = Math.Clamp((ActualWidth - Sidebar.Width.Value) * (Wide ? .72 : .82), 160, 570);
        b.HorizontalAlignment = own ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        b.RightTapped += (_, e) => { e.Handled = true; _ = Actions(msg); };
        b.Holding += (_, e) => { if (e.HoldingState == Microsoft.UI.Input.HoldingState.Started) { e.Handled = true; _ = Actions(msg); } };
        return b;
    }

    private Task Actions(JsonObject msg)
    {
        if (msg.Flag("deleted") || Room is not { } room) return Task.CompletedTask;
        var box = Show(msg.Str("sender") + "  ·  " + msg.Stamp());
        var preview = Label(Summary(msg), 15, Soft, wrap: true);
        preview.MaxLines = 4;
        box.Children.Add(preview);
        var path = MessagePath(msg);
        bool channel = thread == null && room.Str("type") == "channel";
        bool own = msg.Str("sender") == user;
        if (CanSend) box.Children.Add(Option("\uE97A", T("Reply"), () => Quote(msg, false)));
        if (msg.Str("text") != "") box.Children.Add(Option("\uE8C8", T("Copy"), async () =>
        {
            var data = new DataPackage();
            data.SetText(msg.Str("text"));
            Clipboard.SetContent(data);
            await Close();
        }));
        if (msg["attachment"] != null) box.Children.Add(Option("\uE896", T("Download"), () => Download(msg)));
        box.Children.Add(Option("\uE72A", T("Forward"), () => ForwardTo(msg)));
        box.Children.Add(Option("\uE734", T("Bookmark"), async () => await Forward(msg, (await api.Call("saved", Obj())).Id())));
        if (thread == null && (channel ? Right(room, 8) : room.Flag("canPost")))
        {
            bool pinned = room.Num("pinnedMessage") == msg.Seq();
            box.Children.Add(Option("\uE718", pinned ? T("Unpin") : T("Pin"), () => Change(path + "/pin", Obj(("value", !pinned)))));
        }
        if (channel ? Right(room, 2) : own)
            box.Children.Add(Option("\uE70F", T("Edit"), () => Quote(msg, true)));
        if (channel ? Right(room, 4) : own || room.Flag("canModerate"))
            box.Children.Add(Option("\uE74D", T("Delete"), () => Ask(T("DeleteMessage"), () => Change(path + "/delete", Obj())), danger: true));
        return Task.CompletedTask;
    }
    private Task ForwardTo(JsonObject msg)
    {
        var box = Show(T("ForwardTo"));
        foreach (var r in rooms.Rows().Where(r => r.Flag("canPost")))
            box.Children.Add(Option("\uE8BD", Title(r), () => Forward(msg, r.Id())));
        return Task.CompletedTask;
    }
    private async Task Forward(JsonObject msg, string target)
    {
        await api.Call($"rooms/{target}/forward", Obj(("roomId", msg.Str("roomId")), ("sequence", msg.Seq()), ("clientId", Guid.NewGuid().ToString())));
        await Close();
        Toast(T("Forwarded"));
        await Refresh();
    }
    private async Task Change(string path, JsonNode data, string method = "POST")
    {
        await api.Call(path, data, method);
        await Close();
        await Refresh(true);
        if (jump != 0) await Fetch();
    }
}
