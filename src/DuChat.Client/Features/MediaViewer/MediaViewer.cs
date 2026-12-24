using SkiaSharp;
using Windows.System;
using Microsoft.UI.Xaml.Input;

namespace DuChat.Client;

public sealed partial class MainPage
{
    private sealed record MediaItem(JsonObject? Message, string Path, string Name, string Mime);
    private MediaSurface? media;
    private List<MediaItem> gallery = [];
    private int mediaIndex, mediaVersion;
    private CancellationTokenSource? mediaLoad;
    private bool ViewingMedia => media != null;

    private static bool IsPhoto(JsonObject msg) => !msg.Flag("deleted") &&
        msg["attachment"].Str("mime") is "image/jpeg" or "image/png" or "image/webp" or "image/gif";

    private static bool Previewable(JsonObject msg) => msg["attachment"].Num("size") <= 5 * 1024 * 1024;

    private static bool IsVisual(JsonObject msg) => IsPhoto(msg) || !msg.Flag("deleted") &&
        msg["attachment"].Str("mime").StartsWith("video/", StringComparison.Ordinal);

    private Task ViewMedia(IEnumerable<JsonObject> source, JsonObject current)
    {
        var items = source.Where(IsVisual).Select(m => new MediaItem(m, MessagePath(m) + "/attachment",
            m["attachment"].Str("name"), m["attachment"].Str("mime"))).ToList();
        // Refresh may replace the JSON nodes without redrawing identical bubbles.
        var index = items.FindIndex(item => item.Message!.Seq() == current.Seq() &&
            item.Message.Str("roomId") == current.Str("roomId"));
        return index < 0 ? Task.CompletedTask : OpenViewer(items, index);
    }

    private Task PreviewAvatar(string username, string version, string? roomId = null)
    {
        var path = roomId == null ? "avatars/" + Escape(username) : $"rooms/{roomId}/avatar";
        if (OperatingSystem.IsAndroid()) path += "?v=" + Escape(version);
        return OpenViewer([new(null, path, roomId == null ? "@" + username : username, "")], 0);
    }

    private async Task OpenViewer(List<MediaItem> items, int index)
    {
        CloseViewer();
        StopAudio();
        gallery = items;
        mediaIndex = index;
        var surface = media = new MediaSurface(Viewer, prefs);
        surface.Command = command =>
        {
            if (media == surface) _ = Run(() => ViewerCommand(surface, command));
        };
        try
        {
#if __ANDROID__
            pictures.TryGetValue(items[index].Message is { } m ? MessagePath(m) + "/thumbnail" : items[index].Path, out var thumbnail);
            surface.Preview(thumbnail);
#endif
            await LoadMedia(surface, surface.Open());
        }
        catch (Exception)
        {
            if (media == surface) { CloseViewer(); Toast(T("MediaOpenError")); }
        }
    }

    internal void CloseMediaOnExit() => CloseViewer();
    internal void PauseMedia() { if (media is { } activeViewer) _ = Run(() => activeViewer.Send(Obj(("action", "pause")))); }

    private void CloseViewer()
    {
        if (media is not { } old) return;
        media = null;
        cropChoice?.TrySetResult(null);
        cropChoice = null;
        ++mediaVersion;
        mediaLoad?.Cancel();
        mediaLoad = null;
        gallery.Clear();
        old.Close();
        if (old.SettingsChanged) _ = Run(StorePrefs);
    }

    private void ViewerKey(KeyRoutedEventArgs e)
    {
        if (media is not { } surface) return;
        if (cropChoice != null)
        {
            if (e.Key == VirtualKey.Escape) { e.Handled = true; CloseViewer(); }
            return;
        }
        string command = e.Key switch
        {
            VirtualKey.Escape => "close", VirtualKey.Left => "prev", VirtualKey.Right => "next",
            VirtualKey.F11 => "fullscreen", VirtualKey.Space => "play",
            VirtualKey.Up => "in", VirtualKey.Down => "out", _ => ""
        };
        if (command.Length == 0) return;
        e.Handled = true;
        _ = Run(() => ViewerCommand(surface, command));
    }

