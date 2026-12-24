using System.Security.Claims;
using Microsoft.AspNetCore.SignalR;

static class ChatFeatureEndpoints
{
    private const int MaxFileSize = 5 * 1024 * 1024;

    public static void Map(RouteGroupBuilder api, ChatStore store)
    {
        api.MapPost("/saved", async (ClaimsPrincipal user, IHubContext<ChatHub> hub) =>
        {
            var room = await store.CreateRoom(new(Id(user), user.Identity!.Name!, ""), new("saved", "个人收藏", []));
            await Notify(hub, room.Members, room.Id);
            return Results.Ok(new { room.Id });
        });

        api.MapGet("/saved/sources", async (ClaimsPrincipal user) => Results.Ok(await store.SavedSources(Id(user))));

        api.MapPut("/rooms/{room:guid}/messages/{seq:long}/reaction",
            async (Guid room, long seq, SetReaction input, ClaimsPrincipal user, IHubContext<ChatHub> hub) =>
            {
                if (seq <= 0 || input.Symbol is not ("" or "👍" or "❤️" or "😂" or "🔥" or "👏" or "🎉"))
                    return Results.BadRequest();
                var recipients = await store.React(Id(user), room.ToString(), seq, input.Symbol);
                if (recipients is null) return Results.NotFound();
                if (recipients.Length != 0) await Notify(hub, recipients, room.ToString());
                return Results.NoContent();
            });

        api.MapGet("/search", async (string q, Guid? room, int? offset, string? kind, Guid? origin,
            DateTimeOffset? start, DateTimeOffset? end, ClaimsPrincipal user) =>
        {
            string term = q.Trim();
            if (kind is not (null or "media" or "video" or "links" or "files" or "voice" or "saved") ||
                (kind == "saved" && room == null) || (origin != null && kind != "saved")) return Results.BadRequest();
            if (start.HasValue != end.HasValue || start.HasValue &&
                (room == null || start >= end || (end - start)?.TotalHours > 27 || start.Value.UtcDateTime.Year < 1000))
                return Results.BadRequest();
            return (term.Length == 0 && kind == null && !start.HasValue) || term.Length > 100
                ? Results.BadRequest("请输入 1–100 个字符。")
                : offset < 0 ? Results.BadRequest("搜索偏移量无效。")
                : Results.Ok(await store.Search(Id(user), term, room?.ToString(), offset ?? 0, kind, origin?.ToString() ?? "",
                    start?.UtcDateTime, end?.UtcDateTime));
        });

        api.MapGet("/rooms/{room:guid}/changes", async (Guid room, long? after, ClaimsPrincipal user) =>
        {
            if (after < 0) return Results.BadRequest();
            var page = await store.Changes(Id(user), room.ToString(), after);
            return page == null ? Results.NotFound() : Results.Ok(page);
        });
        api.MapPost("/uploads/{id:guid}", (Guid id, UploadSpec spec, ClaimsPrincipal user) =>
            store.Transfer(Id(user), id, spec, null, 0));
        api.MapPut("/uploads/{id:guid}", (Guid id, long offset, HttpRequest request, ClaimsPrincipal user) =>
            store.Transfer(Id(user), id, null, request, offset));
        api.MapPost("/attachments", async (HttpRequest request, ClaimsPrincipal user) =>
        {
            if (!request.HasFormContentType) return Results.BadRequest("请选择一个文件。");
            var form = await request.ReadFormAsync(request.HttpContext.RequestAborted);
            Guid? uploadId = null;
            if (form.TryGetValue("uploadId", out var supplied))
            {
                if (supplied.Count != 1 || !Guid.TryParseExact(supplied[0], "D", out var id) || id == Guid.Empty)
                    return Results.BadRequest("上传标识无效。");
                uploadId = id;
            }
            if (form.Files.Count != 1 || form.Files[0].Length is <= 0 or > MaxFileSize)
                return Results.BadRequest("每条消息可添加一个不超过 5 MB 的非空文件。");
            var upload = form.Files[0];
            string name = Path.GetFileName(upload.FileName.Replace('\\', '/'));
            if (string.IsNullOrWhiteSpace(name) || name.Length > 180 || name.Any(char.IsControl))
                return Results.BadRequest("文件名无效。");
            using var stream = new MemoryStream((int)upload.Length);
            await upload.CopyToAsync(stream, request.HttpContext.RequestAborted);
            byte[] bytes = stream.ToArray();
            var saved = await store.Upload(Id(user), new(name, Mime(bytes), bytes), uploadId);
            return saved is null ? Results.Conflict("上传标识已被使用。") : Results.Ok(saved);
        });

        api.MapGet("/rooms/{room:guid}/messages/{seq:long}/thumbnail",
            async (Guid room, long seq, ClaimsPrincipal user, Thumbnails thumbnails, CancellationToken ct) =>
            {
                var file = await store.Download(Id(user), room.ToString(), seq);
                if (file == null) return Results.NotFound();
                var bytes = await thumbnails.Get(file, ct);
                return bytes == null ? Results.NotFound() : Results.Bytes(bytes, "image/jpeg");
            });

        api.MapPost("/rooms/{room:guid}/messages/{seq:long}/prepare",
            async (Guid room, long seq, ClaimsPrincipal user, VideoTranscoder videos) =>
            {
                var file = await store.Download(Id(user), room.ToString(), seq);
                if (file == null || VideoTranscoder.Format(file.Mime) == null) return Results.NotFound();
                var (pending, converted) = videos.Prepare(file);
                return Results.Ok(new { pending, converted });
            });

        api.MapGet("/rooms/{room:guid}/messages/{seq:long}/attachment",
            async (Guid room, long seq, bool? download, bool? converted, ClaimsPrincipal user, HttpResponse response) =>
            {
                var file = await store.Download(Id(user), room.ToString(), seq);
                if (file != null && converted == true && download == null) file = store.Playback(file);
                if (file is null) return Results.NotFound();
                response.Headers.CacheControl = "private, no-store";
                response.Headers["X-Content-Type-Options"] = "nosniff";
                // A client that already has a save picker consumes the bytes itself.
                // Sending a second download instruction can hand the request to a download manager.
                if (download == false) return Results.File(file.Path, "application/octet-stream", enableRangeProcessing: true);
                bool inline = file.Mime.StartsWith("image/") || file.Mime == "audio/wav" || file.Mime.StartsWith("video/");
                return Results.File(file.Path, file.Mime, download == true || !inline ? file.Name : null, enableRangeProcessing: true);
            });

        api.MapPost("/rooms/{room:guid}/messages/{seq:long}/edit",
            (Guid room, long seq, EditMessage input, ClaimsPrincipal user, IHubContext<ChatHub> hub) =>
                input.Text is not { Length: <= 4000 }
                    ? Task.FromResult<IResult>(Results.BadRequest("消息最多 4000 个字符。"))
                    : Change(store, hub, user, room, seq, input.Text));

        api.MapPost("/rooms/{room:guid}/messages/{seq:long}/delete",
            (Guid room, long seq, ClaimsPrincipal user, IHubContext<ChatHub> hub) => Change(store, hub, user, room, seq, null));

        api.MapPost("/rooms/{room:guid}/messages/{seq:long}/pin",
            async (Guid room, long seq, MessagePin input, ClaimsPrincipal user, IHubContext<ChatHub> hub) =>
            {
                if (seq <= 0) return Results.BadRequest();
                try
                {
                    var recipients = await store.SetPinnedMessage(Id(user), room.ToString(), seq, input.Value);
                    if (recipients is null) return Results.NotFound();
                    if (recipients.Length > 0) await Notify(hub, recipients, room.ToString());
                    return Results.NoContent();
                }
                catch (ChannelWriteDeniedException) { return Results.StatusCode(403); }
            });

        api.MapPost("/rooms/{room:guid}/forward", async (Guid room, ForwardMessage input, ClaimsPrincipal user, IHubContext<ChatHub> hub) =>
        {
            if (input.ClientId == Guid.Empty || input.Sequence <= 0) return Results.BadRequest();
            try
            {
                var result = await store.Send(Id(user), user.Identity!.Name!, room.ToString(), new(input.ClientId.ToString(), "", null),
                    input);
                if (result is null) return Results.NotFound();
                if (result.IsNew) await Notify(hub, result.Recipients, room.ToString());
                if (result.Discussion is { } discussion)
                    await Notify(hub, discussion.Recipients, discussion.Room);
                return Results.Ok(result.Message);
            }
            catch (ArgumentException e) { return Results.BadRequest(e.Message); }
            catch (InvalidOperationException e) { return Results.Conflict(e.Message); }
            catch (DiscussionClosedException) { return Results.Json(new { code = "discussion_closed" }, statusCode: 403); }
            catch (GroupSilencedException) { return Results.Json(new { code = "group_silenced" }, statusCode: 403); }
            catch (ChannelWriteDeniedException) { return Results.StatusCode(403); }
            catch (DirectMessageBlockedException) { return Results.Json(new { code = "communication_unavailable" }, statusCode: 403); }
        });

        api.MapPost("/rooms/{room:guid}/preference", async (Guid room, RoomPreference input, ClaimsPrincipal user, IHubContext<ChatHub> hub) =>
        {
            try
            {
                if (!await store.SetPreference(Id(user), room.ToString(), input)) return Results.NotFound();
                await hub.Clients.User(Id(user)).SendAsync("readChanged", room.ToString());
                return Results.NoContent();
            }
            catch (ArgumentException e) { return Results.BadRequest(e.Message); }
        });
    }

