using System.Data.Common;
using System.Security.Claims;
using Microsoft.AspNetCore.SignalR;

sealed record HistoryBoundary(long Through, bool Both, bool Remove);
sealed record SpacePhoto(byte[]? Picture);

sealed partial class ChatStore
{
    // Upgrade only legacy generic attachments. Read bounded prefixes once, never the full library.
    private static async Task UpgradeVideoTypes(DbConnection db)
    {
        await using var create = Command(db, null, "CREATE TABLE IF NOT EXISTS chat_upgrades (name VARCHAR(64) PRIMARY KEY);");
        await create.ExecuteNonQueryAsync();
        await using var done = Command(db, null, "SELECT 1 FROM chat_upgrades WHERE name='video-v1'");
        if (await done.ExecuteScalarAsync() != null) return;
        string cursor = "";
        while (true)
        {
            var batch = new List<(string Id, string Mime)>();
            await using var query = Command(db, null, """
                SELECT id,SUBSTR(content,1,256) FROM chat_attachments
                WHERE mime='application/octet-stream' AND id>@cursor ORDER BY id LIMIT 250
                """, ("cursor", cursor));
            await using (var reader = await query.ExecuteReaderAsync())
                while (await reader.ReadAsync())
                    batch.Add((reader.GetString(0), ChatFeatureEndpoints.Mime(reader.GetFieldValue<byte[]>(1))));
            if (batch.Count == 0) break;
            foreach (var item in batch.Where(i => i.Mime.StartsWith("video/")))
            {
                await using var change = Command(db, null, "UPDATE chat_attachments SET mime=@mime WHERE id=@id",
                    ("mime", item.Mime), ("id", item.Id));
                await change.ExecuteNonQueryAsync();
            }
            cursor = batch[^1].Id;
        }
        await using var mark = Command(db, null, "INSERT IGNORE INTO chat_upgrades(name) VALUES('video-v1')");
        await mark.ExecuteNonQueryAsync();
    }

    public async Task Seen(string user)
    {
        await using var db = await Open();
        await using var cmd = Command(db, null, """
            UPDATE chat_accounts SET last_seen=UTC_TIMESTAMP(6) WHERE id=@user AND EXISTS(
              SELECT 1 FROM chat_user_settings WHERE user_id=@user AND section='privacy'
              AND JSON_UNQUOTE(JSON_EXTRACT(value,'$.sharePresence'))='true')
            """, ("user", user));
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task<string[]?> ApplyBoundary(string user, string room, HistoryBoundary change)
    {
        await using var db = await Open();
        await using var tx = await db.BeginTransactionAsync();
        await using var check = Command(db, tx, """
            SELECT r.type,r.latest FROM chat_rooms r JOIN chat_members m ON m.room_id=r.id
            WHERE r.id=@room AND m.user_id=@user FOR UPDATE
            """, ("room", room), ("user", user));
        long last;
        await using (var reader = await check.ExecuteReaderAsync())
        {
            if (!await reader.ReadAsync()) return null;
            var type = reader.GetString(0);
            last = reader.GetInt64(1);
            if (type != "direct" && !(type == "saved" && !change.Both && !change.Remove)) return null;
            if (change.Through < 0 || change.Through > last) return null;
        }
        // Only clear the prefix the actor confirmed. Messages arriving during confirmation survive.
        await using var update = Command(db, tx, """
            UPDATE chat_members SET cleared_to=GREATEST(cleared_to,@seq),read_to=GREATEST(read_to,@seq),
              removed=CASE WHEN @remove THEN TRUE ELSE removed END,marked_unread=FALSE
            WHERE room_id=@room AND (user_id=@user OR @both);
            UPDATE chat_rooms SET revision=revision+1 WHERE id=@room;
            """, ("room", room), ("user", user), ("seq", change.Through),
            ("remove", change.Remove && last == change.Through), ("both", change.Both));
        await update.ExecuteNonQueryAsync();
        string[] affected = change.Both ? await MessageRecipients(db, tx, room) : [user];
        await tx.CommitAsync();
        return affected;
    }

    public async Task<string[]?> SetSpacePhoto(string user, string room, byte[]? data)
    {
        await using var db = await Open();
        await using var tx = await db.BeginTransactionAsync();
        await using var check = Command(db, tx, """
            SELECT r.type,r.owner_id FROM chat_rooms r JOIN chat_members m ON m.room_id=r.id
            WHERE r.id=@room AND m.user_id=@user AND r.type IN ('group','channel') FOR UPDATE
            """, ("room", room), ("user", user));
        string type, owner;
        await using (var reader = await check.ExecuteReaderAsync())
        {
            if (!await reader.ReadAsync()) return null;
            type = reader.GetString(0);
            owner = reader.GetString(1);
        }
        if (owner != user && (type != "channel" || !await HasChannelRight(db, tx, room, user, ChannelRights.Profile))) return null;
        await using var cmd = Command(db, tx, """
            INSERT INTO chat_space_profiles(room_id,version,mime,picture) VALUES(@room,@version,@mime,@picture)
            ON DUPLICATE KEY UPDATE version=@version,mime=@mime,picture=@picture;
            UPDATE chat_rooms SET revision=revision+1 WHERE id=@room;
            """, ("room", room), ("version", data == null ? null : Guid.NewGuid().ToString()),
            ("mime", data == null ? null : ChatFeatureEndpoints.Mime(data)), ("picture", data));
        await cmd.ExecuteNonQueryAsync();
        if (type == "channel") await RecordChannelAction(db, tx, room, user, "avatar_changed", "");
        var recipients = await MessageRecipients(db, tx, room);
        await tx.CommitAsync();
        return recipients;
    }
}

static class StandardEndpoints
{
    public static void Map(RouteGroupBuilder api, ChatStore store)
    {
        api.MapPost("/rooms/{room:guid}/history", async (Guid room, HistoryBoundary input, ClaimsPrincipal user, IHubContext<ChatHub> hub) =>
        {
            var targets = await store.ApplyBoundary(ChatSettingsEndpoints.Id(user), room.ToString(), input);
            if (targets == null) return Results.NotFound();
            await hub.Clients.Users(targets).SendAsync("roomChanged", room.ToString());
            return Results.NoContent();
        });
        api.MapPut("/rooms/{room:guid}/avatar", async (Guid room, SpacePhoto input, ClaimsPrincipal user, IHubContext<ChatHub> hub) =>
        {
            if (!ChatStore.ValidSpacePicture(input.Picture)) return Results.BadRequest();
            var targets = await store.SetSpacePhoto(ChatSettingsEndpoints.Id(user), room.ToString(), input.Picture);
            if (targets == null) return Results.NotFound();
            await hub.Clients.Users(targets).SendAsync("roomChanged", room.ToString());
            return Results.NoContent();
        });
    }
}
