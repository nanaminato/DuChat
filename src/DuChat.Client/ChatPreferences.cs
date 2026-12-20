namespace DuChat.Client;

public sealed partial class MainPage
{
    private static string PeerStatus(JsonObject room)
    {
        if (room.Flag("online")) return T("Online");
        return DateTimeOffset.TryParse(room.Str("lastSeen"), out var time)
            ? T("LastSeen") + " " + time.LocalDateTime.ToString("g", Culture) : Kind(room);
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

    private Task ManagePhoto(JsonObject room)
    {
        var box = Show(T("UploadAvatar"), back: () => Details(room));
        var source = api;
        async Task Save(byte[]? data)
        {
            if (source != api || !signedIn) return;
            await Change($"rooms/{room.Id()}/avatar", Obj(("picture", data == null ? null : Convert.ToBase64String(data))), "PUT");
            if (api == source && Room is { } current && current.Id() == room.Id()) await Details(current);
        }
        box.Children.Add(Option("\uE91B", T("UploadAvatar"), async () =>
        {
            var page = sheetScroll;
            if (await Pick(true) is not { } file || page != sheetScroll) return;
            using var encoded = SkiaSharp.SKData.CreateCopy(file.Data);
            using var codec = SkiaSharp.SKCodec.Create(encoded);
            if (codec == null || (long)codec.Info.Width * codec.Info.Height > 32000000 ||
                codec.EncodedFormat is not (SkiaSharp.SKEncodedImageFormat.Png or SkiaSharp.SKEncodedImageFormat.Jpeg or SkiaSharp.SKEncodedImageFormat.Webp))
                throw new InvalidDataException(T("InvalidAvatar"));
            await Save(file.Data);
        }, "PNG / JPEG / WebP · 1 MiB"));
        if (room.Str("avatarVersion") != "")
            box.Children.Add(Option("\uE74D", T("ClearAvatar"), () => Ask(T("ClearAvatar") + "?", () => Save(null)), danger: true));
        return Task.CompletedTask;
    }
}
