using DuChat.Client;

static void Check(bool pass, string message)
{
    if (!pass) throw new InvalidOperationException(message);
}

var cache = new PreviewCache();
int calls = 0;
var download = new TaskCompletionSource<byte[]>();
Task<byte[]> Read(CancellationToken ct)
{
    calls++;
    return download.Task.WaitAsync(ct);
}
using var cancel = new CancellationTokenSource();
var thumbnail = cache.Read("room/1", Read);
var viewer = cache.Read("room/1", Read, cancel.Token);
cancel.Cancel();
try { await viewer; throw new Exception("Viewer should cancel"); } catch (OperationCanceledException) { }
download.SetResult([42]);
var bytes = await thumbnail;
Check(ReferenceEquals(bytes, await cache.Read("room/1", Read)) && calls == 1, "Download should be shared");
cache.Remove("room/1");
await cache.Read("room/1", Read);
Check(calls == 2, "Removed media must be evicted");

download = new();
var stale = cache.Read("room/2", _ => download.Task);
cache.Clear();
download.SetResult([7]);
await stale;
Check((await cache.Read("room/2", _ => Task.FromResult<byte[]>([8])))[0] == 8, "Stale completion repopulated cache");

int hits = 0;
Task<byte[]> Large(CancellationToken token)
{
    hits++;
    return Task.FromResult(new byte[5 * 1024 * 1024]);
}
foreach (var key in new[] { "A", "B", "A", "C", "A", "B" }) await cache.Read(key, Large);
Check(hits == 4, "Byte limit or least-recently-used order is incorrect");
try { await cache.Read("retry", _ => Task.FromException<byte[]>(new IOException())); } catch (IOException) { }
Check((await cache.Read("retry", _ => Task.FromResult<byte[]>([9])))[0] == 9, "Failed transfer was cached");
Console.WriteLine("PASS concurrent reads, cancellation, invalidation, memory budget and retry");

// Exercise the same loopback bridge used by the native WebViews. The fake
// upstream rejects any resource other than the current message.
var api = new ChatApi();
using var http = new HttpClient(new HttpClientHandler { UseProxy = false });
using (var relay = await VideoStream.Open(api, "rooms/one/messages/7"))
{
    Check(new Uri(relay.Url).IsLoopback, "range relay must not listen on a public interface");
    using var seek = new HttpRequestMessage(HttpMethod.Get, relay.Url);
    seek.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(8_000_000, 8_000_002);
    using var result = await http.SendAsync(seek);
    Check(result.StatusCode == System.Net.HttpStatusCode.PartialContent &&
          result.Content.Headers.ContentRange?.From == 8_000_000 &&
          result.Content.Headers.ContentType?.MediaType == "video/mp4", "incorrect partial response");
    var range = await result.Content.ReadAsByteArrayAsync();
    Check(range.SequenceEqual(new byte[] { 1, 2, 3 }), "corrupted range");
    try { await http.GetAsync(relay.Url + "/other"); }
    catch (HttpRequestException) { }
    Check(api.Calls == 1, "unexpected URL reached the authorized client");
}
Console.WriteLine("PASS native range relay, content headers and single-message isolation");

namespace DuChat.Client
{
    internal sealed class ChatApi
    {
        public int Calls { get; private set; }
        public Task<HttpResponseMessage> Video(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            if (request.RequestUri?.OriginalString != "rooms/one/messages/7/attachment" ||
                request.Headers.Range?.ToString() != "bytes=8000000-8000002")
                throw new HttpRequestException();
            var response = new HttpResponseMessage(System.Net.HttpStatusCode.PartialContent)
            {
                Content = new ByteArrayContent([1, 2, 3])
            };
            response.Content.Headers.ContentType = new("video/mp4");
            response.Content.Headers.ContentRange = new(8_000_000, 8_000_002, 12_000_000);
            return Task.FromResult(response);
        }
    }
}
