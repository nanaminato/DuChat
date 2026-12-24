global using System.Text.Json.Nodes;
global using static DuChat.Client.Wire;
global using static DuChat.Client.TestResources;
using DuChat.Client;

static void Assert(bool condition)
{
    if (!condition) throw new InvalidOperationException("Cache invariant failed");
}
try
{
    var api = new ChatApi();
    var first = new HistoryCache("account-a");
    var second = new HistoryCache("account-b");
    var page = await first.Fetch(api, "room", "", () => true);
    Assert(page.Count == 50 && page[0].Seq() == 21 && page[^1].Seq() == 70);
    Assert(await second.Count() == 0);
    await first.Fetch(api, "room", "?before=21", () => true);
    Assert(await first.Count() == 70);
    var reopened = new HistoryCache("account-a");
    var old = await reopened.Page("room", 21);
    Assert(old.Count == 20 && old[1].Flag("deleted") && old[0].Str("text") == "replacement");
    Assert((await reopened.Search(["room"], "replacement", null, 0)).Count == 1);
    await reopened.Purge(new JsonArray(Obj(("id", "room"), ("clearedTo", 30))));
    Assert(await first.Count() == 40);
    await reopened.Purge(new JsonArray());
    Assert(await first.Count() == 0);
    var parts = new TransferParts("account-a", "one");
    var data = new byte[TransferParts.Size];
    Random.Shared.NextBytes(data);
    await parts.Write(0, data);
    await parts.Write(data.Length, [10, 20, 30]);
    await reopened.Clear();
    Assert(await new TransferParts("account-a", "one").Received() == data.Length + 3);
    var actual = await parts.Read(0);
    Assert(data.SequenceEqual(actual));
    Assert(await new TransferParts("account-b", "one").Received() == 0);
    await parts.Remove();
    Assert(await parts.Received() == 0);
    Console.WriteLine("PASS SQLite cache, restart, search, cursor, purging, transfer recovery and account isolation");
}
finally
{
    Directory.Delete(Device.Root, recursive: true);
}

namespace DuChat.Client
{
    // Isolate platform key storage and network access from the SQLite integration test.
    internal static class Device
    {
        internal static readonly string Root = Directory.CreateTempSubdirectory("duchat-storage-").FullName;
        public static Task Save(string key, string value) => Task.CompletedTask;
        public static byte[] Crypt(byte[] value, bool write) => value;
    }

    internal static class TestResources
    {
        public static string T(string key) => key;
        public static string Locale => "en";
        public static System.Globalization.CultureInfo Culture => System.Globalization.CultureInfo.InvariantCulture;
    }

    internal sealed partial class ChatApi
    {
        private readonly HttpClient http = new();
        private static Task Check(HttpResponseMessage response) => Task.CompletedTask;
        public Task<JsonNode> Call(string path, JsonNode? body = null)
        {
            static JsonArray Rows(int start, int count) => new(Enumerable.Range(start, count)
                .Select(n => Obj(("sequence", n), ("text", "initial"))).ToArray());
            return Task.FromResult<JsonNode>(path switch
            {
                "rooms/room/changes" => Obj(("cursor", 70), ("reset", true), ("messages", Rows(21, 50))),
                "rooms/room/changes?after=70" => Obj(("cursor", 72), ("messages", new JsonArray(
                    Obj(("sequence", 1), ("text", "replacement")), Obj(("sequence", 2), ("deleted", true))))),
                "rooms/room/messages?before=21" => Older(),
                _ => throw new InvalidOperationException(path)
            });

            static JsonArray Older()
            {
                var page = Rows(1, 20);
                page[0]!["text"] = "replacement";
                page[1]!["deleted"] = true;
                return page;
            }
        }
    }
}
