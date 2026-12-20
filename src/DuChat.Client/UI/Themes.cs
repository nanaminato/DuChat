namespace DuChat.Client;

// A theme includes both modes. Accent and wallpaper overrides are independent.
internal sealed record ChatColors(string Paper, string Field, string Line, string Ink, string Soft,
    string Link, string Wall, string Outgoing, string Receipt, string Pattern);
internal sealed record ChatTheme(string Id, string LabelKey, string Accent, ChatColors Light, ChatColors Night)
{
    public static readonly ChatTheme[] All =
    [
        new("classic", "Classic", "419FD9",
            new("FFFFFF","F1F1F1","E6E6E6","161B20","8D989F","138BCE","9ACB93","EFFDDE","58A34B","224E33"),
            new("17212B","242F3D","101921","F5F5F5","94A3B3","65B9F3","0E1621","2B5278","77CAED","7398B4")),
        new("midnight", "Midnight", "52A897",
            new("FFFFFF","F1F5F4","DFEAE9","1D3034","708D8C","29897A","C6E5DC","C1F1DC","357666","275652"),
            new("222D33","2C3A42","1B242A","F7FAFA","A2B7BC","72C7B7","172127","38514D","8ED4C1","7BA59A")),
        new("sky", "ThemeSky", "2086C2",
            new("FFFFFF","F0F4F7","E3EBF0","182B3B","647C8D","1475AC","DCECF3","D9F9CE","377452","49778B"),
            new("172533","233648","32485A","F0F6FC","A3B7C9","70C7FF","0F1C29","215651","8DD8CA","86B2C6")),
        new("pine", "ThemePine", "137C6A",
            new("FAFFFD","E7F3EE","D8EBE3","173631","57736A","087362","D2E8DC","B9F2D7","236645","387762"),
            new("132D29","21423D","31544C","E9F9F4","A1C2B6","66DEB6","0B221E","195B4E","91E7C9","7CBFAA")),
        new("iris", "ThemeIris", "7554BC",
            new("FFFDFF","F1EDF9","E7DFF3","302340","78678B","6743AD","E8E2F5","E0D2FF","65459B","7862A8"),
            new("29243B","383151","443B61","FAF5FF","C3B7DE","C4A8FF","19172A","503E7A","D6C1FF","A092CB")),
        new("rose", "ThemeRose", "B94667",
            new("FFFCFC","F9EDF0","F3DDE3","412735","88616C","AB3657","F3E1E6","FFD5DE","96435B","AF6A81"),
            new("34212B","492E3B","563A48","FFF1F5","D8AFBE","FFA7C2","23151E","71374F","FFBDD1","DB97AC")),
        new("ocean", "ThemeSea", "3563AE",
            new("FCFCFF","EAF0FC","DBE4F3","132B47","536D90","275AA7","D6E3F5","C7E2FF","24568C","436DA3"),
            new("15203B","213354","2B4164","EDF3FF","A4B7DC","92B8FF","09142B","254C86","A7D4FF","7396D8"))
    ];

    public static ChatTheme Find(string id) => All.FirstOrDefault(t => t.Id == id) ?? All[0];
    public ChatColors Colors(bool dark) => dark ? Night : Light;
}
