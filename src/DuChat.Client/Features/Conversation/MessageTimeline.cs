namespace DuChat.Client;

public sealed partial class MainPage
{
    private void DrawMessages(bool older = false, bool appending = false)
    {
        if (Room is not { } room) return;
        double offset = history.VerticalOffset;
        double height = history.ScrollableHeight;
        bool end = !appending && height - offset < 90;
        timeline.Children.Clear();
        void Center(UIElement item)
        {
            var label = Box(item, ServiceColor, 14, 11, 3);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.Margin = new(0, 4, 0, 6);
            timeline.Children.Add(label);
        }
        if (messages.Count >= 50 && messages[0].Seq() > room.Num("clearedTo") + 1 && (thread == null || messages.Count < thread.Num("count")))
            Center(Tap(Label(T("EarlierMessages"), 13, "FFFFFF"), () => Fetch(true), 4, 2));
        string date = "";
        Border? marker = null;
        int first = unreadAfter < 0 ? -1 : messages.FindIndex(m => m.Seq() > unreadAfter &&
            m.Str("sender") != user && !m.Flag("deleted"));
        bool Joined(int index)
        {
            if (index <= 0 || index == first || index >= messages.Count) return false;
            var a = messages[index - 1];
            var b = messages[index];
            return a.Str("sender") == b.Str("sender") && !a.Flag("deleted") && !b.Flag("deleted") &&
                a.Str("forwardedFrom") == b.Str("forwardedFrom") && b.Num("replyTo") == 0 &&
                DateTimeOffset.TryParse(a.Str("sentAt"), out var from) && DateTimeOffset.TryParse(b.Str("sentAt"), out var to) &&
                from.LocalDateTime.Date == to.LocalDateTime.Date && (to - from).TotalMinutes is >= 0 and < 5;
        }
        for (int index = 0; index < messages.Count; index++)
        {
            var msg = messages[index];
            if (DateTimeOffset.TryParse(msg.Str("sentAt"), out var stamp))
            {
                var day = stamp.LocalDateTime;
                string heading = DateLabel(day);
                if (date != heading)
                {
                    var title = Label(heading, 12, "FFFFFF", true);
                    if (chatActions && thread == null)
                    {
                        var dateButton = Tap(title, () => Calendar(day.Date, room.Id()), 0, 0);
                        ToolTipService.SetToolTip(dateButton, T("JumpDate"));
                        Center(dateButton);
                    }
                    else Center(title);
                    date = heading;
                }
            }
            if (index == first)
            {
                var label = Label(T("UnreadMessages"), 13, Link, true);
                label.HorizontalAlignment = HorizontalAlignment.Center;
                marker = Box(label, "EF" + Paper, 0, 0, 5);
                marker.Margin = new(Wide ? -14 : -9, 4, Wide ? -14 : -9, 4);
                timeline.Children.Add(marker);
            }
            bool joined = Joined(index);
            var bubble = Bubble(room, msg, joined, Joined(index + 1));
            if (joined) bubble.Margin = new(0, -3, 0, 0);
            if (!Selecting || msg.Flag("deleted")) timeline.Children.Add(bubble);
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
            var note = item.Flag("failed") ? T("FailedRetry") : item.Flag("paused") ? T("ResumeTransfer") :
                item.Num("size") > 0 ? T("Pending") + " · " + item.Num("progress") + "%" : T("Pending");
            var waiting = Tap(Stack(3, Label(item.Str("text") + item.Str("name"), 15, Ink, wrap: true), Label(note, 12, Danger)),
                () => Pending(item), 14, 8, Paper, 16);
            waiting.MaxWidth = Math.Max(190, ChatWidth * .74);
            waiting.HorizontalAlignment = HorizontalAlignment.Right;
            timeline.Children.Add(waiting);
        }
        if (messages.Count == 0 && timeline.Children.Count == 0) Center(Label(T("NoMessagesYet"), 13, "FFFFFF"));
        if (jump > 0)
        {
            if (messages.Count > 0 && messages[^1].Seq() < room.Num("latest"))
                Center(Tap(Label(T("NextPage"), 13, "FFFFFF"), LoadLater, 6, 2));
            Center(Tap(Label(T("LatestMessages"), 14, "FFFFFF", true), () => Open(selected, latest: true), 6, 2));
        }
        var view = history;
        bool locating = locateUnread && messages.Count > 0;
        if (locating) view.UpdateLayout();
        DispatcherQueue.TryEnqueue(() =>
        {
            if (view != history || Room == null) return;
            view.UpdateLayout();
            if (locating && locateUnread)
            {
                var position = marker?.TransformToVisual(timeline).TransformPoint(new(0, 0)).Y ?? 0;
                view.ChangeView(null, Math.Max(0, position - 36), null, true);
                locateUnread = false;
                _ = Run(Mark);
                return;
            }
            view.ChangeView(null, older ? Math.Max(0, offset + view.ScrollableHeight - height) : end ? view.ScrollableHeight : offset, null, true);
        });
    }
}
