using System.Text.Json;
using System.Data.Common;
using MySqlConnector;

sealed record Account(string Id, string Name, string Password);
sealed record Room(string Id, string Type, string Title, long Latest, long Read, long Unread, long Revision,
    bool Pinned, bool Archived, bool Muted, string? ParentId, bool CanPost, string Preview, DateTime? LastSent,
    string? AvatarName, string? AvatarVersion, bool PreviewDeleted, long? PinnedMessage, bool CanManage, int ChannelRights = 0, bool SignPosts = false, bool CanModerate = false,
    bool MarkedUnread = false, bool LastSilent = false, string? LastSender = null, long? PeerRead = null,
    bool LastVoice = false, bool LastOutgoing = false, string Description = "", DateTime? MuteUntil = null,
    long ClearedTo = 0, bool Removed = false, bool Online = false, DateTime? LastSeen = null, bool ChannelOwner = false, long EventCursor = 0);
sealed record Attachment(string Id, string Name, string Mime, long Size);
sealed record ChatMessage(string RoomId, long Sequence, string ClientId, string Sender, string Text, long? ReplyTo,
    Attachment? Attachment, bool Edited, bool Deleted, string? ForwardedFrom, DateTime? SentAt, bool DiscussionRoot = false,
    string? SavedFrom = null, long? SavedSequence = null, ReactionCount[]? Reactions = null);
sealed record Login(string Name, string Password, string? Invite);
sealed record OpenRoom(string Type, string? Title, string[] Members, byte[]? Picture = null);
sealed record PostMessage(string ClientId, string Text, long? ReplyTo, string? AttachmentId = null, bool Silent = false);
sealed record ReadTo(long Sequence);
sealed record MessageChange(string[] Recipients, DiscussionRoomChange? Discussion);
sealed record DiscussionRoomChange(string Room, string[] Recipients);
sealed record SendResult(ChatMessage Message, string[] Recipients, bool IsNew, DiscussionRoomChange? Discussion = null);

sealed partial class ChatStore(string connection, bool fcmEnabled, string provider, string storage)
{
    private readonly bool sqlite = ParseProvider(provider);
    private readonly string connectionString = ParseProvider(provider)
        ? SqliteSettings(connection)
        : new MySqlConnectionStringBuilder(connection) { GuidFormat = MySqlGuidFormat.None, UseAffectedRows = false }.ConnectionString;

    internal static string ToJson<T>(T value) => JsonSerializer.Serialize(value, JsonSerializerOptions.Web);
    internal static T FromJson<T>(string json) => JsonSerializer.Deserialize<T>(json, JsonSerializerOptions.Web)!;

    private static async Task AddMember(DbConnection db, DbTransaction tx, string room, string user)
    {
        await using var insert = Command(db, tx, """
            INSERT INTO chat_members(room_id,user_id) VALUES(@id,@user)
            ON DUPLICATE KEY UPDATE read_to=read_to
            """, ("id", room), ("user", user));
        await insert.ExecuteNonQueryAsync();
    }

