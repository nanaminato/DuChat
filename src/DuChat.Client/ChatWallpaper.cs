using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Foundation;

namespace DuChat.Client;

public sealed partial class MainPage
{
    private BitmapImage? wallpaperPhoto;
    private WriteableBitmap? pattern;
    private string patternColor = "";
    private const int TileSize = 672;

    private static LinearGradientBrush Fade(string start, string end, double x, double y) => new()
    {
        StartPoint = new Point(0, 0), EndPoint = new Point(x, y),
        GradientStops =
        {
            new GradientStop { Offset = 0, Color = Paint(start).Color },
            new GradientStop { Offset = 1, Color = Paint(end).Color }
        }
    };

    private void DrawWallpaper()
    {
        var width = Wallpaper.ActualWidth;
        var height = Wallpaper.ActualHeight;
        Wallpaper.Children.Clear();
        Wallpaper.Background = null;
        if (height <= 0 || width <= 0) return;
        Wallpaper.Clip = new RectangleGeometry { Rect = new Rect(0, 0, width, height) };
        var custom = signedIn ? roomWalls[selected] : null;
        var key = custom.Str("photo");
        if (key != photoKey)
        {
            photoKey = key;
            roomPhoto = null;
            if (key != "") _ = Run(() => ReadRoomPhoto(key, scope));
        }
        var color = custom.Str(Dark ? "dark" : "light");
        Conversation.Background = Paint(color != "" ? color : Wall);
        var background = custom == null ? wallpaperPhoto : roomPhoto;
        if (background != null && signedIn)
        {
            Wallpaper.Background = new ImageBrush { ImageSource = background, Stretch = Stretch.UniformToFill };
            return;
        }
        if (custom == null ? prefs.Flag("plain") : custom.Flag("plain")) return;
        var classic = custom == null && !Dark && Palette.Theme.Id == "classic" && Wall == Palette.Colors.Wall;
        if (classic)
        {
            Wallpaper.Background = Fade("8EC186", "65A78D", -.16, .95);
            var light = Fade("E3DE89", "00E3DE89", .45, .35);
            light.GradientStops.Insert(1, new GradientStop { Offset = .44, Color = Paint("A4E3DE89").Color });
            var glow = Fade("00EFE5BF", "E9E3BF", .96, .97);
            glow.GradientStops.Insert(1, new GradientStop { Offset = .52, Color = Paint("00EFE5BF").Color });
            Wallpaper.Children.Add(new Grid { Width = width, Height = height, Background = light });
            Wallpaper.Children.Add(new Grid { Width = width, Height = height, Background = glow });
        }
        if (pattern == null || patternColor != Palette.Colors.Pattern)
        {
            patternColor = Palette.Colors.Pattern;
            pattern = DrawTile(patternColor);
        }
        for (int y = 0; y < height; y += TileSize)
            for (int x = 0; x < width; x += TileSize)
            {
                var tile = new Image { Source = pattern, Width = TileSize, Height = TileSize, Opacity = classic ? .21 : .14 };
                Canvas.SetLeft(tile, x);
                Canvas.SetTop(tile, y);
                Wallpaper.Children.Add(tile);
            }
    }

