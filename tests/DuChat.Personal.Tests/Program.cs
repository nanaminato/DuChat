using DuChat.Personal;
using System.Security.Cryptography;

static void Assert(bool ok, string description)
{
    if (!ok) throw new Exception(description);
}
static async Task Until(Func<bool> predicate, string description, int seconds = 12)
{
    var deadline = DateTime.UtcNow.AddSeconds(seconds);
    while (!predicate())
    {
        if (DateTime.UtcNow > deadline) throw new TimeoutException(description);
        await Task.Delay(30);
    }
}
static string Address(PersonalNode n) => "127.0.0.1:" + n.Port;
static bool Online(PersonalNode a, PersonalNode b) => a.Peers().Any(p => p.Id == b.Id && p.Online);
static async Task Pair(PersonalNode a, PersonalNode b)
{
    a.AllowPairing(); b.AllowPairing();
    await a.Connect(Address(b), b.Id);
    await Until(() => b.Peers().Any(p => p.Id == a.Id), "incoming request");
    var x = a.Peers().Single(p => p.Id == b.Id);
    var y = b.Peers().Single(p => p.Id == a.Id);
    Assert(x.Code == y.Code && x.Code != null, "fingerprint");
    await a.Confirm(b.Id, x.Code!);
    Assert(!Online(a, b) && !Online(b, a), "no one-sided pairing");
    await b.Confirm(a.Id, y.Code!);
    await Until(() => Online(a, b) && Online(b, a), "both approved");
    a.AllowPairing(false); b.AllowPairing(false);
}

var key = Identity.Create();
string state = "";
Task Store(string value) { state = value; return Task.CompletedTask; }
Task Ignore(string _) => Task.CompletedTask;
await using var one = new PersonalNode(key, "one", "", Store, 0, false);
await using var two = new PersonalNode(Identity.Create(), "two", "", Ignore, 0, false);
await using var three = new PersonalNode(Identity.Create(), "three", "", Ignore, 0, false);
await Pair(one, two);
await Pair(three, one);
Console.WriteLine("PASS mutual TLS and two independent pairings");
await Task.WhenAll(one.SendText(two.Id, "你好"), two.SendText(one.Id, "hola"), three.SendText(one.Id, "secret"));
await Until(() => one.History(two.Id).Length == 2 && one.History(three.Id).Length == 1 &&
    !two.History(one.Id).Any(m => m.Pending), "delivery");
Assert(two.History(three.Id).Length == 0 && three.History(two.Id).Length == 0, "no fanout");
var payload = RandomNumberGenerator.GetBytes(12 * 1024 * 1024 + 123);
var hash = SHA256.HashData(payload);
string file = await one.Offer(two.Id, "../demo.bin", new MemoryStream(payload));
await Until(() => two.Transfers().Any(), "file offer");
Assert(two.Transfers()[0].Done == 0 && !two.Transfers()[0].Name.Contains('/'), "explicit acceptance");
var output = new SlowOutput();
bool saved = false;
await two.Accept(one.Id, file, new Destination(output, () => { saved = true; return Task.CompletedTask; }, () => throw new Exception("discarded")));
await Until(() => two.Transfers().Any(t => t.Done > 0), "first chunk");
one.Disconnect(two.Id);
await Until(() => !Online(two, one), "disconnected");
await two.SendText(one.Id, "queued");
Assert(two.History(one.Id).Last().Pending, "offline queue");
await one.Connect(Address(two), two.Id);
await Until(() => saved && one.Transfers().Length == 0 && !two.History(one.Id).Any(m => m.Pending), "resumed transfer", 25);
Assert(hash.SequenceEqual(SHA256.HashData(output.ToArray())), "hash");
Assert(state.Length < 10000 && one.History(two.Id).Count(m => m.Text == "queued") == 1, "metadata only, no duplicate");
Assert(three.Transfers().Length == 0, "no extra replica");
Console.WriteLine("PASS direct text, queued delivery, consent, resume, hash and isolation");
// Bidirectional transfer must work even when each chunk exceeds TCP send buffers.
var first = await one.Offer(two.Id, "A.bin", new MemoryStream(payload));
var second = await two.Offer(one.Id, "B.bin", new MemoryStream(payload));
await Until(() => two.Transfers().Length == 2 && one.Transfers().Length == 2, "duplex offers");
int commits = 0;
Destination Sink() => new(Stream.Null, () => { Interlocked.Increment(ref commits); return Task.CompletedTask; },
    () => throw new Exception("duplex discarded"));
