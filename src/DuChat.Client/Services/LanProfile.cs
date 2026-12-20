#if !__WASM__
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace DuChat.Client;

// Only private HTTPS IPv4 origins can use an explicit, device-local certificate pin.
internal sealed class LanProfile
{
    public Uri Origin { get; }
    public string Pin { get; }
    public static Uri? DefaultOrigin { get; } = LoadDefault();

    private LanProfile(Uri origin, string pin)
    {
        Origin = origin;
        Pin = pin;
    }

    private static Uri? LoadDefault()
    {
        using var stream = typeof(LanProfile).Assembly.GetManifestResourceStream("DuChat.Lan.json");
        if (stream == null) return null;
        var origin = ChatApi.ParseServer(JsonNode.Parse(stream).Str("url"));
        return Supports(origin) ? origin : throw new InvalidDataException("Invalid DuChat LAN address.");
    }

    public static bool Supports(Uri origin)
    {
        if (origin.Scheme != Uri.UriSchemeHttps || origin.HostNameType != UriHostNameType.IPv4) return false;
        var ip = IPAddress.Parse(origin.Host).GetAddressBytes();
        return ip[0] == 10 || ip[0] == 172 && ip[1] is >= 16 and <= 31 || ip[0] == 192 && ip[1] == 168;
    }

    private static string Key(Uri origin) => "tls-pin:" + origin.GetLeftPart(UriPartial.Authority);

    public static async Task<LanProfile?> Load(Uri origin) => Supports(origin)
        ? new(origin, await Device.Read(Key(origin), strict: true)) : null;

    public Task Forget() => Device.Save(Key(Origin), "");

    public Task Trust(Certificate info)
    {
        if (!info.CanTrust || info.Origin != Origin || info.Until <= DateTime.UtcNow)
            throw new InvalidDataException(T("InvalidCertificate"));
        return Device.Save(Key(Origin), info.Fingerprint);
    }

    internal sealed record Certificate(Uri Origin, string Fingerprint, DateTime From, DateTime Until,
        bool NameMatches, bool CanTrust, bool Accepted);

    private Certificate Check(X509Certificate2 leaf, SslPolicyErrors errors)
    {
        var from = leaf.NotBefore.ToUniversalTime();
        var until = leaf.NotAfter.ToUniversalTime();
        var now = DateTime.UtcNow;
        var hash = leaf.GetCertHashString(HashAlgorithmName.SHA256);
        var matches = (errors & SslPolicyErrors.RemoteCertificateNameMismatch) == 0 &&
            leaf.MatchesHostname(Origin.Host, allowWildcards: false, allowCommonName: false);
        // A DHCP lease may have changed since the server issued its own IP certificate.
        // A mismatched SAN is eligible only within the original private /24, after explicit review.
        var ip = IPAddress.Parse(Origin.Host).GetAddressBytes();
        var sameLan = leaf.Extensions.OfType<X509SubjectAlternativeNameExtension>()
            .SelectMany(ext => ext.EnumerateIPAddresses())
            .Any(other => other.AddressFamily == AddressFamily.InterNetwork &&
                other.GetAddressBytes().AsSpan(0, 3).SequenceEqual(ip.AsSpan(0, 3)));
        var canTrust = now >= from && now <= until && (matches || sameLan) &&
            !errors.HasFlag(SslPolicyErrors.RemoteCertificateNotAvailable) &&
            leaf.SubjectName.RawData.AsSpan().SequenceEqual(leaf.IssuerName.RawData) &&
            !leaf.Extensions.OfType<X509BasicConstraintsExtension>().Any(ext => ext.CertificateAuthority) &&
            leaf.Extensions.OfType<X509EnhancedKeyUsageExtension>()
                .All(ext => ext.EnhancedKeyUsages.Cast<Oid>().Any(oid => oid.Value == "1.3.6.1.5.5.7.3.1"));
        var accepted = Pin.Length == 0 ? errors == SslPolicyErrors.None : hash == Pin && canTrust;
        return new(Origin, hash, from, until, matches, canTrust, accepted);
    }

    public bool Verify(object sender, X509Certificate? certificate, X509Chain? chain, SslPolicyErrors errors) =>
        certificate is X509Certificate2 leaf && Check(leaf, errors).Accepted;

    // No HTTP, credentials, cookie or registration invite is sent during inspection.
    public async Task<Certificate> Inspect()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var socket = new TcpClient(AddressFamily.InterNetwork);
        await socket.ConnectAsync(IPAddress.Parse(Origin.Host), Origin.Port, timeout.Token);
        Certificate? info = null;
        using var tls = new SslStream(socket.GetStream(), false, (_, certificate, _, errors) =>
        {
            if (certificate is X509Certificate2 leaf) info = Check(leaf, errors);
            return info?.Accepted == true;
        });
        try
        {
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = Origin.Host }, timeout.Token);
        }
        catch (Exception ex) when (info is { Accepted: false } && ex is AuthenticationException or IOException) { }
        return info ?? throw new InvalidDataException(T("InvalidCertificate"));
    }
}
#endif
