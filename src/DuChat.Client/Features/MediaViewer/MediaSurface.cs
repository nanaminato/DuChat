using Microsoft.UI.Windowing;
#if __WASM__
using System.Runtime.InteropServices.JavaScript;
#endif

namespace DuChat.Client;

// The same offline document renders the media on all targets. The application owns the gallery,
// authenticated transport and file picker. The document can only request actions on the current item.
internal sealed partial class MediaSurface
{
    private readonly JsonObject preferences;
    private readonly bool crop;
#if !__WASM__
    private readonly Grid host;
#endif
    internal MediaSurface(Grid host, JsonObject preferences, bool crop = false)
    {
        this.preferences = preferences;
        this.crop = crop;
#if !__WASM__
        this.host = host;
#endif
    }

    public Action<string>? Command { get; set; }
    public bool SettingsChanged { get; private set; }
    private bool closed, ready, full = false;
    private readonly TaskCompletionSource initialized = new(TaskCreationOptions.RunContinuationsAsynchronously);
#if !__WASM__
    private Microsoft.UI.Xaml.Controls.WebView2? browser;
#if !__ANDROID__
    private Window? window;
#endif
#endif

    private static string Resource(string name)
    {
        using var stream = typeof(MediaSurface).Assembly.GetManifestResourceStream("DuChat.Viewer." + name)
            ?? throw new InvalidOperationException(name);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private string Document()
    {
        var words = Obj();
        foreach (var key in crop
            ? new[] { "Cancel", "SetAvatar", "MirrorAvatar", "MediaRotate", "ResetZoom", "AvatarZoom", "CropAvatar" }
            : new[] { "Close", "Download", "GoMessage", "Forward", "ZoomIn", "ZoomOut", "ResetZoom",
            "Retry", "MediaPrevious", "MediaNext", "MediaFull", "MediaRestore", "MediaPlay", "MediaPause",
            "MediaMute", "MediaVolume", "MediaSpeed", "MediaPosition", "MediaOpenError", "MediaRotate", "MediaPreparing" })
            words[key] = T(key);
        var config = Obj(("language", Locale), ("words", words), ("fullscreen", full),
            ("reduce", preferences.Flag("reduceMotion") || preferences.Flag("powerSave")),
            ("platform", OperatingSystem.IsBrowser() ? "web" : OperatingSystem.IsAndroid() ? "android" : "desktop"));
        string page = crop ? "crop" : "viewer";
        var mediaOrigin = OperatingSystem.IsBrowser() ? new Uri(Device.Origin).GetLeftPart(UriPartial.Authority) : "http://127.0.0.1:*";
        return Resource(page + ".html").Replace("media-src blob:;", "media-src blob: " + mediaOrigin + ";")
            .Replace("/*STYLE*/", Resource(page + ".css"))
            .Replace("/*SCRIPT*/", Resource(page + ".js")).Replace("/*CONFIG*/", config.ToJsonString());
    }

    public async Task Open()
    {
#if __WASM__
        ShowFrame(Document(), Handle);
        await Task.CompletedTask;
#else
#if __ANDROID__
        if (!crop)
        {
            // Let Uno paint the already decoded image before the first WebView startup.
            if (thumbnail != null) await Task.Delay(32);
            if (closed) return;
            OpenNative();
            await initialized.Task.WaitAsync(TimeSpan.FromSeconds(12));
            return;
        }
#endif
        var view = browser = new Microsoft.UI.Xaml.Controls.WebView2();
        view.WebMessageReceived += (_, args) =>
        {
            if (closed || browser != view) return;
            if (args.WebMessageAsJson is { Length: <= 48 } json && json.StartsWith('"') &&
                JsonNode.Parse(json) is JsonValue value && value.TryGetValue<string>(out var command))
                view.DispatcherQueue.TryEnqueue(() => Handle(command));
        };
#if !__ANDROID__
        if (!crop) OpenWindow(view);
        else
#endif
        {
            host.Visibility = Visibility.Visible;
            host.Children.Add(view);
        }
        await view.EnsureCoreWebView2Async();
        if (closed) return;
        view.NavigateToString(Document());
        view.Focus(FocusState.Programmatic);
#endif
        await initialized.Task.WaitAsync(TimeSpan.FromSeconds(12));
    }

#if !__ANDROID__ && !__WASM__
    private void OpenWindow(Microsoft.UI.Xaml.Controls.WebView2 view)
    {
        window = new Window { Title = "DuChat · " + T("MediaViewer") };
        var root = new Grid { Background = Palette.Paint("000000") };
        root.Children.Add(view);
        window.Content = root;
        window.Closed += (_, _) =>
        {
            if (!closed)
            {
                RememberWindow();
                browser = null; // The OS already destroyed the native host.
            }
            window = null;
            Handle("close");
        };
        PlaceWindow();
        window.Activate();
        if (!preferences.Flag("mediaWindowed")) ToggleFullScreen();
    }
#endif

    private void Handle(string command)
    {
        if (closed) return;
#if __ANDROID__
        if (command == "rendered") { Reveal(); return; }
#endif
        if (command == "ready")
        {
            if (ready) return;
            ready = true;
            initialized.TrySetResult();
        }
        Command?.Invoke(command);
    }

    private VideoStream? playback;
    public void StopVideo()
    {
        playback?.Dispose();
        playback = null;
    }

    public Task StreamVideo(int id, string mime, VideoStream stream)
    {
        StopVideo();
        playback = stream;
        return Send(Obj(("action", "loaded"), ("id", id), ("mime", mime), ("url", stream.Url)));
    }

    public Task Send(JsonObject data)
    {
#if __ANDROID__
        if (data.Str("action") == "show")
        {
            currentPhoto = null;
            if (showingPhoto) Reveal();
            showingPhoto = true;
        }
#endif
        return Deliver(data.ToJsonString());
    }

    public Task Chunk(int id, string base64) =>
        Deliver($"{{\"action\":\"chunk\",\"id\":{id},\"data\":\"{base64}\"}}");

    private async Task Deliver(string json)
    {
        if (!ready || closed) return;
#if __WASM__
        PostFrame(json);
        await Task.CompletedTask;
#else
#if __ANDROID__
        if (native != null)
        {
            native.EvaluateJavascript("window.receiveMedia(" + json + ")", null);
            return;
        }
#endif
        if (browser != null) await browser.ExecuteScriptAsync("window.receiveMedia(" + json + ")");
#endif
    }

    public void ToggleFullScreen()
    {
#if !__ANDROID__ && !__WASM__
        if (window == null || closed) return;
        if (!full) RememberWindow();
        full = !full;
        window.AppWindow.SetPresenter(full ? AppWindowPresenterKind.FullScreen : AppWindowPresenterKind.Default);
        if (!full) PlaceWindow();
        preferences["mediaWindowed"] = !full;
        SettingsChanged = true;
        if (ready) _ = Send(Obj(("action", "fullscreen"), ("full", full)));
#endif
    }

#if !__ANDROID__ && !__WASM__
    private void PlaceWindow()
    {
        var main = App.Host.AppWindow;
        var area = WorkArea(main);
        int width = Math.Min(area.Width, preferences.Num("viewerWidth") is >= 400 and var w ? (int)w : 1000);
        int height = Math.Min(area.Height, preferences.Num("viewerHeight") is >= 280 and var h ? (int)h : 720);
        int x = preferences.ContainsKey("viewerX") ? (int)preferences.Num("viewerX") : (area.Width - width) / 2;
        int y = preferences.ContainsKey("viewerY") ? (int)preferences.Num("viewerY") : (area.Height - height) / 2;
        window!.AppWindow.Resize(new(width, height));
        window.AppWindow.Move(new(area.X + Math.Clamp(x, 0, area.Width - width),
            area.Y + Math.Clamp(y, 0, area.Height - height)));
    }

    private void RememberWindow()
    {
        if (full || window == null || !ready) return;
        var app = window.AppWindow;
        if (app.Presenter is OverlappedPresenter presenter && presenter.State != OverlappedPresenterState.Restored) return;
        if (app.Size.Width < 400 || app.Size.Height < 280) return;
        var area = WorkArea(app);
        preferences["viewerWidth"] = app.Size.Width;
        preferences["viewerHeight"] = app.Size.Height;
        preferences["viewerX"] = app.Position.X - area.X;
        preferences["viewerY"] = app.Position.Y - area.Y;
        SettingsChanged = true;
    }
#endif

    public void Close()
    {
        if (closed) return;
        closed = true;
        StopVideo();
        initialized.TrySetResult();
        Command = null;
#if __WASM__
        HideFrame();
#else
#if __ANDROID__
        if (!crop) { CloseNative(); return; }
#endif
        var view = browser;
        browser = null;
        if (view != null && ready) view.NavigateToString("<body style=\"background:black\"></body>");
        if (view != null && host.Children.Contains(view))
        {
            host.Children.Remove(view);
            host.Visibility = Visibility.Collapsed;
        }
#if !__ANDROID__
        RememberWindow();
        window?.Close();
        window = null;
#endif
#endif
    }

#if __WASM__
    [JSImport("showViewer","duchat")]
    private static partial void ShowFrame(string html, [JSMarshalAs<JSType.Function<JSType.String>>] Action<string> receive);
    [JSImport("postViewer","duchat")]
    private static partial void PostFrame(string json);
    [JSImport("hideViewer","duchat")]
    private static partial void HideFrame();
#endif
}
