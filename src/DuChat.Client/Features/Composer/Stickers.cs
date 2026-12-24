using Microsoft.UI.Xaml.Media.Imaging;
using System.Security.Cryptography;

namespace DuChat.Client;

public sealed partial class MainPage
{
    private JsonObject stickerSet = Obj();
    private bool AnimateStickers => !prefs.Flag("powerSave") && !prefs.Flag("reduceMotion") && !prefs.Flag("stillStickers");

    private Task StickerSettings()
    {
        var box = SettingsPage(T("StickerSettings"), ChatSettings);
        LocalSwitch(box, "stillStickers", T("LoopGif"), true);
        LocalSwitch(box, "fixedStickers", T("SortStickers"), true);
        LocalSwitch(box, "noSuggest", T("SuggestStickers"), true);
        box.Children.Add(Divider(7));
        GroupLabel(box, T("MyStickers"));
        HelpText(box, T("StickerHint"));
        box.Children.Add(MenuItem("\uE710", T("ImportSticker"), () => ImportSticker(StickerSettings)));
        FillStickerGrid(box, true);
        return Task.CompletedTask;
    }

    private Task ImportSticker(Func<Task> back)
    {
        var box = Show(T("ImportSticker"), back: back);
        var trigger = Input(T("StickerTrigger"), "", 12);
        var small = Check(T("CustomEmoji"), false);
        var page = sheetScroll;
        string owner = scope;
        box.Children.Add(trigger);
        box.Children.Add(small);
        HelpText(box, T("StickerHint"));
        box.Children.Add(Primary(T("ChooseFile"), async () =>
        {
            if (await Pick(FilePurpose.Sticker) is not { } item || owner != scope || page != sheetScroll) return;
            using var bytes = SkiaSharp.SKData.CreateCopy(item.Data);
            using var codec = SkiaSharp.SKCodec.Create(bytes);
            if (codec == null || (long)codec.Info.Width * codec.Info.Height > 4194304)
                throw new InvalidDataException(T("InvalidAvatar"));
            var extension = codec.EncodedFormat switch
            {
                SkiaSharp.SKEncodedImageFormat.Gif => ".gif",
                SkiaSharp.SKEncodedImageFormat.Png => ".png",
                SkiaSharp.SKEncodedImageFormat.Webp => ".webp",
                SkiaSharp.SKEncodedImageFormat.Jpeg => ".jpg",
                _ => throw new InvalidDataException(T("InvalidAvatar"))
            };
            var key = Convert.ToHexString(SHA256.HashData(item.Data));
            if (stickerSet.Count >= 24 && !stickerSet.ContainsKey(key)) { Toast(T("StickerHint")); return; }
            stickerSet[key] = Obj(("data", Convert.ToBase64String(item.Data)), ("trigger", trigger.Text.Trim()),
                ("name", (small.IsChecked == true ? "duchat-emoji-" : "duchat-sticker-") + key[..10] + extension),
                ("used", DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
            await Device.Save("stickers" + owner, stickerSet.ToJsonString());
            if (scope == owner && page == sheetScroll) await back();
        }));
        return Task.CompletedTask;
    }

    private void FillStickerGrid(StackPanel box, bool manage, bool gif = false)
    {
        string owner = scope, destination = DraftKey;
        var items = stickerSet.Where(p => manage || p.Value.Str("name").EndsWith(".gif") == gif)
            .OrderByDescending(p => prefs.Flag("fixedStickers") ? 0 : p.Value.Num("used")).ToList();
        if (!manage && items.Count == 0) HelpText(box, T("StickerHint"));
        foreach (var chunk in items.Chunk(4))
        {
            var row = new Grid { Margin = new(6, 4, 6, 4) };
            for (int i = 0; i < 4; i++) row.ColumnDefinitions.Add(new ColumnDefinition());
            foreach (var pair in chunk)
            {
                var data = pair.Value!;
                var image = new Image { Height = 56, Stretch = Stretch.Uniform };
                image.Loaded += async (_, _) => await Run(async () =>
                {
                    using var stream = new MemoryStream(Convert.FromBase64String(data.Str("data")));
                    var bitmap = new BitmapImage { DecodePixelWidth = 120 };
                    await bitmap.SetSourceAsync(stream.AsRandomAccessStream());
                    if (scope == owner) image.Source = bitmap;
                });
                var tile = Stack(3, image);
                if (manage) tile.Children.Add(Label(data.Str("trigger") + "  ×", 12, Soft));
                var button = Tap(tile, async () =>
                {
                    if (owner != scope) return;
                    if (manage)
                    {
                        await Ask(T("RemoveSticker"), async () =>
                        {
                            if (scope != owner) return;
                            stickerSet.Remove(pair.Key);
                            await Device.Save("stickers" + owner, stickerSet.ToJsonString());
                            if (scope == owner) await StickerSettings();
                        });
                        return;
                    }
                    if (destination != DraftKey || editing != 0 || !CanSend) return;
                    attachment = DraftFile.FromBytes(data.Str("name"), Convert.FromBase64String(data.Str("data")));
                    data["used"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                    Composer();
                    await Device.Save("stickers" + owner, stickerSet.ToJsonString());
                }, 5, 4);
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, manage ? T("RemoveSticker") : T("MyStickers"));
                Grid.SetColumn(button, row.Children.Count);
                row.Children.Add(button);
            }
            box.Children.Add(row);
        }
    }
}
