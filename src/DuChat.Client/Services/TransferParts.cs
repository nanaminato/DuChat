using System.Security.Cryptography;
using System.Net;
using System.Net.Http.Headers;

namespace DuChat.Client;

internal sealed class TransferParts(string account, string id)
{
    internal const int Size = 512 * 1024;
    internal const long MaxSize = 2L * 1024 * 1024 * 1024;
    private readonly string prefix = "parts/" + account + "/" + id + "/";
    private string Key(long offset) => prefix + (offset / Size).ToString("D8", System.Globalization.CultureInfo.InvariantCulture);

    public static Task Forget(string account) => HistoryCache.Range("parts/" + account + "/", "parts/" + account + "/~", 0, Obj());
    public Task Remove() => HistoryCache.Range(prefix, prefix + "~", 0, Obj());

    public Task Write(long offset, byte[] data)
    {
        var item = Obj(("end", offset + data.Length), ("bytes", Convert.ToBase64String(data)));
        return HistoryCache.Range(prefix, prefix, 0, Obj((Key(offset), item)));
    }

    public async Task<long> Received() => JsonNode.Parse(await HistoryCache.Range(prefix, prefix + "~", 1))
        .Rows().FirstOrDefault().Num("end");

    public async Task<byte[]> Read(long offset)
    {
        var item = JsonNode.Parse(await HistoryCache.Range(Key(offset), Key(offset) + "~", 1)).Rows().SingleOrDefault();
        if (item == null) throw new InvalidDataException(T("DownloadIncomplete"));
        return Convert.FromBase64String(item.Str("bytes"));
    }
}

internal sealed partial class ChatApi
{
    public async Task<bool> SendParts(JsonObject item, TransferParts parts, Func<bool> active, Action<int> progress)
    {
        long size = item.Num("size");
        string path = "uploads/" + item.Id();
        var state = await Call(path, Obj(("name", item.Str("name")), ("size", size)));
        while (!state.Flag("complete"))
        {
            if (!active()) return false;
            long offset = state.Num("received");
            if (offset < 0 || offset >= size || offset % TransferParts.Size != 0)
                throw new InvalidDataException(T("TransferFailed"));
            var bytes = await parts.Read(offset);
            using var request = new HttpRequestMessage(HttpMethod.Put, path + "?offset=" + offset);
            request.Headers.Add("X-Part-SHA256", Convert.ToHexString(SHA256.HashData(bytes)));
            request.Content = new ByteArrayContent(bytes);
            using var response = await http.SendAsync(request);
            if (response.StatusCode == HttpStatusCode.Conflict) throw new HttpRequestException();
            await Check(response);
            state = Parse(await response.Content.ReadAsStringAsync());
            if (state.Num("received") != offset + bytes.Length) throw new InvalidDataException(T("TransferFailed"));
            progress((int)(state.Num("received") * 100 / size));
        }
        if (state.Num("received") != size) throw new InvalidDataException(T("TransferFailed"));
        return active();
    }

    public async Task<byte[]> DownloadPart(string path, long offset, long size)
    {
        long end = Math.Min(offset + TransferParts.Size, size) - 1;
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Range = new RangeHeaderValue(offset, end);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        await Check(response);
        var range = response.Content.Headers.ContentRange;
        if (response.StatusCode != HttpStatusCode.PartialContent || range?.From != offset || range.To != end || range.Length != size)
            throw new InvalidDataException(T("DownloadIncomplete"));
        var bytes = new byte[end + 1 - offset];
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
        await stream.ReadExactlyAsync(bytes, timeout.Token);
        return bytes;
    }
}
