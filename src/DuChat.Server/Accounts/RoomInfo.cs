sealed record RoomInfo(long Media, long Files, long Voice, long Links, long Members,
    string Bio, bool Blocked, List<string> CommonGroups, long Video);

sealed partial class ChatStore
{
    public async Task<RoomInfo?> GetRoomInfo(string user, string room)
    {
        await using var db = await Open();
        string? peer;
        long members;
        bool blocked;
        await using (var access = Command(db, null, """
            SELECT other.user_id, (SELECT COUNT(*) FROM chat_members WHERE room_id=r.id),
                EXISTS(SELECT 1 FROM chat_blocks WHERE blocker_id=@user AND target_id=other.user_id)
            FROM chat_members mine JOIN chat_rooms r ON mine.room_id=r.id
            LEFT JOIN chat_members other ON r.type='direct' AND other.room_id=r.id AND other.user_id<>@user
            WHERE mine.user_id=@user AND r.id=@room
            """, ("user", user), ("room", room)))
        await using (var reader = await access.ExecuteReaderAsync())
        {
            if (!await reader.ReadAsync()) return null;
            peer = reader.IsDBNull(0) ? null : reader.GetString(0);
            members = reader.GetInt64(1);
            blocked = reader.GetBoolean(2);
        }

        var groups = new List<string>();
        var bio = "";
        if (peer != null && !blocked && !await Blocked(db, null, user, peer))
        {
            await using (var shared = Command(db, null, """
                SELECT r.id FROM chat_rooms r
                JOIN chat_members mine ON mine.room_id=r.id AND mine.user_id=@user
                JOIN chat_members other ON other.room_id=r.id AND other.user_id=@peer
                WHERE r.type='group' ORDER BY r.last_activity DESC
                """, ("user", user), ("peer", peer)))
            await using (var reader = await shared.ExecuteReaderAsync())
                while (await reader.ReadAsync()) groups.Add(reader.GetString(0));

            var (low, high) = FriendPair(user, peer);
            await using var about = Command(db, null, """
                SELECT JSON_UNQUOTE(JSON_EXTRACT(profile.value,'$.bio'))
                FROM chat_friends f
                JOIN chat_user_settings profile ON profile.user_id=@peer AND profile.section='profile'
                JOIN chat_user_settings privacy ON privacy.user_id=@peer AND privacy.section='privacy'
                WHERE f.low_id=@low AND f.high_id=@high AND f.accepted
                  AND JSON_UNQUOTE(JSON_EXTRACT(privacy.value,'$.shareBio'))='true'
                """, ("low", low), ("high", high), ("peer", peer));
            bio = await about.ExecuteScalarAsync() as string ?? "";
        }

        // Count in the database, including items beyond the first page of search results.
        await using var cmd = Command(db, null, """
            SELECT COUNT(CASE WHEN f.mime LIKE 'image/%' THEN 1 END),
                   COUNT(CASE WHEN f.mime NOT LIKE 'image/%' AND f.mime NOT LIKE 'video/%' AND f.mime<>'audio/wav' THEN 1 END),
                   COUNT(CASE WHEN f.mime='audio/wav' THEN 1 END),
                   COUNT(CASE WHEN INSTR(LOWER(msg.body),'http://')>0 OR INSTR(LOWER(msg.body),'https://')>0 THEN 1 END),
                   COUNT(CASE WHEN f.mime LIKE 'video/%' THEN 1 END)
            FROM chat_messages msg JOIN chat_members m ON m.room_id=msg.room_id AND m.user_id=@user
            LEFT JOIN chat_attachments f ON f.id=msg.attachment_id
            WHERE msg.room_id=@room AND msg.seq>m.cleared_to AND NOT msg.deleted
            """, ("user", user), ("room", room));
        await using var counts = await cmd.ExecuteReaderAsync();
        await counts.ReadAsync();
        return new(counts.GetInt64(0), counts.GetInt64(1), counts.GetInt64(2), counts.GetInt64(3),
            members, bio, blocked, groups, counts.GetInt64(4));
    }

    public async Task<bool> RemoveContact(string user, string peer)
    {
        var (low, high) = FriendPair(user, peer);
        await using var db = await Open();
        await using var cmd = Command(db, null, """
            DELETE FROM chat_friends WHERE low_id=@low AND high_id=@high AND (accepted OR requester_id=@user)
            """, ("user", user), ("low", low), ("high", high));
        return await cmd.ExecuteNonQueryAsync() == 1;
    }
}
