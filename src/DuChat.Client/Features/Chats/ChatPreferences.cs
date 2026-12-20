namespace DuChat.Client;

public sealed partial class MainPage
{
    private Task RoomMenu(JsonObject room, Windows.Foundation.Point? anchor = null)
    {
        var panel = ContextActions(Title(room), anchor);
        panel.Children.Add(MenuItem("\uE77B", InfoTitle(room), () => Details(room)));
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
        HistoryOptions(panel, room);
        return Task.CompletedTask;
    }

    private void RoomPreferences(StackPanel panel, JsonObject room)
    {
        foreach (var (key, icon, on, off) in new[] { ("muted", "\uE7ED", "Mute", "Unmute"),
                     ("pinned", "\uE718", "PinChat", "Unpin"), ("archived", "\uE7B8", "Archive", "Unarchive") })
        {
            var active = room.Flag(key);
            if (key == "muted" && extended)
            {
                panel.Children.Add(MenuItem(icon, active ? MuteLabel(room) : T("Mute"), () => MuteOptions(room)));
                continue;
            }
            panel.Children.Add(MenuItem(icon, T(active ? off : on), async () =>
            {
                await Change($"rooms/{room.Id()}/preference", Obj(("key", key), ("value", !active)));
                if (Inspector.Visibility == Visibility.Visible && Room is { } current) await Details(current);
            }));
        }
    }

    private static string MuteLabel(JsonObject room) =>
        DateTimeOffset.TryParse(room.Str("muteUntil"), out var time)
            ? T("MutedUntil") + " " + time.LocalDateTime.ToString("g", Culture)
            : room.Flag("muted") ? T("MuteForever") : T("Notifications");

    private Task MutedChats()
    {
        var box = SettingsPage(T("MutedChats"), Notifications);
        foreach (var room in Chats.Where(r => r.Flag("muted")))
            box.Children.Add(Option("\uE7ED", Title(room), () => MuteOptions(room, MutedChats), MuteLabel(room)));
        if (box.Children.Count == 0) HelpText(box, T("NoResults"));
        return Task.CompletedTask;
    }

    private Task MuteOptions(JsonObject room, Func<Task>? back = null)
    {
        var box = Show(Title(room), back: back, dense: true);
        var source = api;
        HelpText(box, MuteLabel(room));
        foreach (var (minutes, label) in new[] { (60, "Hour"), (480, "EightHours"), (1440, "DayMute"),
                     (10080, "WeekMute"), (0, "MuteForever"), (-1, "Unmute") })
        {
            if (minutes < 0 && !room.Flag("muted")) continue;
            box.Children.Add(MenuItem(minutes < 0 ? "\uEA8F" : minutes == 0 ? "\uE7ED" : "\uE823", T(label), async () =>
            {
                var data = Obj(("key", "muted"), ("value", minutes >= 0));
                if (minutes > 0) data["minutes"] = minutes;
                await Change($"rooms/{room.Id()}/preference", data);
                if (!signedIn || api != source) return;
                if (back != null) await back();
                else if (Inspector.Visibility == Visibility.Visible && Room is { } current) await Details(current);
            }));
        }
        return Task.CompletedTask;
    }

    private void HistoryOptions(StackPanel panel, JsonObject room)
    {
        if (!extended || room.Str("type") is not ("direct" or "saved")) return;
        panel.Children.Add(Divider());
        panel.Children.Add(MenuItem("\uE75C", T("ClearHistory"), () => ConfirmHistory(room, false)));
        if (room.Str("type") == "direct")
            panel.Children.Add(MenuItem("\uE74D", T("RemoveChat"), () => ConfirmHistory(room, true), danger: true));
    }

    private Task ConfirmHistory(JsonObject room, bool remove)
    {
        string id = room.Id(), title = remove ? T("RemoveChat") : T("ClearHistory");
        long through = room.Num("latest");
        var source = api;
        var box = Show(title);
        box.Children.Add(Label(Title(room), 16, Ink, true, true));
        box.Children.Add(Label(remove ? T("RemoveChatHint") : T("ClearHint"), 14, Soft, wrap: true));
        var both = Check(T("ForBoth") + " · " + Title(room), false);
        if (room.Str("type") == "direct") box.Children.Add(both);
        box.Children.Add(Primary(title, async () =>
        {
            bool shared = both.IsChecked == true;
            var undo = Show(title);
            var page = sheetScroll;
            var status = Label("", 14, Ink, wrap: true);
            undo.Children.Add(status);
            var cancel = Primary(T("Undo"), Close);
            undo.Children.Add(cancel);
            for (int n = 5; n > 0; n--)
            {
                status.Text = (shared ? T("ForBoth") : T("OnlyYou")) + " · " + Title(room) + " · " + n;
                await Task.Delay(1000);
                if (source != api || !signedIn || page != sheetScroll) return;
            }
            cancel.IsEnabled = false;
            await source.Call($"rooms/{id}/history", Obj(("through", through), ("both", shared), ("remove", remove)));
            if (source != api || !signedIn) return;
            if (page == sheetScroll) await Close();
            if (remove) { recents.Remove(id); SaveRecents(); }
            await Refresh();
        }, true));
        box.Children.Add(Option("\uE711", T("Cancel"), Close));
        return Task.CompletedTask;
    }
}
