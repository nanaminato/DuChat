#if !__WASM__ && !__ANDROID__
using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Windows.Graphics;

namespace DuChat.Client;

internal sealed partial class MediaSurface
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public Rect Screen, Work; public int Flags; }

    [DllImport("user32.dll")]
    private static extern nint MonitorFromRect(ref Rect rect, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);

    private static RectInt32 WorkArea(AppWindow app)
    {
        var origin = app.Position;
        var size = app.Size;
        if (OperatingSystem.IsWindows())
        {
            var bounds = new Rect { Left = origin.X, Top = origin.Y, Right = origin.X + size.Width, Bottom = origin.Y + size.Height };
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfo(MonitorFromRect(ref bounds, 2), ref info))
                return new(info.Work.Left, info.Work.Top, info.Work.Right - info.Work.Left, info.Work.Bottom - info.Work.Top);
        }
        return new(origin.X, origin.Y, Math.Max(500, size.Width), Math.Max(360, size.Height));
    }
}
#endif
