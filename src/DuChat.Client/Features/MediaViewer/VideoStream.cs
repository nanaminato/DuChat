using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace DuChat.Client;

// The isolated viewer never gets the account's cookies. Each URL is valid only
// for the selected video. Seeking reuses the server's existing HTTP Range path.
internal sealed class VideoStream : IDisposable
{
    public string Url { get; }

#if __WASM__
    private readonly ChatApi api;
    private readonly string path;

    private VideoStream(ChatApi api, string token)
    {
        this.api = api;
        path = "live/stream/" + token;
        Url = new Uri(api.Origin, "/api/chat/" + path).AbsoluteUri;
    }

    internal static async Task<VideoStream> Open(ChatApi api, string message, bool converted = false)
    {
        var grant = await api.Call(message + "/play?stream=true" + (converted ? "&converted=true" : ""), Obj());
        return new VideoStream(api, grant.Str("token"));
    }

    public void Dispose() => _ = Revoke();

    private async Task Revoke()
    {
        try { await api.Call(path, method: "DELETE"); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex.Message); } // Also expires on server.
    }
#else
    // Native WebViews have neither the app's cookie jar nor its LAN certificate
    // pin. Relay only this file on an ephemeral loopback socket through ChatApi.
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource stop = new();
    private readonly string resource = "/" + Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private readonly ChatApi api;
    private readonly string path;

    internal static Task<VideoStream> Open(ChatApi api, string message, bool converted = false) =>
        Task.FromResult(new VideoStream(api, message, converted));

    private VideoStream(ChatApi api, string message, bool converted)
    {
        this.api = api;
        path = message + "/attachment" + (converted ? "?converted=true" : "");
        listener.Start(8);
        Url = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}{resource}";
        _ = Accept(stop.Token);
    }

    public void Dispose()
    {
        stop.Cancel();
        listener.Stop();
        stop.Dispose();
    }

    private async Task Accept(CancellationToken ct)
    {
        var slots = new SemaphoreSlim(6);
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await slots.WaitAsync(ct);
                var client = await listener.AcceptTcpClientAsync(ct);
                _ = Serve(client, slots, ct);
            }
        }
        catch (Exception ex) when (ct.IsCancellationRequested || ex is SocketException) { }
    }

    private async Task Serve(TcpClient client, SemaphoreSlim slots, CancellationToken ct)
    {
        using var socket = client;
        try
        {
            using var stream = socket.GetStream();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            byte[] request = new byte[8192];
            int count = 0;
            while (count < request.Length)
            {
                int n = await stream.ReadAsync(request.AsMemory(count), timeout.Token);
                if (n == 0) return;
                count += n;
                if (request.AsSpan(0, count).EndsWith("\r\n\r\n"u8)) break;
            }
            if (count == request.Length) return;
            var lines = Encoding.ASCII.GetString(request, 0, count).Split("\r\n");
            if (lines[0] != "GET " + resource + " HTTP/1.1" ||
                !lines.Any(x => x.Equals("Host: " + new Uri(Url).Authority, StringComparison.OrdinalIgnoreCase))) return;
            var range = lines.FirstOrDefault(x => x.StartsWith("Range:", StringComparison.OrdinalIgnoreCase));
            using var upstream = new HttpRequestMessage(HttpMethod.Get, path);
            if (range != null)
            {
                if (!RangeHeaderValue.TryParse(range[6..].Trim(), out var parsed) ||
                    parsed.Unit != "bytes" || parsed.Ranges.Count != 1) return;
                upstream.Headers.Range = parsed;
            }
            using var response = await api.Video(upstream, ct);
            var headers = response.Content.Headers;
            var type = headers.ContentType?.MediaType;
            if (!response.IsSuccessStatusCode || type is not ("video/mp4" or "video/webm") ||
                headers.ContentLength is not long length)
            {
                await stream.WriteAsync("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray(), ct);
                return;
            }
            string status = response.StatusCode == HttpStatusCode.PartialContent ? "206 Partial Content" : "200 OK";
            string position = headers.ContentRange == null ? "" : $"Content-Range: {headers.ContentRange}\r\n";
            string head = $"HTTP/1.1 {status}\r\nContent-Type: {type}\r\nContent-Length: {length}\r\n{position}" +
                "Accept-Ranges: bytes\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(head), ct);
            await using var body = await response.Content.ReadAsStreamAsync(ct);
            await body.CopyToAsync(stream, 65536, ct);
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException or SocketException or
            OperationCanceledException or ObjectDisposedException) { /* Seeks abandon the previous range. */ }
        finally { slots.Release(); }
    }
#endif
}
