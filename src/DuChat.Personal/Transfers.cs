using System.Security.Cryptography;

namespace DuChat.Personal;

// The host owns destination creation. Only a verified complete file is published.
public sealed record Destination(Stream Output, Func<Task> Commit, Func<Task> Discard);
public sealed record TransferView(string Id, string Peer, string Name, bool Sent, long Length, long Done, bool Accepted);
public sealed partial class PersonalNode
{
    public event Action? FailedTransfer;
    private sealed class Transfer(string peer, Frame offer, Stream? input)
    {
        public readonly string Peer = peer;
        public readonly Frame Offer = offer;
        public readonly Stream? Source = input;
        public Destination? Target;
        public IncrementalHash? Digest;
        public long Done;
        public DateTime Last = DateTime.UtcNow;
        public byte[]? Buffer;
        public readonly SemaphoreSlim Io = new(1);
    }
    private readonly Dictionary<(string Peer, string Id), Transfer> transfers = [];
    public const long FileLimit = 1024L * 1024 * 1024 * 1024;
    public TransferView[] Transfers(string? peer = null)
    {
        lock (gate) return transfers.Values.Where(t => peer == null || peer == t.Peer).Select(t =>
            new TransferView(t.Offer.Id, t.Peer, t.Offer.Text, t.Source != null, t.Offer.Size, t.Done, t.Target != null || t.Buffer != null)).ToArray();
    }
    public static string SafeName(string value)
    {
        var name = new string(value.Where(c => !char.IsControl(c) && !"\\/:*?\"<>|".Contains(c) &&
            char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format).Take(150).ToArray()).Trim(' ', '.');
        if (name.Length == 0) return "file.bin";
        if (System.Text.RegularExpressions.Regex.IsMatch(name, @"^(CON|PRN|AUX|NUL|LPT[0-9]|COM[0-9])(\.|$)",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase)) name = "_" + name;
        return name;
    }

    // The sender retains an open handle, never a staging copy. Hash before offering
    // so the receiver can reject changes to a source made during a resumed transfer.
    public async Task<string> Offer(string peer, string name, Stream source)
    {
        string id = Guid.NewGuid().ToString("N");
        try
        {
            lock (gate) if (!ledger.Contacts.ContainsKey(peer)) throw new InvalidOperationException();
            if (!source.CanRead || !source.CanSeek || source.Length is < 0 or > FileLimit)
                throw new InvalidDataException("A seekable local file is required.");
            source.Position = 0;
            var hash = Convert.ToHexString(await SHA256.HashDataAsync(source, token));
            source.Position = 0;
            var offer = new Frame("offer", id, SafeName(name), source.Length, hash);
            lock (gate)
            {
                token.ThrowIfCancellationRequested();
                if (!ledger.Contacts.ContainsKey(peer) || transfers.Count >= 20) throw new InvalidOperationException();
                transfers.Add((peer, id), new(peer, offer, source));
            }
            Changed();
            await SendIfOnline(peer, offer);
            return id;
        }
        catch { await source.DisposeAsync(); throw; }
    }
    public async Task Accept(string peer, string id, Destination target)
    {
        bool attached = false;
        try
        {
            lock (gate)
            {
                if (!transfers.TryGetValue((peer, id), out var t) || t.Target != null || t.Source != null ||
                    !target.Output.CanWrite) throw new InvalidOperationException();
                t.Digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                t.Target = target;
                attached = true;
            }
            Changed();
            await SendIfOnline(peer, new("get", id));
        }
        finally
        {
            if (!attached) { await target.Output.DisposeAsync(); await target.Discard(); }
        }
    }

    private async Task Resume(Link link)
    {
        Frame[] offers;
        lock (gate) offers = transfers.Values.Where(t => t.Peer == link.Peer && t.Source != null).Select(t => t.Offer).ToArray();
        foreach (var offer in offers) await link.Send(offer, token);
    }

