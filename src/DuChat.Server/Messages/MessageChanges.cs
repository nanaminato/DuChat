using System.Data.Common;

sealed record ChangePage(long Cursor, long ClearedTo, bool Reset, bool More, List<ChatMessage> Messages);

sealed partial class ChatStore
{
    // Every writer holds the room lock until commit. Per-room cursor order therefore
    // follows commit order even when writes to other rooms interleave.
    private static async Task RecordEvent(DbConnection db, DbTransaction tx, string room, long seq, string kind)
    {
        await using var insert = Command(db, tx, """
            DELETE FROM chat_events WHERE room_id=@room AND seq=@seq;
            INSERT INTO chat_events(room_id,seq,kind) VALUES(@room,@seq,@kind)
            """, ("room", room), ("seq", seq), ("kind", kind));
        await insert.ExecuteNonQueryAsync();
    }

    public async Task<ChangePage?> Changes(string user, string room, long? after)
    {
        await using var db = await Open();
        await using var tx = await db.BeginTransactionAsync();
        await using var state = Command(db, tx, """
            SELECT m.cleared_to,COALESCE((SELECT MAX(id) FROM chat_events WHERE room_id=@room),0),r.event_floor
            FROM chat_members m JOIN chat_rooms r ON m.room_id=r.id WHERE m.user_id=@user AND m.room_id=@room
            """, ("room", room), ("user", user));
        long cleared, head, floor;
        await using (var reader = await state.ExecuteReaderAsync())
        {
            if (!await reader.ReadAsync()) return null;
            cleared = reader.GetInt64(0);
            head = reader.GetInt64(1);
            floor = reader.GetInt64(2);
        }
        bool reset = after == null || after > head || after < floor;
        var ids = new List<(long Event, long Seq)>();
        if (!reset)
        {
            await using var changes = Command(db, tx, """
                SELECT id,seq FROM chat_events WHERE room_id=@room AND id>@after AND seq>@cleared ORDER BY id LIMIT 101
                """, ("room", room), ("after", after), ("cleared", cleared));
            await using var events = await changes.ExecuteReaderAsync();
            while (await events.ReadAsync()) ids.Add((events.GetInt64(0), events.GetInt64(1)));
        }
        bool more = ids.Count > 100;
        long cursor = more ? ids[99].Event : head;
        var items = new List<ChatMessage>();
        if (reset || ids.Count != 0)
        {
            // Collapse repeated edits in one page into the latest visible state (including tombstones).
            string filter = reset ? "ORDER BY msg.seq DESC LIMIT 50" :
                "AND msg.seq IN (" + string.Join(",", ids.Take(100).Select(e => e.Seq).Distinct()) + ") ORDER BY msg.seq";
            await using var query = Command(db, tx, MessageSelect +
                " WHERE msg.room_id=@room AND msg.seq>@cleared " + filter, ("room", room), ("cleared", cleared));
            await using (var rows = await query.ExecuteReaderAsync())
                while (await rows.ReadAsync()) items.Add(Message(rows, room));
            if (reset) items.Reverse();
            if (items.Count > 0) await LoadReactions(db, room, user, items, tx);
        }
        await tx.CommitAsync();
        return new(cursor, cleared, reset, more, items);
    }
}
