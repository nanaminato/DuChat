using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;

namespace DuChat.Personal;

public sealed partial class PersonalNode : IAsyncDisposable
{
    private readonly object gate = new();
    private readonly SemaphoreSlim saving = new(1);
    private readonly CancellationTokenSource stop = new();
    private readonly Dictionary<string, Link> links = [];
    private readonly Dictionary<string, Nearby> nearby = [];
    private readonly HashSet<string> dialing = [];
    private readonly Func<string, Task> persist;
    private readonly X509Certificate2 local;
    private readonly Ledger ledger;
    private readonly TcpListener listener;
    private readonly CancellationToken token;
    private readonly HashSet<Task> tasks = [];
    private readonly SemaphoreSlim capacity = new(24);
    private DateTime pairingUntil;
    private int version;
    public int Version => Volatile.Read(ref version);
    public string Id { get; }
    public int Port { get; }
    public string Name { get { lock (gate) return ledger.Name; } }
    public bool Pairing { get { lock (gate) return DateTime.UtcNow < pairingUntil; } }
    public string? LastError { get; private set; }
    public bool AutoDiscovery { get; private set; }
    private void Changed() => Interlocked.Increment(ref version);
    private void Error(Exception ex)
    {
        if (token.IsCancellationRequested) return;
        LastError = ex.GetType().Name;
        System.Diagnostics.Debug.WriteLine(ex);
        Changed();
    }
    private void Background(Func<Task> work)
    {
        lock (gate)
        {
            if (token.IsCancellationRequested) return;
            var task = Task.Run(async () =>
            {
                try { await work(); }
                catch (Exception ex) { Error(ex); }
            });
            tasks.Add(task);
            _ = task.ContinueWith(t => { lock (gate) tasks.Remove(t); }, TaskScheduler.Default);
        }
    }

    public PersonalNode(byte[] certificate, string defaultName, string state, Func<string, Task> save,
        int port = LocalNetwork.DefaultPort, bool discover = true)
    {
        token = stop.Token;
        local = X509CertificateLoader.LoadPkcs12(certificate, null);
        Id = Identity.Fingerprint(local);
        persist = save;
        ledger = Ledger.Parse(state);
        ledger.Trim();
        if (ledger.Name == "") ledger.Name = Clean(defaultName);
        listener = new TcpListener(discover ? IPAddress.Any : IPAddress.Loopback, port);
        try { listener.Start(12); }
        catch (SocketException e) when (e.SocketErrorCode == SocketError.AddressAlreadyInUse)
        {
            listener = new TcpListener(discover ? IPAddress.Any : IPAddress.Loopback, 0);
            listener.Start(12);
        }
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        Background(AcceptLoop);
        Background(Maintain);
        if (discover) Background(async () =>
        {
            AutoDiscovery = true;
            try
            {
                await LocalNetwork.Discover(() => new(LocalNetwork.Service, Id, Pairing ? Name : "DuChat", Port, Pairing),
                    Seen, token);
            }
            finally { AutoDiscovery = false; }
        });
    }

