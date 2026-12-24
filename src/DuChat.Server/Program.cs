using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.FileProviders;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 6 * 1024 * 1024);
LanHosting.Configure(builder);
var config = builder.Configuration;
string Required(string key) => config[key] ?? throw new InvalidOperationException("Set " + key);
string invite = Required("Chat:Invite");
if (invite.Length < 24) throw new InvalidOperationException("Chat invite must be at least 24 characters.");
var keyDirectory = Directory.CreateDirectory(Path.GetFullPath(Required("Chat:Keys")));
builder.Services.AddDataProtection().SetApplicationName("DuChat.Session").PersistKeysToFileSystem(keyDirectory);
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
{
    options.Cookie.Name = "DuChat.Session";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    options.ExpireTimeSpan = TimeSpan.FromDays(7);
    options.SlidingExpiration = false;
    options.Events.OnValidatePrincipal = async ctx =>
    {
        var store = ctx.HttpContext.RequestServices.GetRequiredService<ChatStore>();
        var name = await store.ActiveDeviceName(ctx.Principal?.FindFirstValue(ClaimTypes.NameIdentifier),
            ctx.Principal?.FindFirstValue(ChatSettingsEndpoints.DeviceClaim));
        if (name is null) ctx.RejectPrincipal();
        else if (ctx.Principal!.Identity!.Name != name)
        {
            var identity = new ClaimsIdentity(ctx.Principal.Claims.Where(c => c.Type != ClaimTypes.Name), CookieAuthenticationDefaults.AuthenticationScheme);
            identity.AddClaim(new(ClaimTypes.Name, name));
            ctx.ReplacePrincipal(new ClaimsPrincipal(identity));
        }
    };
    options.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = 401; return Task.CompletedTask; };
    options.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = 403; return Task.CompletedTask; };
});
builder.Services.AddAuthorization();
builder.Services.AddSignalR();
builder.Services.AddSingleton<ChatConnections>();
builder.Services.AddSingleton<PasswordHasher<Account>>();
var fcmProject = config["ChatFcm:ProjectId"]?.Trim();
if (string.IsNullOrEmpty(fcmProject)) fcmProject = null;
var storage = Path.GetFullPath(config["Chat:Storage"] ?? Path.Combine(keyDirectory.FullName, "..", "storage"));
var relative = Path.GetRelativePath(Path.GetFullPath(Required("Chat:Client")), storage);
if (!Path.IsPathRooted(relative) && !relative.StartsWith(".." + Path.DirectorySeparatorChar) && relative != "..")
    throw new InvalidOperationException("Chat:Storage must be outside Chat:Client.");
var store = new ChatStore(builder.Configuration.GetConnectionString("Chat") ?? throw new InvalidOperationException("Set ConnectionStrings__Chat"),
    fcmProject is not null, config["ChatDatabase:Provider"] ?? "MySql", storage);
await store.Initialize();
await store.InitializeChannelAdministration();
await store.InitializeGroupModeration();

builder.Services.AddSingleton(store);
builder.Services.AddSingleton<MediaEncoder>();
builder.Services.AddSingleton<VideoTranscoder>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<VideoTranscoder>());
builder.Services.AddSingleton<Thumbnails>();
builder.Services.AddHostedService<StorageMaintenance>();
var pushIdentity = ChatPush.LoadIdentity(config["ChatPush:KeyFile"] ?? Path.Combine(keyDirectory.FullName, "web-push.json"));
builder.Services.AddHostedService(sp => new ChatPush(store, pushIdentity,
    config["ChatPush:Subject"] ?? "mailto:chat-admin@example.invalid", sp.GetRequiredService<ILogger<ChatPush>>()));
if (fcmProject is not null)
    builder.Services.AddHostedService(sp => new ChatFcm(store, fcmProject,
        sp.GetRequiredService<ILogger<ChatFcm>>()));

