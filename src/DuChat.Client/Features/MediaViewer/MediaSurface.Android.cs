#if __ANDROID__
using Android.Webkit;
using NativeView = Android.Webkit.WebView;

namespace DuChat.Client;

internal sealed partial class MediaSurface
{
    private const string PageOrigin = "https://duchat.invalid/";
    private NativeView? native;
    private ContentPresenter? presenter;
    private sealed record Photo(string Url, byte[] Bytes, string Mime);
    private volatile Photo? currentPhoto;

    // Only the current image or the app-owned single-video relay is accessible.
    private sealed class OfflineClient(MediaSurface owner) : WebViewClient
    {
        public override WebResourceResponse? ShouldInterceptRequest(NativeView? view, IWebResourceRequest? request)
        {
            if (request?.IsForMainFrame == true && request.Url?.Scheme == "data") return null;
            if (owner.playback is { } video && request?.Url?.ToString() == video.Url) return null;
            var photo = owner.currentPhoto;
            if (photo == null || request?.Url?.ToString() != photo.Url)
                return new WebResourceResponse("text/plain", "utf-8", 404, "Not Found", null, Stream.Null);
            return new WebResourceResponse(photo.Mime, null, 200, "OK",
                new Dictionary<string, string> { ["Cache-Control"] = "no-store" },
                new Android.Runtime.InputStreamInvoker(new Java.IO.ByteArrayInputStream(photo.Bytes)));
        }

        public override bool ShouldOverrideUrlLoading(NativeView? view, IWebResourceRequest? request) => true;
    }

    private sealed class Commands(MediaSurface owner) : Java.Lang.Object
    {
        private readonly Microsoft.UI.Dispatching.DispatcherQueue queue = owner.host.DispatcherQueue;
        [JavascriptInterface, Java.Interop.Export("send")]
        public void Send(string command)
        {
            if (command is { Length: <= 24 })
                queue.TryEnqueue(() => owner.Handle(command));
        }
    }

    private Image? thumbnail;
    private bool showingPhoto;

    public void Preview(Microsoft.UI.Xaml.Media.Imaging.BitmapImage? bitmap)
    {
        if (bitmap == null) return;
        thumbnail = new Image { Source = bitmap, Stretch = Microsoft.UI.Xaml.Media.Stretch.Uniform };
        host.Children.Add(thumbnail);
        host.Visibility = Visibility.Visible;
    }

    private void Reveal()
    {
        if (native != null) native.Alpha = 1;
        if (thumbnail == null) return;
        host.Children.Remove(thumbnail);
        thumbnail = null;
    }

    private void OpenNative()
    {
        var view = native = new NativeView(Droid.MainActivity.Foreground!);
        if (thumbnail != null) view.Alpha = 0;
        var settings = view.Settings;
        settings.JavaScriptEnabled = true;
        settings.AllowFileAccess = false;
        settings.AllowContentAccess = false;
        settings.BlockNetworkLoads = false;
        settings.CacheMode = CacheModes.NoCache;
        view.SetBackgroundColor(Android.Graphics.Color.Black);
        view.SetWebViewClient(new OfflineClient(this));
        view.AddJavascriptInterface(new Commands(this), "duchatViewer");
        presenter = new ContentPresenter { Content = view, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch };
        host.Visibility = Visibility.Visible;
        host.Children.Add(presenter);
        var html = Document().Replace("img-src blob:;", "img-src blob: https://duchat.invalid;");
        view.LoadData(Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(html)), "text/html", "base64");
    }

    public Task ShowPhoto(int id, byte[] bytes, string mime)
    {
        var url = PageOrigin + "image/" + id;
        currentPhoto = new Photo(url, bytes, mime);
        return Send(Obj(("action", "loaded"), ("id", id), ("mime", mime), ("url", url)));
    }

    private void CloseNative()
    {
        currentPhoto = null;
        Reveal();
        host.Visibility = Visibility.Collapsed;
        if (native is not { } view) return;
        native = null;
        if (presenter != null)
        {
            host.Children.Remove(presenter);
            presenter.Content = null;
            presenter = null;
        }
        view.RemoveJavascriptInterface("duchatViewer");
        view.StopLoading();
        view.Destroy();
    }
}
#endif
