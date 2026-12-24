using System.Net;
using System.Text.Json.Serialization;
using Microsoft.Extensions.DependencyInjection;
using System.Text;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;

namespace DuChat.Client;

// SignalR events use string arguments. Keep them available in trimmed WASM and Android builds.
[JsonSerializable(typeof(string))]
internal partial class HubTypes : JsonSerializerContext { }

internal sealed class RequestError(int status, string detail) : Exception(detail)
{
    public int Status { get; } = status;
}

internal sealed partial class ChatApi : IAsyncDisposable
{
    public Uri Origin { get; }
    private readonly CookieContainer cookies = new();
    private readonly HttpClient http;
    private HubConnection? hub;
    private readonly SemaphoreSlim starting = new(1, 1);
    public bool Online => hub?.State == HubConnectionState.Connected;
    public event Action<string>? Changed;
    public event Action<string, string, string>? Ring;
    public event Action<string, string, string>? Typing;

    public async Task SendTyping(string id, bool typing)
    {
        if (hub?.State != HubConnectionState.Connected) return;
        try { await hub.SendCoreAsync("Typing", [id, typing ? "start" : "stop"]); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex.Message); }
    }

    public string Session => cookies.GetCookies(Origin)["DuChat.Session"]?.Value ?? "";

    public static Uri ParseServer(string address)
    {
        if (!Uri.TryCreate(address.Trim(), UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("https" or "http") || uri.UserInfo != "" ||
            uri.AbsolutePath != "/" || uri.Query != "" || uri.Fragment != "")
            throw new FormatException();
        return uri;
    }

#if __WASM__
    public static Task<ChatApi> Open(Uri origin, string session = "") => Task.FromResult(new ChatApi(origin, session));

    private ChatApi(Uri origin, string session)
#else
    private readonly LanProfile? lan;

    public static async Task<ChatApi> Open(Uri origin, string session = "") =>
        new(origin, session, await LanProfile.Load(origin));

    private ChatApi(Uri origin, string session, LanProfile? profile)
#endif
    {
        Origin = origin;
        if (session.Length > 0)
            cookies.Add(origin, new Cookie("DuChat.Session", session, "/") { HttpOnly = true, Secure = origin.Scheme == "https" });
#if __WASM__
        http = new HttpClient();
#else
        lan = profile;
        if (lan != null)
        {
            http = new HttpClient(new SocketsHttpHandler
            {
                CookieContainer = cookies,
                AllowAutoRedirect = false,
                UseProxy = false,
                SslOptions = new() { RemoteCertificateValidationCallback = lan.Verify }
            });
        }
        else http = new HttpClient(new HttpClientHandler { CookieContainer = cookies, AllowAutoRedirect = false });
#endif
        http.BaseAddress = new Uri(origin, "/api/chat/");
        http.Timeout = TimeSpan.FromSeconds(35);
        http.DefaultRequestHeaders.Add("X-DuChat", "1");
        if (!OperatingSystem.IsBrowser()) http.DefaultRequestHeaders.UserAgent.ParseAdd(
            OperatingSystem.IsAndroid() ? "DuChat/1.0 (Android)" : "DuChat/1.0 (Windows)");
    }

    public void BindAccount(string id)
    {
        if (id.Length > 0) http.DefaultRequestHeaders.Add("X-DuChat-Account", id);
    }

    public async Task Connect()
    {
        if (!await starting.WaitAsync(0)) return;
        try
        {
            if (hub == null)
            {
                hub = new HubConnectionBuilder().WithUrl(new Uri(Origin, "/hubs/chat"), options =>
                {
                    options.Transports = HttpTransportType.WebSockets;
                    options.SkipNegotiation = true;
#if !__WASM__
                    options.Cookies = cookies;
                    if (lan != null)
                        options.WebSocketConfiguration = socket => socket.RemoteCertificateValidationCallback = lan.Verify;
#endif
                }).AddJsonProtocol(o => o.PayloadSerializerOptions.TypeInfoResolverChain.Insert(0, HubTypes.Default))
                  .WithAutomaticReconnect().Build();
                foreach (string name in new[] { "roomChanged", "readChanged", "socialChanged", "identityChanged" })
                    hub.On<string>(name, _ => Changed?.Invoke(name));
                hub.On<string, string, string>("ring", (id, room, media) => Ring?.Invoke(id, room, media));
                hub.On<string, string, string>("typing", (room, name, state) => Typing?.Invoke(room, name, state));
                hub.On("settingsChanged", () => Changed?.Invoke("settingsChanged"));
                hub.Reconnected += _ => { Changed?.Invoke("reconnected"); return Task.CompletedTask; };
                hub.Reconnecting += _ => { Changed?.Invoke("offline"); return Task.CompletedTask; };
                hub.Closed += _ => { Changed?.Invoke("offline"); return Task.CompletedTask; };
            }
            if (hub.State == HubConnectionState.Disconnected)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
                await hub.StartAsync(timeout.Token);
                Changed?.Invoke("reconnected");
            }
        }
        finally { starting.Release(); }
    }

    private static async Task Check(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode) return;
        string text = await response.Content.ReadAsStringAsync();
        string? reason = null;
        if (text.Length < 400 && text.StartsWith('"')) reason = JsonNode.Parse(text)?.ToString();
        if (text.Length < 400 && text.StartsWith('{') && response.Content.Headers.ContentType?.MediaType == "application/json")
        {
            var code = JsonNode.Parse(text).Str("code");
            reason = code switch
            {
                "discussion_closed" => T("CommentsClosed"),
                "group_silenced" => T("Muted"),
                "communication_unavailable" => T("Unavailable"),
                "username_taken" => T("NameTaken"),
                "invalid_username" => T("InvalidRegistration"),
                _ => null
            };
        }
        throw new RequestError((int)response.StatusCode, reason ?? "");
    }

    public async Task<bool> PrepareVideo(string message, CancellationToken ct, Func<Task>? waiting = null)
    {
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            JsonNode state;
            try { state = await Call(message + "/prepare", Obj()); }
            catch (RequestError error) when (error.Status == 404) { return false; }
            if (!state.Flag("pending")) return state.Flag("converted");
            if (waiting != null)
            {
                ct.ThrowIfCancellationRequested();
                await waiting();
                waiting = null;
            }
            await Task.Delay(1500, ct);
        }
    }

    public async Task<JsonNode> Call(string path, JsonNode? body = null, string? method = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method ?? (body == null ? "GET" : "POST")), path);
        if (body != null) request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        using var response = await http.SendAsync(request);
        await Check(response);
        string json = await response.Content.ReadAsStringAsync();
        return string.IsNullOrWhiteSpace(json) ? new JsonObject() : JsonNode.Parse(json) ?? new JsonObject();
    }

#if !__WASM__
    internal Task<HttpResponseMessage> Video(HttpRequestMessage request, CancellationToken ct) =>
        http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
#endif

    public async Task<byte[]> Bytes(string path, CancellationToken cancellation = default)
    {
        using var r = await http.GetAsync(path, cancellation);
        await Check(r);
        return await r.Content.ReadAsByteArrayAsync(cancellation);
    }

    public async Task<JsonNode> Upload(string name, byte[] content, string? uploadId = null)
    {
        using var form = new MultipartFormDataContent();
        if (uploadId != null) form.Add(new StringContent(uploadId), "uploadId");
        form.Add(new ByteArrayContent(content), "file", name);
        using var r = await http.PostAsync(uploadId == null ? "settings/avatar" : "attachments", form);
        await Check(r);
        return uploadId == null ? new JsonObject() : JsonNode.Parse(await r.Content.ReadAsStringAsync())!;
    }

    public async ValueTask DisposeAsync()
    {
        Changed = null;
        Ring = null;
        Typing = null;
        http.Dispose();
        if (hub != null) await hub.DisposeAsync();
    }
}
