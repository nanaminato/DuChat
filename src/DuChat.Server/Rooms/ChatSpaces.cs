using System.Data.Common;
using System.Security.Claims;
using Microsoft.AspNetCore.SignalR;

sealed class ChannelWriteDeniedException : Exception;
sealed record SpaceName(string Title, string? Description = null, byte[]? Picture = null);
sealed record ChangeSubscription(bool Subscribed);
sealed record ChannelSummary(string Id, string Title, bool Subscribed, bool Owner, string Description, string? AvatarVersion);

sealed partial class ChatStore
{
    internal static bool ValidSpacePicture(byte[]? data) => data == null ||
        data.Length is > 0 and <= 1_048_576 && ChatFeatureEndpoints.Mime(data) is "image/png" or "image/jpeg" or "image/webp";

    private static async Task SaveSpaceProfile(DbConnection db, DbTransaction tx, string id, string description, byte[]? data)
    {
        await using var insert = Command(db, tx, """
            INSERT INTO chat_space_profiles(room_id,description,version,mime,picture)
            VALUES(@room,@description,@version,@mime,@picture)
            """, ("room", id), ("description", description), ("version", data == null ? null : Guid.NewGuid().ToString()),
            ("mime", data == null ? null : ChatFeatureEndpoints.Mime(data)), ("picture", data));
        await insert.ExecuteNonQueryAsync();
    }

    public async Task<StoredFile?> SpacePicture(string user, string id)
    {
        await using var db = await Open();
        await using var cmd = Command(db, null, """
            SELECT p.mime,p.picture FROM chat_space_profiles p JOIN chat_rooms r ON r.id=p.room_id
            WHERE r.id=@id AND p.picture IS NOT NULL AND (r.type='channel' OR
                (r.type='group' AND EXISTS(SELECT 1 FROM chat_members m WHERE m.room_id=r.id AND m.user_id=@user)))
            """, ("id", id), ("user", user));
        await using var reader = await cmd.ExecuteReaderAsync();
        return await reader.ReadAsync() ? new("avatar", reader.GetString(0), reader.GetFieldValue<byte[]>(1)) : null;
    }

    public async Task<(string Id, string[] Recipients)?> CreateSpace(string user, SpaceName body, string? parent)
    {
        await using var db = await Open();
        await using var tx = await db.BeginTransactionAsync();
        string[] members;
        if (parent is null) members = [user];
        else
        {
            await using var check = Command(db, tx, "SELECT type FROM chat_rooms WHERE id=@room FOR SHARE", ("room", parent));
            if (await check.ExecuteScalarAsync() as string != "group" || !await IsMember(db, tx, parent, user)) return null;
            await using var select = Command(db, tx, """
                SELECT m.user_id FROM chat_members m
                WHERE m.room_id=@room ORDER BY m.user_id
                """, ("room", parent));
            var topicMembers = new List<string>();
            await using (var reader = await select.ExecuteReaderAsync())
                while (await reader.ReadAsync()) topicMembers.Add(reader.GetString(0));
            members = topicMembers.ToArray();
        }

        string id = Guid.NewGuid().ToString();
        await using var add = Command(db, tx, """
            INSERT INTO chat_rooms(id,type,title,parent_id,owner_id) VALUES(@id,@type,@title,@parent,@owner)
            """, ("id", id), ("type", parent is null ? "channel" : "topic"), ("title", body.Title.Trim()),
            ("parent", parent), ("owner", user));
        await add.ExecuteNonQueryAsync();
        if (parent == null && (body.Picture != null || !string.IsNullOrWhiteSpace(body.Description)))
            await SaveSpaceProfile(db, tx, id, body.Description?.Trim() ?? "", body.Picture);
        foreach (string member in members) await AddMember(db, tx, id, member);
        await tx.CommitAsync();
        return (id, members);
    }

