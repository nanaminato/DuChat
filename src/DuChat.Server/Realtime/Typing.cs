sealed partial class ChatStore
{
    public async Task<List<string>> TypingRecipients(string user, string room)
    {
        await using var db = await Open();
        await using var cmd = Command(db, null, """
            SELECT peer.user_id FROM chat_rooms r
            JOIN chat_members sender ON sender.room_id=r.id AND sender.user_id=@user
            JOIN chat_members peer ON peer.room_id=r.id AND peer.user_id<>@user
            LEFT JOIN chat_group_moderation gm ON gm.group_id=IF(r.type='topic',r.parent_id,r.id) AND gm.user_id=@user
            WHERE r.id=@room AND r.type IN ('direct','group','topic') AND COALESCE(gm.silenced,FALSE)=FALSE
              AND NOT EXISTS (SELECT 1 FROM chat_blocks b WHERE
                 (b.blocker_id=@user AND b.target_id=peer.user_id) OR (b.blocker_id=peer.user_id AND b.target_id=@user))
            """, ("room", room), ("user", user));
        await using var reader = await cmd.ExecuteReaderAsync();
        List<string> result = [];
        while (await reader.ReadAsync()) result.Add(reader.GetString(0));
        return result;
    }
}
