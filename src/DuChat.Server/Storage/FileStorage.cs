using System.Data.Common;
using System.Security.Cryptography;

sealed record DiskFile(string Name, string Mime, string Path);
sealed record UploadSpec(string Name, long Size);

sealed partial class ChatStore
{
    private const int PartSize = 512 * 1024;
    private const long MaxUpload = 2L * 1024 * 1024 * 1024;

    private async Task UpgradeStorage(DbConnection db)
    {
        Directory.CreateDirectory(Path.Combine(storage, "temporary"));
        await using var schema = Command(db, null, """
            CREATE TABLE IF NOT EXISTS chat_uploads (
                id CHAR(36) PRIMARY KEY, owner_id CHAR(36) NOT NULL, name VARCHAR(180) NOT NULL,
                size BIGINT NOT NULL, received BIGINT NOT NULL DEFAULT 0,
                touched DATETIME(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6), INDEX(touched)
            );
            CREATE TABLE IF NOT EXISTS chat_events (
                id BIGINT AUTO_INCREMENT PRIMARY KEY, room_id CHAR(36) NOT NULL,
                seq BIGINT NOT NULL, kind VARCHAR(12) NOT NULL, INDEX(room_id,id)
            );
            """);
        await schema.ExecuteNonQueryAsync();
        await using var legacy = Command(db, null, sqlite
            ? "SELECT 1 FROM pragma_table_info('chat_attachments') WHERE name='content'"
            : "SELECT 1 FROM information_schema.columns WHERE table_schema=DATABASE() AND table_name='chat_attachments' AND column_name='content'");
        if (await legacy.ExecuteScalarAsync() == null) return;

        // The old BLOB column is the one-time migration marker. Never reset a v2 database.
        await using var tx = await db.BeginTransactionAsync();
        await using var clear = Command(db, tx, """
            DELETE FROM chat_channel_comment_reads;
            DELETE FROM chat_channel_comment_follows;
            DELETE FROM chat_channel_comments;
            DELETE FROM chat_channel_threads;
            DELETE FROM chat_push_queue;
            DELETE FROM chat_fcm_queue;
            DELETE FROM chat_reactions;
            DELETE FROM chat_message_versions;
            DELETE FROM chat_events;
            UPDATE chat_messages SET reply_to=NULL;
            DELETE FROM chat_messages;
            DELETE FROM chat_attachments;
            UPDATE chat_rooms SET latest=0,pinned_message=NULL,revision=revision+1;
            UPDATE chat_members SET read_to=0,cleared_to=0,marked_unread=FALSE;
            """);
        await clear.ExecuteNonQueryAsync();
        if (sqlite)
        {
            await using var alter = Command(db, tx, """
                ALTER TABLE chat_attachments DROP COLUMN content;
                ALTER TABLE chat_attachments ADD COLUMN object_key CHAR(64) NOT NULL DEFAULT '';
                """);
            await alter.ExecuteNonQueryAsync();
        }
        await tx.CommitAsync();
        if (!sqlite)
        {
            await using var alter = Command(db, null, """
                ALTER TABLE chat_attachments DROP COLUMN content, ADD COLUMN object_key CHAR(64) NOT NULL,
                    MODIFY COLUMN size BIGINT NOT NULL
                """);
            await alter.ExecuteNonQueryAsync();
        }
    }

    private string ObjectPath(string hash)
    {
        if (hash.Length != 64 || !hash.All(char.IsAsciiHexDigit)) throw new InvalidDataException();
        return Path.Combine(storage, "objects", hash[..2], hash[2..4], hash);
    }

    private string PartPath(Guid id) => Path.Combine(storage, "temporary", id.ToString("N") + ".part");

    private static async Task<string> DetectMime(string path)
    {
        await using var file = File.OpenRead(path);
        var header = new byte[Math.Min(256, file.Length)];
        await file.ReadExactlyAsync(header);
        if (header.AsSpan().StartsWith("RIFF"u8) && file.Length <= DuChat.VoiceClip.MaxBytes + DuChat.VoiceClip.Header)
        {
            file.Position = 0;
            header = new byte[file.Length];
            await file.ReadExactlyAsync(header);
        }
        var mime = ChatFeatureEndpoints.Mime(header);
        return mime == "audio/wav" && header.Length != file.Length ? "application/octet-stream" : mime;
    }

