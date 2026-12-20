using SkiaSharp;

namespace DuChat.Client;

// Only an oriented, scaled preview crosses the WebView bridge. Render the final
// selection directly from the decoded pixels, never from the lossy preview.
internal sealed class AvatarImage : IDisposable
{
    private readonly SKBitmap pixels;
    private readonly int turns;
    private readonly bool flip, alpha;
    public int Width => turns % 2 == 0 ? pixels.Width : pixels.Height;
    public int Height => turns % 2 == 0 ? pixels.Height : pixels.Width;

    public AvatarImage(byte[] data)
    {
        using var bytes = SKData.CreateCopy(data);
        using var codec = SKCodec.Create(bytes);
        if (codec == null || codec.EncodedFormat is not (SKEncodedImageFormat.Png or SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Webp))
            throw new InvalidDataException(T("InvalidAvatar"));
        var info = codec.Info;
        if ((long)info.Width * info.Height > 64_000_000 || Math.Max(info.Width, info.Height) > 16384)
            throw new InvalidDataException(T("AvatarDimensions"));
        var size = codec.GetScaledDimensions(Math.Min(1, 3072f / Math.Max(info.Width, info.Height)));
        // Some formats (notably PNG) cannot be subsampled during decode.
        if (size.Width < 1 || size.Height < 1 || (long)size.Width * size.Height > 32_000_000)
            throw new InvalidDataException(T("AvatarDimensions"));
        alpha = info.AlphaType != SKAlphaType.Opaque;
        (turns, flip) = codec.EncodedOrigin switch
        {
            SKEncodedOrigin.TopRight => (0, true),
            SKEncodedOrigin.BottomRight => (2, false),
            SKEncodedOrigin.BottomLeft => (2, true),
            SKEncodedOrigin.LeftTop => (1, true),
            SKEncodedOrigin.RightTop => (1, false),
            SKEncodedOrigin.RightBottom => (3, true),
            SKEncodedOrigin.LeftBottom => (3, false),
            _ => (0, false)
        };
        pixels = SKBitmap.Decode(codec, new SKImageInfo(size.Width, size.Height))
            ?? throw new InvalidDataException(T("InvalidAvatar"));
    }

    private static void Orient(SKCanvas canvas, int width, int height, int rotation, bool mirror)
    {
        // Rotate first, then mirror horizontally in the rotated coordinate space.
        canvas.Translate((rotation % 2 == 0 ? width : height) * .5f, (rotation % 2 == 0 ? height : width) * .5f);
        if (mirror) canvas.Scale(-1, 1);
        canvas.RotateDegrees(rotation * 90);
        canvas.Translate(-width * .5f, -height * .5f);
    }

    private void Draw(SKCanvas canvas)
    {
        Orient(canvas, pixels.Width, pixels.Height, turns, flip);
        using var image = SKImage.FromBitmap(pixels);
        canvas.DrawImage(image, 0, 0, new SKSamplingOptions(SKFilterMode.Linear));
    }

    public byte[] Preview()
    {
        float scale = Math.Min(1, 1440f / Math.Max(Width, Height));
        using var preview = new SKBitmap(Math.Max(1, (int)Math.Round(Width * scale)), Math.Max(1, (int)Math.Round(Height * scale)));
        using var canvas = new SKCanvas(preview);
        canvas.Clear(SKColors.Transparent);
        canvas.Scale((float)preview.Width / Width, (float)preview.Height / Height);
        Draw(canvas);
        using var data = preview.Encode(alpha ? SKEncodedImageFormat.Png : SKEncodedImageFormat.Jpeg, 93);
        return data?.ToArray() ?? throw new InvalidDataException(T("InvalidAvatar"));
    }

    public (string Name, byte[] Data) Crop(string command)
    {
        var values = command.Split(',');
        if (values.Length != 5 || !int.TryParse(values[0], out int rotation) || rotation is < 0 or > 3 ||
            values[1] is not ("0" or "1") || !int.TryParse(values[2], out int x) || !int.TryParse(values[3], out int y) ||
            !int.TryParse(values[4], out int side) || side < 1 || x < 0 || y < 0 ||
            x > (rotation % 2 == 0 ? Width : Height) - side || y > (rotation % 2 == 0 ? Height : Width) - side)
            throw new InvalidDataException(T("InvalidAvatar"));

        for (int edge = Math.Min(side, 800); edge > 0; edge /= 2)
        {
            using var square = new SKBitmap(edge, edge);
            using var canvas = new SKCanvas(square);
            canvas.Clear(SKColors.Transparent);
            canvas.Scale((float)edge / side);
            canvas.Translate(-x, -y);
            Orient(canvas, Width, Height, rotation, values[1] == "1");
            Draw(canvas);
            using var data = square.Encode(alpha ? SKEncodedImageFormat.Png : SKEncodedImageFormat.Jpeg, 92);
            if (data != null && data.Size is > 0 and <= 1_048_576)
                return (alpha ? "avatar.png" : "avatar.jpg", data.ToArray());
        }
        throw new InvalidDataException(T("InvalidAvatar"));
    }

    public void Dispose() => pixels.Dispose();
}
