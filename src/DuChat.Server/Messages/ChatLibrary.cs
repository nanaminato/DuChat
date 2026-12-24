using System.Data.Common;

sealed record ReactionCount(string Symbol, long Count, bool Mine);
sealed record SetReaction(string Symbol);
sealed record SavedSource(string RoomId, long Count);

sealed partial class ChatStore
{
    public async Task<SavedSource[]> SavedSources(string user)
    {
        await using var db = await Open();
        await using var query = Command(db, null, """
            SELECT COALESCE(msg.saved_from,''),COUNT(*)
            FROM chat_members m JOIN chat_rooms r ON r.id=m.room_id
            JOIN chat_messages msg ON msg.room_id=r.id
            WHERE m.user_id=@user AND msg.seq>m.cleared_to AND r.type='saved' AND NOT msg.deleted
            GROUP BY msg.saved_from ORDER BY MAX(msg.seq) DESC
            """, ("user", user));
        await using var reader = await query.ExecuteReaderAsync();
        var sources = new List<SavedSource>();
        while (await reader.ReadAsync()) sources.Add(new(reader.GetString(0), reader.GetInt64(1)));
        return sources.ToArray();
    }

    // One aggregate query per history page. Never expose which other users reacted.
    private static async Task LoadReactions(DbConnection db, string room, string user, List<ChatMessage> items, DbTransaction? tx = null)
    {
        await using var query = Command(db, tx, $"""
            SELECT seq,symbol,COUNT(*),MAX(CASE WHEN user_id=@user THEN 1 ELSE 0 END)
            FROM chat_reactions WHERE room_id=@room AND seq IN ({string.Join(",", items.Select(m => m.Sequence))})
              AND EXISTS (SELECT 1 FROM chat_members WHERE room_id=@room AND user_id=@user)
            GROUP BY seq,symbol ORDER BY seq,COUNT(*) DESC,symbol
            """, ("user", user), ("room", room));
        await using var reader = await query.ExecuteReaderAsync();
        var counts = new Dictionary<long, List<ReactionCount>>();
        while (await reader.ReadAsync())
        {
            long seq = reader.GetInt64(0);
            if (!counts.TryGetValue(seq, out var list)) counts[seq] = list = [];
            list.Add(new(reader.GetString(1), reader.GetInt64(2), reader.GetBoolean(3)));
        }
        for (int i = 0; i < items.Count; i++)
            if (!items[i].Deleted && counts.TryGetValue(items[i].Sequence, out var list))
                items[i] = items[i] with { Reactions = list.ToArray() };
    }

    public async Task<string[]?> React(string user, string room, long seq, string symbol)
    {
        await using var db = await Open();
        await using var tx = await db.BeginTransactionAsync();
        await using var clock = Command(db, tx, "SELECT type FROM chat_rooms WHERE id=@room FOR UPDATE", ("room", room));
        if (await clock.ExecuteScalarAsync() is not string type || !await IsMember(db, tx, room, user)) return null;
        var recipients = await MessageRecipients(db, tx, room);
        if (symbol.Length > 0)
        {
            if (type is "group" or "topic" && (await GroupModeration(db, tx, room, user) & 2) != 0) return null;
            if (type == "direct")
                foreach (var peer in recipients)
                    if (peer != user && await Blocked(db, tx, user, peer)) return null;
        }
        await using var target = Command(db, tx, """
            SELECT COALESCE(a.symbol,'') FROM chat_messages m LEFT JOIN chat_reactions a
              ON a.room_id=m.room_id AND a.seq=m.seq AND a.user_id=@user
            WHERE m.room_id=@room AND m.seq=@seq AND NOT m.deleted
              AND EXISTS(SELECT 1 FROM chat_members WHERE room_id=@room AND user_id=@user AND cleared_to<@seq)
            """, ("room", room), ("seq", seq), ("user", user));
        if (await target.ExecuteScalarAsync() is not string previous) return null;
        if (previous == symbol) return [];
        await using var change = Command(db, tx, """
            DELETE FROM chat_reactions WHERE room_id=@room AND seq=@seq AND user_id=@user;
            INSERT INTO chat_reactions(room_id,seq,user_id,symbol) SELECT @room,@seq,@user,@symbol WHERE @symbol<>'';
            UPDATE chat_rooms SET revision=revision+1 WHERE id=@room;
            """, ("room", room), ("seq", seq), ("user", user), ("symbol", symbol));
        await change.ExecuteNonQueryAsync();
        await RecordEvent(db, tx, room, seq, "reaction");
        await tx.CommitAsync();
        return recipients;
    }
}
