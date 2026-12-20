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
        renderedTarget = Destination;
        writable = CanSend;
        if (!writable)
        {
            input = null;
            var bar = Stack(4, Label(thread.Flag("closed") ? T("评论已关闭", "Comments closed") : T("只读会话", "Read only"), 14, Soft));

            footer.Children.Add(Box(bar, Paper, 0, 16, 12));
            return;
        }
        var key = DraftKey;
        var quote = messages.Find(m => m.Seq() == (editing > 0 ? editing : reply));
        var field = input = Input(T("输入消息", "Message"), editing > 0 ? quote.Str("text") : drafts.GetValueOrDefault(key, ""), 4000);
        field.Background = Paint(Paper);
        field.AcceptsReturn = true;
        field.TextWrapping = TextWrapping.Wrap;
        field.MaxHeight = 132;
        field.TextChanged += (_, _) => { if (editing == 0 && input == field) drafts[key] = field.Text; };
        field.KeyDown += async (_, e) =>
        {
            if (e.Key == VirtualKey.Enter && !OperatingSystem.IsAndroid() &&
                !Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down))
            {
                e.Handled = true;
                await Run(Send);
            }
        };
        var attach = Icon("\uE723", T("添加附件", "Attach"), async () =>
        {
            var file = await Pick();
            if (file != null && DraftKey == key) { attachment = file; Composer(); }
        });
        if (editing > 0) attach.Visibility = Visibility.Collapsed;
        var row = Row(1, attach, field, Icon(editing > 0 ? "\uE73E" : "\uE724", T("发送", "Send"), Send, "FFFFFF", Accent, 42));
        var stack = Stack(0);
        if (reply > 0 || editing > 0 || attachment != null)
        {
            string hint = (editing > 0 ? T("编辑  ", "Edit  ") : reply > 0 ? T("回复  ", "Reply  ") : "") +
                (quote == null ? "" : Summary(quote)) + "  " + attachment?.Name;
            var line = Row(0, Label(hint, 14, Link), Icon("\uE711", T("取消", "Cancel"), () =>
            { editing = reply = 0; attachment = null; Composer(); return Task.CompletedTask; }));
            line.Margin = new(14, 0, 0, 0);
            stack.Children.Add(line);
        }
        stack.Children.Add(row);
        var area = Box(stack, Paper, 23, 5, 5);
        double margin = Wide ? 26 : 9;
        area.Margin = new(margin, 3, margin, Wide ? 19 : 9);
        footer.Children.Add(area);
    }

    private async Task Send()
    {
        if (sending || input == null || !CanSend) return;
        string text = input.Text.Trim();
        if (text == "" && attachment == null && editing == 0) return;
        var origin = api;
        var key = DraftKey;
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
                    Toast(ex.Message != "" ? ex.Message : T("发送失败，请检查权限", "Message rejected"));
                    DrawMessages();
                }
                catch (Exception ex) when (ex is TaskCanceledException or HttpRequestException or RequestError { Status: >= 500 })
                {
                    Toast(T("网络异常，恢复后自动重试", "Offline · Will retry"));
                    return;
                }
            }
        }
        finally { draining = false; }
    }
    private Task Pending(JsonObject item)
    {
        var panel = Show(T("待发送消息", "Outbox"));
        panel.Children.Add(Label(item.Str("text") + " " + item.Str("name"), 15, wrap: true));
        panel.Children.Add(Option("\uE72C", T("重试", "Retry"), async () =>
        { await Close(); item["failed"] = false; await Persist(); await Drain(); }));
        if (!draining) panel.Children.Add(Option("\uE74D", T("移除", "Remove"), async () =>
        { await Close(); outbox.Remove(item.Id()); await Persist(); DrawMessages(); }, danger: true));
        return Task.CompletedTask;
    }
    private static async Task<(string Name, byte[] Data)?> Pick(bool avatar = false)
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        picker.FileTypeFilter.Add("*");
        var file = await picker.PickSingleFileAsync();
        if (file == null) return null;
        var properties = await file.GetBasicPropertiesAsync();
        ulong max = avatar ? 1048576UL : 5242880UL;
        if (properties.Size == 0 || properties.Size > max)
            throw new InvalidDataException(T("请选择非空文件，最大 ", "Choose a nonempty file up to ") + max / 1048576 + " MiB");
        using var stream = await file.OpenStreamForReadAsync();
        byte[] data = new byte[properties.Size];
        await stream.ReadExactlyAsync(data);
        return (file.Name, data);
    }
    private async Task Download(JsonObject msg)
    {
        string name = Path.GetFileName(msg["attachment"].Str("name"));
        var save = new FileSavePicker { SuggestedFileName = name };
        string ext = Path.GetExtension(name);
        save.FileTypeChoices.Add(T("文件", "File"), new List<string> { ext == "" ? ".bin" : ext });
        var file = await save.PickSaveFileAsync();
        if (file == null) return;
        var bytes = await api.Bytes(MessagePath(msg) + "/attachment?download=true");
        await FileIO.WriteBytesAsync(file, bytes);
        await Close();
        Toast(T("已保存", "Saved"));
    }

    private async Task Picture(Border host, string path)
    {
        var source = api;
        try
        {
            if (!pictures.TryGetValue(path, out var bitmap))
            {
                byte[] data = await source.Bytes(path);
                using var stream = new MemoryStream(data);
                bitmap = new BitmapImage { DecodePixelWidth = path.StartsWith("avatars/") ? 128 : 500 };
                await bitmap.SetSourceAsync(stream.AsRandomAccessStream());
                if (source != api) return;
                if (pictures.Count > 48) pictures.Clear();
                pictures[path] = bitmap;
            }
            host.Child = null;
            host.Background = new ImageBrush { ImageSource = bitmap, Stretch = Stretch.UniformToFill };
        }
        catch (Exception) { if (host.Child is ProgressRing) host.Child = Glyph("\uE91B"); }
    }
}
