using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Options;

static class AccountSwitch
{
    // Browser sessions stay HttpOnly. A saved slot contains the original signed ticket,
    // with the original lifetime and the original server-side revocation identity.
    private const string Path = "/api/chat/accounts";
    private static string Slot(string id) => "DuChat.Slot." + id;
    private static CookieOptions Options(HttpContext ctx) => new()
    {
        HttpOnly = true, Secure = ctx.Request.IsHttps, SameSite = SameSiteMode.Strict,
        Path = Path, MaxAge = TimeSpan.FromDays(7)
    };

    public static void Map(RouteGroupBuilder api, ChatStore store)
    {
        api.MapPost("/accounts/keep", (HttpContext ctx) =>
        {
            var id = ChatSettingsEndpoints.Id(ctx.User);
            if (ctx.Request.Cookies["DuChat.Session"] is not { Length: > 0 } ticket) return Results.Unauthorized();
            ctx.Response.Cookies.Append(Slot(id), ticket, Options(ctx));
            return Results.NoContent();
        }).RequireAuthorization();
        api.MapPost("/accounts/{account:guid}/forget", (Guid account, HttpContext ctx) =>
        {
            ctx.Response.Cookies.Delete(Slot(account.ToString()), Options(ctx));
            return Results.NoContent();
        });
        api.MapPost("/accounts/{account:guid}/switch", async (Guid account, HttpContext ctx, IOptionsMonitor<CookieAuthenticationOptions> options) =>
        {
            var id = account.ToString();
            var value = ctx.Request.Cookies[Slot(id)];
            var format = options.Get(CookieAuthenticationDefaults.AuthenticationScheme).TicketDataFormat;
            var ticket = value == null ? null : format.Unprotect(value);
            if (ticket == null || ticket.Properties.ExpiresUtc is not { } expiry || expiry <= DateTimeOffset.UtcNow ||
                ChatSettingsEndpoints.Id(ticket.Principal) != id ||
                !await store.ActiveDevice(id, ChatSettingsEndpoints.Device(ticket.Principal)))
            {
                ctx.Response.Cookies.Delete(Slot(id), Options(ctx));
                return Results.NotFound();
            }
            await ctx.SignInAsync(ticket.Principal, ticket.Properties);
            return Results.NoContent();
        });
    }
}