    // Original line drawings, rasterized once per palette. Every tile shares the same pixels.
    private static WriteableBitmap DrawTile(string color)
    {
        string[] sketches =
        [
            "M2 13L30 3 23 29 15 22 10 27 9 17Z M9 17L26 6 13 20 10 27 M13 20L15 22",
            "M6 17Q6 9 10 4L15 9Q18 8 21 9L26 4Q29 13 28 19C28 30 5 31 6 17Z M11 17v1 M22 17v1 M14 20q2 3 4 0 M1 19l8 1 M2 24l7 -2 M25 20l6 -1 M25 22l5 2",
            "M4 19C1 12 5 4 15 4C29 3 34 19 23 24Q16 28 11 24L4 28 6 22Z M10 13v2 M21 13v2 M12 18q4 4 8 0",
            "M5 26Q10 19 10 13Q17 2 30 2Q29 15 19 22L13 22Z M10 13L4 14 1 20 10 18 M19 22L18 28 12 30 13 22 M20 8a3 3 0 1 0 .1 0 M4 24L1 27 M8 27L5 30",
            "M5 17C4 7 12 2 21 6S30 24 20 27 6 24 5 17Z M6 14C-6 19 2 25 17 19S36 7 25 10 M10 22Q22 20 27 14 M12 10l4 -2",
            "M2 19Q4 7 18 7T30 19Z M5 19Q5 25 16 25T27 19 M9 7Q10 1 15 3L16 7 M20 7L24 3 M8 15h1 M14 14h1 M21 15h1 M11 26l-2 4 M22 26l2 4",
            "M3 8Q18 0 29 9L16 30Z M6 12Q16 6 26 12 M10 14l3 2 M18 13a2 2 0 1 0 .1 0 M15 20l1 2",
            "M4 20Q3 15 9 13C6 2 23 0 22 12C32 8 35 25 23 24L9 24Q4 24 4 20Z M10 27l-2 3 M17 27l-2 3 M24 27l-2 3",
            "M12 30C3 20 7 6 27 3C30 20 22 26 12 25 M5 30L24 7 M15 19L15 12 M18 15l7 -2 M10 23l-1 -6",
            "M2 14Q16 3 30 14Q30 26 16 26T2 14Z M9 11C8 1 25 1 24 11 M7 16h2 M14 17h2 M21 16h2 M8 26l-2 4 M24 26l2 4",
            "M5 10L26 10 25 25Q16 30 6 25Z M25 13Q36 13 25 21 M9 7Q12 6 9 3 M16 7Q19 6 16 1 M4 29H28 M12 17C12 12 16 15 16 16C19 11 24 16 16 21Z",
            "M5 28V10H27V28Z M3 10V6H29V10Z M14 6C-2 -3 13 0 16 6C21 -3 33 0 18 6 M14 7V28 M18 7V28",
            "M2 15C1 9 10 7 13 12C14 3 26 2 28 9C33 20 16 27 14 30C13 24 3 23 2 15Z M19 10Q21 7 24 9",
            "M4 10H28Q31 10 31 14V25H2V10Z M8 10L11 6H19L22 10 M16 13a5 5 0 1 0 .1 0 M24 14h2",
            "M5 9Q4 3 10 5L13 8H19Q26 1 27 8L26 12Q31 27 16 27T6 12Z M12 15h.5 M20 15h.5 M11 20Q16 15 21 20Q17 27 11 20Z M15 20h2",
            "M5 14Q5 4 15 4Q26 4 26 14V24Q26 28 22 28H10Q5 28 5 24Z M14 28V32H17V28 M11 11v8 M16 9v12 M21 11v8",
            "M3 19Q5 6 16 8Q21 6 23 10L28 9 27 15Q33 22 24 25H9Q4 25 3 19Z M4 16Q0 10 3 8 M10 25V29 M21 25V29 M21 16h1 M24 20h3 M13 8V4L16 3 18 6",
            "M4 15C8 5 21 5 25 13L31 8 30 23 25 18C18 27 9 25 4 15Z M11 10Q15 16 11 21 M8 14h1 M15 12l3 3 -3 3 M3 10a2 2 0 1 1 .1 0",
            "M7 19C-2 10 10 1 17 10Q20 3 27 6Q33 11 25 19L17 26 9 19Z M3 28Q10 20 18 28T31 26",
            "M6 12Q16 3 26 12L30 28H2Z M16 9V3L23 5 16 6 M10 28V20Q16 12 22 20V28 M4 19H9 M23 19H28",
            "M5 9Q5 4 10 5L25 6Q29 6 28 10L26 25L4 24Z M4 20L12 13 17 18 21 15 27 21 M21 10a2 2 0 1 0 .1 0 M7 25V28H24V25"
        ];
        string[] dots = ["M16 2L20 12 30 16 20 19 16 30 12 19 2 16 12 12Z",
            "M16 7a9 9 0 1 1 -.1 0", "M2 17Q4 3 17 6T25 24Q14 31 10 20T21 17Q18 22 16 17",
            "M7 15L12 11 16 3 20 11 29 14 22 20 24 29 16 24 8 29 10 19 3 14Z"];
        using var raster = new SKBitmap(TileSize * 2, TileSize * 2, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(raster);
        canvas.Clear(SKColors.Transparent);
        canvas.Scale(2);
        using var pen = new SKPaint { Color = SKColor.Parse("#" + color), IsAntialias = true, Style = SKPaintStyle.Stroke,
            StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
        var random = new Random(651);
        void Sketch(string path, int x, int y, int size, int angle)
        {
            using var shape = SKPath.ParseSvgPathData(path);
            canvas.Save();
            canvas.Translate(x, y);
            canvas.RotateDegrees(angle);
            canvas.Scale(size / 32f);
            canvas.Translate(-16, -16);
            pen.StrokeWidth = .94f * 32 / size;
            canvas.DrawPath(shape, pen);
            canvas.Restore();
        }
        for (int y = 0; y < TileSize; y += 48)
            for (int x = 0; x < TileSize; x += 48)
            {
                int shift = y % 96 == 0 ? 0 : 24;
                int cx = x + shift + 24 + random.Next(-6, 7);
                int cy = y + 24 + random.Next(-6, 7);
                int size = random.Next(23, 49);
                string path = sketches[random.Next(sketches.Length)];
                int angle = random.Next(-49, 50);
                // Wrap strokes at the edges so adjoining tiles are seamless.
                foreach (int dx in new[] { -TileSize, 0, TileSize })
                    foreach (int dy in new[] { -TileSize, 0, TileSize })
                    {
                        if (cx + dx < -32 || cx + dx > TileSize + 32 || cy + dy < -32 || cy + dy > TileSize + 32) continue;
                        Sketch(path, cx + dx, cy + dy, size, angle);
                    }
                Sketch(dots[random.Next(dots.Length)], x + shift + 9, y + 9, random.Next(7, 15), angle);
            }
        canvas.Flush();
        var source = new WriteableBitmap(raster.Width, raster.Height);
        using var pixels = source.PixelBuffer.AsStream();
        pixels.Write(raster.GetPixelSpan());
        source.Invalidate();
        return source;
    }
}
