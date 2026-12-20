using System.Collections.Concurrent;
using System.Security.Claims;
using Microsoft.AspNetCore.SignalR;

sealed class ChatConnections
{
    private readonly ConcurrentDictionary<string, (string Device, string User, Action Abort)> peers = new();
    public void Add(HubCallerContext context, string device) => peers[context.ConnectionId] = (device, context.UserIdentifier!, context.Abort);
    public bool Online(string user) => peers.Values.Any(p => p.User == user);
    public void Remove(string connection) => peers.TryRemove(connection, out _);
    public void Abort(string[] devices)
    {
        var revoked = devices.ToHashSet(StringComparer.Ordinal);
        foreach (var (_, peer) in peers)
            if (revoked.Contains(peer.Device))
                try { peer.Abort(); }
                catch (ObjectDisposedException) { }
    }
}

// Recipients are assigned by stored membership. Connections cannot subscribe to arbitrary rooms.
sealed class ChatHub(ChatStore store, ChatConnections connections) : Hub
{
    public override async Task OnConnectedAsync()
    {
        string? user = Context.User?.FindFirstValue(ClaimTypes.NameIdentifier);
        string? device = Context.User?.FindFirstValue(ChatSettingsEndpoints.DeviceClaim);
        if (device is null) { Context.Abort(); return; }
        if (user == null || !await store.ActiveDevice(user, device)) { Context.Abort(); return; }
        connections.Add(Context, device);
        await base.OnConnectedAsync();
    }

    public async Task Typing(string room, string state)
    {
        if (!Guid.TryParseExact(room, "D", out var id) || state is not ("start" or "stop") ||
            Context.UserIdentifier is not { } user || Context.User?.Identity?.Name is not { } name) return;
        // Per connection, without retaining messages or activity in storage.
        long now = Environment.TickCount64;
        if (Context.Items.TryGetValue(state, out var value) && value is long previous && now - previous < 600) return;
        Context.Items[state] = now;
        var recipients = await store.TypingRecipients(user, id.ToString());
        if (recipients.Count > 0)
            await Clients.Users(recipients).SendAsync("typing", id.ToString(), name, state);
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        connections.Remove(Context.ConnectionId);
        if (Context.UserIdentifier is { } user && !connections.Online(user)) await store.Seen(user);
        await base.OnDisconnectedAsync(exception);
    }
}
