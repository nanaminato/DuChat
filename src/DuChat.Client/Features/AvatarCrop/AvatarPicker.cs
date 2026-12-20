namespace DuChat.Client;

public sealed partial class MainPage
{
    private TaskCompletionSource<string?>? cropChoice;

    private async Task<(string Name, byte[] Data)?> PickAvatar()
    {
        var source = api;
        var page = sheetScroll;
        bool Active() => signedIn && source == api && page == sheetScroll && Overlay.Visibility == Visibility.Visible;
        if (ViewingMedia || await Pick(FilePurpose.Avatar) is not { } file || !Active() || ViewingMedia) return null;
        using var image = await Task.Run(() => new AvatarImage(file.Data));
        if (!Active() || ViewingMedia) return null;
        var choice = cropChoice = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var surface = media = new MediaSurface(Viewer, prefs, crop: true);
        surface.Command = command =>
        {
            if (media != surface) return;
            if (command == "close") CloseViewer();
            else if (command == "error") choice.TrySetException(new InvalidDataException(T("InvalidAvatar")));
            else if (command.StartsWith("crop:", StringComparison.Ordinal) && command.Length <= 40)
                choice.TrySetResult(command[5..]);
        };
        try
        {
            await surface.Open();
            if (media != surface || !Active()) return null;
            var preview = await Task.Run(image.Preview);
            const int chunk = 192 * 1024;
            for (int i = 0; i < preview.Length && media == surface; i += chunk)
                await surface.Chunk(0, Convert.ToBase64String(preview, i, Math.Min(chunk, preview.Length - i)));
            if (media != surface || !Active()) return null;
            await surface.Send(Obj(("action", "loaded"), ("width", image.Width), ("height", image.Height)));
            if (await choice.Task is not { } command || media != surface || !Active()) return null;
            var result = await Task.Run(() => image.Crop(command));
            return media == surface && Active() ? result : null;
        }
        finally
        {
            if (media == surface) CloseViewer();
        }
    }
}