    public async Task Initialize()
    {
        await using var db = await Open();
        await using var command = Command(db, null, """
            CREATE TABLE IF NOT EXISTS chat_accounts (
                id CHAR(36) PRIMARY KEY, name VARCHAR(32) NOT NULL UNIQUE, password VARCHAR(512) NOT NULL
            );
            CREATE TABLE IF NOT EXISTS chat_rooms (
                id CHAR(36) PRIMARY KEY, type VARCHAR(10) NOT NULL, title VARCHAR(100) NOT NULL,
                direct_key VARCHAR(73) UNIQUE, latest BIGINT NOT NULL DEFAULT 0
            );
            CREATE TABLE IF NOT EXISTS chat_space_profiles (
                room_id CHAR(36) PRIMARY KEY, description VARCHAR(255) NOT NULL DEFAULT '',
                version CHAR(36), mime VARCHAR(32), picture MEDIUMBLOB,
                FOREIGN KEY(room_id) REFERENCES chat_rooms(id) ON DELETE CASCADE
            );
            CREATE TABLE IF NOT EXISTS chat_members (
                room_id CHAR(36) NOT NULL, user_id CHAR(36) NOT NULL, read_to BIGINT NOT NULL DEFAULT 0,
                PRIMARY KEY(room_id,user_id), INDEX(user_id,room_id),
                FOREIGN KEY(room_id) REFERENCES chat_rooms(id), FOREIGN KEY(user_id) REFERENCES chat_accounts(id)
            );
            CREATE TABLE IF NOT EXISTS chat_messages (
                room_id CHAR(36) NOT NULL, seq BIGINT NOT NULL, sender_id CHAR(36) NOT NULL,
                client_id CHAR(36) NOT NULL, body TEXT NOT NULL, reply_to BIGINT NULL,
                PRIMARY KEY(room_id,seq), UNIQUE(room_id,sender_id,client_id),
                CONSTRAINT fk_chat_message_room FOREIGN KEY(room_id) REFERENCES chat_rooms(id),
                CONSTRAINT fk_chat_message_sender FOREIGN KEY(sender_id) REFERENCES chat_accounts(id),
                FOREIGN KEY(room_id,reply_to) REFERENCES chat_messages(room_id,seq)
            ) CHARACTER SET utf8mb4;
            """);
        await command.ExecuteNonQueryAsync();
        await Upgrade(db);
    }

    public async Task<Account?> Find(string name)
    {
        await using var db = await Open();
        return await Find(db, name);
    }

    private static async Task<Account?> Find(DbConnection db, string name, DbTransaction? tx = null)
    {
        await using var cmd = Command(db, tx, "SELECT id,name,password FROM chat_accounts WHERE name=@name", ("name", name));
        await using var reader = await cmd.ExecuteReaderAsync();
        return await reader.ReadAsync() ? new(reader.GetString(0), reader.GetString(1), reader.GetString(2)) : null;
    }

    public async Task<bool> Register(Account user)
    {
        await using var db = await Open();
        await using var tx = await db.BeginTransactionAsync();
        await using var cmd = Command(db, tx, """
            INSERT INTO chat_accounts(id,name,password) VALUES(@id,@name,@password);
            INSERT INTO chat_usernames(name,user_id) VALUES(@name,@id);
            """,
            ("id", user.Id), ("name", user.Name), ("password", user.Password));
        try { await cmd.ExecuteNonQueryAsync(); await tx.CommitAsync(); return true; }
        catch (DbException e) when (ChatStore.IsDuplicate(e)) { return false; }
    }

    public async Task<(string Id, string[] Members)> CreateRoom(Account user, OpenRoom request)
    {
        await using var db = await Open();
        var others = new List<Account>();
        foreach (var name in request.Members.Select(x => x.Trim().ToLowerInvariant()).Distinct())
        {
            var found = await Find(db, name) ?? throw new ArgumentException("成员不存在：" + name);
            if (found.Id != user.Id && await Blocked(db, null, user.Id, found.Id)) throw new DirectMessageBlockedException();
            if (request.Type == "group" && found.Id != user.Id &&
                !(await GetSetting(found.Id, "privacy", new PrivacySettings())).GroupInvites)
                throw new ArgumentException($"{found.Name} 当前不接受群邀请。");
            if (found.Id != user.Id) others.Add(found);
        }
        if (request.Type == "direct" && others.Count != 1)
            throw new ArgumentException("请选择有效成员。");
        string[] members = [.. others.Select(x => x.Id).Order(), user.Id];
        string? directKey = request.Type switch
        {
            "direct" => string.Join(":", members.Order(StringComparer.Ordinal)),
            "saved" => "saved:" + user.Id,
            _ => null,
        };
        await using var tx = await db.BeginTransactionAsync();
        string id = await SaveRoom(db, tx, request.Type, request.Title ?? "", directKey,
            request.Type == "group" ? user.Id : null, members);
        if (request.Type == "group" && request.Picture != null)
            await SaveSpaceProfile(db, tx, id, "", request.Picture);
        await tx.CommitAsync();
        return (id, members);
    }

