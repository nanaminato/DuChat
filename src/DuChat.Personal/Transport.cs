using System.Buffers.Binary;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DuChat.Personal;

public static class Identity
{
    public static byte[] Create()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=DuChat Personal", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        var now = DateTimeOffset.UtcNow;
        using var certificate = request.CreateSelfSigned(now.AddDays(-1), now.AddYears(10));
        return certificate.Export(X509ContentType.Pkcs12);
    }

    public static string Fingerprint(X509Certificate certificate) => certificate.GetCertHashString(HashAlgorithmName.SHA256);
    internal static bool Valid(string? id) => id is { Length: 64 } && id.All(Uri.IsHexDigit);
    internal static string Code(string a, string b)
    {
        var ids = string.CompareOrdinal(a, b) < 0 ? a + b : b + a;
        var tag = Convert.ToHexString(SHA256.HashData(Convert.FromHexString(ids)));
        return $"{tag[..4]} {tag[4..8]} {tag[8..12]} {tag[12..16]}";
    }
}

internal sealed record Frame(string Kind, string Id = "", string Text = "", long Size = 0, string Hash = "", int Bytes = 0);

[JsonSerializable(typeof(Frame))]
[JsonSerializable(typeof(Ledger))]
[JsonSerializable(typeof(Announcement))]
internal partial class WireJson : JsonSerializerContext;

internal sealed class LinkLost(Exception cause) : IOException("Disconnected", cause);

internal sealed class Link(TcpClient socket, X509Certificate2 local) : IDisposable
{
    internal const int ChunkSize = 512 * 1024;
    private const int MaxHeader = 32 * 1024;
    private readonly SemaphoreSlim writing = new(1);
    private readonly SslStream tls = new(socket.GetStream(), false);
    private readonly byte[] size = new byte[4];
    private readonly byte[] header = new byte[MaxHeader];
    private byte[]? buffer;
    internal string Peer = "", Name = "", Address = "";
    internal bool LocalApproved, RemoteApproved, Ready;
    internal int ChunksInFlight;
    internal readonly DateTime Created = DateTime.UtcNow;
    internal DateTime LastWrite = DateTime.UtcNow;
    internal string CompareCode => Identity.Code(Identity.Fingerprint(local), Peer);

    internal async Task Authenticate(bool outgoing, Func<string, bool> permitted, CancellationToken token)
    {
        // A provisional connection can only exchange pairing frames until both users
        // have confirmed the same certificate pair. Subsequent connections pin both certificates.
        bool Validate(object _, X509Certificate? cert, X509Chain? chain, SslPolicyErrors errors)
        {
            if (cert is not X509Certificate2 certificate || certificate.NotAfter < DateTime.Now ||
                certificate.NotBefore > DateTime.Now) return false;
            Peer = Identity.Fingerprint(certificate);
            return permitted(Peer);
        }
        socket.NoDelay = true;
        if (outgoing)
        {
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = "duchat.local",
                ClientCertificates = new X509CertificateCollection { local },
                LocalCertificateSelectionCallback = (_, _, _, _, _) => local,
                RemoteCertificateValidationCallback = Validate,
                AllowRenegotiation = false,
                AllowTlsResume = false
            }, token);
        }
        else
        {
            await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = local,
                ClientCertificateRequired = true,
                RemoteCertificateValidationCallback = Validate,
                AllowRenegotiation = false,
                AllowTlsResume = false
            }, token);
        }
        if (!tls.IsMutuallyAuthenticated || !tls.IsEncrypted || !Identity.Valid(Peer) ||
            tls.SslProtocol is not (SslProtocols.Tls12 or SslProtocols.Tls13))
            throw new AuthenticationException("Mutual TLS 1.2+ required.");
    }

    internal async Task Send(Frame frame, CancellationToken token, ReadOnlyMemory<byte> bytes = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        await writing.WaitAsync(timeout.Token);
        try
        {
            byte[] message = JsonSerializer.SerializeToUtf8Bytes(frame with { Bytes = bytes.Length }, WireJson.Default.Frame);
            if (message.Length > MaxHeader || bytes.Length > ChunkSize) throw new InvalidDataException();
            byte[] prefix = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(prefix, message.Length);
            await tls.WriteAsync(prefix, timeout.Token);
            await tls.WriteAsync(message, timeout.Token);
            if (bytes.Length > 0) await tls.WriteAsync(bytes, timeout.Token);
            LastWrite = DateTime.UtcNow;
        }
        catch (Exception ex) { Dispose(); throw new LinkLost(ex); }
        finally { writing.Release(); }
    }

    internal async Task<(Frame Frame, ReadOnlyMemory<byte> Payload)> Read(CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(45));
        await tls.ReadExactlyAsync(size, timeout.Token);
        int length = BinaryPrimitives.ReadInt32BigEndian(size);
        if (length is < 2 or > MaxHeader) throw new InvalidDataException();
        await tls.ReadExactlyAsync(header.AsMemory(0, length), timeout.Token);
        var frame = JsonSerializer.Deserialize(header.AsSpan(0, length), WireJson.Default.Frame);
        if (frame == null || frame.Id == null || frame.Kind == null || frame.Text == null || frame.Hash == null ||
            frame.Bytes is < 0 or > ChunkSize || (frame.Bytes > 0 && frame.Kind != "data")) throw new InvalidDataException();
        if (frame.Bytes == 0) return (frame, default);
        var payload = (buffer ??= new byte[ChunkSize]).AsMemory(0, frame.Bytes);
        await tls.ReadExactlyAsync(payload, timeout.Token);
        return (frame, payload);
    }

    public void Dispose() { socket.Dispose(); tls.Dispose(); }
}
