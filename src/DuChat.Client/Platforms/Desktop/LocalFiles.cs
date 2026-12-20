using DuChat.Personal;
using Windows.Storage.Pickers;

namespace DuChat.Client;

internal static class LocalFiles
{
    internal static Stream Open(string path) =>
        new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true);
    internal static async Task<(string Name, Stream Data)?> Source()
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.Downloads };
        picker.FileTypeFilter.Add("*");
        var file = await picker.PickSingleFileAsync();
        if (file == null) return null;
        return (file.Name, Open(file.Path));
    }

    internal static Destination Destination(string name)
    {
        string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "DuChat");
        return LocalDestination.Create(folder, name);
    }
}
