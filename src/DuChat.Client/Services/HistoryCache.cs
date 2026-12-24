#if __WASM__
using System.Runtime.InteropServices.JavaScript;
#else
using Microsoft.Data.Sqlite;
using System.Text;
#endif

namespace DuChat.Client;

// Ordered keys give SQLite and IndexedDB the same page boundaries. Cursor and changed
// messages are committed together. No account-wide message list lives in memory.
internal sealed partial class HistoryCache(string scope = "")
{
    private readonly string prefix = "h2/" + scope + "/";
    private readonly SemaphoreSlim writes = new(1, 1);
    private string Messages(string room) => prefix + "m/" + room + "/";
    private string State(string room) => prefix + "s/" + room;
    private static string SeqKey(long value) => value.ToString("D19", System.Globalization.CultureInfo.InvariantCulture);

    public static async Task Delete(string scope)
    {
        await new HistoryCache(scope).Clear();
        await TransferParts.Forget(scope);
        await Device.Save("history" + scope, "");
        await Device.Save("offline" + scope, "");
    }

    public async Task Clear()
    {
        await writes.WaitAsync();
        try { await Range(prefix, prefix + "~", 0, Obj()); }
        finally { writes.Release(); }
    }

    public async Task<int> Count() => int.Parse(await Range(prefix + "m/", prefix + "m/~", 0));
    private static async Task<List<JsonObject>> Read(string from, string to, int limit) =>
        JsonNode.Parse(await Range(from, to, limit)).Rows().ToList();

    public async Task<List<JsonObject>> Page(string room, long before = long.MaxValue, int limit = 50)
    {
        var rows = await Read(Messages(room), Messages(room) + SeqKey(before), limit);
        rows.Reverse();
        return rows;
    }

    public async Task<JsonArray> Search(IEnumerable<string> rooms, string term, DateTime? day, int offset)
    {
        var matches = new List<JsonObject>();
        foreach (var id in rooms)
        {
            long before = long.MaxValue;
            while (true)
            {
                var page = await Page(id, before, 100);
                matches.AddRange(page.Where(m => !m.Flag("deleted") &&
                    (m.Str("text").Contains(term, StringComparison.OrdinalIgnoreCase) ||
                     m["attachment"].Str("name").Contains(term, StringComparison.OrdinalIgnoreCase)) &&
                    (day == null || DateTimeOffset.TryParse(m.Str("sentAt"), out var at) && at.LocalDateTime.Date == day)));
                matches = matches.OrderByDescending(m => m.Str("sentAt")).Take(offset + 50).ToList();
                if (page.Count < 100) break;
                before = page[0].Seq();
            }
        }
        return new JsonArray(matches.Skip(offset).Select(m => m.DeepClone()).ToArray());
    }

    public async Task<HashSet<string>> Purge(JsonNode rooms)
    {
        await writes.WaitAsync();
        try
        {
            var allowed = rooms.Rows().ToDictionary(r => r.Id());
            var stale = new HashSet<string>();
            foreach (var state in await Read(State(""), State("~"), int.MaxValue))
            {
                var id = state.Id();
                if (!allowed.TryGetValue(id, out var room))
                {
                    var changes = Obj();
                    changes[State(id)] = null;
                    await Range(Messages(id), Messages(id) + "~", 0, changes);
                }
                if (room == null) continue;
                if (room.Num("eventCursor") != state.Num("cursor")) stale.Add(id);
                long cleared = room.Num("clearedTo");
                if (state.Num("clearedTo") < cleared)
                {
                    state["clearedTo"] = cleared;
                    await Range(Messages(id), Messages(id) + SeqKey(cleared + 1), 0, Obj((State(id), state.DeepClone())));
                }
            }
            return stale;
        }
        finally { writes.Release(); }
    }

    public async Task<List<JsonObject>> Fetch(ChatApi api, string room, string query, Func<bool> current,
        bool cachedOnly = false, int window = 50)
    {
        await writes.WaitAsync();
        try
        {
            if (!current()) return [];
            var state = (await Read(State(room), State(room) + "~", 1)).SingleOrDefault();
            if (cachedOnly && state == null) return [];
            string path = $"rooms/{room}/";
            var start = Messages(room);
            while (current())
            {
                var cursor = state == null ? "" : "?after=" + state.Num("cursor");
                var changes = await api.Call(path + "changes" + cursor);
                if (!current()) return [];
                long cleared = changes.Num("clearedTo");
                state = Obj(("id", room), ("cursor", changes.Num("cursor")), ("clearedTo", cleared));
                var batch = Obj((State(room), state));
                foreach (var msg in changes["messages"].Rows()) batch[start + SeqKey(msg.Seq())] = msg.DeepClone();
                await Range(start, start + (changes.Flag("reset") ? "~" : SeqKey(cleared + 1)), 0, batch);
                if (!changes.Flag("more")) break;
            }
            if (!current() || cachedOnly) return [];
            if (query == "") return await Page(room, limit: window);
            var page = (await api.Call(path + "messages" + query)).Rows().ToList();
            if (!current()) return [];
            var older = Obj();
            foreach (var msg in page) older[start + SeqKey(msg.Seq())] = msg.DeepClone();
            await Range(start, start, 0, older);
            return page;
        }
        finally { writes.Release(); }
    }

#if __WASM__
    [JSImport("historyRange", "duchat")]
    private static partial Task<string> BrowserRange(string from, string to, int limit, string changes);
    internal static Task<string> Range(string from, string to, int limit, JsonObject? changes = null) =>
        BrowserRange(from, to, limit, changes?.ToJsonString() ?? "");
#else
    internal static Task<string> Range(string from, string to, int limit, JsonObject? changes = null) => Task.Run(() =>
    {
        Directory.CreateDirectory(Device.Root);
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(Device.Root, "history-v2.db"), Pooling = false
        }.ConnectionString);
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "PRAGMA auto_vacuum=FULL; CREATE TABLE IF NOT EXISTS history(k TEXT PRIMARY KEY, data BLOB NOT NULL) WITHOUT ROWID";
        cmd.ExecuteNonQuery();
        cmd.Parameters.AddWithValue("$from", from);
        cmd.Parameters.AddWithValue("$to", to);
        const string range = " WHERE k >= $from AND k < $to";
        if (changes == null)
        {
            if (limit == 0)
            {
                cmd.CommandText = "SELECT COUNT(*) FROM history" + range;
                return cmd.ExecuteScalar()!.ToString()!;
            }
            cmd.CommandText = "SELECT data FROM history" + range + " ORDER BY k DESC LIMIT $limit";
            cmd.Parameters.AddWithValue("$limit", limit);
            using var reader = cmd.ExecuteReader();
            var records = new List<string>();
            while (reader.Read()) records.Add(Encoding.UTF8.GetString(Device.Crypt((byte[])reader[0], false)));
            return "[" + string.Join(",", records) + "]";
        }
        using var tx = db.BeginTransaction();
        cmd.Transaction = tx;
        cmd.CommandText = "DELETE FROM history" + range;
        cmd.ExecuteNonQuery();
        foreach (var (key, value) in changes)
        {
            cmd.Parameters.Clear();
            cmd.Parameters.AddWithValue("$key", key);
            cmd.CommandText = "DELETE FROM history WHERE k=$key";
            if (value != null)
            {
                cmd.CommandText = "INSERT OR REPLACE INTO history(k,data) VALUES($key,$value)";
                cmd.Parameters.AddWithValue("$value", Device.Crypt(Encoding.UTF8.GetBytes(value.ToJsonString()), true));
            }
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
        return "";
    });
#endif
}
