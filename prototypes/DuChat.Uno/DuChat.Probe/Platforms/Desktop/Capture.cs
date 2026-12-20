using Microsoft.UI.Xaml.Media.Imaging;
using System.Runtime.InteropServices.WindowsRuntime;
using SkiaSharp;

namespace DuChat.Probe;

public sealed partial class MainPage
{
    // Test-only opt-in. Save the actual rendered client surface without any other desktop windows.
    async partial void SaveFrame()
    {
        var file = Environment.GetEnvironmentVariable("DUCHAT_PROBE_SCREENSHOT");
        if (string.IsNullOrEmpty(file)) return;
        try
        {
            await Task.Delay(900);
            var surface = new RenderTargetBitmap();
            await surface.RenderAsync(Shell);
            var pixels = (await surface.GetPixelsAsync()).ToArray();
            using var bitmap = new SKBitmap(surface.PixelWidth, surface.PixelHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
            System.Runtime.InteropServices.Marshal.Copy(pixels, 0, bitmap.GetPixels(), pixels.Length);
            using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(file, png.ToArray());
        }
        catch (Exception ex) { Console.WriteLine(ex); }
    }
}
