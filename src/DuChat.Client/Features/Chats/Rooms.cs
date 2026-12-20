namespace DuChat.Client;

public sealed partial class MainPage
{
    private string selected = "";
    private JsonObject? Room => rooms.Rows().FirstOrDefault(r => r.Id() == selected);
    private IEnumerable<JsonObject> Chats => rooms.Rows().Where(r => r.Str("type") != "saved" && !r.Flag("removed") &&
        (r.Str("type") != "direct" || r.Num("latest") > 0 || !string.IsNullOrWhiteSpace(drafts.GetValueOrDefault(r.Id()))));
    private JsonObject? SavedRoom => rooms.Rows().FirstOrDefault(r => r.Str("type") == "saved");

    private Task OpenSaved() => SavedRoom is { } saved ? Open(saved.Id()) : Create("saved", Obj());

    private void Status()
    {
        search.PlaceholderText = api.Online ? T("Search") : T("Connecting");
    }

    private static string Title(JsonObject r) => r.Str("type") == "saved" ? T("SavedMessages") : r.Str("title");
    private static string Kind(JsonObject r) => r.Str("type") switch
    {
        "direct" => "@" + r.Str("avatarName"),
        "topic" => T("Topic"),
        "group" => T("Group"),
        "channel" => T("Channel"),
        _ => T("OnlyYou")
    };

    private Border Avatar(JsonObject room, int size)
    {
        var avatar = Initial(Title(room), size, room.Str("type") switch
        {
            "saved" => "\uE734",
            "topic" => "\uE8F2",
            _ => null
        });
        if (room.Str("avatarVersion") is { Length: > 0 } version)
        {
            string path = room.Str("avatarName") is { Length: > 0 } name
                ? "avatars/" + Escape(name) : $"rooms/{room.Id()}/avatar";
            _ = Picture(avatar, path + "?v=" + Escape(version));
        }
        return avatar;
    }

    private Task Direct(string name)
    {
        var existing = rooms.Rows().FirstOrDefault(r => r.Str("type") == "direct" &&
            r.Str("avatarName").Equals(name, StringComparison.OrdinalIgnoreCase));
        return existing != null ? OpenResult(existing.Id()) : Create("rooms", Obj(("type", "direct"), ("members", Strings([name]))));
    }

    private async Task Create(string path, JsonObject data)
    {
        var source = api;
        var result = await source.Call(path, data);
        if (source != api || !signedIn) return;
        await Close();
        globalSearch = false;
        category = "";
        folder = filter = "";
        archive = false;
        await Refresh();
        if (source != api || !signedIn) return;
        BuildRail();
        await Open(result.Id());
    }

    private static string PeerStatus(JsonObject room)
    {
        if (room.Flag("online")) return T("Online");
        return DateTimeOffset.TryParse(room.Str("lastSeen"), out var time)
            ? T("LastSeen") + " " + time.LocalDateTime.ToString("g", Culture) : Kind(room);
    }

    private static bool Right(JsonObject room, int bit) => (room.Num("channelRights") & bit) != 0;
}
