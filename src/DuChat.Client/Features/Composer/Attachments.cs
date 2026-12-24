using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.ApplicationModel.DataTransfer;

namespace DuChat.Client;

public sealed partial class MainPage
{
    private enum FilePurpose { Wallpaper, Sticker, Avatar }

    private static async Task<(string Name, byte[] Data)?> Pick(FilePurpose purpose = FilePurpose.Wallpaper)
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = purpose == FilePurpose.Avatar
            ? PickerLocationId.PicturesLibrary : PickerLocationId.DocumentsLibrary };
        if (purpose == FilePurpose.Avatar)
        {
            foreach (var extension in new[] { ".jpg", ".jpeg", ".png", ".webp" }) picker.FileTypeFilter.Add(extension);
        }
        else picker.FileTypeFilter.Add("*");
        var file = await picker.PickSingleFileAsync();
        return file == null ? null : await ReadAttachment(file, purpose);
    }

    private static async Task<(string Name, byte[] Data)> ReadAttachment(StorageFile file, FilePurpose purpose = FilePurpose.Wallpaper)
    {
        var properties = await file.GetBasicPropertiesAsync();
        ulong max = purpose switch { FilePurpose.Avatar => 32UL, FilePurpose.Sticker => 1UL, _ => 5UL } * 1048576UL;
        if (properties.Size == 0 || properties.Size > max)
            throw new InvalidDataException(T("ChooseANonemptyFileUpTo") + max / 1048576 + " MiB");
        using var stream = await file.OpenStreamForReadAsync();
        byte[] data = new byte[properties.Size];
        await stream.ReadExactlyAsync(data);
        return (file.Name, data);
    }

    private static async Task<DraftFile?> ChooseAttachment()
    {
#if __WASM__
        return BrowserAttachment(await BrowserFiles.Choose());
#else
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        picker.FileTypeFilter.Add("*");
        var file = await picker.PickSingleFileAsync();
        return file == null ? null : await FromStorage(file);
#endif
    }

#if __WASM__
    private static DraftFile? BrowserAttachment(string json)
    {
        if (json == "") return null;
        var info = Parse(json);
        if (info.Num("size") is <= 0 or > TransferParts.MaxSize)
        {
            BrowserFiles.Release(info.Id());
            throw new InvalidDataException(T("FileSize"));
        }
        return new(info.Str("name"), info.Num("size"), null, info.Id());
    }
#else
    private static async Task<DraftFile> FromStorage(StorageFile file)
    {
        var size = (long)(await file.GetBasicPropertiesAsync()).Size;
        if (size is <= 0 or > TransferParts.MaxSize) throw new InvalidDataException(T("FileSize"));
        return new(file.Name, size, () => file.OpenStreamForReadAsync());
    }