var app = builder.Build();
app.Use(async (ctx, next) =>
{
    if (ctx.Request.Path.StartsWithSegments("/api/chat")) ctx.Response.Headers.CacheControl = "private, no-store";
    if (ctx.Request.Path.StartsWithSegments("/hubs/chat") && ctx.Request.Headers.TryGetValue("Origin", out var origin) &&
        !string.Equals(origin.ToString(), $"{ctx.Request.Scheme}://{ctx.Request.Host}", StringComparison.OrdinalIgnoreCase))
    {
        ctx.Response.StatusCode = 403;
        return;
    }
    if (!HttpMethods.IsGet(ctx.Request.Method) && !HttpMethods.IsHead(ctx.Request.Method) &&
        ctx.Request.Path.StartsWithSegments("/api/chat") &&
        ctx.Request.Headers["X-DuChat"] != "1")
    {
        ctx.Response.StatusCode = 403;
        return;
    }
    await next();
});
app.UseAuthentication();
app.UseAuthorization();
// A second browser tab can change the same-origin cookie while the first tab has unsent messages.
app.Use(async (ctx, next) =>
{
    if (ctx.Request.Path.StartsWithSegments("/api/chat") &&
        ctx.Request.Headers.TryGetValue("X-DuChat-Account", out var expected) &&
        !string.Equals(ctx.User.FindFirstValue(ClaimTypes.NameIdentifier),expected.ToString(),StringComparison.Ordinal))
    {
        ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return;
    }
    await next();
});
var client = new PhysicalFileProvider(Path.GetFullPath(Required("Chat:Client")));
var types = new Microsoft.AspNetCore.StaticFiles.FileExtensionContentTypeProvider();
types.Mappings[".wasm"] = "application/wasm";
types.Mappings[".mjs"] = "text/javascript";
types.Mappings[".dat"] = "application/octet-stream";
types.Mappings[".blat"] = "application/octet-stream";
types.Mappings[".webmanifest"] = "application/manifest+json";
types.Mappings[".ttf"] = "font/ttf";
types.Mappings[".manifest"] = "application/json";
// Only serve precompressed siblings of public, known static assets from the selected web root.
app.Use(async (ctx,next) =>
{
    var path = ctx.Request.Path.Value;
    if (path != null && (HttpMethods.IsGet(ctx.Request.Method) || HttpMethods.IsHead(ctx.Request.Method)) &&
        Path.GetExtension(path) is ".js" or ".wasm" or ".ttf" or ".css" or ".dat" or ".mjs" &&
        types.TryGetContentType(path,out var mime) && client.GetFileInfo(path).Exists)
    {
        ctx.Response.Headers.Vary = "Accept-Encoding";
        var accepted = ctx.Request.GetTypedHeaders().AcceptEncoding;
        foreach (var encoding in new[] { "br", "gzip" })
        {
            if (accepted?.Any(e => e.Value.Equals(encoding,StringComparison.OrdinalIgnoreCase) && e.Quality != 0) != true) continue;
            var compressed = client.GetFileInfo(path + (encoding=="br" ? ".br" : ".gz"));
            if (!compressed.Exists || compressed.PhysicalPath is null) continue;
            ctx.Response.Headers.ContentEncoding = encoding;
            await Results.File(compressed.PhysicalPath,mime,lastModified:compressed.LastModified).ExecuteAsync(ctx);
            return;
        }
    }
    await next();
});
app.UseStaticFiles(new StaticFileOptions { FileProvider = client, ContentTypeProvider = types });
app.MapGet("/", () => Results.Redirect("/chat"));
app.MapGet("/chat", () => Results.File(client.GetFileInfo("index.html").PhysicalPath!, "text/html; charset=utf-8"));
app.MapHub<ChatHub>("/hubs/chat", options => options.CloseOnAuthenticationExpiration = true).RequireAuthorization();