    private static async Task<IResult> Change(ChatStore store, IHubContext<ChatHub> hub, ClaimsPrincipal user, Guid room, long seq, string? text)
    {
        try
        {
            var result = await store.ChangeMessage(Id(user), room.ToString(), seq, text);
            if (result is null) return Results.NotFound();
            if (result.Recipients.Length > 0) await Notify(hub, result.Recipients, room.ToString());
            if (result.Discussion is { } discussion)
                await Notify(hub, discussion.Recipients, discussion.Room);
            return Results.NoContent();
        }
        catch (ArgumentException e) { return Results.BadRequest(e.Message); }
    }

    private static Task Notify(IHubContext<ChatHub> hub, string[] users, string room) => hub.Clients.Users(users).SendAsync("roomChanged", room);
    private static string Id(ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.NameIdentifier)!;

    internal static string Mime(ReadOnlySpan<byte> data)
    {
        if (data.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) return "image/png";
        if (data.StartsWith(new byte[] { 255, 216, 255 })) return "image/jpeg";
        if (data.StartsWith("GIF87a"u8) || data.StartsWith("GIF89a"u8)) return "image/gif";
        if (data.Length >= 12 && data.StartsWith("RIFF"u8) && data[8..12].SequenceEqual("WEBP"u8)) return "image/webp";
        if (data.Length >= 16 && data[4..8].SequenceEqual("ftyp"u8) &&
            System.Text.Encoding.ASCII.GetString(data[8..12]) is "isom" or "iso2" or "mp41" or "mp42" or "avc1" or "M4V ")
            return "video/mp4";
        if (data.Length >= 16 && data.StartsWith(new byte[] { 0x1A, 0x45, 0xDF, 0xA3 }) &&
            data[..Math.Min(256, data.Length)].IndexOf("webm"u8) >= 0) return "video/webm";
        if (data.Length >= 16 && data[4..12].SequenceEqual("ftypqt  "u8)) return "video/quicktime";
        if (data.Length >= 16 && data.StartsWith(new byte[] { 0x1A, 0x45, 0xDF, 0xA3 }) &&
            data[..Math.Min(256, data.Length)].IndexOf("matroska"u8) >= 0) return "video/x-matroska";
        if (data.Length >= 12 && data.StartsWith("RIFF"u8) && data[8..12].SequenceEqual("AVI "u8)) return "video/x-msvideo";
        if (DuChat.VoiceClip.Valid(data)) return "audio/wav";
        return "application/octet-stream";
    }
}
