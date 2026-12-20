using Microsoft.UI.Xaml.Media.Imaging;
using System.Security.Cryptography;

namespace DuChat.Client;

public sealed partial class MainPage
{
    private JsonObject roomWalls = Obj();
    private string photoKey = "";
    private BitmapImage? roomPhoto;

    private async Task ReadRoomPhoto(string key, string account)
    {
        var data = await Device.Read("background" + account + key);
        if (data == "" || account != scope || key != photoKey) return;
        var image = await DecodeWallpaper(Convert.FromBase64String(data));
        if (account != scope || key != photoKey) return;
        roomPhoto = image;
        DrawWallpaper();
    }

    private Task RoomWallpaper(JsonObject room)
    {
        var id = room.Id();
        var owner = scope;
        var box = Show(T("ChatBackground"), dense: true);
        var page = sheetScroll;
        HelpText(box, Title(room) + " · " + T("OnlyThisDevice"));
        async Task Apply(JsonObject? value)
        {
            if (scope != owner || page != sheetScroll) return;
            string previous = roomWalls[id].Str("photo");
            var next = roomWalls.DeepClone().AsObject();
            if (value == null) next.Remove(id);
            else next[id] = value;
            await Device.Save("roomWalls" + owner, next.ToJsonString());
            if (owner != scope) return;
            roomWalls = next;
            DrawWallpaper();
            if (sheetScroll == page) await Close();
            if (previous != "" && !next.Any(p => p.Value.Str("photo") == previous))
                await Device.Save("background" + owner + previous, "");
        }
        box.Children.Add(MenuItem("\uE72C", T("UseDefault"), () => Apply(null)));
        box.Children.Add(MenuItem("\uE91B", T("WallpaperFile"), async () =>
        {
            if (await Pick() is not { } file || owner != scope || page != sheetScroll) return;
            var jpeg = PrepareWall(file.Data);
            var key = Convert.ToHexString(SHA256.HashData(jpeg));
            if (!roomWalls.Any(p => p.Value.Str("photo") == key))
                await Device.Save("background" + owner + key, Convert.ToBase64String(jpeg));
            await Apply(Obj(("photo", key)));
        }));
        var plain = Check(T("PlainBackground"), roomWalls[id].Flag("plain"));
        FormField(box, plain);
        foreach (var theme in ChatTheme.All)
        {
            var colors = theme.Colors(Dark);
            var panel = Box(Stack(6, PreviewLine(T("PreviewIn"), Paper, false),
                PreviewLine(T("PreviewOut"), colors.Outgoing, true)), colors.Wall, 10, 14, 12);
            var item = Tap(Stack(4, panel, Label(T(theme.LabelKey), 14, Link)), () =>
                Apply(Obj(("light", theme.Colors(false).Wall), ("dark", theme.Colors(true).Wall),
                    ("plain", plain.IsChecked == true))), 18, 7);
            box.Children.Add(item);
        }
        return Task.CompletedTask;
    }
}
