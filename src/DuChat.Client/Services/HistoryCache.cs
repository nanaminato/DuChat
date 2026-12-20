namespace DuChat.Client;

/// <summary>Recent message snapshots for one signed-in account, stored on native clients only.</summary>
internal sealed class HistoryCache
{
    private const int MaxRooms = 24;
    private const int MessagesPerRoom = 50;
    private readonly string key;
    private readonly JsonObject rooms;

    public HistoryCache() : this("", "") { }

    private HistoryCache(string scope, string json)
    {
        key = Key(scope);
        rooms = Parse(json);
    }

    private static string Key(string scope) => "history" + scope;
    public static async Task<HistoryCache> Load(string scope) => new(scope, await Device.Read(Key(scope)));
    public static Task Delete(string scope) => Device.Save(Key(scope), "");

    public int Count => rooms.Sum(pair => pair.Value.Rows().Count());

    public IEnumerable<JsonObject> Messages(string room) => room == ""
        ? rooms.SelectMany(pair => pair.Value.Rows())
        : rooms[room].Rows();

    public void Remember(string id, List<JsonObject> data)
    {
        rooms.Remove(id);
        rooms[id] = new JsonArray(data.TakeLast(MessagesPerRoom).Select(m => m.DeepClone()).ToArray());
        while (rooms.Count > MaxRooms) rooms.Remove(rooms.First().Key);
    }

    public bool Purge(JsonNode memberships)
    {
        var allowed = memberships.Rows().ToDictionary(r => r.Id(), r => r.Num("clearedTo"));
        var stale = rooms.Select(p => p.Key).Where(id => !allowed.ContainsKey(id) ||
            rooms[id].Rows().Any(m => m.Seq() <= allowed[id])).ToArray();
        foreach (var id in stale) rooms.Remove(id);
        return stale.Length != 0;
    }

    public void Clear() => rooms.Clear();
    public Task Save() => Device.Save(key, rooms.ToJsonString());
}
