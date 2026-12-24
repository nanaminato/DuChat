using Microsoft.AspNetCore.SignalR;
using System.Security.Cryptography;

sealed partial class ChatStore
{
    public async Task<string?> CallPeer(string user, string room)
    {
        await using var db = await Open();
        await using var cmd = Command(db, null, """
            SELECT p.user_id FROM chat_rooms r
            JOIN chat_members m ON m.room_id=r.id AND m.user_id=@user
            JOIN chat_members p ON p.room_id=r.id AND p.user_id<>@user
            JOIN chat_friends f ON f.accepted AND
               ((f.low_id=@user AND f.high_id=p.user_id) OR (f.high_id=@user AND f.low_id=p.user_id))
            LEFT JOIN chat_user_settings pref ON pref.user_id=p.user_id AND pref.section='privacy'
            WHERE r.id=@room AND r.type='direct'
              AND COALESCE(JSON_UNQUOTE(JSON_EXTRACT(pref.value,'$.allowCalls')),'true')<>'false'
              AND NOT EXISTS (SELECT 1 FROM chat_blocks b WHERE
                (b.blocker_id=@user AND b.target_id=p.user_id) OR (b.blocker_id=p.user_id AND b.target_id=@user))
            """, ("user", user), ("room", room));
        return await cmd.ExecuteScalarAsync() as string;
    }
}

