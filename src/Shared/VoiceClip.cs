using System.Buffers.Binary;

namespace DuChat;

// Only the canonical mono PCM format emitted by the clients is playable inline.
// Everything else is handled as a regular file attachment.
internal static class VoiceClip
{
    internal const int Rate = 16000;
    internal const int MaxBytes = 60 * Rate * 2;
    internal const int Header = 44;

    private static void WriteHeader(Span<byte> bytes, int length)
    {
        "RIFF"u8.CopyTo(bytes);
        BinaryPrimitives.WriteInt32LittleEndian(bytes[4..], length + 36);
        "WAVEfmt "u8.CopyTo(bytes[8..]);
        BinaryPrimitives.WriteInt32LittleEndian(bytes[16..], 16);
        BinaryPrimitives.WriteInt16LittleEndian(bytes[20..], 1);
        BinaryPrimitives.WriteInt16LittleEndian(bytes[22..], 1);
        BinaryPrimitives.WriteInt32LittleEndian(bytes[24..], Rate);
        BinaryPrimitives.WriteInt32LittleEndian(bytes[28..], Rate * 2);
        BinaryPrimitives.WriteInt16LittleEndian(bytes[32..], 2);
        BinaryPrimitives.WriteInt16LittleEndian(bytes[34..], 16);
        "data"u8.CopyTo(bytes[36..]);
        BinaryPrimitives.WriteInt32LittleEndian(bytes[40..], length);
    }

    internal static bool Valid(ReadOnlySpan<byte> bytes)
    {
        int length = bytes.Length - Header;
        if (length is < 2 or > MaxBytes || length % 2 != 0) return false;
        Span<byte> expected = stackalloc byte[Header];
        WriteHeader(expected, length);
        return bytes[..Header].SequenceEqual(expected);
    }

    internal static byte[] Pack(byte[] pcm)
    {
        int size = Math.Min(pcm.Length & ~1, MaxBytes);
        if (size < 2) throw new InvalidDataException();
        var data = new byte[size + Header];
        WriteHeader(data, size);
        Buffer.BlockCopy(pcm, 0, data, Header, size);
        return data;
    }
}