    private static async Task<string> SaveRoom(DbConnection db, DbTransaction tx, string type, string title,
        string? directKey, string? owner, string[] members)
    {
        string id = Guid.NewGuid().ToString();
        await using (var insert = Command(db, tx, """
            INSERT INTO chat_rooms(id,type,title,direct_key,owner_id) VALUES(@id,@type,@title,@key,@owner)
            ON DUPLICATE KEY UPDATE id=id
            """, ("id", id), ("type", type), ("title", title), ("key", directKey), ("owner", owner)))
            await insert.ExecuteNonQueryAsync();
        if (directKey is not null)
        {
            await using var select = Command(db, tx, "SELECT id FROM chat_rooms WHERE direct_key=@key FOR UPDATE", ("key", directKey));
            id = (string)(await select.ExecuteScalarAsync())!;
        }
        foreach (var member in members.Order(StringComparer.Ordinal))
            await AddMember(db, tx, id, member);
        return id;
    }

    public async Task<Room[]> Rooms(string user, ChatConnections? peers = null)
    {
        await using var db = await Open();
        await using var cmd = Command(db, null, """
            SELECT r.id,r.type,IF(r.type='direct',COALESCE(NULLIF(JSON_UNQUOTE(JSON_EXTRACT(profile.value,'$.displayName')),''),peer.name),r.title),r.latest,m.read_to,
              (SELECT COUNT(*) FROM chat_messages msg WHERE msg.room_id=r.id AND msg.seq>m.read_to AND msg.sender_id<>@user AND NOT msg.deleted),
              r.revision,m.pinned,m.archived,(m.muted AND (m.mute_until IS NULL OR m.mute_until>UTC_TIMESTAMP(6))),r.parent_id,(COALESCE(gm.silenced,FALSE)=FALSE AND (r.type<>'channel' OR r.owner_id=@user OR EXISTS (
                SELECT 1 FROM chat_channel_admins g WHERE g.room_id=r.id AND g.user_id=@user AND (g.rights & 1)=1))),
              CASE WHEN last.deleted THEN '消息已删除' ELSE COALESCE(NULLIF(LEFT(last.body,140),''),f.name,'') END,last.sent_at,
              peer.name,COALESCE(picture.version,sp.version),COALESCE(last.deleted,FALSE),CASE WHEN r.pinned_message>m.cleared_to THEN r.pinned_message END,
              COALESCE(r.type='group' AND r.owner_id=@user,FALSE),
              CASE WHEN r.type<>'channel' THEN 0 WHEN r.owner_id=@user THEN 127
                   ELSE COALESCE((SELECT g.rights FROM chat_channel_admins g WHERE g.room_id=r.id AND g.user_id=@user),0) END, COALESCE(cp.sign_posts,FALSE),
              COALESCE(gr.owner_id=@user OR gm.administrator,FALSE),m.marked_unread,COALESCE(last.silent,FALSE),
              CASE WHEN r.type IN ('group','topic') AND NOT last.deleted THEN author.name END,
              CASE WHEN r.type='direct' AND NOT EXISTS(
                SELECT 1 FROM chat_blocks b WHERE (b.blocker_id=@user AND b.target_id=p.user_id)
                 OR (b.blocker_id=p.user_id AND b.target_id=@user)) THEN p.read_to END,
              COALESCE(NOT last.deleted AND last.body='' AND f.mime='audio/wav',FALSE),
              COALESCE(r.type='direct' AND last.sender_id=@user,FALSE),COALESCE(sp.description,''),
              CASE WHEN m.mute_until>UTC_TIMESTAMP(6) THEN m.mute_until END,m.cleared_to,m.removed,
              CASE WHEN JSON_UNQUOTE(JSON_EXTRACT(priv.value,'$.sharePresence'))='true' AND EXISTS(
                  SELECT 1 FROM chat_friends cf WHERE cf.accepted AND
                  ((cf.low_id=@user AND cf.high_id=p.user_id) OR (cf.high_id=@user AND cf.low_id=p.user_id)))
                  AND NOT EXISTS(SELECT 1 FROM chat_blocks b WHERE (b.blocker_id=@user AND b.target_id=p.user_id)
                     OR (b.blocker_id=p.user_id AND b.target_id=@user)) THEN p.user_id END,peer.last_seen,COALESCE(r.type='channel' AND r.owner_id=@user,FALSE),
              COALESCE((SELECT MAX(e.id) FROM chat_events e WHERE e.room_id=r.id),0)
            FROM chat_members m JOIN chat_rooms r ON r.id=m.room_id
            LEFT JOIN chat_space_profiles sp ON sp.room_id=r.id
            LEFT JOIN chat_rooms gr ON gr.type='group' AND gr.id=IF(r.type='topic',r.parent_id,r.id)
            LEFT JOIN chat_group_moderation gm ON gm.group_id=gr.id AND gm.user_id=@user
            LEFT JOIN chat_channel_profiles cp ON cp.room_id=r.id
            LEFT JOIN chat_members p ON r.type='direct' AND p.room_id=r.id AND p.user_id<>m.user_id
            LEFT JOIN chat_accounts peer ON peer.id=p.user_id
            LEFT JOIN chat_user_settings profile ON profile.user_id=peer.id AND profile.section='profile'
            LEFT JOIN chat_user_settings priv ON priv.user_id=peer.id AND priv.section='privacy'
            LEFT JOIN chat_profile_pictures picture ON picture.user_id=peer.id
            LEFT JOIN chat_messages last ON last.room_id=r.id AND last.seq=r.latest AND last.seq>m.cleared_to
            LEFT JOIN chat_accounts author ON author.id=last.sender_id
            LEFT JOIN chat_attachments f ON f.id=last.attachment_id
            WHERE m.user_id=@user ORDER BY m.pinned DESC,r.last_activity DESC,r.id
            """, ("user", user));
        await using var reader = await cmd.ExecuteReaderAsync();
        var rooms = new List<Room>();
        while (await reader.ReadAsync())
            rooms.Add(new(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetInt64(3), reader.GetInt64(4), reader.GetInt64(5),
                reader.GetInt64(6), reader.GetBoolean(7), reader.GetBoolean(8), reader.GetBoolean(9),
                reader.IsDBNull(10) ? null : reader.GetString(10), reader.GetBoolean(11), reader.GetString(12), ReadTimestamp(reader, 13),
                reader.IsDBNull(14) ? null : reader.GetString(14), reader.IsDBNull(15) ? null : reader.GetString(15), reader.GetBoolean(16),
                reader.IsDBNull(17) ? null : reader.GetInt64(17), reader.GetBoolean(18), reader.GetInt32(19), reader.GetBoolean(20), reader.GetBoolean(21),
                reader.GetBoolean(22), reader.GetBoolean(23), reader.IsDBNull(24) ? null : reader.GetString(24),
                reader.IsDBNull(25) ? null : reader.GetInt64(25), reader.GetBoolean(26), reader.GetBoolean(27), reader.GetString(28),
                ReadTimestamp(reader, 29), reader.GetInt64(30), reader.GetBoolean(31),
                !reader.IsDBNull(32) && peers?.Online(reader.GetString(32)) == true,
                reader.IsDBNull(32) ? null : ReadTimestamp(reader, 33), reader.GetBoolean(34), reader.GetInt64(35)));
        return rooms.ToArray();
    }