    public async Task<ChannelSummary[]> Channels(string user, string term, int offset, int limit, bool discover)
    {
        await using var db = await Open();
        await using var cmd = Command(db, null, """
            SELECT r.id,r.title,(m.user_id IS NOT NULL),(r.owner_id=@user),COALESCE(p.description,''),p.version
            FROM chat_rooms r LEFT JOIN chat_space_profiles p ON p.room_id=r.id
            LEFT JOIN chat_members m ON m.room_id=r.id AND m.user_id=@user
            WHERE r.type='channel' AND (NOT @discover OR m.user_id IS NULL) AND (@term='' OR INSTR(LOWER(r.title),LOWER(@term))>0)
            ORDER BY r.title,r.id LIMIT @size OFFSET @offset
            """, ("user", user), ("term", term), ("size", limit), ("offset", offset), ("discover", discover));
        await using var reader = await cmd.ExecuteReaderAsync();
        var channels = new List<ChannelSummary>();
        while (await reader.ReadAsync()) channels.Add(new(reader.GetString(0), reader.GetString(1), reader.GetBoolean(2), reader.GetBoolean(3),
            reader.GetString(4), reader.IsDBNull(5) ? null : reader.GetString(5)));
        return channels.ToArray();
    }

    public async Task<int> Subscribe(string user, string channel, bool enabled)
    {
        await using var db = await Open();
        await using var tx = await db.BeginTransactionAsync();
        await using var read = Command(db, tx, "SELECT owner_id FROM chat_rooms WHERE id=@room AND type='channel' FOR UPDATE", ("room", channel));
        if (await read.ExecuteScalarAsync() is not string owner) return 404;
        if (!enabled && owner == user) return 403;
        if (enabled)
        {
            // A new subscription can read history without treating old broadcasts as unread.
            await using var add = Command(db, tx, """
                INSERT INTO chat_members(room_id,user_id,read_to) SELECT id,@user,latest FROM chat_rooms WHERE id=@room
                ON DUPLICATE KEY UPDATE read_to=chat_members.read_to
                """, ("room", channel), ("user", user));
            await add.ExecuteNonQueryAsync();
        }
        else
        {
            await RemoveChannelSubscription(db, tx, channel, user);
        }
        await tx.CommitAsync();
        return 204;
    }
}

static class ChatSpaceEndpoints
{
    public static void Map(RouteGroupBuilder api, ChatStore store)
    {
        api.MapGet("/rooms/{room:guid}/avatar", async (Guid room, ClaimsPrincipal user, HttpResponse response) =>
        {
            var file = await store.SpacePicture(Id(user), room.ToString());
            if (file == null) return Results.NotFound();
            response.Headers["X-Content-Type-Options"] = "nosniff";
            return Results.File(file.Content, file.Mime);
        });
        api.MapGet("/channels", (ClaimsPrincipal user, string? q, int? offset, int? limit, bool? discover) =>
            store.Channels(Id(user), (q ?? "").Trim(), Math.Max(0, offset ?? 0), Math.Clamp(limit ?? 200, 1, 200), discover == true));
        api.MapPost("/channels", (SpaceName body, ClaimsPrincipal user, IHubContext<ChatHub> hub) => Create(body, user, hub, null));
        api.MapPost("/rooms/{parent:guid}/topics", (Guid parent, SpaceName body, ClaimsPrincipal user, IHubContext<ChatHub> hub) =>
            Create(body, user, hub, parent.ToString()));
        api.MapPost("/channels/{room:guid}/subscription", async (Guid room, ChangeSubscription body, ClaimsPrincipal user, IHubContext<ChatHub> hub) =>
        {
            int result = await store.Subscribe(Id(user), room.ToString(), body.Subscribed);
            if (result == 204) await hub.Clients.User(Id(user)).SendAsync("readChanged", room.ToString());
            return Results.StatusCode(result);
        });

        async Task<IResult> Create(SpaceName body, ClaimsPrincipal user, IHubContext<ChatHub> hub, string? parent)
        {
            if (string.IsNullOrWhiteSpace(body.Title) || body.Title.Length > 100)
                return Results.BadRequest("请填写 1–100 个字符的名称。");
            if (body.Description?.Length > 255 || !ChatStore.ValidSpacePicture(body.Picture) ||
                (parent != null && (body.Picture != null || body.Description != null))) return Results.BadRequest();
            var result = await store.CreateSpace(Id(user), body, parent);
            if (result is null) return Results.NotFound();
            await hub.Clients.Users(result.Value.Recipients).SendAsync("roomChanged", result.Value.Id);
            return Results.Ok(new { result.Value.Id });
        }
    }

    private static string Id(ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.NameIdentifier)!;
}
