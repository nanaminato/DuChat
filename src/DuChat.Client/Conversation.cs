using Windows.System;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;

namespace DuChat.Client;

public sealed partial class MainPage
{
    private readonly HashSet<string> dismissedContacts = [];
    private long jump, post, reply, editing;
    private int request;
    private string threadPath = "";
    private JsonNode? thread;
    private List<JsonObject> messages = [];
    private Dictionary<long, JsonObject> counts = [];
    private readonly Dictionary<string, string> drafts = [];
    private Grid header = null!, footer = null!, emojiHost = null!;
    private ScrollViewer history = null!;
    private StackPanel timeline = null!;
    private TextBox? input;
    private string Destination => thread?.Str("groupId") ?? selected;
    private bool CanSend => thread == null ? Room.Flag("canPost") : thread.Flag("canComment") && !thread.Flag("closed");
    private static bool Right(JsonObject room, int bit) => (room.Num("channelRights") & bit) != 0;
    private static string Summary(JsonObject m) => m.Flag("deleted") ? T("MessageDeleted")
        : m.Str("text") != "" ? m.Str("text") : m["attachment"].Str("mime") == "audio/wav" ? T("VoiceNote") : m["attachment"].Str("name");
    private static string MessagePath(JsonObject m) => $"rooms/{m.Str("roomId")}/messages/{m.Seq()}";
    private void ClearChat()
    {
        StopAudio();
        request++;
        chosen.Clear();
        forwardIds.Clear();
        jump = reply = editing = post = 0;
        thread = null;
        threadPath = "";
        input = null;
        emojiPanel = null;
        attachment = null;
        messages = [];
        counts = [];
    }
    private async Task Open(string id, long at = 0)
    {
        await Close();
        if (searchRoom != "" && (!Wide || id != searchRoom || at == 0)) EndSearch();
        if (selected != id)
        {
            Inspector.Visibility = Visibility.Collapsed;
            Inspector.Children.Clear();
        }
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
        chosen.RemoveWhere(seq => !next.Any(m => m.Seq() == seq && !m.Flag("deleted")));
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
        if (!active || jump != 0 || Room == null || !Wide && searchRoom != "" || history.ScrollableHeight - history.VerticalOffset > 100) return;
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
    private void DrawRoom()
    {
        if (!signedIn) return;
        Chat.Children.Clear();
        if (Room == null)
        {
            var hint = Box(Label(T("SelectAChatToStartMessaging"), 13, "FFFFFF", true), ServiceColor, 16, 12, 4);
            hint.VerticalAlignment = VerticalAlignment.Center;
            hint.HorizontalAlignment = HorizontalAlignment.Center;
            Chat.Children.Add(hint);
            return;
        }
        header = new Grid { Background = Paint(Paper) };
        footer = new Grid();
        timeline = Stack(5);
        timeline.VerticalAlignment = VerticalAlignment.Bottom;
        timeline.Margin = new(Wide ? 14 : 9, 12, Wide ? 14 : 9, 9);
        history = Scroll(timeline);
        history.VerticalContentAlignment = VerticalAlignment.Bottom;
        var viewport = history;
        var down = Icon("\uE70D", T("LatestMessages"), () =>
        {
            if (jump > 0) return Open(selected);
            viewport.ChangeView(null, viewport.ScrollableHeight, null);
            return Task.CompletedTask;
        }, Link, Paper, 42);
        down.HorizontalAlignment = HorizontalAlignment.Right;
        down.VerticalAlignment = VerticalAlignment.Bottom;
        down.Margin = new(0, 0, 15, 15);
        down.Visibility = Visibility.Collapsed;
        history.ViewChanged += async (_, e) =>
        {
            if (history != viewport) return;
            double fromBottom = viewport.ScrollableHeight - viewport.VerticalOffset;
            down.Visibility = fromBottom > 160 ? Visibility.Visible : Visibility.Collapsed;
            if (!e.IsIntermediate && fromBottom < 5) await Run(Mark);
        };
        var middle = new Grid();
        middle.Children.Add(history);
        middle.Children.Add(down);
        emojiHost = new Grid { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
        middle.Children.Add(emojiHost);
        history.Tapped += (_, _) =>
        {
            if (emojiPanel != null) emojiPanel.Visibility = Visibility.Collapsed;
        };
        Chat.Children.Add(Column(1, header, middle, footer));
        DrawHeader();
        DrawMessages();
        Composer();
    }
    private void DrawHeader()
    {
        if (Room is not { } room) return;
        header.Children.Clear();
        if (chosen.Count > 0) { SelectionBar(); return; }
        var back = Icon("\uE72B", T("Back"), () => { Back(); return Task.CompletedTask; });
        if (Wide && room.Str("type") != "saved" && thread == null && jump == 0) back.Visibility = Visibility.Collapsed;
        var text = Stack(0, Label(Title(room), Wide ? 14 : 16, Ink, true), Label(thread == null ? Kind(room) :
            CommentCount(thread.Num("count")), 13, Soft));
        var avatar = Avatar(room, 39);
        if (Wide) avatar.Visibility = Visibility.Collapsed;
        var title = Row(1, avatar, text);
        title.ColumnSpacing = Wide ? 0 : 10;
        var buttons = Across(0, Icon("\uE721", T("Search"), () => Search(selected)));
        if (Wide) buttons.Children.Add(Icon("\uE8A0", T("Details"), () =>
        {
            if (Inspector.Visibility != Visibility.Visible) return Details(room);
            HideInspector();
            return Task.CompletedTask;
        }));
        buttons.Children.Add(Icon("\uE712", T("More"), () => RoomMenu(room, new Windows.Foundation.Point(UiWidth - (Inspector.Visibility == Visibility.Visible ? Inspector.Width : 0) - 298, 50))));
        var bar = Row(1, back, Tap(title, () => room.Str("type") == "saved" && messageLibrary ? SavedSources(room) : Details(room), 4, 0), buttons);
        bar.Margin = new(Wide ? 12 : 2, 7, 5, 7);
        var lines = Stack(0, bar, new Grid { Height = 1, Background = Paint(Line) });
        string peer = room.Str("avatarName");
        if (room.Str("type") == "direct" && peer.Length > 0 && !dismissedContacts.Contains(room.Id())
            && !friends.Rows().Any(f => f.Str("username") == peer))
        {
            var add = Tap(Label(T("AddContact") + " · " + Title(room), 14, Link, true),
                () => Change("friends", Obj(("username", peer))), 10, 9);
            add.HorizontalContentAlignment = HorizontalAlignment.Center;
            lines.Children.Add(Row(0, add, Icon("\uE711", T("Close"), () =>
            {
                dismissedContacts.Add(room.Id());
                DrawHeader();
                return Task.CompletedTask;
            })));
        }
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
    private string ServiceColor => Dark ? "AA31495E" : Palette.Theme.Id == "classic" ? "8040683A" : "9955788B";

    private Task RoomMenu(JsonObject room, Windows.Foundation.Point? anchor = null)
    {
        var panel = ContextActions(Title(room), anchor);
        panel.Children.Add(MenuItem("\uE77B", T("Details"), () => Details(room)));
        panel.Children.Add(MenuItem("\uE721", T("SearchInChat"), () => Search(room.Id())));
        if (room.Str("type") != "saved")
        {
            RoomPreferences(panel, room);
            bool read = room.Num("unread") > 0 || room.Flag("markedUnread");
            if (read || chatActions)
                panel.Children.Add(MenuItem("\uE73E", T(read ? "MarkRead" : "MarkUnread"), () => ToggleRead(room)));
            panel.Children.Add(MenuItem("\uE8B7", T("ChangeFolder"), () => ChangeFolder(room)));
        }
        else if (messageLibrary)
            panel.Children.Add(MenuItem("\uE8B7", T("ByChat"), () => SavedSources(room)));
        return Task.CompletedTask;
    }

    private void RoomPreferences(StackPanel panel, JsonObject room)
    {
        foreach (var (key, icon, on, off) in new[] { ("muted", "\uE7ED", "Mute", "Unmute"),
                     ("pinned", "\uE718", "PinChat", "Unpin"), ("archived", "\uE7B8", "Archive", "Unarchive") })
        {
            var active = room.Flag(key);
            panel.Children.Add(MenuItem(icon, T(active ? off : on), async () =>
            {
                await Change($"rooms/{room.Id()}/preference", Obj(("key", key), ("value", !active)));
                if (Inspector.Visibility == Visibility.Visible && Room is { } current) await Details(current);
            }));
        }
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
            var label = Box(item, ServiceColor, 14, 11, 3);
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
            var bubble = Bubble(room, msg);
            if (chosen.Count == 0 || msg.Flag("deleted")) timeline.Children.Add(bubble);
            else
            {
                bool marked = chosen.Contains(msg.Seq());
                bubble.IsHitTestVisible = false;
                var mark = Glyph(marked ? "\uE73E" : "\uECCA", marked ? Link : Soft, 18);
                var circle = Box(mark, Paper, 13);
                circle.Height = circle.Width = 26;
                circle.VerticalAlignment = VerticalAlignment.Center;
                var row = Row(1, circle, bubble);
                row.ColumnSpacing = 8;
                timeline.Children.Add(Tap(row, () => SelectMessage(msg), 4, 3, marked ? "40" + Accent : "00000000"));
            }
        }
        foreach (var item in outbox.Select(k => k.Value).OfType<JsonObject>().Where(m => m.Str("room") == Destination && m.Str("thread") == threadPath))
        {
            var id = item.Id();
            if (messages.Any(m => m.Str("clientId") == id)) continue;
            var note = item.Flag("failed") ? T("FailedRetry") : T("Pending");
            var waiting = Tap(Stack(3, Label(item.Str("text") + item.Str("name"), 15, Ink, wrap: true), Label(note, 12, Danger)),
                () => Pending(item), 14, 8, Paper, 16);
            waiting.MaxWidth = Math.Max(190, ChatWidth * .74);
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
        if (msg.Str("forwardedFrom") != "")
        {
            var source = Chats.FirstOrDefault(r => r.Id() == msg.Str("savedFrom"));
            if (source != null && msg.Num("savedSequence") > 0)
                box.Children.Add(Tap(Label(T("From") + Title(source) + "  ↗", 13, Link, true),
                    () => Open(source.Id(), msg.Num("savedSequence")), 1, 2));
            else box.Children.Add(Label(T("From") + msg.Str("forwardedFrom"), 13, Link));
        }
        if (msg.Num("replyTo") is > 0 and var quote)
        {
            var original = messages.Find(m => m.Seq() == quote);
            box.Children.Add(Tap(Label(original == null ? T("ReplyNumber") + quote : original.Str("sender") + "  " + Summary(original), 13, Link),
                () => Open(msg.Str("roomId"), quote), 7, 4, (Dark ? "40" : "16") + Accent, 6));
        }
        if (msg["attachment"] is JsonObject voice && voice.Str("mime") == "audio/wav" && !msg.Flag("deleted"))
        {
            var origin = api;
            box.Children.Add(VoicePlayer(voice.Num("size"), () => origin.Bytes(MessagePath(msg) + "/attachment")));
        }
        else if (msg["attachment"] is JsonObject file && !msg.Flag("deleted"))
        {
            var preview = Stack(4);
            if (file.Str("mime").StartsWith("image/"))
            {
                var picture = Box(new ProgressRing { Width = 24, Height = 24, IsActive = true }, Field, 10);
                picture.Width = Math.Min(224, Math.Max(126, UiWidth * .5));
                picture.Height = 140;
                preview.Children.Add(picture);
                picture.Loaded += (_, _) => _ = Picture(picture, MessagePath(msg) + "/attachment");
            }
            preview.Children.Add(Label(file.Str("name") + " · " + Math.Ceiling(file.Num("size") / 1024d) + " KB", 13, Link, true, true));
            box.Children.Add(Tap(preview, () => Download(msg), 4, 4));
        }
        TextBlock? body = null;
        if (msg["attachment"] == null && !msg.Flag("deleted") && !prefs.Flag("smallEmoji") &&
            msg.Str("text") is { Length: <= 3 and > 0 } single && SingleEmoji.Contains(single))
            box.Children.Add(EmojiMark(single, MessageSize * 2.5));
        else if (msg.Str("text") != "" || msg.Flag("deleted"))
        {
            body = Label(msg.Flag("deleted") ? Summary(msg) : msg.Str("text"), MessageSize,
                msg.Flag("deleted") ? Soft : Ink, wrap: true);
            box.Children.Add(body);
        }
        if (!msg.Flag("deleted") && (msg.Flag("discussionRoot") || (thread == null && counts.ContainsKey(msg.Seq()))))
        {
            var info = counts.GetValueOrDefault(msg.Seq());
            var caption = info == null ? T("Discussion") : CommentCount(info.Num("count")) +
                (info.Num("unread") > 0 ? " · " + info.Num("unread") + T("UnreadSuffix") : "") + (info.Flag("closed") ? T("Closed") : "");
            box.Children.Add(Tap(Label(caption, 13, Link, true), () => Comments(room, msg.Seq()), 2, 4));
        }
        string time = (msg.Flag("edited") ? T("Edited") : "") + msg.Stamp().Split(' ').Last();
        var meta = Across(5, Label(time, 11, own ? Palette.Colors.Receipt : Soft));
        if (own)
        {
            meta.Children.Add(Glyph("\uE73E", Palette.Colors.Receipt, 12));
            if (room.Str("type") == "direct" && room.Num("peerRead") >= msg.Seq())
            {
                var second = Glyph("\uE73E", Palette.Colors.Receipt, 12);
                second.Margin = new(-12, 0, 0, 0);
                meta.Children.Add(second);
            }
        }

        meta.HorizontalAlignment = HorizontalAlignment.Right;
        if (body != null && box.Children.Last() == body && body.Text.Length <= 32 && !body.Text.Contains('\n'))
        {
            box.Children.Remove(body);
            var line = Row(0, body, meta);
            line.ColumnSpacing = 12;
            meta.VerticalAlignment = VerticalAlignment.Bottom;
            box.Children.Add(line);
        }
        else box.Children.Add(meta);
        if (msg["reactions"] is JsonArray reactions && reactions.Count > 0 && thread == null)
        {
            var badges = Across(4);
            foreach (var item in reactions.Rows())
            {
                string symbol = item.Str("symbol");
                bool mine = item.Flag("mine");
                badges.Children.Add(Tap(Across(3, EmojiMark(symbol, 13, mine ? "FFFFFF" : Link), Label(item.Num("count").ToString(), 12, mine ? "FFFFFF" : Link)),
                    () => React(msg, symbol), 7, 3, mine ? Accent : "20" + Accent, 12));
            }
            box.Children.Add(HorizontalScroll(badges));
        }
        bool right = own && !(Wide && prefs.Flag("leftAlign"));
        string color = own ? Palette.Colors.Outgoing : Paper;
        bool quickReact = prefs.Flag("doubleReact") && messageLibrary && thread == null && !msg.Flag("deleted");
        bool quickReply = (prefs.Flag("doubleReply") || messageLibrary && !quickReact) && CanSend && !msg.Flag("deleted");
        var b = Tap(box, () => Wide || quickReact || quickReply ? Task.CompletedTask : Actions(msg), 11, 6,
            msg.Seq() == jump ? Dark ? "55492B" : "FFF0B7" : color, 14);
        if (quickReply || quickReact || Wide)
        {
            b.DoubleTapped += (_, e) =>
            {
                e.Handled = true;
                if (quickReact) _ = Run(() => React(msg, QuickReaction));
                else if (CanSend && !msg.Flag("deleted")) _ = Run(() => Quote(msg, false));
            };
            b.KeyDown += (_, e) =>
            {
                if (e.Key == VirtualKey.Enter) { e.Handled = true; _ = Actions(msg); }
            };
        }
        b.CornerRadius = right ? new(14, 14, 3, 14) : new(14, 14, 14, 3);
        b.MaxWidth = Math.Clamp(ChatWidth * (Wide ? .68 : .79), 156, 540);
        b.HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        if (!Wide && CanSend && !msg.Flag("deleted")) Swipe(b, () => Quote(msg, false));
        b.RightTapped += (_, e) => { e.Handled = true; _ = Actions(msg, e.GetPosition(Safe)); };
        b.Holding += (_, e) => { if (e.HoldingState == Microsoft.UI.Input.HoldingState.Started) { e.Handled = true; _ = Actions(msg); } };
        var content = HoverTools(b, msg, right);
        if (right || !Wide) return content;
        var avatar = own ? AccountAvatar(33) : room.Str("type") == "direct" ? Avatar(room, 33) : Initial(msg.Str("sender"), 33);
        avatar.VerticalAlignment = VerticalAlignment.Bottom;
        var row = Row(1, avatar, content);
        row.ColumnSpacing = 8;
        return row;
    }

    private static ScrollViewer HorizontalScroll(UIElement content) => new()
    {
        Content = content,
        HorizontalScrollMode = ScrollMode.Enabled,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
        VerticalScrollMode = ScrollMode.Disabled,
        VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
    };

    private async Task React(JsonObject msg, string symbol)
    {
        var current = msg["reactions"].Rows().FirstOrDefault(r => r.Flag("mine"));
        string next = current.Str("symbol") == symbol ? "" : symbol;
        var source = api;
        await source.Call(MessagePath(msg) + "/reaction", Obj(("symbol", next)), "PUT");
        if (source != api || selected != msg.Str("roomId")) return;
        await Close();
        await Fetch();
    }

    private Task Actions(JsonObject msg, Windows.Foundation.Point? position = null)
    {
        if (msg.Flag("deleted") || Room is not { } room) return Task.CompletedTask;
        var box = ContextActions(msg.Str("sender") + "  ·  " + msg.Stamp(), position);
        if (messageLibrary && thread == null)
        {
            var bar = Across(3);
            bar.HorizontalAlignment = HorizontalAlignment.Center;
            foreach (var symbol in ReactionSymbols)
            {
                var chosen = msg["reactions"].Rows().Any(r => r.Flag("mine") && r.Str("symbol") == symbol);
                var item = Tap(EmojiMark(symbol, 22, chosen ? "FFFFFF" : Ink), () => React(msg, symbol), 7, 5,
                    chosen ? Accent : "00000000", 21);
                bar.Children.Add(item);
            }
            box.Children.Add(bar);
            box.Children.Add(Divider());
        }
        var path = MessagePath(msg);
        bool channel = thread == null && room.Str("type") == "channel";
        bool own = msg.Str("sender") == user;
        if (CanSend) box.Children.Add(MenuItem("\uE97A", T("Reply"), () => Quote(msg, false)));
        if (msg.Str("text") != "") box.Children.Add(MenuItem("\uE8C8", T("Copy"), async () =>
        {
            var data = new DataPackage();
            data.SetText(msg.Str("text"));
            Clipboard.SetContent(data);
            await Close();
        }));
        if (msg["attachment"] != null) box.Children.Add(MenuItem("\uE896", T("Download"), () => Download(msg)));
        box.Children.Add(MenuItem("\uE72A", T("Forward"), () => ForwardTo(msg)));
        if (room.Str("type") != "saved") box.Children.Add(MenuItem("\uE734", T("Bookmark"), () => SaveMessage(msg)));
        if (thread == null && (channel ? Right(room, 8) : room.Flag("canPost")))
        {
            bool pinned = room.Num("pinnedMessage") == msg.Seq();
            box.Children.Add(MenuItem("\uE718", pinned ? T("Unpin") : T("Pin"), () => Change(path + "/pin", Obj(("value", !pinned)))));
        }
        box.Children.Add(MenuItem("\uE762", T("SelectMessage"), () => SelectMessage(msg)));
        if (channel ? Right(room, 2) : own)
            box.Children.Add(MenuItem("\uE70F", T("Edit"), () => Quote(msg, true)));
        if (channel ? Right(room, 4) : own || room.Flag("canModerate"))
            box.Children.Add(MenuItem("\uE74D", T("Delete"), () => Ask(T("DeleteMessage"), () => Change(path + "/delete", Obj())), danger: true));
        return Task.CompletedTask;
    }
    private Task ForwardTo(JsonObject msg) => ChooseDestination(id => Forward(msg, id), () => SaveMessage(msg));

    private Task ChooseDestination(Func<string, Task> forward, Func<Task> save)
    {
        var box = Show(T("ForwardTo"), dense: true);
        var query = Input(T("Search"));
        query.Margin = new(14, 8, 14, 8);
        box.Children.Add(query);
        if (Room.Str("type") != "saved") box.Children.Add(MenuItem("\uE734", T("SavedMessages"), save));
        var targets = Stack(0);
        void Filter()
        {
            targets.Children.Clear();
            foreach (var r in Chats.Where(r => r.Flag("canPost") && Title(r).Contains(query.Text.Trim(), StringComparison.OrdinalIgnoreCase)))
            {
                var line = Row(1, Avatar(r, 36), Label(Title(r), 14, Ink, true));
                line.ColumnSpacing = 12;
                targets.Children.Add(Tap(line, () => forward(r.Id()), 16, 7, radius: 0));
            }
        }
        Filter();
        query.TextChanged += (_, _) => Filter();
        box.Children.Add(targets);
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
