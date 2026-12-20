using Windows.Storage;
using Windows.Storage.Pickers;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.System;

namespace DuChat.Client;

public sealed partial class MainPage
{
    private bool writable, draining, sending;
    private string renderedTarget = "";
    private JsonObject outbox = Obj();
    private (string Name, byte[] Data)? attachment;
    private readonly Dictionary<string, BitmapImage> pictures = [];
    private string DraftKey => threadPath == "" ? selected : threadPath;

    private async Task Quote(JsonObject msg, bool edit)
    {
        await Close();
        editing = edit ? msg.Seq() : 0;
        reply = edit ? 0 : msg.Seq();
        if (edit) attachment = null;
        Composer();
        input?.Focus(FocusState.Programmatic);
    }
    private void Composer()
    {
        footer.Children.Clear();
        emojiHost.Children.Clear();
        emojiPanel = null;
        renderedTarget = Destination;
        writable = CanSend;
        if (!writable)
        {
            input = null;
            var bar = Stack(4, Label(thread.Flag("closed") ? T("CommentsClosed") : T("ReadOnly"), 14, Soft));

            footer.Children.Add(Box(bar, Paper, 0, 16, 12));
            return;
        }
        var key = DraftKey;
        var quote = messages.Find(m => m.Seq() == (editing > 0 ? editing : reply));
        var field = input = Input(T("Message"), editing > 0 ? quote.Str("text") : drafts.GetValueOrDefault(key, ""), 4000);
        field.Background = Paint(Paper);
        field.AcceptsReturn = true;
        field.MinHeight = 38;
        field.FontSize = Wide ? 14 : 16;
        field.Padding = new(5, 8, 5, 7);
        field.TextWrapping = TextWrapping.Wrap;
        field.MaxHeight = 132;
        field.TextChanged += (_, _) =>
        {
            if (editing != 0 || input != field) return;
            drafts[key] = field.Text;
            if (field.Text.Length == 0) StopTyping();
            else if (field.FocusState != FocusState.Unfocused) StartTyping();
        };
        field.LostFocus += (_, _) => { if (field == input) StopTyping(); };
        field.PreviewKeyDown += async (_, e) =>
        {
            static bool Down(VirtualKey key) => Microsoft.UI.Input.InputKeyboardSource
                .GetKeyStateForCurrentThread(key).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
#if !__WASM__ && !__ANDROID__
            if (e.Key == VirtualKey.V && Down(VirtualKey.Control) && AcceptAttachment)
            {
                var clip = Windows.ApplicationModel.DataTransfer.Clipboard.GetContent();
                if (clip.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.StorageItems))
                {
                    e.Handled = true;
                    await Run(() => PrepareFile(clip));
                    return;
                }
            }
#endif
            if (e.Key == VirtualKey.Up && field.Text.Length == 0 && editing == 0 && reply == 0 && attachment == null &&
                (thread != null || Room.Str("type") != "channel" || Room is { } room && Right(room, 2)) &&
                messages.LastOrDefault(m => m.Str("sender") == user && !m.Flag("deleted") && m.Str("text") != "") is { } recent)
            {
                e.Handled = true;
                await Run(() => Quote(recent, true));
                input?.Select(input.Text.Length, 0);
                return;
            }
            if (e.Key == VirtualKey.Enter && !OperatingSystem.IsAndroid() && !Down(VirtualKey.Shift)
                && Down(VirtualKey.Control) == prefs.Flag("ctrlSend"))
            {
                e.Handled = true;
                await Run(Send);
            }
        };
        var attach = Icon("\uE723", T("Attach"), async () =>
        {
            var file = await Pick();
            if (file != null && DraftKey == key) { attachment = file; Composer(); }
        });
        if (editing > 0) attach.Visibility = Visibility.Collapsed;
        var emoji = emojiPanel = new Grid { Visibility = Visibility.Collapsed };
        var picker = Icon("\uE899", T("Emoji"), () =>
        {
            if (emoji.Visibility == Visibility.Visible) emoji.Visibility = Visibility.Collapsed;
            else OpenEmoji(emoji, field);
            return Task.CompletedTask;
        });
        var send = Icon(editing > 0 ? "\uE73E" : "\uE724", T("Send"), Send, Link);
        if (chatActions && editing == 0)
        {
            send.RightTapped += (_, e) => { e.Handled = true; SendOptions(e.GetPosition(Safe)); };
            send.Holding += (_, e) =>
            {
                if (e.HoldingState == Microsoft.UI.Input.HoldingState.Started)
                {
                    e.Handled = true;
                    SendOptions(e.GetPosition(Safe));
                }
            };
        }
        var mic = Icon("\uE720", T("VoiceNote"), VoiceDialog);
        void ShowSendButton()
        {
            bool record = chatActions && editing == 0 && attachment == null && field.Text.Length == 0;
            mic.Visibility = record ? Visibility.Visible : Visibility.Collapsed;
            send.Visibility = record ? Visibility.Collapsed : Visibility.Visible;
        }
        ShowSendButton();
        field.TextChanged += (_, _) => ShowSendButton();
        var row = Row(1, attach, field, picker, mic, send);
        var stack = Stack(0);
        if (Wide)
        {
            emoji.Background = Paint(Paper);
            emoji.CornerRadius = new(10);
            emoji.Padding = new(6);
            emoji.BorderBrush = Paint(Line);
            emoji.BorderThickness = new(1);
            emoji.Margin = new(0, 0, 12, 8);
            emojiHost.Children.Add(emoji);
        }
        else stack.Children.Add(emoji);
        field.GotFocus += (_, _) => emoji.Visibility = Visibility.Collapsed;
        if (reply > 0 || editing > 0)
        {
            string title = editing > 0 ? T("Edit") : T("ReplyPrefix") + (quote == null ? "" : Author(quote));
            var line = Row(1, Glyph(editing > 0 ? "\uE70F" : "\uE97A", Link),
                QuotePreview(title, quote == null ? "" : Summary(quote)), Icon("\uE711", T("Cancel"), () =>
                { editing = reply = 0; Composer(); input?.Focus(FocusState.Programmatic); return Task.CompletedTask; }));
            line.ColumnSpacing = 12;
            line.Margin = new(11, 3, 0, 4);
            stack.Children.Add(line);
        }
        if (attachment is { } pendingFile)
        {
            var line = Row(0, FileCard(pendingFile.Name, pendingFile.Data.Length), Icon("\uE711", T("Remove"), () =>
            { attachment = null; Composer(); input?.Focus(FocusState.Programmatic); return Task.CompletedTask; }));
            line.Margin = new(8, 4, 0, 4);
            stack.Children.Add(line);
        }
        stack.Children.Add(row);
        var area = Box(stack, Paper, 0, 4, Wide ? 3 : 6);
        area.BorderThickness = new(0, 1, 0, 0);
        area.BorderBrush = Paint(Line);
        footer.Children.Add(area);
    }

    private void SendOptions(Windows.Foundation.Point point)
    {
        var box = ContextActions(T("Send"), point);
        box.Children.Add(MenuItem("\uE724", T("Send"), async () => { await Close(); await SendMessage(false); }));
        box.Children.Add(MenuItem("\uE7ED", T("SendSilent"), async () => { await Close(); await SendMessage(true); }));
    }

    private Task Send() => Overlay.Visibility == Visibility.Visible ? Task.CompletedTask :
        SendMessage(chatActions && prefs.Flag("silentSend"));

    private async Task SendMessage(bool silent)
    {
        if (sending || input == null || !CanSend) return;
        string text = input.Text.Trim();
        if (text == "" && attachment == null && editing == 0) return;
        var origin = api;
        var key = DraftKey;
        StopTyping();
        sending = true;
        try
        {
            if (editing > 0)
            {
                await api.Call($"rooms/{Destination}/messages/{editing}/edit", Obj(("text", text)));
                if (key != DraftKey || origin != api) return;
                editing = 0;
                Composer();
                await Fetch();
                return;
            }
            var id = Guid.NewGuid().ToString();
            long root = reply > 0 ? reply : thread.Num("rootSequence");
            var item = Obj(("id", id), ("room", Destination), ("thread", threadPath), ("text", text), ("replyTo", root > 0 ? root : null));
            if (silent) item["silent"] = true;
            if (attachment is { } file)
            {
                item["name"] = file.Name;
                item["data"] = Convert.ToBase64String(file.Data);
            }
            outbox[id] = item;
            try { await Persist(); }
            catch { outbox.Remove(id); throw; }
            if (key == DraftKey && api == origin)
            {
                unreadAfter = -1;
                locateUnread = false;
                drafts.Remove(key);
                reply = 0;
                attachment = null;
                if (item.Str("name") != "" || root > 0 || jump > 0) { jump = 0; Composer(); }
                else if (input != null) input.Text = "";
                input?.Focus(FocusState.Programmatic);
                history.ChangeView(null, history.ScrollableHeight, null, true);
                DrawMessages();
            }
        }
        finally { sending = false; }
        await Drain();
    }
    private Task Persist() => Device.Save(scope, outbox.ToJsonString());
    private async Task Drain()
    {
        if (draining || !signedIn || outbox.Count == 0) return;
        draining = true;
        var source = api;
        try
        {
            while (source == api && outbox.Select(p => p.Value).OfType<JsonObject>().FirstOrDefault(x => !x.Flag("failed")) is { } item)
            {
                try
                {
                    var id = item.Id();
                    var body = Obj(("clientId", id), ("text", item.Str("text")), ("replyTo", item["replyTo"]?.DeepClone()));
                    if (item.Flag("silent")) body["silent"] = true;
                    if (item["data"] != null)
                    {
                        var upload = await source.Upload(item.Str("name"), Convert.FromBase64String(item.Str("data")), id);
                        body["attachmentId"] = upload.Id();
                    }
                    await source.Call($"rooms/{item.Str("room")}/messages", body);
                    if (source != api) return;
                    outbox.Remove(id);
                    await Persist();
                    if (item.Str("room") == Destination && jump == 0) await Fetch();
                    Signal("roomChanged");
                }
                catch (RequestError ex) when (ex.Status is >= 400 and < 500 and not 401 and not 429)
                {
                    if (source != api) return;
                    item["failed"] = true;
                    await Persist();
                    Toast(ex.Status == 403 ? T("MessageRejected") : ErrorMessage(ex));
                    DrawMessages();
                }
                catch (Exception ex) when (ex is TaskCanceledException or HttpRequestException or RequestError { Status: >= 500 })
                {
                    Toast(T("OfflineWillRetry"));
                    return;
                }
            }
        }
        finally { draining = false; }
    }
    private Task Pending(JsonObject item)
    {
        var panel = Show(T("Outbox"));
        panel.Children.Add(Label(item.Str("text") + " " + item.Str("name"), 15, wrap: true));
        panel.Children.Add(Option("\uE72C", T("Retry"), async () =>
        { await Close(); item["failed"] = false; await Persist(); await Drain(); }));
        if (!draining) panel.Children.Add(Option("\uE74D", T("Remove"), async () =>
        { await Close(); outbox.Remove(item.Id()); await Persist(); DrawMessages(); }, danger: true));
        return Task.CompletedTask;
    }
    private static async Task<(string Name, byte[] Data)?> Pick(bool avatar = false)
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        picker.FileTypeFilter.Add("*");
        var file = await picker.PickSingleFileAsync();
        return file == null ? null : await ReadAttachment(file, avatar);
    }

    private static async Task<(string Name, byte[] Data)> ReadAttachment(StorageFile file, bool avatar)
    {
        var properties = await file.GetBasicPropertiesAsync();
        ulong max = avatar ? 1048576UL : 5242880UL;
        if (properties.Size == 0 || properties.Size > max)
            throw new InvalidDataException(T("ChooseANonemptyFileUpTo") + max / 1048576 + " MiB");
        using var stream = await file.OpenStreamForReadAsync();
        byte[] data = new byte[properties.Size];
        await stream.ReadExactlyAsync(data);
        return (file.Name, data);
    }
    private async Task Download(JsonObject msg)
    {
        var source = api;
        string name = Path.GetFileName(msg["attachment"].Str("name"));
        var save = new FileSavePicker { SuggestedFileName = name };
        string ext = Path.GetExtension(name);
        save.FileTypeChoices.Add(T("File"), new List<string> { ext == "" ? ".bin" : ext });
        var file = await save.PickSaveFileAsync();
        if (file == null || source != api) return;
        var bytes = await source.Bytes(MessagePath(msg) + "/attachment?download=false");
        if (source != api) return;
        if (bytes.Length == 0 || bytes.Length != msg["attachment"].Num("size"))
            throw new InvalidDataException(T("DownloadIncomplete"));
        await FileIO.WriteBytesAsync(file, bytes);
        if (Viewer.Visibility != Visibility.Visible) await Close();
        Toast(T("Saved"));
    }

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