// Native and browser clients use the same HTTPS media page. The fragment contains only
// a short-lived, scoped capability. Neither an account cookie nor a password leaves the client.
static class LiveEndpoints
{
    private record VideoGrant(string User, string Device, string Room, long Seq, DateTime Expires, bool Streaming, bool Converted);
    private sealed class Leg(string user, string device)
    {
        public string User { get; } = user;
        public string Device { get; } = device;
        public string Key { get; } = KeyForPage();
        public DateTime Seen { get; set; } = DateTime.UtcNow;
        public List<string> Inbox { get; } = [];
    }
    private sealed class Call(string room, string peer, bool video, Leg caller)
    {
        public string Id { get; } = Guid.NewGuid().ToString();
        public string Room { get; } = room;
        public string Peer { get; } = peer;
        public bool Video { get; } = video;
        public Leg Caller { get; } = caller;
        public Leg? Answer { get; set; }
        public DateTime Created { get; } = DateTime.UtcNow;
        public bool Stale(DateTime now) => now - Created > TimeSpan.FromHours(4) ||
            Answer == null && now - Created > TimeSpan.FromMinutes(1) ||
            now - Caller.Seen > TimeSpan.FromMinutes(1) || Answer != null && now - Answer.Seen > TimeSpan.FromMinutes(1);
    }
    public sealed record CallRequest(bool Video);
    public sealed record Reply(bool Accept);
    public sealed record Signal(string Token, string? Data = null, bool End = false);
    private static string KeyForPage() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    public static void Map(RouteGroupBuilder api, RouteGroupBuilder secured, ChatStore store)
    {
        var gate = new object();
        var videos = new Dictionary<string, VideoGrant>();
        var calls = new List<Call>();
        void Expire()
        {
            var now = DateTime.UtcNow;
            calls.RemoveAll(c => c.Stale(now));
            foreach (var pair in videos.Where(v => v.Value.Expires < now).ToArray()) videos.Remove(pair.Key);
        }
        secured.MapPost("/rooms/{room:guid}/messages/{seq:long}/play", async (Guid room, long seq, bool? stream, bool? converted, HttpContext ctx) =>
        {
            var user = ChatSettingsEndpoints.Id(ctx.User);
            if (!await store.CanPlay(user, room.ToString(), seq)) return Results.NotFound();
            var token = KeyForPage();
            lock (gate)
            {
                Expire();
                if (videos.Values.Count(v => v.User == user) >= 20) return Results.StatusCode(429);
                videos[token] = new(user, ChatSettingsEndpoints.Device(ctx.User), room.ToString(), seq,
                    DateTime.UtcNow.AddMinutes(stream == true ? 240 : 1), stream == true, converted == true);
            }
            return Results.Ok(new { token });
        });
        // A sandboxed viewer has no account cookie. Authorize every range against
        // the originating device and message, even when the player seeks backwards.
        api.MapGet("/live/stream/{token}", async (string token, HttpResponse response) =>
        {
            VideoGrant? grant;
            lock (gate)
            {
                Expire();
                if (!videos.TryGetValue(token, out grant) || !grant.Streaming) return Results.NotFound();
            }
            if (!await store.ActiveDevice(grant.User, grant.Device)) return Results.NotFound();
            var file = await store.Download(grant.User, grant.Room, grant.Seq);
            if (file != null && grant.Converted) file = store.Playback(file);
            if (file?.Mime is not ("video/mp4" or "video/webm")) return Results.NotFound();
            response.Headers["X-Content-Type-Options"] = "nosniff";
            return Results.File(file.Path, file.Mime, enableRangeProcessing: true);
        });
        secured.MapDelete("/live/stream/{token}", (string token, HttpContext ctx) =>
        {
            lock (gate)
            {
                if (videos.TryGetValue(token, out var grant) && grant.Streaming &&
                    grant.Device == ChatSettingsEndpoints.Device(ctx.User)) videos.Remove(token);
            }
            return Results.NoContent();
        });
        api.MapPost("/live/play", async (Signal input) =>
        {
            VideoGrant? grant;
            lock (gate)
            {
                Expire();
                if (input.Token == null || !videos.TryGetValue(input.Token, out grant) || grant.Streaming) return Results.NotFound();
                videos.Remove(input.Token);
            }
            if (!await store.ActiveDevice(grant.User, grant.Device)) return Results.NotFound();
            var file = await store.Download(grant.User, grant.Room, grant.Seq);
            return file?.Mime is "video/mp4" or "video/webm" or "image/gif"
                ? Results.File(file.Path, file.Mime) : Results.NotFound();
        });
        secured.MapPost("/rooms/{room:guid}/call", async (Guid room, CallRequest input, HttpContext ctx, ChatConnections connections, IHubContext<ChatHub> hub) =>
        {
            string user = ChatSettingsEndpoints.Id(ctx.User);
            var peer = await store.CallPeer(user, room.ToString());
            if (peer == null || !connections.Online(peer)) return Results.NotFound();
            var call = new Call(room.ToString(), peer, input.Video, new Leg(user, ChatSettingsEndpoints.Device(ctx.User)));
            lock (gate)
            {
                Expire();
                if (calls.Any(c => c.Caller.User == user || c.Peer == user || c.Peer == peer || c.Caller.User == peer))
                    return Results.Conflict();
                calls.Add(call);
            }
            await hub.Clients.User(peer).SendAsync("ring", call.Id, call.Room, call.Video ? "video" : "audio");
            return Results.Ok(new { token = call.Caller.Key, call.Id });
        });
        secured.MapPost("/calls/{id:guid}/reply", async (Guid id, Reply input, HttpContext ctx, IHubContext<ChatHub> hub) =>
        {
            var user = ChatSettingsEndpoints.Id(ctx.User);
            Call? call;
            lock (gate)
            {
                Expire();
                call = calls.Find(c => c.Id == id.ToString() && c.Peer == user && c.Answer == null);
            }
            if (call == null) return Results.NotFound();
            if (input.Accept && await store.CallPeer(call.Caller.User, call.Room) != user) return Results.NotFound();
            lock (gate)
            {
                if (!calls.Contains(call) || call.Answer != null || call.Stale(DateTime.UtcNow)) return Results.NotFound();
                if (input.Accept) call.Answer = new Leg(user, ChatSettingsEndpoints.Device(ctx.User));
                else calls.Remove(call);
            }
            await hub.Clients.User(user).SendAsync("ring", call.Id, call.Room, "stop");
            return Results.Ok(new { token = call.Answer?.Key });
        });
        // Only WebRTC descriptions and ICE candidates pass through this bounded mailbox.
        api.MapPost("/live/signal", async (Signal input, IHubContext<ChatHub> hub) =>
        {
            if (input.Token is not { Length: 64 } || input.Data?.Length > 65536) return Results.BadRequest();
            Call? call;
            Leg leg;
            lock (gate)
            {
                Expire();
                call = calls.Find(c => c.Caller.Key == input.Token || c.Answer?.Key == input.Token);
                if (call == null) return Results.NotFound();
                leg = call.Caller.Key == input.Token ? call.Caller : call.Answer!;
            }
            if (input.End || !await store.ActiveDevice(leg.User, leg.Device) || await store.CallPeer(call.Caller.User, call.Room) != call.Peer)
            {
                lock (gate) calls.Remove(call);
                await hub.Clients.User(call.Peer).SendAsync("ring", call.Id, call.Room, "stop");
                return input.End ? Results.NoContent() : Results.NotFound();
            }
            lock (gate)
            {
                if (!calls.Contains(call)) return Results.NotFound();
                leg.Seen = DateTime.UtcNow;
                var other = leg == call.Caller ? call.Answer : call.Caller;
                if (input.Data != null)
                {
                    if (other == null || other.Inbox.Count >= 80) return Results.Conflict();
                    other.Inbox.Add(input.Data);
                }
                var pending = leg.Inbox.ToArray();
                leg.Inbox.Clear();
                return Results.Ok(new { caller = leg == call.Caller, video = call.Video, connected = other != null, pending });
            }
        });
    }
}
