namespace DuChat.Client;

public sealed partial class MainPage
{
    private int alert;

    private async void Toast(string message)
    {
        var serial = ++alert;
        Notice.Text = message;
        Banner.Visibility = Visibility.Visible;
        await Task.Delay(3200);
        if (serial == alert) Banner.Visibility = Visibility.Collapsed;
    }

    private void NotifyChanges(JsonNode previous, JsonNode next)
    {
        if (prefs.Flag("hideAlerts")) return;
        var config = settings["notifications"];
        foreach (var room in next.Rows())
        {
            var key = room.Str("type") switch { "direct" => "direct", "channel" => "channels", _ => "groups" };
            if (room.Flag("muted") || !config.Flag(key) || room.Num("unread") == 0 || (active && selected == room.Id())) continue;
            var old = previous.Rows().FirstOrDefault(r => r.Id() == room.Id());
            if (room.Num("latest") <= old.Num("latest")) continue;
            Toast(Title(room) + " · " + (!config.Flag("preview") ? T("NewMessage") : room.Flag("lastVoice") ? T("VoiceNote") : room.Str("preview")));
            if (config.Flag("sound") && !room.Flag("lastSilent")) Device.Notify();
            break;
        }
    }

    private void UpdateUnreadCount()
    {
        if (!signedIn) return;
        var visible = Chats.Where(r => !r.Flag("archived") && (!prefs.Flag("omitMuted") || !r.Flag("muted")));
        var count = visible.Sum(r => prefs.Flag("countChats")
            ? r.Num("unread") > 0 || r.Flag("markedUnread") ? 1L : 0L
            : Math.Max(r.Num("unread"), r.Flag("markedUnread") ? 1L : 0L));
        App.Host.Title = count > 0 ? $"DuChat ({count})" : "DuChat";
    }
}
