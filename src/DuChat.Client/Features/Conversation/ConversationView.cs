namespace DuChat.Client;

public sealed partial class MainPage
{
    private Grid header = null!, footer = null!, emojiHost = null!;
    private ScrollViewer history = null!;
    private StackPanel timeline = null!;
    private string ServiceColor => Dark ? "AA31495E" : Palette.Theme.Id == "classic" ? "8040683A" : "9955788B";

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
            if (jump > 0) return Open(selected, latest: true);
            viewport.ChangeView(null, viewport.ScrollableHeight, null, prefs.Flag("instantScroll") || prefs.Flag("powerSave"));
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
        var pane = Column(1, header, middle, footer);
#if !__ANDROID__ && !__WASM__
        AttachmentDrop(pane);
#endif
        Chat.Children.Add(pane);
        DrawHeader();
        DrawMessages();
        Composer();
    }

    private void DrawHeader()
    {
        if (Room is not { } room) return;
        header.Children.Clear();
        if (Selecting) { SelectionBar(); return; }
        var back = Icon("\uE72B", T("Back"), () => { Back(); return Task.CompletedTask; });
        if (Wide && room.Str("type") != "saved" && thread == null && jump == 0) back.Visibility = Visibility.Collapsed;
        var name = Label(Title(room), Wide ? 14 : 16, Ink, true);
        var text = Stack(0, room.Flag("muted") ? Row(0, name, Glyph("\uE7ED", Soft, 14)) : name, thread == null
            ? ActivityLine(room, PeerStatus(room), 13, room.Flag("online") ? Link : Soft) : Label(CommentCount(thread.Num("count")), 13, Soft));
        var avatar = Avatar(room, 39);
        if (Wide) avatar.Visibility = Visibility.Collapsed;
        var title = Row(1, avatar, text);
        title.ColumnSpacing = Wide ? 0 : 10;
        var buttons = Across(0, Icon("\uE721", T("Search"), () => Search(selected)));
        if (CanCall(room) && (Wide || UiWidth >= 365))
            buttons.Children.Add(Icon("\uE717", T("Calls"), () => CallChoice(room)));
        if (Wide) buttons.Children.Add(Icon("\uE8A0", InfoTitle(room), () =>
        {
            if (Inspector.Visibility != Visibility.Visible) return room.Str("type") == "saved" && messageLibrary ? SavedSources(room) : Details(room);
            HideInspector();
            return Task.CompletedTask;
        }));
        buttons.Children.Add(Icon("\uE712", T("More"), () => ChatMenu(room, new Windows.Foundation.Point(UiWidth - (Inspector.Visibility == Visibility.Visible ? Inspector.Width : 0) - 298, 50))));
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
}
