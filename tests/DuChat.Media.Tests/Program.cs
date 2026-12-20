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