    private async Task<Attachment?> PublishFile(string user, Guid id, string name, string path)
    {
        string hash;
        long size;
        await using (var input = File.OpenRead(path))
        {
            size = input.Length;
            hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(input));
        }
        var mime = await DetectMime(path);
        var target = ObjectPath(hash);
        using var lease = await LockObject(hash);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        try { File.Move(path, target); }
        catch (IOException) when (File.Exists(target) && new FileInfo(target).Length == size) { File.Delete(path); }
        await using var db = await Open();
        await using var cmd = Command(db, null, """
            INSERT INTO chat_attachments(id,owner_id,name,mime,size,object_key) VALUES(@id,@user,@name,@mime,@size,@hash)
            ON DUPLICATE KEY UPDATE id=id;
            SELECT 1 FROM chat_attachments WHERE id=@id AND owner_id=@user AND name=@name AND object_key=@hash
            """, ("id", id.ToString()), ("user", user), ("name", name), ("mime", mime), ("size", size), ("hash", hash));
        if (await cmd.ExecuteScalarAsync() == null) return null;
        if (mime.StartsWith("video/")) VideoPublished?.Invoke(new(name, mime, target));
        return new(id.ToString(), name, mime, size);
    }

    public async Task<Attachment?> Upload(string user, StoredFile file, Guid? uploadId)
    {
        var path = PartPath(Guid.NewGuid());
        try
        {
            await File.WriteAllBytesAsync(path, file.Content);
            return await PublishFile(user, uploadId ?? Guid.NewGuid(), file.Name, path);
        }
        finally { File.Delete(path); }
    }

    // Serialize requests for the same upload without holding a DB transaction during network I/O.
    private readonly SemaphoreSlim[] uploadLocks = Enumerable.Range(0, 128).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

    private SemaphoreSlim UploadLock(Guid id) => uploadLocks[id.GetHashCode() & 127];
    private readonly SemaphoreSlim[] objectLocks = Enumerable.Range(0, 128).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

    private sealed class Release(SemaphoreSlim mutex) : IDisposable
    {
        public void Dispose() => mutex.Release();
    }

    internal async Task<IDisposable> LockObject(string hash, CancellationToken ct = default)
    {
        var mutex = objectLocks[hash.GetHashCode() & 127];
        await mutex.WaitAsync(ct);
        return new Release(mutex);
    }

    internal string ThumbnailPath(string hash) => Path.Combine(storage, "thumbnails", hash[..2], hash[2..4], hash + ".jpg");

    public async Task<IResult> Transfer(string user, Guid id, UploadSpec? spec, HttpRequest? request, long offset)
    {
        if (id == Guid.Empty || offset < 0 || spec != null &&
            (spec.Size is <= 0 or > MaxUpload || string.IsNullOrWhiteSpace(spec.Name) || spec.Name.Length > 180 ||
             spec.Name.Any(char.IsControl) || spec.Name.IndexOfAny(['/', '\\']) >= 0)) return Results.BadRequest();

        var gate = UploadLock(id);
        await gate.WaitAsync(request?.HttpContext.RequestAborted ?? default);
        try
        {
            await using var db = await Open();
            var key = id.ToString();
            await using var existing = Command(db, null, "SELECT owner_id,name,size FROM chat_attachments WHERE id=@id", ("id", key));
            await using (var reader = await existing.ExecuteReaderAsync())
                if (await reader.ReadAsync())
                    return reader.GetString(0) != user || spec != null && (reader.GetString(1) != spec.Name || reader.GetInt64(2) != spec.Size)
                        ? Results.Conflict() : Results.Ok(new { received = reader.GetInt64(2), complete = true });

            if (spec != null)
            {
                await using var start = Command(db, null, """
                    INSERT IGNORE INTO chat_uploads(id,owner_id,name,size) VALUES(@id,@user,@name,@size)
                    """, ("id", key), ("user", user), ("name", spec.Name), ("size", spec.Size));
                await start.ExecuteNonQueryAsync();
            }
            string name;
            long size, received;
            await using var lookup = Command(db, null, "SELECT name,size,received FROM chat_uploads WHERE id=@id AND owner_id=@user",
                ("id", key), ("user", user));
            await using (var reader = await lookup.ExecuteReaderAsync())
            {
                if (!await reader.ReadAsync()) return Results.NotFound();
                name = reader.GetString(0);
                size = reader.GetInt64(1);
                received = reader.GetInt64(2);
            }
            if (spec != null && (name != spec.Name || size != spec.Size)) return Results.Conflict();
            var path = PartPath(id);
            if (received > 0 && (!File.Exists(path) || new FileInfo(path).Length < received)) received = 0;
            if (request != null)
            {
                if (offset != received) return Results.Conflict(new { received });
                var bytes = new byte[Math.Min(PartSize, size - received)];
                var ct = request.HttpContext.RequestAborted;
                if (request.ContentLength is long length && length != bytes.Length) return Results.BadRequest();
                try { await request.Body.ReadExactlyAsync(bytes, ct); }
                catch (EndOfStreamException) { return Results.BadRequest(); }
                if (await request.Body.ReadAsync(new byte[1], ct) != 0 ||
                    !Convert.ToHexString(SHA256.HashData(bytes)).Equals(request.Headers["X-Part-SHA256"], StringComparison.OrdinalIgnoreCase))
                    return Results.BadRequest();
                await using var output = new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None, 65536, true);
                output.SetLength(received);
                output.Position = received;
                await output.WriteAsync(bytes, ct);
                received += bytes.Length;
            }
            if (received == size)
            {
                if (await PublishFile(user, id, name, path) == null) return Results.Conflict();
                await using var finish = Command(db, null, "DELETE FROM chat_uploads WHERE id=@id", ("id", key));
                await finish.ExecuteNonQueryAsync();
            }
            else
            {
                await using var progress = Command(db, null, "UPDATE chat_uploads SET received=@received,touched=UTC_TIMESTAMP(6) WHERE id=@id",
                    ("id", key), ("received", received));
                await progress.ExecuteNonQueryAsync();
            }
            return Results.Ok(new { received, complete = received == size });
        }
        finally { gate.Release(); }
    }
}
