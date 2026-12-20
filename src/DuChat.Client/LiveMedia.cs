namespace DuChat.Client;

public sealed partial class MainPage
{
    private int callVersion;
    private string ringing = "";
    private bool CanCall(JsonObject room) => extended && room.Str("type") == "direct" &&
        friends.Rows().Any(p => p.Str("username") == room.Str("avatarName") && p.Str("state") == "friend");

    private Task Calls()
    {
        var box = Show(T("Calls"), dense: true);
        HelpText(box, T("CallHelp"));
        foreach (var peer in MatchingContacts("").Where(p => p.Str("state") == "friend"))
        {
            var name = peer.Str("username");
            var status = rooms.Rows().FirstOrDefault(r => r.Str("type") == "direct" && r.Str("avatarName") == name);
            async Task Choose()
            {
                if (status != null) await CallChoice(status);
                else
                {
                    await Direct(name);
                    if (Room is { } current && current.Str("avatarName") == name) await CallChoice(current);
                }
            }
            box.Children.Add(MenuItem("\uE717", peer.Str("displayName"), Choose, status == null ? "@" + name : PeerStatus(status)));
        }
        box.Children.Add(MenuItem("\uE8FA", T("Contacts"), Contacts));
        box.Children.Add(MenuItem("\uE767", T("AudioSettings"), AudioSettings));
        return Task.CompletedTask;
    }

    private Task CallChoice(JsonObject room)
    {
        var box = Show(Title(room), dense: true);
        async Task Dial(bool video)
        {
            var source = api;
            try
            {
                var call = await source.Call("rooms/" + room.Id() + "/call", Obj(("video", video)));
                if (source != api || !signedIn) return;
                await Close();
                await LaunchMedia("call", call.Str("token"));
            }
            catch (RequestError e) when (e.Status is 404 or 409) { Toast(T("UnavailableCall")); }
        }
        box.Children.Add(MenuItem("\uE717", T("VoiceCall"), () => Dial(false)));
        box.Children.Add(MenuItem("\uE714", T("VideoCall"), () => Dial(true)));
        HelpText(box, T("CallHelp"));
        return Task.CompletedTask;
    }

    private async void IncomingCall(string id, string room, string media)
    {
        if (media == "stop" && ringing != id) return;
        int version = ++callVersion;
        CallBanner.Children.Clear();
        if (media == "stop") return;
        ringing = id;
        var source = api;
        var chat = rooms.Rows().FirstOrDefault(r => r.Id() == room);
        if (chat == null)
        {
            await Run(() => Refresh(true));
            if (source != api || version != callVersion) return;
            chat = rooms.Rows().FirstOrDefault(r => r.Id() == room);
        }
        if (chat == null) return;
        async Task Reply(bool accept)
        {
            if (version != callVersion || source != api) return;
            CallBanner.Children.Clear();
            var response = await source.Call($"calls/{id}/reply", Obj(("accept", accept)));
            if (accept && source == api && signedIn) await LaunchMedia("call", response.Str("token"));
        }
        var label = Stack(2, Label(Title(chat), 15, Ink, true), Label(media == "video" ? T("VideoCall") : T("VoiceCall"), 13, Soft));
        var row = Row(1, Avatar(chat, 42), label, Icon("\uE711", T("Decline"), () => Reply(false), "FFFFFF", Danger, 44),
            Icon("\uE717", T("Accept"), () => Reply(true), "FFFFFF", "269964", 44));
        row.ColumnSpacing = 10;
        var banner = Box(row, Paper, 20, 14, 12);
        banner.BorderThickness = new(1);
        banner.BorderBrush = Paint(Line);
        CallBanner.Children.Add(banner);
        await Task.Delay(TimeSpan.FromMinutes(1));
        if (version == callVersion) CallBanner.Children.Clear();
    }

    private async Task PlayMedia(JsonObject message)
    {
        var source = api;
        var grant = await source.Call(MessagePath(message) + "/play", Obj());
        if (source != api || !signedIn) return;
        await LaunchMedia(message["attachment"].Str("mime") == "image/gif" ? "gif" : "video", grant.Str("token"));
    }

    private static string MediaPath(string kind, string token) => "/live.html#" + kind + "/" + token + "/" + Locale;
    private Task LaunchMedia(string kind, string token)
    {
        var path = MediaPath(kind, token);
#if __WASM__
        Device.OpenLive(path);
        return Task.CompletedTask;
#else
        return OpenLive();
        async Task OpenLive()
        {
            if (!await Windows.System.Launcher.LaunchUriAsync(new Uri(api.Origin, path)))
                throw new InvalidDataException(T("UnavailableCall"));
        }
#endif
    }
}