    private async Task ViewerCommand(MediaSurface surface, string command)
    {
        if (surface != media) return;
        var current = gallery[mediaIndex].Message;
        switch (command)
        {
            case "retry": await LoadMedia(surface); break;
            case "prev" when mediaIndex > 0: --mediaIndex; await LoadMedia(surface); break;
            case "next" when mediaIndex + 1 < gallery.Count: ++mediaIndex; await LoadMedia(surface); break;
            case "close": CloseViewer(); break;
            case "fullscreen": surface.ToggleFullScreen(); break;
            case "out": case "in": case "play": await surface.Send(Obj(("action", command))); break;
            case "locate" when current != null:
                CloseViewer();
                await OpenResult(current.Str("roomId"), current.Seq());
                break;
            case "save" when current != null:
                await Download(current);
                break;
            case "forward" when current != null:
                CloseViewer();
                await ForwardTo(current);
                break;
        }
    }

    private async Task LoadMedia(MediaSurface surface, Task? opening = null)
    {
        var source = api;
        surface.StopVideo();
        mediaLoad?.Cancel();
        using var loading = mediaLoad = new CancellationTokenSource();
        var id = ++mediaVersion;
        var item = gallery[mediaIndex];
        var msg = item.Message;
        var photo = !item.Mime.StartsWith("video/", StringComparison.Ordinal);
        bool Current() => media == surface && source == api && id == mediaVersion && signedIn;
        // Start any missing download while the Android viewer is being initialized.
        var imagePath = msg != null && !Previewable(msg) ? MessagePath(msg) + "/thumbnail" : item.Path;
        var bytesTask = photo ? PhotoBytes(imagePath, loading.Token) : Task.FromResult(Array.Empty<byte>());
        if (opening != null)
        {
            try { await opening; }
            catch
            {
                loading.Cancel();
                if (mediaLoad == loading) mediaLoad = null;
                try { await bytesTask; } catch { /* Opening already failed. */ }
                throw;
            }
        }
        try
        {
            if (!Current()) { await bytesTask; return; }
            await surface.Send(Obj(("action", "show"), ("id", id), ("name", item.Name),
                ("index", mediaIndex), ("count", gallery.Count), ("message", msg != null),
                ("caption", msg.Str("text")), ("author", msg == null ? item.Name : msg.Str("sender") == user ? AccountName : msg.Str("sender")),
                ("date", msg == null ? "" : msg.Stamp()), ("animate", AnimateStickers)));
            if (!Current()) return;
            if (!photo)
            {
                var path = MessagePath(msg!);
                var converted = await source.PrepareVideo(path, loading.Token,
                    () => surface.Send(Obj(("action", "preparing"), ("id", id))));
                if (!Current()) return;
                var video = await VideoStream.Open(source, path, converted);
                if (!Current()) { video.Dispose(); return; }
                await surface.StreamVideo(id, converted ? "video/mp4" : item.Mime, video);
                return;
            }
            var bytes = await bytesTask;
            if (!Current()) return;
            string mime = item.Mime;
            if (photo)
            {
                using var data = SKData.CreateCopy(bytes);
                using var codec = SKCodec.Create(data);
                if (codec == null || (long)codec.Info.Width * codec.Info.Height > 32_000_000)
                    throw new InvalidDataException();
                mime = codec.EncodedFormat switch
                {
                    SKEncodedImageFormat.Jpeg => "image/jpeg", SKEncodedImageFormat.Png => "image/png",
                    SKEncodedImageFormat.Webp => "image/webp", SKEncodedImageFormat.Gif => "image/gif",
                    _ => throw new InvalidDataException()
                };
#if __ANDROID__
                await surface.ShowPhoto(id, bytes, mime);
                return;
#endif
            }
            // Photo chunks are a multiple of three bytes.
            const int chunk = 192 * 1024;
            for (int offset = 0; offset < bytes.Length && Current(); offset += chunk)
                await surface.Chunk(id, Convert.ToBase64String(bytes, offset, Math.Min(chunk, bytes.Length - offset)));
            if (Current()) await surface.Send(Obj(("action", "loaded"), ("id", id), ("mime", mime)));
        }
        catch (Exception) when (!Current()) { }
        catch (Exception)
        {
            await surface.Send(Obj(("action", "error"), ("id", id)));
        }
        finally { if (mediaLoad == loading) mediaLoad = null; }
    }
}