var api = app.MapGroup("/api/chat");
api.MapPost("/register", async (Login body, PasswordHasher<Account> hash) =>
{
    string name = Normalize(body.Name);
    if (!ValidName(name) || body.Password is not { Length: >= 10 and <= 128 }) return Results.BadRequest("账号为 3–32 位英文字母、数字或下划线，密码至少 10 位。");
    if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(body.Invite ?? ""), Encoding.UTF8.GetBytes(invite)))
        return Results.StatusCode(403);
    var account = new Account(Guid.NewGuid().ToString(), name, "");
    return await store.Register(account with { Password = hash.HashPassword(account, body.Password) })
        ? Results.NoContent() : Results.Conflict("账号已存在。");
});
api.MapPost("/login", async (Login body, PasswordHasher<Account> hash, HttpContext ctx) =>
{
    string name = Normalize(body.Name);
    if (!ValidName(name) || body.Password is not { Length: >= 10 and <= 128 }) return Results.Unauthorized();
    var account = await store.Find(name);
    if (account is null) return Results.Unauthorized();
    if (hash.VerifyHashedPassword(account, account.Password, body.Password) == PasswordVerificationResult.Failed)
        return Results.Unauthorized();
    string? device = await store.AddDevice(account, ctx.Request.Headers.UserAgent.ToString());
    if (device is null) return Results.Unauthorized();
    var identity = new ClaimsIdentity([new(ClaimTypes.NameIdentifier, account.Id), new(ClaimTypes.Name, account.Name),
        new(ChatSettingsEndpoints.DeviceClaim, device)], CookieAuthenticationDefaults.AuthenticationScheme);
    await ctx.SignInAsync(new ClaimsPrincipal(identity), new AuthenticationProperties { IsPersistent = true });
    return Results.Ok(new { account.Name });
});
var secured = api.MapGroup("").RequireAuthorization();
secured.MapGet("/me", (ClaimsPrincipal user) => Results.Ok(new { id = Id(user), name = user.Identity!.Name, messageLibrary = true, chatActions = true, dialogTools = true, peopleSearch = true, roomInfo = true, spaceProfiles = true, extendedChat = true, storageVersion = 2 }));
secured.MapPost("/logout", async (HttpContext ctx, ChatConnections sockets) =>
{
    sockets.Abort(await store.RevokeDevices(Id(ctx.User), ChatSettingsEndpoints.Device(ctx.User)));
    await ctx.SignOutAsync();
    return Results.NoContent();
});
secured.MapGet("/rooms", (ClaimsPrincipal user, ChatConnections peers) => store.Rooms(Id(user), peers));
secured.MapGet("/rooms/{room:guid}/members", async (Guid room, ClaimsPrincipal user) =>
{
    var members = await store.Members(room.ToString(), Id(user));
    return members is null ? Results.NotFound() : Results.Ok(members);
});
secured.MapPost("/rooms", async (OpenRoom request, ClaimsPrincipal user, IHubContext<ChatHub> hub) =>
{
    if (request.Type is not ("direct" or "group") || request.Members is not { Length: <= 30 }
        || (request.Type == "direct" && (request.Members.Length == 0 || request.Picture != null))
        || !ChatStore.ValidSpacePicture(request.Picture)
        || request.Members.Any(m => !ValidName(Normalize(m))) || request.Title?.Length > 100
        || (request.Type == "group" && string.IsNullOrWhiteSpace(request.Title))) return Results.BadRequest("请填写会话类型、名称和已注册成员。");
    try
    {
        var room = await store.CreateRoom(new(Id(user), user.Identity!.Name!, ""), request);
        await Push(hub, room.Members, room.Id);
        return Results.Ok(new { room.Id });
    }
    catch (ArgumentException e) { return Results.BadRequest(e.Message); }
    catch (DirectMessageBlockedException) { return Results.Json(new { code = "communication_unavailable" }, statusCode: 403); }
});
secured.MapGet("/rooms/{room:guid}/messages", async (Guid room, long? after, long? before, ClaimsPrincipal user) =>
{
    if ((after.HasValue && before.HasValue) || after < 0 || before <= 0) return Results.BadRequest();
    var messages = await store.History(Id(user), room.ToString(), after, before);
    return messages is null ? Results.NotFound() : Results.Ok(messages);
});
secured.MapPost("/rooms/{room:guid}/messages", async (Guid room, PostMessage request, ClaimsPrincipal user, IHubContext<ChatHub> hub) =>
{
    if (!Guid.TryParse(request.ClientId, out var clientId) || request.Text is not { Length: <= 4000 }
        || (string.IsNullOrWhiteSpace(request.Text) && request.AttachmentId is null) || request.ReplyTo <= 0
        || (request.AttachmentId is not null && !Guid.TryParseExact(request.AttachmentId, "D", out _)))
        return Results.BadRequest("消息内容、附件或引用无效。");
    try
    {
        var result = await store.Send(Id(user), user.Identity!.Name!, room.ToString(), request with { ClientId = clientId.ToString() });
        if (result is null) return Results.NotFound();
        if (result.IsNew) await Push(hub, result.Recipients, room.ToString());
        if (result.Discussion is { } discussion)
            await Push(hub, discussion.Recipients, discussion.Room);
        return Results.Ok(result.Message);
    }
    catch (ArgumentException e) { return Results.BadRequest(e.Message); }
    catch (InvalidOperationException e) { return Results.Conflict(e.Message); }
    catch (DiscussionClosedException) { return Results.Json(new { code = "discussion_closed" }, statusCode: 403); }
    catch (GroupSilencedException) { return Results.Json(new { code = "group_silenced" }, statusCode: 403); }
    catch (ChannelWriteDeniedException) { return Results.StatusCode(403); }
    catch (DirectMessageBlockedException) { return Results.Json(new { code = "communication_unavailable" }, statusCode: 403); }
});
secured.MapPost("/rooms/{room:guid}/read", async (Guid room, ReadTo request, ClaimsPrincipal user, IHubContext<ChatHub> hub) =>
{
    if (request.Sequence < 0) return Results.BadRequest();
    var recipients = await store.MarkRead(Id(user), room.ToString(), request.Sequence);
    if (recipients == null) return Results.NotFound();
    await hub.Clients.Users(recipients).SendAsync("readChanged", room.ToString());
    return Results.NoContent();
});
AccountSwitch.Map(api, store);
LiveEndpoints.Map(api, secured, store);
StandardEndpoints.Map(secured, store);
ChatFeatureEndpoints.Map(secured, store);
ChatSpaceEndpoints.Map(secured, store);
ChatChannelAdminEndpoints.Map(secured, store);
ChatChannelDiscussionEndpoints.Map(secured, store);
ChatSettingsEndpoints.Map(secured, store);
IdentityEndpoints.Map(secured, store);
ChatPush.Map(secured, store, pushIdentity);
ChatFcm.Map(secured, store, fcmProject);
ChatSocialEndpoints.Map(secured, store);
await app.RunAsync();

static Task Push(IHubContext<ChatHub> hub, string[] users, string room) => hub.Clients.Users(users).SendAsync("roomChanged", room);
static string Id(ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.NameIdentifier)!;
static string Normalize(string? name) => name?.Trim().ToLowerInvariant() ?? "";
static bool ValidName(string name) => Regex.IsMatch(name, @"\A[a-z0-9_]{3,32}\z", RegexOptions.CultureInvariant);
