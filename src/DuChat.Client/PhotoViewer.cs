using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.System;

namespace DuChat.Client;

public sealed partial class MainPage
{
    private List<JsonObject> photos = [];
    private int photoIndex;
    private Image? photo;
    private ScrollViewer? photoScroll;
    private double magnification = 1;

    private static bool IsPhoto(JsonObject msg) =>
        !msg.Flag("deleted") && msg["attachment"].Str("mime").StartsWith("image/", StringComparison.Ordinal);

    private void AddPhotoGrid(StackPanel panel, List<JsonObject> items, bool rail)
    {
        var width = rail ? Sidebar.Width.Value : Inspector.Visibility == Visibility.Visible && Wide ? Inspector.Width : Sheet.Width;
        var edge = Math.Clamp((width - 12) / 3, 58, 146);
        foreach (var chunk in items.Chunk(3))
        {
            var row = new Grid { ColumnSpacing = 3, Margin = new(3, 0, 3, 3) };
            for (int i = 0; i < 3; i++) row.ColumnDefinitions.Add(new ColumnDefinition());
            foreach (var msg in chunk)
            {
                var tile = Box(Glyph("\uE91B"), Field, 2);
                tile.Height = edge;
                tile.Loaded += (_, _) => _ = Picture(tile, MessagePath(msg) + "/attachment");
                var button = Tap(tile, () => ViewPhotos(items, msg), 0, 0, radius: 2);
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, msg["attachment"].Str("name"));
                ToolTipService.SetToolTip(button, msg.Stamp());
                Grid.SetColumn(button, row.Children.Count);
                row.Children.Add(button);
            }
            panel.Children.Add(row);
        }
    }

    private Task ViewPhotos(IEnumerable<JsonObject> source, JsonObject current)
    {
        photos = source.Where(IsPhoto).ToList();
        photoIndex = photos.IndexOf(current);
        if (photoIndex < 0) return Task.CompletedTask;
        StopAudio();
        Shell.IsHitTestVisible = Overlay.IsHitTestVisible = false;
        Viewer.Visibility = Visibility.Visible;
        return LoadPhoto();
    }

    private void HidePhotos()
    {
        if (Viewer.Visibility != Visibility.Visible) return;
        photo = null;
        photoScroll = null;
        Viewer.Visibility = Visibility.Collapsed;
        Viewer.Children.Clear();
        Shell.IsHitTestVisible = Overlay.IsHitTestVisible = true;
        photos.Clear();
    }

    private Task StepPhoto(int delta)
    {
        int next = photoIndex + delta;
        if (next < 0 || next >= photos.Count) return Task.CompletedTask;
        photoIndex = next;
        return LoadPhoto();
    }

    private void FitPhoto()
    {
        if (photo == null || photoScroll == null) return;
        var scroll = photoScroll;
        var width = Math.Max(1, scroll.ActualWidth);
        var height = Math.Max(1, scroll.ActualHeight);
        photo.Width = width * magnification;
        photo.Height = height * magnification;
        scroll.HorizontalScrollMode = scroll.VerticalScrollMode = magnification > 1 ? ScrollMode.Enabled : ScrollMode.Disabled;
        photo.ManipulationMode = magnification > 1 ? ManipulationModes.System : ManipulationModes.TranslateX;
    }

    private Task ZoomPhoto(double scale)
    {
        magnification = Math.Clamp(scale, 1, 4);
        FitPhoto();
        if (photoScroll is { } scroll)
        {
            scroll.UpdateLayout();
            scroll.ChangeView(scroll.ScrollableWidth / 2, scroll.ScrollableHeight / 2, null, true);
        }
        return Task.CompletedTask;
    }

    private void PhotoKey(KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Escape: HidePhotos(); break;
            case VirtualKey.Right: _ = Run(() => StepPhoto(1)); break;
            case VirtualKey.Left: _ = Run(() => StepPhoto(-1)); break;
            case VirtualKey.Up: _ = ZoomPhoto(magnification + 1); break;
            case VirtualKey.Down: _ = ZoomPhoto(magnification - 1); break;
            default: return;
        }
        e.Handled = true;
    }

    private Task PreviewAvatar(string username, string? roomId = null)
    {
        StopAudio();
        photos.Clear();
        photoIndex = 0;
        Shell.IsHitTestVisible = Overlay.IsHitTestVisible = false;
        Viewer.Visibility = Visibility.Visible;
        return LoadPhoto(username, roomId);
    }

    private async Task LoadPhoto(string? avatar = null, string? roomId = null)
    {
        var msg = avatar == null ? photos[photoIndex] : null;
        var source = api;
        Viewer.Children.Clear();
        magnification = 1;
        var image = photo = new Image { Stretch = Stretch.Uniform };
        image.DoubleTapped += (_, e) => { e.Handled = true; _ = ZoomPhoto(magnification > 1 ? 1 : 2); };
        image.ManipulationCompleted += (_, e) =>
        {
            if (photo != image || magnification != 1 || Math.Abs(e.Cumulative.Translation.X) < 64) return;
            _ = Run(() => StepPhoto(e.Cumulative.Translation.X > 0 ? -1 : 1));
        };
        var viewport = photoScroll = new ScrollViewer
        {
            Content = image, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden
        };
        viewport.SizeChanged += (_, _) => { if (photo == image) FitPhoto(); };
        var spinner = new ProgressRing { Width = 36, Height = 36, IsActive = true, IsHitTestVisible = false };
        var body = new Grid();
        body.Children.Add(viewport);
        body.Children.Add(spinner);
        var close = Icon("\uE711", T("Close"), () => { HidePhotos(); return Task.CompletedTask; }, "FFFFFF");
        Grid top;
        if (msg != null)
        {
            var name = Label(msg["attachment"].Str("name"), 14, "FFFFFF", true);
            var title = Stack(1, name, Label($"{photoIndex + 1} / {photos.Count}    {msg.Stamp()}", 12, "BBC5D0"));
            top = Row(1, close, title,
                Icon("\uE8BD", T("GoMessage"), () => { HidePhotos(); return OpenResult(msg.Str("roomId"), msg.Seq()); }, "FFFFFF"),
                Icon("\uE896", T("Download"), () => Download(msg), "FFFFFF"));
        }
        else top = Row(1, close, Label(roomId == null ? "@" + avatar : avatar!, 15, "FFFFFF", true));
        top.Margin = new(5, 6, 8, 6);
        top.ColumnSpacing = 6;
        var controls = Across(10);
        controls.HorizontalAlignment = HorizontalAlignment.Center;
        controls.Margin = new(6, 5, 6, 12);
        var previousPhoto = Icon("\uE76B", T("PhotoPrevious"), () => StepPhoto(-1), "FFFFFF");
        var nextPhoto = Icon("\uE76C", T("PhotoNext"), () => StepPhoto(1), "FFFFFF");
        previousPhoto.IsEnabled = photoIndex > 0;
        nextPhoto.IsEnabled = photoIndex < photos.Count - 1;
        if (msg != null) controls.Children.Add(previousPhoto);
        controls.Children.Add(Icon("\uE71F", T("ZoomOut"), () => ZoomPhoto(magnification - 1), "FFFFFF"));
        controls.Children.Add(Icon("\uE72C", T("ResetZoom"), () => ZoomPhoto(1), "FFFFFF"));
        controls.Children.Add(Icon("\uE8A3", T("ZoomIn"), () => ZoomPhoto(magnification + 1), "FFFFFF"));
        if (msg != null) controls.Children.Add(nextPhoto);
        var footer = Stack(2);
        var caption = Label(msg.Str("text"), 14, "FFFFFF", wrap: true);
        caption.MaxLines = 3;
        caption.HorizontalAlignment = HorizontalAlignment.Center;
        caption.Margin = new(18, 0, 18, 0);
        if (caption.Text != "") footer.Children.Add(caption);
        footer.Children.Add(controls);
        Viewer.Children.Add(Column(1, top, body, footer));
        close.Focus(FocusState.Programmatic);
        try
        {
            var path = msg != null ? MessagePath(msg) + "/attachment" :
                roomId == null ? "avatars/" + Escape(avatar!) : $"rooms/{roomId}/avatar";
            var bytes = await source.Bytes(path);
            if (source != api || photo != image) return;
            using var data = SkiaSharp.SKData.CreateCopy(bytes);
            using var decoder = SkiaSharp.SKCodec.Create(data);
            if (decoder == null || (long)decoder.Info.Width * decoder.Info.Height > 32000000)
                throw new InvalidDataException();
            using var stream = new MemoryStream(bytes);
            var bitmap = new BitmapImage { DecodePixelWidth = Math.Min(3200, decoder.Info.Width) };
            await bitmap.SetSourceAsync(stream.AsRandomAccessStream());
            if (photo == image && api == source) image.Source = bitmap;
        }
        catch (Exception) { if (photo == image) Toast(T("PhotoError")); }
        finally { spinner.IsActive = false; }
    }
}
