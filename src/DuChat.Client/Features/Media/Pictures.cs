using Microsoft.UI.Xaml.Media.Imaging;

namespace DuChat.Client;

public sealed partial class MainPage
{
    private readonly Dictionary<string, BitmapImage> pictures = [];
    private int cacheVersion;

    private async Task Picture(Border host, string path)
    {
        var source = api;
        try
        {
            if (!pictures.TryGetValue(path, out var bitmap))
            {
                var version = cacheVersion;
                byte[] data = await source.Bytes(path);
                using var stream = new MemoryStream(data);
                bitmap = new BitmapImage { DecodePixelWidth = path.StartsWith("avatars/") || path.Contains("/avatar?v=") ? 128 : 500 };
                await bitmap.SetSourceAsync(stream.AsRandomAccessStream());
                if (source != api || cacheVersion != version) return;
                if (pictures.Count > 48) pictures.Clear();
                pictures[path] = bitmap;
            }
            host.Child = null;
            host.Background = new ImageBrush { ImageSource = bitmap, Stretch = Stretch.UniformToFill };
        }
        catch (Exception) { if (host.Child is ProgressRing) host.Child = Glyph("\uE91B"); }
    }
}