#endif

    private static async Task Stage(DraftFile file, TransferParts parts, Func<bool> active)
    {
        await using var input = file.Open == null ? null : await file.Open();
        for (long offset = 0; offset < file.Size; offset += TransferParts.Size)
        {
            if (!active()) throw new OperationCanceledException();
            var bytes = new byte[Math.Min(TransferParts.Size, file.Size - offset)];
#if __WASM__
            if (input == null)
            {
                var chunk = await BrowserFiles.Read(file.BrowserId, offset);
                if (!Convert.TryFromBase64String(chunk, bytes, out int written) || written != bytes.Length)
                    throw new InvalidDataException(T("TransferFailed"));
            }
            else
#endif
            await input!.ReadExactlyAsync(bytes);
            await parts.Write(offset, bytes);
        }
    }

    private readonly HashSet<string> downloading = [];

    private async Task Download(JsonObject msg)
    {
        var source = api;
        var file = msg["attachment"]!;
        string name = Path.GetFileName(file.Str("name"));
        string id = file.Id();
        if (!downloading.Add(id)) return;
        var parts = new TransferParts(scope, "download-" + id);
        try
        {
            long size = file.Num("size");
            var save = new FileSavePicker { SuggestedFileName = name };
            string ext = Path.GetExtension(name);
            save.FileTypeChoices.Add(T("File"), new List<string> { ext == "" ? ".bin" : ext });
            var target = await save.PickSaveFileAsync();
            if (target == null || source != api) return;
            long received = await parts.Received();
            // Always reauthorize a resumed download, including a previously failed local save.
            if (received == size) received = (size - 1) / TransferParts.Size * TransferParts.Size;
            bool paused = false;
            var progress = Label(name, 14, wrap: true);
            if (!ViewingMedia && size > TransferParts.Size)
            {
                var panel = Show(T("Download"));
                panel.Children.Add(progress);
                panel.Children.Add(Option("\uE769", T("MediaPause"), async () => { paused = true; await Close(); }));
            }
            while (received < size)
            {
                var bytes = await source.DownloadPart(MessagePath(msg) + "/attachment?download=false", received, size);
                if (source != api) return;
                await parts.Write(received, bytes);
                received += bytes.Length;
                progress.Text = name + " · " + received * 100 / size + "%";
                if (paused || source != api) return;
            }
            await using (var output = await target.OpenStreamForWriteAsync())
            {
                if (output.CanSeek && output.Length != 0) output.SetLength(0);
                for (long offset = 0; offset < size; offset += TransferParts.Size)
                {
                    if (source != api) return;
                    await output.WriteAsync(await parts.Read(offset));
                }
                await output.FlushAsync();
            }
            await parts.Remove();
            if (source != api) return;
            if (!ViewingMedia) await Close();
            Toast(T("Saved"));
        }
        catch (RequestError ex) when (ex.Status is 403 or 404)
        {
            await parts.Remove();
            throw;
        }
        finally { downloading.Remove(id); }
    }
#if !__ANDROID__
    private bool AcceptAttachment => signedIn && CanSend && input != null && editing == 0 && !sending &&
        attachment == null && Conversation.Visibility == Visibility.Visible &&
        Overlay.Visibility != Visibility.Visible && !ViewingMedia;

#if __WASM__
    private void ReceiveBrowserFile(double position, string name)
    {
        if (!AcceptAttachment || name.Length == 0) return;
        if (position < 0)
        {
            if (input?.FocusState == FocusState.Unfocused) return;
        }
        else if (position * UiWidth < Sidebar.Width.Value || position * UiWidth > Sidebar.Width.Value + ChatWidth)
            return;
        var claim = BrowserFiles.Claim();
        _ = Run(() =>
        {
            attachment = BrowserAttachment(claim);
            if (attachment == null) Toast(T("FileSize"));
            Composer();
            input?.Focus(FocusState.Programmatic);
            return Task.CompletedTask;
        });
    }
#else
    private async Task PrepareFile(DataPackageView data)
    {
        var target = DraftKey;
        var origin = api;
        if (!AcceptAttachment || !data.Contains(StandardDataFormats.StorageItems)) return;
        var items = await data.GetStorageItemsAsync();
        if (items.Count != 1 || items[0] is not StorageFile file) { Toast(T("FileSize")); return; }
        var chosenFile = await FromStorage(file);
        if (api != origin || target != DraftKey || !AcceptAttachment) return;
        attachment = chosenFile;
        Composer();
        input?.Focus(FocusState.Programmatic);
    }

    private void AttachmentDrop(Grid area)
    {
        area.AllowDrop = true;
        area.DragOver += (_, args) =>
        {
            if (AcceptAttachment && args.DataView.Contains(StandardDataFormats.StorageItems))
                args.AcceptedOperation = DataPackageOperation.Copy;
        };
        area.Drop += async (_, args) =>
        {
            var deferral = args.GetDeferral();
            try { await Run(() => PrepareFile(args.DataView)); }
            finally { deferral.Complete(); }
        };
    }
#endif
#endif
}