    private static string Clean(string s) => new string(s.Where(c => !char.IsControl(c) &&
        char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format).Take(48).ToArray()).Trim();
    private async Task Save()
    {
        await saving.WaitAsync();
        try
        {
            string state;
            lock (gate) { ledger.Trim(); state = ledger.Encode(); }
            await persist(state);
            Changed();
        }
        finally { saving.Release(); }
    }
    public Task Rename(string name)
    {
        var clean = Clean(name);
        if (clean == "") throw new ArgumentException();
        lock (gate) ledger.Name = clean;
        return Save();
    }
    public Entry[] History(string peer)
    {
        lock (gate) return ledger.Items.Where(m => m.Peer == peer).ToArray();
    }
    public async Task Bookmark(string peer, string id)
    {
        lock (gate)
        {
            int index = ledger.Items.FindIndex(e => e.Peer == peer && e.Id == id);
            if (index < 0) return;
            var old = ledger.Items[index];
            if (!old.Saved && ledger.Items.Count(e => e.Saved) >= 100) throw new InvalidOperationException("100");
            ledger.Items[index] = old with { Saved = !old.Saved };
        }
        await Save();
    }
    public Task Clear(string peer)
    {
        lock (gate) ledger.Items.RemoveAll(e => e.Peer == peer && !e.Saved && !e.Pending);
        return Save();
    }
    public PeerView[] Peers()
    {
        lock (gate) return ledger.Contacts.Keys.Union(links.Keys).Select(id =>
        {
            var link = links.GetValueOrDefault(id);
            var contact = ledger.Contacts.GetValueOrDefault(id);
            return new PeerView(id, contact?.Name ?? link!.Name, link?.Address ?? contact!.Address,
                contact != null, link?.Ready == true,
                link is { Ready: false } ? link.CompareCode : null, link?.LocalApproved == true);
        }).ToArray();
    }
    public Nearby[] Discoveries()
    {
        lock (gate) return nearby.Values.Where(n => !links.ContainsKey(n.Id) && !ledger.Contacts.ContainsKey(n.Id)).ToArray();
    }
    private void Seen(Nearby item, bool advertised)
    {
        if (item.Id == Id) return;
        lock (gate)
        {
            if (!advertised && !ledger.Contacts.ContainsKey(item.Id)) return;
            if (nearby.Count >= 64 && !nearby.ContainsKey(item.Id)) return;
            bool fresh = !nearby.ContainsKey(item.Id);
            nearby[item.Id] = item with { Name = Clean(item.Name) };
            if (fresh) Changed();
        }
    }
    public void AllowPairing(bool enable = true)
    {
        lock (gate)
        {
            pairingUntil = enable ? DateTime.UtcNow.AddMinutes(2) : default;
            if (!enable) foreach (var l in links.Values.Where(l => !l.Ready)) l.Dispose();
        }
        Changed();
    }
    public void Disconnect(string peer)
    {
        lock (gate) links.GetValueOrDefault(peer)?.Dispose();
    }
    public async Task Forget(string peer)
    {
        lock (gate)
        {
            pairingUntil = default;
            ledger.Contacts.Remove(peer);
            ledger.Items.RemoveAll(e => e.Peer == peer);
            links.Remove(peer, out var link);
            link?.Dispose();
        }
        foreach (var item in Transfers(peer)) await Cancel(peer, item.Id);
        await Save();
    }
    private async Task AcceptLoop()
    {
        while (!token.IsCancellationRequested)
        {
            var socket = await listener.AcceptTcpClientAsync(token);
            if (socket.Client.RemoteEndPoint is not IPEndPoint ep || !LocalNetwork.Private(ep.Address) ||
                !capacity.Wait(0)) { socket.Dispose(); continue; }
            Background(async () =>
            {
                try { await StartLink(socket, false, null); }
                finally { capacity.Release(); }
            });
        }
    }
    public async Task Connect(string address, string? expected = null)
    {
        var remote = LocalNetwork.Parse(address);
        lock (gate)
        {
            if (!Pairing && (expected == null || !ledger.Contacts.ContainsKey(expected))) throw new InvalidOperationException();
            if (!dialing.Add(address)) return;
        }
        var socket = new TcpClient(AddressFamily.InterNetwork);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(6));
            await socket.ConnectAsync(remote, timeout.Token);
            await StartLink(socket, true, expected);
        }
        catch { socket.Dispose(); throw; }
        finally { lock (gate) dialing.Remove(address); }
    }

    private async Task StartLink(TcpClient socket, bool outgoing, string? expected)
    {
        var link = new Link(socket, local);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(12));
            bool Allowed(string peer)
            {
                lock (gate) return peer != Id && (expected == null || peer == expected) &&
                    (Pairing || ledger.Contacts.ContainsKey(peer));
            }
            await link.Authenticate(outgoing, Allowed, timeout.Token);
            await link.Send(new("hello", LocalNetwork.Service, Name, Port), timeout.Token);
            var hello = (await link.Read(timeout.Token)).Frame;
            if (hello.Kind != "hello" || hello.Id != LocalNetwork.Service || hello.Size is < 1024 or > 65535 ||
                Clean(hello.Text) == "") throw new InvalidDataException();
            var remote = (IPEndPoint)socket.Client.RemoteEndPoint!;
            link.Address = outgoing ? remote.ToString() : $"{remote.Address}:{hello.Size}";
            link.Name = Clean(hello.Text);
            lock (gate)
            {
                token.ThrowIfCancellationRequested();
                if (!Allowed(link.Peer) || links.Count >= 16 || links.ContainsKey(link.Peer))
                { link.Dispose(); return; }
                link.LocalApproved = ledger.Contacts.ContainsKey(link.Peer);
                links.Add(link.Peer, link);
            }
            Changed();
            Background(() => ReadLoop(link));
        }
        catch { link.Dispose(); throw; }
    }

    public async Task Confirm(string peer, string displayedCode)
    {
        Link link;
        Task accepted;
        lock (gate)
        {
            link = links[peer];
            if (!Pairing || link.CompareCode != displayedCode || link.LocalApproved) throw new InvalidOperationException();
            // Queue approval before publishing local consent to the reader. The
            // link writer preserves order even for simultaneous confirmations.
            accepted = link.Send(new("accept"), token);
            link.LocalApproved = true;
        }
        await accepted;
        await Ready(link);
    }
    private async Task Ready(Link link)
    {
        lock (gate)
        {
            if (link.Ready || !link.LocalApproved || !link.RemoteApproved ||
                links.GetValueOrDefault(link.Peer) != link) { Changed(); return; }
            if (!ledger.Contacts.ContainsKey(link.Peer)) pairingUntil = default;
            ledger.Contacts[link.Peer] = new(link.Name, link.Address);
            link.Ready = true;
        }
        await Save();
        Entry[] pending;
        lock (gate) pending = ledger.Items.Where(e => e.Peer == link.Peer && e.Pending).ToArray();
        foreach (var item in pending) await link.Send(new("text", item.Id, item.Text), token);
        await Resume(link);
    }

    private async Task ReadLoop(Link link)
    {
        try
        {
            if (link.LocalApproved) await link.Send(new("accept"), token);
            while (!token.IsCancellationRequested)
            {
                var (frame, bytes) = await link.Read(token);
                if (frame.Kind == "ping") continue;
                if (frame.Kind == "accept")
                {
                    lock (gate) link.RemoteApproved = true;
                    await Ready(link);
                    continue;
                }
                lock (gate)
                {
                    if (!link.Ready || links.GetValueOrDefault(link.Peer) != link ||
                       !Guid.TryParseExact(frame.Id, "N", out _)) throw new InvalidDataException();
                }
                if (frame.Kind == "text")
                {
                    if (frame.Text.Length is < 1 or > 4000) throw new InvalidDataException();
                    lock (gate)
                    {
                        if (!ledger.Items.Any(m => m.Peer == link.Peer && m.Id == frame.Id))
                            ledger.Items.Add(new(frame.Id, link.Peer, false, frame.Text, DateTime.UtcNow));
                    }
                    await Save();
                    await link.Send(new("ack", frame.Id), token);
                }
                else if (frame.Kind == "ack")
                {
                    lock (gate)
                    {
                        var i = ledger.Items.FindIndex(m => m.Peer == link.Peer && m.Id == frame.Id && m.Pending);
                        if (i >= 0) ledger.Items[i] = ledger.Items[i] with { Pending = false };
                    }
                    await Save();
                }
                else if (frame.Kind == "get")
                {
                    // A full TCP send buffer must not stop this side reading when
                    // both devices are transferring large files at the same time.
                    if (Interlocked.Increment(ref link.ChunksInFlight) > 20) throw new InvalidDataException();
                    Background(async () =>
                    {
                        try { await TransferFrame(link, frame, default); }
                        catch (LinkLost) { link.Dispose(); }
                        finally { Interlocked.Decrement(ref link.ChunksInFlight); }
                    });
                }
                else await TransferFrame(link, frame, bytes);
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException) { }
        finally
        {
            lock (gate) if (links.GetValueOrDefault(link.Peer) == link) links.Remove(link.Peer);
            link.Dispose();
            Changed();
        }
    }
    public async Task SendText(string peer, string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 4000) throw new ArgumentException();
        var entry = new Entry(Guid.NewGuid().ToString("N"), peer, true, text, DateTime.UtcNow, true);
        lock (gate)
        {
            if (!ledger.Contacts.ContainsKey(peer) || ledger.Items.Count(m => m.Pending) >= 100)
                throw new InvalidOperationException();
            ledger.Items.Add(entry);
        }
        await Save();
        await SendIfOnline(peer, new("text", entry.Id, text));
    }
    private async Task SendIfOnline(string peer, Frame frame)
    {
        Link? link;
        lock (gate) link = links.GetValueOrDefault(peer);
        if (link?.Ready != true) return;
        try { await link.Send(frame, token); }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException) { link.Dispose(); }
    }

    private async Task Maintain()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        int ticks = 0;
        while (await timer.WaitForNextTickAsync(token))
        {
            var now = DateTime.UtcNow;
            lock (gate)
            {
                foreach (var item in nearby.Values.Where(n => now - n.Seen > TimeSpan.FromSeconds(22)).ToArray())
                    nearby.Remove(item.Id);
                foreach (var link in links.Values)
                {
                    if (!link.Ready && ((!Pairing && !link.LocalApproved) || now - link.Created > TimeSpan.FromMinutes(2))) link.Dispose();
                    else if (now - link.LastWrite > TimeSpan.FromSeconds(12)) Background(() => link.Send(new("ping"), token));
                }
                foreach (var (peer, contact) in ledger.Contacts)
                {
                    if (links.ContainsKey(peer)) continue;
                    var endpoint = nearby.GetValueOrDefault(peer)?.Address ?? contact.Address;
                    Background(async () =>
                    {
                        if (string.CompareOrdinal(Id, peer) > 0) await Task.Delay(1200, token);
                        lock (gate) if (links.ContainsKey(peer)) return;
                        try { await Connect(endpoint, peer); }
                        catch (Exception ex) when (ex is SocketException or IOException or OperationCanceledException) { }
                    });
                }
            }
            await ExpireTransfers();
            if (++ticks % 720 == 0) await Save();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await stop.CancelAsync();
        listener.Stop();
        Task[] remaining;
        lock (gate)
        {
            foreach (var link in links.Values) link.Dispose();
            remaining = tasks.ToArray();
        }
        await Task.WhenAll(remaining);
        await CloseTransfers();
        await Save();
        local.Dispose();
    }
}
