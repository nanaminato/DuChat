using System.Data.Common;

sealed class StorageMaintenance(ChatStore store, IConfiguration config, ILogger<StorageMaintenance> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        int keep = Math.Max(50, config.GetValue("Chat:EventLimit", 4096));
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        do
        {
            try { await store.Maintain(keep, stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) { log.LogError(ex, "Storage maintenance failed. The next pass will retry."); }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

sealed partial class ChatStore
{
    private async Task StorageIndexes(DbConnection db)
    {
        foreach (var (table, columns) in new[]
        {
            ("chat_attachments", "object_key"), ("chat_attachments", "orphaned_at"),
            ("chat_messages", "attachment_id"), ("chat_events", "room_id,seq")
        })
        {
            string name = $"ix_{table}_{columns.Replace(',', '_')}";
            await using var check = Command(db, null, sqlite
                ? "SELECT 1 FROM sqlite_master WHERE type='index' AND name=@name"
                : "SELECT 1 FROM information_schema.statistics WHERE table_schema=DATABASE() AND table_name=@table AND index_name=@name",
                ("name", name), ("table", table));
            if (await check.ExecuteScalarAsync() != null) continue;
            await using var index = Command(db, null, $"CREATE INDEX {name} ON {table}({columns})");
            await index.ExecuteNonQueryAsync();
        }
    }

    internal async Task Maintain(int keep, CancellationToken ct)
    {
        await using var db = await Open();
        var expired = DateTime.UtcNow.AddHours(-24);
        var partial = DateTime.UtcNow.AddDays(-7);
        await CompactEvents(db, keep, ct);
        await using (var query = Command(db, null, "SELECT id FROM chat_uploads WHERE touched<@cutoff", ("cutoff", partial)))
        {
            foreach (var key in await Keys(query, ct))
            {
                var id = Guid.Parse(key);
                var gate = UploadLock(id);
                await gate.WaitAsync(ct);
                try
                {
                    await using var remove = Command(db, null, "DELETE FROM chat_uploads WHERE id=@id AND touched<@cutoff",
                        ("id", key), ("cutoff", partial));
                    if (await remove.ExecuteNonQueryAsync(ct) == 1) File.Delete(PartPath(id));
                }
                finally { gate.Release(); }
            }
        }

        // Unsent uploads get a full grace period. A clear in a direct/saved room
        // counts only after every member has cleared the message. Other rooms
        // retain history even when there are currently no readers.
        await using (var mark = Command(db, null, $"""
            UPDATE chat_attachments SET orphaned_at=UTC_TIMESTAMP(6)
            WHERE orphaned_at IS NULL AND NOT EXISTS ({LiveReferences})
            """))
            await mark.ExecuteNonQueryAsync(ct);
        await using (var revive = Command(db, null, $"""
            UPDATE chat_attachments SET orphaned_at=NULL
            WHERE orphaned_at IS NOT NULL AND EXISTS ({LiveReferences})
            """))
            await revive.ExecuteNonQueryAsync(ct);
        await using (var query = Command(db, null, "SELECT id FROM chat_attachments WHERE orphaned_at<@cutoff", ("cutoff", expired)))
            foreach (var id in await Keys(query, ct)) await CollectAttachment(db, id, expired, ct);

        // Recover a crash between filesystem publication and metadata commit (or
        // between metadata deletion and unlink). Only inspect our exact hash layout.
        // Reconciliation is less frequent than the indexed metadata pass.
        if (DateTime.UtcNow < reconcileAfter) return;
        foreach (var folder in new[] { "objects", "thumbnails", "videos" })
        {
            var root = Path.Combine(storage, folder);
            if (!Directory.Exists(root)) continue;
            var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2,
                AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true };
            var files = Directory.EnumerateFiles(root, "*", options)
                .Select(path => (path, key: Path.GetFileNameWithoutExtension(
                    folder == "videos" && path.EndsWith(".mp4.tmp") ? path[..^4] : path)))
                .Where(f => f.key.Length == 64 && f.key.All(char.IsAsciiHexDigit) &&
                    (f.path == ObjectPath(f.key) || f.path == ThumbnailPath(f.key) ||
                     f.path == VideoPath(f.key) || f.path == VideoPath(f.key) + ".tmp") &&
                    File.GetLastWriteTimeUtc(f.path) < expired);
            foreach (var batch in files.Chunk(256))
            {
                ct.ThrowIfCancellationRequested();
                foreach (var (path, _) in batch.Where(f => f.path.EndsWith(".mp4.tmp")))
                    if (File.GetLastWriteTimeUtc(path) < expired) File.Delete(path);
                var args = batch.Select((f, i) => ("p" + i, (object?)f.key)).ToArray();
                var parameters = string.Join(",", args.Select(p => "@" + p.Item1));
                await using var query = Command(db, null,
                    $"SELECT DISTINCT object_key FROM chat_attachments WHERE object_key IN ({parameters})", args);
                var used = (await Keys(query, ct)).ToHashSet();
                foreach (var (_, key) in batch.Where(f => !used.Contains(f.key)))
                {
                    using var lease = await LockObject(key, ct);
                    await RemoveObjectIfUnused(db, key, ct);
                }
            }
        }
        reconcileAfter = DateTime.UtcNow.AddDays(1);
    }

    private DateTime reconcileAfter;

    private const string LiveReferences = """
        SELECT 1 FROM chat_messages msg JOIN chat_rooms r ON r.id=msg.room_id
        WHERE msg.attachment_id=chat_attachments.id AND NOT msg.deleted AND r.type<>'deleted'
          AND (r.type NOT IN ('direct','saved') OR EXISTS (
            SELECT 1 FROM chat_members m WHERE m.room_id=msg.room_id AND m.cleared_to<msg.seq))
        """;

    private static async Task<List<string>> Keys(DbCommand cmd, CancellationToken ct)
    {
        var ids = new List<string>();
        await using var rows = await cmd.ExecuteReaderAsync(ct);
        while (await rows.ReadAsync(ct)) ids.Add(rows.GetString(0));
        return ids;
    }

    private async Task CollectAttachment(DbConnection db, string id, DateTime cutoff, CancellationToken ct)
    {
        await using var tx = await db.BeginTransactionAsync(ct);
        await using var check = Command(db, tx, $"""
            SELECT object_key FROM chat_attachments WHERE id=@id AND orphaned_at<@cutoff
                AND NOT EXISTS ({LiveReferences}) FOR UPDATE
            """, ("id", id), ("cutoff", cutoff));
        if (await check.ExecuteScalarAsync(ct) is not string hash) return;
        await using var drop = Command(db, tx, """
            UPDATE chat_messages SET attachment_id=NULL WHERE attachment_id=@id;
            DELETE FROM chat_attachments WHERE id=@id;
            """, ("id", id));
        await drop.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
        using var lease = await LockObject(hash, ct);
        await RemoveObjectIfUnused(db, hash, ct);
    }

    private async Task RemoveObjectIfUnused(DbConnection db, string key, CancellationToken ct)
    {
        await using var references = Command(db, null, "SELECT 1 FROM chat_attachments WHERE object_key=@key LIMIT 1", ("key", key));
        if (await references.ExecuteScalarAsync(ct) != null) return;
        // A non-media attachment may never have had a thumbnail directory.
        foreach (var path in new[] { ThumbnailPath(key), VideoPath(key), ObjectPath(key) })
            if (File.Exists(path)) File.Delete(path);
    }

    private static async Task CompactEvents(DbConnection db, int keep, CancellationToken ct)
    {
        await using var candidates = Command(db, null,
            "SELECT room_id FROM chat_events GROUP BY room_id HAVING COUNT(*)>@keep", ("keep", keep));
        foreach (var room in await Keys(candidates, ct))
        {
            await using var tx = await db.BeginTransactionAsync(ct);
            await using var clock = Command(db, tx, "SELECT id FROM chat_rooms WHERE id=@room FOR UPDATE", ("room", room));
            await clock.ExecuteScalarAsync(ct);
            await using var boundary = Command(db, tx, """
                SELECT id FROM chat_events WHERE room_id=@room ORDER BY id DESC LIMIT 1 OFFSET @keep
                """, ("room", room), ("keep", keep));
            if (await boundary.ExecuteScalarAsync(ct) is not long floor) continue;
            await using var trim = Command(db, tx, """
                UPDATE chat_rooms SET event_floor=@floor WHERE id=@room;
                DELETE FROM chat_events WHERE room_id=@room AND id<=@floor;
                """, ("room", room), ("floor", floor));
            await trim.ExecuteNonQueryAsync(ct);
            await tx.CommitAsync(ct);
        }
    }
}
