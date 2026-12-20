using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.ApplicationModel.DataTransfer;

namespace DuChat.Client;

public sealed partial class MainPage
{
    private enum FilePurpose { Attachment, Sticker, Avatar }

    private static async Task<(string Name, byte[] Data)?> Pick(FilePurpose purpose = FilePurpose.Attachment)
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

    private static async Task<(string Name, byte[] Data)> ReadAttachment(StorageFile file, FilePurpose purpose = FilePurpose.Attachment)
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
        if (!ViewingMedia) await Close();
        Toast(T("Saved"));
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
        var receiver = api;
        var key = DraftKey;
        _ = Run(async () =>
        {
            var file = await BrowserFiles.Read();
            if (receiver != api || key != DraftKey || !AcceptAttachment) return;
            if (file.Length == 0) { Toast(T("FileSize")); return; }
            attachment = (name, Convert.FromBase64String(file));
            Composer();
            input?.Focus(FocusState.Programmatic);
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
        var chosenFile = await ReadAttachment(file);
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