    private async Task TransferFrame(Link link, Frame f, ReadOnlyMemory<byte> data)
    {
        string peer = link.Peer;
        Transfer? t;
        bool complete;
        lock (gate)
        {
            transfers.TryGetValue((peer, f.Id), out t);
            complete = ledger.Items.Any(e => e.Peer == peer && !e.Sent && e.Id == f.Id && e.Size >= 0);
        }
        if (f.Kind == "offer")
        {
            if (f.Size is < 0 or > FileLimit || SafeName(f.Text) != f.Text || !Identity.Valid(f.Hash))
                throw new InvalidDataException();
            if (complete) { await link.Send(new("done", f.Id), token); return; }
            if (t == null)
            {
                lock (gate)
                {
                    if (transfers.Count < 20 && transfers.Values.Count(item => item.Peer == peer) < 8)
                    {
                        transfers[(peer, f.Id)] = new(peer, f, null);
                        Changed();
                        return;
                    }
                }
                await link.Send(new("cancel", f.Id), token);
                return;
            }
            if (t.Offer != f || t.Source != null) throw new InvalidDataException();
            if (t.Target != null) await link.Send(new("get", f.Id, Size: t.Done), token);
            return;
        }
        if (t == null)
        {
            if (f.Kind is "get" or "data") await link.Send(new("cancel", f.Id), token);
            return;
        }
        if (f.Kind == "cancel") { await RemoveTransfer(t); FailedTransfer?.Invoke(); return; }

        await t.Io.WaitAsync(token);
        try
        {
            lock (gate) if (!transfers.ContainsKey((peer, f.Id))) return;
            t.Last = DateTime.UtcNow;
            if (f.Kind == "get" && t.Source != null)
            {
                if (f.Size < 0 || f.Size > t.Offer.Size) throw new InvalidDataException();
                t.Source.Position = f.Size;
                int n = (int)Math.Min(Link.ChunkSize, t.Offer.Size - f.Size);
                var memory = (t.Buffer ??= new byte[Link.ChunkSize]).AsMemory(0, n);
                await t.Source.ReadExactlyAsync(memory, token);
                await link.Send(new("data", f.Id, Size: f.Size), token, memory);
                t.Done = f.Size + n;
                Changed();
            }
            else if (f.Kind == "data" && t.Target != null)
            {
                if (f.Size < t.Done) return;
                if (f.Size != t.Done || data.Length != Math.Min(Link.ChunkSize, t.Offer.Size - t.Done))
                    throw new InvalidDataException();
                await t.Target.Output.WriteAsync(data, token);
                t.Digest!.AppendData(data.Span);
                t.Done += data.Length;
                Changed();
                if (t.Done < t.Offer.Size)
                {
                    await link.Send(new("get", f.Id, Size: t.Done), token);
                    return;
                }
                if (Convert.ToHexString(t.Digest.GetHashAndReset()) != t.Offer.Hash)
                    throw new InvalidDataException("SHA-256 mismatch");
                await t.Target.Output.FlushAsync(token);
                await t.Target.Output.DisposeAsync();
                await t.Target.Commit();
                t.Target = null;
                await Record(t);
                await link.Send(new("done", f.Id), token);
            }
            else if (f.Kind == "done" && t.Source != null) await Record(t);
            else throw new InvalidDataException();
        }
        catch (LinkLost) { throw; }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            Error(ex);
            FailedTransfer?.Invoke();
            await Discard(t);
            await SendIfOnline(peer, new("cancel", f.Id));
        }
        finally { t.Io.Release(); }
    }
    private async Task Record(Transfer t)
    {
        lock (gate)
        {
            transfers.Remove((t.Peer, t.Offer.Id));
            ledger.Items.Add(new(t.Offer.Id, t.Peer, t.Source != null, t.Offer.Text, DateTime.UtcNow, Size: t.Offer.Size));
        }
        t.Digest?.Dispose();
        if (t.Source != null) await t.Source.DisposeAsync();
        await Save();
    }
    public async Task Cancel(string peer, string id)
    {
        Transfer? t;
        lock (gate) transfers.TryGetValue((peer, id), out t);
        if (t != null) await RemoveTransfer(t);
        await SendIfOnline(peer, new("cancel", id));
    }
    private async Task RemoveTransfer(Transfer t)
    {
        await t.Io.WaitAsync();
        try { await Discard(t); }
        finally { t.Io.Release(); }
    }
    private async Task Discard(Transfer t)
    {
        lock (gate) if (!transfers.Remove((t.Peer, t.Offer.Id))) return;
        Changed();
        t.Digest?.Dispose();
        if (t.Source != null) await t.Source.DisposeAsync();
        if (t.Target != null)
        {
            try { await t.Target.Output.DisposeAsync(); }
            finally { await t.Target.Discard(); }
        }
    }
    private async Task CloseTransfers()
    {
        Transfer[] items;
        lock (gate) items = transfers.Values.ToArray();
        foreach (var item in items) await RemoveTransfer(item);
    }
    private async Task ExpireTransfers()
    {
        Transfer[] expired;
        lock (gate) expired = transfers.Values.Where(t => DateTime.UtcNow - t.Last > TimeSpan.FromHours(24)).ToArray();
        foreach (var item in expired) await Cancel(item.Peer, item.Offer.Id);
    }
}