await Task.WhenAll(one.Accept(two.Id, second, Sink()), two.Accept(one.Id, first, Sink()));
await Until(() => commits == 2 && one.Transfers().Length == 0 && two.Transfers().Length == 0, "duplex", 20);
Console.WriteLine("PASS simultaneous transfers in both directions");

// Verify that modified sources are rejected and partial data is discarded.
var altered = new byte[2000];
var changed = await three.Offer(one.Id, "changed.bin", new MemoryStream(altered));
await Until(() => one.Transfers().Any(t => t.Id == changed), "changed file offer");
altered[0] = 1;
bool rejected = false, incorrect = false;
await one.Accept(three.Id, changed, new(new MemoryStream(), () => { incorrect = true; return Task.CompletedTask; },
    () => { rejected = true; return Task.CompletedTask; }));
await Until(() => rejected && three.Transfers().Length == 0, "bad checksum cleanup");
Assert(!incorrect, "don't publish modified data");

var folder = Directory.CreateTempSubdirectory("duchat-personal-");
try
{
    var existing = Path.Combine(folder.FullName, "same.txt");
    await File.WriteAllTextAsync(existing, "keep");
    var download = LocalDestination.Create(folder.FullName, "same.txt");
    await download.Output.WriteAsync(new byte[] { 1, 2, 3 });
    await download.Output.DisposeAsync();
    await download.Commit();
    Assert(await File.ReadAllTextAsync(existing) == "keep", "no overwrite");
    Assert(File.Exists(Path.Combine(folder.FullName, "same (1).txt")), "collision naming");
    var partial = LocalDestination.Create(folder.FullName, "cancel.txt");
    await partial.Output.DisposeAsync();
    await partial.Discard();
    Assert(folder.GetFiles().Length == 2, "no leftover partial");
}
finally { folder.Delete(true); }
foreach (string address in new[] { "8.8.8.8", "0.0.0.0", "192.168.1.2:80", "host.example" })
{
    try { LocalNetwork.Parse(address); throw new Exception("not local"); }
    catch (FormatException) { }
}
var savedEntry = one.History(two.Id).First();
await one.Bookmark(two.Id, savedEntry.Id);
await one.Clear(two.Id);
Assert(one.History(two.Id).Single().Saved, "clear preserves favorites");
Console.WriteLine("PASS checksum mismatch, filename collisions, partial cleanup, LAN scope and favorites");

var incoming = await three.Offer(one.Id, "cancel.bin", new MemoryStream(payload));
await Until(() => one.Transfers().Length == 1, "reverse offer");
await one.Cancel(three.Id, incoming);
await Until(() => three.Transfers().Length == 0, "cancel");
await one.Forget(three.Id);
await Until(() => !Online(three, one), "revoked");
try { await three.Connect(Address(one), one.Id); } catch (Exception) { }
Assert(!Online(one, three), "no reconnect after revoke");
await using var restored = new PersonalNode(key, "new", state, Ignore, 0, false);
Assert(restored.Id == one.Id && restored.Peers().Length == 1 && restored.History(two.Id).Any(), "identity restored");
Console.WriteLine("PASS cancellation, revocation and persistent identity");

sealed class SlowOutput : MemoryStream
{
    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken token = default)
    {
        await Task.Delay(18, token);
        await base.WriteAsync(buffer, token);
    }
}