    public async Task<ChatMessage[]?> History(string user, string room, long? after, long? before)
    {
        await using var db = await Open();
        if (!await IsMember(db, null, room, user)) return null;
        string sql = MessageSelect + """
             WHERE msg.room_id=@room AND EXISTS(
                 SELECT 1 FROM chat_members access WHERE access.room_id=msg.room_id AND access.user_id=@user AND msg.seq>access.cleared_to)
            """;

        sql += after.HasValue ? " AND msg.seq>@cursor ORDER BY msg.seq ASC LIMIT 50"
            : " AND msg.seq<@cursor ORDER BY msg.seq DESC LIMIT 50";
        await using var cmd = Command(db, null, sql, ("room", room), ("user", user), ("cursor", after ?? before ?? long.MaxValue));
        await using var reader = await cmd.ExecuteReaderAsync();
        var items = new List<ChatMessage>();
        while (await reader.ReadAsync()) items.Add(Message(reader, room));
        await reader.DisposeAsync();
        if (!after.HasValue) items.Reverse();
        if (items.Count > 0) await LoadReactions(db, room, user, items);
        return items.ToArray();
    }

    public async Task<SendResult?> Send(string user, string name, string room, PostMessage input, ForwardMessage? forward = null)
    {
        await using var db = await Open();
        await using var tx = await db.BeginTransactionAsync();
        await using var clock = Command(db, tx, "SELECT latest,type,owner_id FROM chat_rooms WHERE id=@room FOR UPDATE", ("room", room));
        long latest;
        string roomType, owner;
        await using (var reader = await clock.ExecuteReaderAsync())
        {
            if (!await reader.ReadAsync()) return null;
            roomType = reader.GetString(1);
            owner = reader.IsDBNull(2) ? "" : reader.GetString(2);
            latest = reader.GetInt64(0);
        }
        if (!await IsMember(db, tx, room, user)) return null;
        if (roomType == "channel" && owner != user &&
            !await HasChannelRight(db, tx, room, user, ChannelRights.Publish))
            throw new ChannelWriteDeniedException();
        if (roomType is "group" or "topic" && (await GroupModeration(db, tx, room, user) & 2) != 0)
            throw new GroupSilencedException();
        string requestKey = RequestKey(input, forward);
        // A locking read observes a competing sender's committed retry even under repeatable read.
        await using (var lookup = Command(db, tx, MessageColumns + ",self.cleared_to " + MessageTables + """
             JOIN chat_members self ON self.user_id=@user AND self.room_id=msg.room_id
             WHERE msg.room_id=@room AND msg.sender_id=@user AND msg.client_id=@client FOR UPDATE
            """, ("room", room), ("user", user), ("client", input.ClientId)))
        {
            await using var reader = await lookup.ExecuteReaderAsync();
            if (await reader.ReadAsync())
            {
                var saved = Message(reader, room);
                if (saved.Sequence <= reader.GetInt64(reader.FieldCount - 1))
                    throw new InvalidOperationException("Message is no longer available.");
                if ((!reader.IsDBNull(12) && reader.GetString(12) != requestKey) ||
                    (reader.IsDBNull(12) && (saved.Text != input.Text || saved.ReplyTo != input.ReplyTo || forward is not null || input.AttachmentId is not null)))
                    throw new InvalidOperationException("同一消息 ID 已用于不同内容。");
                return new(saved, [], false);
            }
        }
        if (roomType == "direct")
            foreach (string peer in await MessageRecipients(db, tx, room))
                if (peer != user && await Blocked(db, tx, user, peer)) throw new DirectMessageBlockedException();
        Attachment? attachment = null;
        string? forwardedFrom = null;
        if (forward is not null)
        {
            var source = await ForwardSource(db, tx, user, forward) ?? throw new ArgumentException("找不到可转发的消息。");
            input = input with { Text = source.Text, AttachmentId = source.Attachment?.Id };
            forwardedFrom = source.ForwardedFrom ?? source.Sender;
            attachment = source.Attachment;
        }
        else if (input.AttachmentId is { } attachmentId)
        {
            attachment = await OwnedAttachment(db, tx, user, attachmentId) ?? throw new ArgumentException("找不到附件。");
        }
        long? commentRoot = null;
        if (input.ReplyTo is { } reply)
        {
            await using var parent = Command(db, tx, "SELECT seq FROM chat_messages WHERE room_id=@room AND seq=@seq AND EXISTS(SELECT 1 FROM chat_members WHERE room_id=@room AND user_id=@user AND cleared_to<@seq) FOR SHARE",
                ("room", room), ("seq", reply), ("user", user));
            if (await parent.ExecuteScalarAsync() is null) throw new ArgumentException("回复目标不在该会话中。");
            if (roomType == "group") commentRoot = await FindCommentRoot(db, tx, room, reply);
        }
        // Only a private saved copy can retain a link to its source conversation.
        var origin = roomType == "saved" && forward?.RoomId.ToString() != room ? forward : null;
        long seq = checked(latest + 1);
        await using (var insert = Command(db, tx, """
            INSERT INTO chat_messages(room_id,seq,sender_id,client_id,body,reply_to,attachment_id,forwarded_from,request_key,sent_at,saved_from,saved_seq,silent)
            VALUES(@room,@seq,@user,@client,@body,@reply,@attachment,@forwarded,@request,UTC_TIMESTAMP(6),@origin,@original,@silent);
            UPDATE chat_rooms SET latest=@seq,last_activity=CURRENT_TIMESTAMP(6) WHERE id=@room;
            UPDATE chat_members SET removed=FALSE WHERE room_id=@room AND removed;
            UPDATE chat_members SET archived=FALSE WHERE room_id=@room AND archived AND (NOT muted OR mute_until<=UTC_TIMESTAMP(6)) AND user_id<>@user
                AND NOT EXISTS (SELECT 1 FROM chat_user_settings s WHERE s.user_id=chat_members.user_id
                    AND s.section='archive' AND JSON_UNQUOTE(JSON_EXTRACT(s.value,'$.keep'))='true');
            """, ("room", room), ("seq", seq), ("user", user), ("client", input.ClientId), ("body", input.Text), ("reply", input.ReplyTo),
            ("attachment", attachment?.Id), ("forwarded", forwardedFrom), ("request", requestKey),
            ("silent", input.Silent), ("origin", origin?.RoomId.ToString()), ("original", origin?.Sequence)))
            await insert.ExecuteNonQueryAsync();
        if (commentRoot is { } root)
        {
            await using var comment = Command(db, tx, """
                INSERT INTO chat_channel_comments(group_id,seq,root_seq) VALUES(@room,@seq,@root)
                """, ("room", room), ("seq", seq), ("root", root));
            await comment.ExecuteNonQueryAsync();
        }
        if (attachment != null)
        {
            await using var retain = Command(db, tx,
                "UPDATE chat_attachments SET orphaned_at=NULL WHERE id=@id AND orphaned_at IS NOT NULL", ("id", attachment.Id));
            await retain.ExecuteNonQueryAsync();
        }
        await RecordEvent(db, tx, room, seq, "created");
        await EnqueuePush(db, tx, room, seq, user);
        if (fcmEnabled) await EnqueueFcmMessage(db, tx, room, seq, user);
        var recipients = await MessageRecipients(db, tx, room);
        if (roomType == "channel")
            await RecordChannelAction(db, tx, room, user, "post_published", seq.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var discussion = roomType == "channel" ? await MirrorChannelPost(db, tx, room, seq) : null;
        await tx.CommitAsync();
        return new(new(room, seq, input.ClientId, name, input.Text, input.ReplyTo, attachment, false, false, forwardedFrom, DateTime.UtcNow,
            SavedFrom: origin?.RoomId.ToString(), SavedSequence: origin?.Sequence), recipients, true, discussion);
    }

    public async Task<string[]?> MarkRead(string user, string room, long seq)
    {
        await using var db = await Open();
        await using var cmd = Command(db, null, """
            UPDATE chat_members SET marked_unread=FALSE,read_to=GREATEST(read_to, LEAST((SELECT latest FROM chat_rooms WHERE id=@room),@seq)) WHERE room_id=@room AND user_id=@user
            """, ("room", room), ("user", user), ("seq", seq));
        if (await cmd.ExecuteNonQueryAsync() == 0) return null;
        await using var peer = Command(db, null, """
            SELECT m.user_id FROM chat_members m JOIN chat_rooms r ON r.id=m.room_id
            WHERE r.id=@room AND r.type='direct' AND m.user_id<>@user
              AND NOT EXISTS (SELECT 1 FROM chat_blocks b WHERE (b.blocker_id=@user AND b.target_id=m.user_id)
                 OR (b.blocker_id=m.user_id AND b.target_id=@user))
            """, ("room", room), ("user", user));
        return await peer.ExecuteScalarAsync() is string id ? [user, id] : [user];
    }

    internal static async Task<bool> IsMember(DbConnection db, DbTransaction? tx, string room, string user)
    {
        await using var cmd = Command(db, tx, "SELECT 1 FROM chat_members WHERE room_id=@room AND user_id=@user",
            ("room", room), ("user", user));
        return await cmd.ExecuteScalarAsync() is not null;
    }

    private const string MessageSelect = MessageColumns + " " + MessageTables;
    private const string MessageColumns = """
        SELECT msg.seq,msg.client_id,a.name,msg.body,msg.reply_to,f.id,f.name,f.mime,f.size,
               msg.edited,msg.deleted,msg.forwarded_from,msg.request_key,msg.room_id,msg.sent_at,
               EXISTS (SELECT 1 FROM chat_channel_threads t WHERE t.group_id=msg.room_id AND t.root_seq=msg.seq),
               msg.saved_from,msg.saved_seq
        """;
    private const string MessageTables = """
        FROM chat_messages msg JOIN chat_accounts a ON a.id=msg.sender_id
        LEFT JOIN chat_attachments f ON f.id=msg.attachment_id
        """;

    private static ChatMessage Message(DbDataReader reader, string room)
    {
        bool deleted = reader.GetBoolean(10);
        var attachment = deleted || reader.IsDBNull(5) ? null : new Attachment(reader.GetString(5), reader.GetString(6), reader.GetString(7), reader.GetInt64(8));
        return new(room, reader.GetInt64(0), reader.GetString(1), reader.GetString(2), deleted ? "" : reader.GetString(3),
            reader.IsDBNull(4) ? null : reader.GetInt64(4), attachment, reader.GetBoolean(9), deleted,
            deleted || reader.IsDBNull(11) ? null : reader.GetString(11),
            ReadTimestamp(reader, 14), reader.GetBoolean(15),
            deleted || reader.IsDBNull(16) ? null : reader.GetString(16), deleted || reader.IsDBNull(17) ? null : reader.GetInt64(17));
    }

    private static DateTime? ReadTimestamp(DbDataReader reader, int index) => reader.IsDBNull(index)
        ? null : DateTime.SpecifyKind(reader.GetDateTime(index), DateTimeKind.Utc);

    internal async Task<DbConnection> Open()
    {
        DbConnection db = sqlite ? new Microsoft.Data.Sqlite.SqliteConnection(connectionString) : new MySqlConnection(connectionString);
        try
        {
            await db.OpenAsync();
            if (db is Microsoft.Data.Sqlite.SqliteConnection local) ConfigureSqlite(local);
            return db;
        }
        catch { await db.DisposeAsync(); throw; }
    }

    internal static DbCommand Command(DbConnection db, DbTransaction? tx, string sql, params (string Name, object? Value)[] args)
    {
        var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = db is Microsoft.Data.Sqlite.SqliteConnection ? SqliteSql(sql) : sql;
        foreach (var (name, value) in args)
        {
            var parameter = cmd.CreateParameter();
            parameter.ParameterName = "@" + name;
            parameter.Value = value ?? DBNull.Value;
            cmd.Parameters.Add(parameter);
        }
        return cmd;
    }
}
