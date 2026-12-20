using System.IO.Compression;
using System.Text;

namespace DuChat.Personal;

internal static class LocalHistory
{
    // Compress only local metadata, before platform protection. Never archive transfer bytes.
    internal static string Pack(string value)
    {
        using var output = new MemoryStream();
        using (var encoder = new BrotliStream(output, CompressionLevel.Fastest, leaveOpen: true))
        using (var writer = new StreamWriter(encoder, new UTF8Encoding(false)))
            writer.Write(value);
        return "br1:" + Convert.ToBase64String(output.GetBuffer(), 0, (int)output.Length);
    }

    internal static string Unpack(string value)
    {
        if (!value.StartsWith("br1:", StringComparison.Ordinal)) return value;
        using var source = new MemoryStream(Convert.FromBase64String(value[4..]));
        using var decoder = new BrotliStream(source, CompressionMode.Decompress);
        using var reader = new StreamReader(decoder, Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
