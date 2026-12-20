using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;

namespace DuChat.Client;

public sealed partial class MainPage
{
    private Task WallpaperGallery()
    {
        var box = Show(T("ChatBackground"), back: Appearance, settingsLayout: true);
        foreach (var theme in ChatTheme.All)
        {
            string color = theme.Colors(Dark).Wall;
            var panel = Box(Stack(5, PreviewLine(T("PreviewIn"), Paper, false),
                PreviewLine(T("PreviewOut"), Palette.Colors.Outgoing, true)), color, 9, 12, 10);
            box.Children.Add(Tap(Stack(3, panel, Label(T(theme.LabelKey), 13, Link)), async () =>
            {
                await SetPhoto(null);
                await SaveAppearance(() =>
                {
                    prefs[Dark ? "nightWall" : "wall"] = color;
                    prefs.Remove("plain");
                });
            }, 0, 3));
        }
        box.Children.Insert(0, Option("\uE91B", T(prefs.Flag("plain") ? "ShowPattern" : "PlainBackground"), async () =>
        {
            await SetPhoto(null);
            await SaveAppearance(() => prefs["plain"] = !prefs.Flag("plain"));
        }));
        return Task.CompletedTask;
    }

    private async Task PickWallpaper()
    {
        if (await Pick() is not { } file) return;
        await SetPhoto(PrepareWall(file.Data));
        await SaveAppearance(() => prefs.Remove("plain"));
    }

    private static byte[] PrepareWall(byte[] bytes)
    {
        using var encoded = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(encoded);
        if (codec == null || (long)codec.Info.Width * codec.Info.Height > 32000000)
            throw new InvalidDataException(T("InvalidWallpaper"));
        float scale = Math.Min(1, 1920f / Math.Max(codec.Info.Width, codec.Info.Height));
        var dimensions = codec.GetScaledDimensions(scale);
        using var photo = SKBitmap.Decode(codec, new SKImageInfo(dimensions.Width, dimensions.Height));
        if (photo == null) throw new InvalidDataException(T("InvalidWallpaper"));
        using var jpeg = photo.Encode(SKEncodedImageFormat.Jpeg, 85);
        if (jpeg == null) throw new InvalidDataException(T("InvalidWallpaper"));
        return jpeg.ToArray();
    }

    private async Task SetPhoto(byte[]? bytes)
    {
        var photo = bytes == null ? null : await DecodeWallpaper(bytes);
        await Device.Save("wallpaper", bytes == null ? "" : Convert.ToBase64String(bytes));
        wallpaperPhoto = photo;
    }

    private async Task LoadWallpaper()
    {
        var data = await Device.Read("wallpaper");
        try { wallpaperPhoto = data.Length == 0 ? null : await DecodeWallpaper(Convert.FromBase64String(data)); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { wallpaperPhoto = null; }
    }

    private static async Task<BitmapImage> DecodeWallpaper(byte[] data)
    {
        using var stream = new MemoryStream(data);
        var photo = new BitmapImage();
        await photo.SetSourceAsync(stream.AsRandomAccessStream());
        return photo;
    }
}
