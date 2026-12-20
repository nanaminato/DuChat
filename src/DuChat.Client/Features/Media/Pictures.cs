using Microsoft.UI.Xaml.Media.Imaging;

namespace DuChat.Client;

public sealed partial class MainPage
{
    private readonly Dictionary<string, BitmapImage> pictures = [];
    private int cacheVersion;
    private readonly PreviewCache originals = new();

    private void ClearPictures()
    {
        cacheVersion++;
        originals.Clear();
        pictures.Clear();
    }

    private Task<byte[]> PhotoBytes(string path, CancellationToken token = default)
    {
        var source = api;
        return OperatingSystem.IsAndroid()
            ? originals.Read(path, ct => source.Bytes(path, ct), token)
            : source.Bytes(path, token);
    }

    private async Task Picture(Border host, string path)
    {
        var source = api;
        try
        {
            if (!pictures.TryGetValue(path, out var bitmap))
            {
                var version = cacheVersion;
                byte[] data = await PhotoBytes(path);
                if (source != api || cacheVersion != version) return;
                using var stream = new MemoryStream(data);
                bitmap = new BitmapImage { DecodePixelWidth = path.StartsWith("avatars/") || path.Contains("/avatar?v=") ? 128 : 500 };
                await bitmap.SetSourceAsync(stream.AsRandomAccessStream());
                if (source != api || cacheVersion != version) return;
                if (pictures.Count >= 48) pictures.Remove(pictures.Keys.First());
                pictures[path] = bitmap;
            }
            host.Child = null;
            host.Background = new ImageBrush { ImageSource = bitmap, Stretch = Stretch.UniformToFill };
        }
        catch (Exception) { if (host.Child is ProgressRing) host.Child = Glyph("\uE91B"); }
    }
}
