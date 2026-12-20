using System.Net;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Connections;

internal static class LanHosting
{
    public static void Configure(WebApplicationBuilder builder)
    {
        var local = builder.Configuration["Chat:Url"] ?? "http://127.0.0.1:5190";
        var lan = builder.Configuration.GetSection("Chat:Lan");
        if (!lan.Exists())
        {
            builder.WebHost.UseUrls(local);
            return;
        }

        // DHCP can change the LAN address after startup. Restrict both endpoints before TLS.
        var loopback = new Uri(local);
        var endpoint = new Uri(lan["Url"] ?? throw new InvalidOperationException("Set Chat:Lan:Url"));
        if (loopback.Scheme != "http" || loopback.Host != "127.0.0.1" ||
            endpoint.Scheme != "https" || endpoint.HostNameType != UriHostNameType.IPv4 ||
            endpoint.AbsolutePath != "/" || endpoint.UserInfo != "" || endpoint.Query != "" || endpoint.Fragment != "" ||
            !System.Net.IPNetwork.TryParse(lan["Subnet"], out var subnet) || subnet.PrefixLength < 24 ||
            !IPAddress.TryParse(endpoint.Host, out var address) ||
            !(address.Equals(IPAddress.Any) || subnet.Contains(address)) ||
            !(System.Net.IPNetwork.Parse("10.0.0.0/8").Contains(subnet.BaseAddress) ||
              System.Net.IPNetwork.Parse("172.16.0.0/12").Contains(subnet.BaseAddress) ||
              System.Net.IPNetwork.Parse("192.168.0.0/16").Contains(subnet.BaseAddress)))
            throw new InvalidOperationException("Expected a loopback URL and a private HTTPS IPv4 address in a /24 or smaller LAN.");

        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadOnly);
        var cert = store.Certificates.Find(X509FindType.FindByThumbprint,
            lan["Thumbprint"] ?? throw new InvalidOperationException("Set Chat:Lan:Thumbprint"), validOnly: false)
            .SingleOrDefault();
        if (cert == null || !cert.HasPrivateKey ||
            (!address.Equals(IPAddress.Any) && !cert.MatchesHostname(endpoint.Host, false, false)) ||
            cert.NotBefore.ToUniversalTime() > DateTime.UtcNow || cert.NotAfter.ToUniversalTime() <= DateTime.UtcNow)
            throw new InvalidOperationException("Missing, invalid or expired DuChat LAN server certificate.");

        builder.WebHost.ConfigureKestrel(options =>
        {
            options.Listen(IPAddress.Loopback, loopback.Port);
            options.Listen(address, endpoint.Port, listener =>
            {
                listener.Use(next => connection =>
                {
                    if (connection.LocalEndPoint is IPEndPoint host && subnet.Contains(host.Address) &&
                        connection.RemoteEndPoint is IPEndPoint peer && subnet.Contains(peer.Address))
                        return next(connection);
                    connection.Abort();
                    return Task.CompletedTask;
                });
                listener.UseHttps(cert);
            });
        });
    }
}
