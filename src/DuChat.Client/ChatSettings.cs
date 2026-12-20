using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;

namespace DuChat.Client;

public sealed partial class MainPage
{
    private int MessageSize => prefs.Num("messageSize") is >= 12 and <= 22 and var size ? (int)size : Wide ? 14 : 16;

    private Task ChatSettings()
    {
        var box = SettingsPage(T("ChatSettings"), Settings, Icon("\uE72C", T("ResetAppearance"), ResetStyle));
        renderingAppearance = true;
        void Section(string key)
        {
            var title = Label(T(key), 14, Link, true);
            title.Margin = new(22, 15, 18, 11);
            box.Children.Add(title);
        }
        void Toggle(string key, string caption, bool inverted = false)
        {
            var check = Check(T(caption), prefs.Flag(key) != inverted);
            check.Margin = new(21, 4, 14, 4);
            check.Click += async (_, _) => await Run(() => SaveAppearance(() => prefs[key] = (check.IsChecked == true) != inverted));
            box.Children.Add(check);
        }
        Grid Strip()
        {
            var grid = new Grid { ColumnSpacing = 7, Margin = new(20, 5, 20, 7) };
            box.Children.Add(grid);
            return grid;
        }
        static void Cell(Grid row, FrameworkElement child)
        {
            Grid.SetColumn(child, row.ColumnDefinitions.Count);
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(child);
        }
        Section("Theme");
        var cards = Strip();
        void Preview(string id, bool night, string label)
        {
            var theme = ChatTheme.Find(id);
            var colors = theme.Colors(night);
            bool on = Palette.Theme == theme && Dark == night;
            var incoming = Box(new Grid { Height = 14, Width = 36 }, colors.Paper, 3);
            incoming.HorizontalAlignment = HorizontalAlignment.Left;
            var outgoing = Box(new Grid { Height = 14, Width = 36 }, colors.Outgoing, 3);
            outgoing.HorizontalAlignment = HorizontalAlignment.Right;
            var marker = Box(new Grid { Width = 8, Height = 8, Background = Paint(on ? "FFFFFF" : "00000000"),
                CornerRadius = new(4) }, "00000000", 11, 4, 4);
            marker.BorderBrush = Paint(night ? theme.Accent : "FFFFFF");
            marker.BorderThickness = new(2);
            marker.HorizontalAlignment = HorizontalAlignment.Center;
            marker.Margin = new(0, 12, 0, 2);
            var sample = Box(Stack(6, incoming, outgoing, marker), night ? "405365" : id == "sky" ? "78C2E9" : "95D28E", 6, 6, 9);
            var caption = Label(T(label), 12, on ? Link : Soft, on);
            caption.HorizontalAlignment = HorizontalAlignment.Center;
            Cell(cards, Tap(Stack(5, sample, caption), () => SaveAppearance(() =>
            {
                prefs["theme"] = id;
                prefs["mode"] = night ? "dark" : "light";
                ClearOverrides();
                prefs.Remove("plain");
            }), 0, 0));
        }
        Preview("classic", false, "Classic");
        Preview("sky", false, "DayMode");
        Preview("classic", true, "Dark");
        Preview("midnight", true, "Midnight");
        var accents = Strip();
        foreach (var color in new[] { "419FD9", "38BAD1", "50AC41", "D66991", "E48A43", "906AD0", "D45448", "657997", "DDA727" })
        {
            var dot = Box(new Grid(), color, 13);
            if (color == Accent)
            {
                dot.Child = Box(new Grid(), color, 10);
                dot.Padding = new(2);
                ((Border)dot.Child).BorderThickness = new(3);
                ((Border)dot.Child).BorderBrush = Paint(Paper);
            }
            dot.Height = dot.Width = 24;
            var button = Tap(dot, () => SaveAppearance(() => prefs["accent"] = color), 0, 6);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, T("Accent") + " #" + color);
            Cell(accents, button);
        }
        var custom = Tap(Glyph("\uE790", Link, 21), AccentPicker, 0, 4);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(custom, T("CustomAccent"));
        ToolTipService.SetToolTip(custom, T("CustomAccent"));
        Cell(accents, custom);
        box.Children.Add(Divider(7));
        box.Children.Add(MenuItem("\uE790", T("Theme"), MoreThemes, T(Palette.Theme.LabelKey)));
        box.Children.Add(MenuItem("\uE708", T("AutoNight"), ModeOptions,
            T(prefs.Str("mode") switch { "light" => "Light", "dark" => "Dark", _ => "System" })));
        box.Children.Add(Divider(7));
        Section("ChatBackground");
        var thumb = new Border { Width = 76, Height = 76, CornerRadius = new(5), Background = Paint(Wall) };
        if (Wallpaper.Background != null) thumb.Background = Wallpaper.Background;
        if (wallpaperPhoto == null && pattern != null && !prefs.Flag("plain"))
            thumb.Child = new Image { Source = pattern, Opacity = .28, Stretch = Stretch.UniformToFill };
        var choices = Stack(0, Tap(Label(T("WallpaperGallery"), 14, Link), WallpaperGallery),
            Tap(Label(T("WallpaperFile"), 14, Link), PickWallpaper));
        var preview = Row(1, thumb, choices);
        preview.ColumnSpacing = 5;
        preview.Margin = new(22, 5, 12, 10);
        box.Children.Add(preview);
        if (Wide) Toggle("leftAlign", "LeftAlign");
        box.Children.Add(Divider(7));
        Section("QuickActions");
        box.Children.Add(MenuItem(RailAction.Icon, T(RailAction.Label), QuickActionSettings, "›"));
        var hint = Label(T("QuickActionsHint"), 13, Soft, wrap: true);
        box.Children.Add(Box(hint, Field, 0, 21, 9));
        Section("Messages");
        var value = Label(MessageSize.ToString(), 14, Link);
        var sampleText = Label(T("PreviewIn"), MessageSize, Ink, wrap: true);
        var bubble = Box(sampleText, Paper, 13, 12, 7);
        bubble.HorizontalAlignment = HorizontalAlignment.Left;
        var previewBox = Box(bubble, Wall, 9, 12, 12);
        previewBox.Margin = new(20, 0, 20, 6);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(previewBox, T("ChatPreview"));
        box.Children.Add(previewBox);
        var slider = new Slider { Minimum = 12, Maximum = 22, StepFrequency = 1, Value = MessageSize };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(slider, T("MessageSize"));
        slider.ValueChanged += (_, e) =>
        {
            int size = (int)e.NewValue;
            if (size == MessageSize) return;
            prefs["messageSize"] = size;
            value.Text = size.ToString();
            sampleText.FontSize = size;
            if (Room != null) DrawMessages();
            _ = Run(() => Device.Save("preferences", prefs.ToJsonString()));
        };
        var sizeRow = Row(1, Label(T("MessageSize"), 14), slider, value);
        sizeRow.ColumnSpacing = 14;
        sizeRow.Margin = new(22, 0, 22, 6);
        box.Children.Add(sizeRow);
        if (!OperatingSystem.IsAndroid())
        {
            foreach (bool ctrl in new[] { false, true })
            {
                var choice = new RadioButton
                {
                    Content = Label(T(ctrl ? "SendCtrlEnter" : "SendEnter"), 14, wrap: true),
                    GroupName = "sendShortcut",
                    IsChecked = prefs.Flag("ctrlSend") == ctrl,
                    Margin = new(20, 0, 12, 0)
                };
                choice.Click += async (_, _) =>
                {
                    prefs["ctrlSend"] = ctrl;
                    await Run(() => Device.Save("preferences", prefs.ToJsonString()));
                };
                box.Children.Add(choice);
            }
        }
        if (chatActions) Toggle("silentSend", "SendSilent");
        if (messageLibrary)
        {
            foreach (bool react in new[] { false, true })
            {
                var action = new RadioButton
                {
                    Content = Label(T(react ? "ReactOnDouble" : "ReplyOnDouble"), 14, wrap: true),
                    GroupName = "doubleTap", IsChecked = react == prefs.Flag("doubleReact"),
                    Margin = new(20, 0, 12, 0)
                };
                action.Click += async (_, _) =>
                {
                    prefs["doubleReact"] = react;
                    prefs["doubleReply"] = !react;
                    await Run(() => Device.Save("preferences", prefs.ToJsonString()));
                };
                box.Children.Add(action);
            }
            box.Children.Add(MenuItem("\uE899", T("QuickReaction"), ReactionSettings, QuickReaction));
        }
        else Toggle("doubleReply", "DoubleReply");
        if (!OperatingSystem.IsAndroid())
        {
            Toggle("hideReply", "ReplyButton", true);
            if (messageLibrary) Toggle("hideReact", "ReactButton", true);
        }
        Toggle("smallEmoji", "LargeEmoji", true);
        Toggle("showTabs", "ShowTabs");
        box.Children.Add(MenuItem("\uE899", T("StickerSettings"), StickerSettings));
        if (!OperatingSystem.IsAndroid()) box.Children.Add(MenuItem("\uE765", T("Keyboard"), KeyboardHelp));
        box.Children.Add(Divider(7));
        box.Children.Add(MenuItem("\uE8B7", T("ChatFolders"), Folders));
        if (chatActions) box.Children.Add(MenuItem("\uE7B8", T("ArchiveSettings"), ArchiveSettings));
        box.Children.Add(MenuItem("\uE7B8", T("Archived"), () => FilterChats("", true)));
        box.Children.Add(MenuItem("\uE72C", T("ResetAppearance"), ResetStyle));
        return Task.CompletedTask;
    }

    private Task KeyboardHelp() => KeyboardHelp(Appearance);
    private Task KeyboardHelp(Func<Task> back)
    {
        var box = SettingsPage(T("ShortcutsGestures"), back);
        HelpText(box, T("QuickActionsHint"));
        box.Children.Add(MenuItem(RailAction.Icon, T(RailAction.Label), QuickActionSettings));
        if (OperatingSystem.IsAndroid()) return Task.CompletedTask;
        box.Children.Add(Divider(7));
        void Key(string command, string key)
        {
            var row = Row(0, Label(T(command), 14, Ink, wrap: true), Box(Label(key, 13, Link), Field, 6, 8, 4));
            row.ColumnSpacing = 8;
            row.Margin = new(8, 6, 8, 6);
            box.Children.Add(row);
        }
        Key("SearchAll", "Ctrl + K");
        Key("SearchInChat", "Ctrl + F");
        Key("SavedMessages", "Ctrl + 0");
        Key("SwitchChat", "Ctrl + Tab");
        Key("EditLast", "↑");
        Key("Send", prefs.Flag("ctrlSend") ? "Ctrl + Enter" : "Enter");
        Key("Back", "Esc");
        return Task.CompletedTask;
    }

    private Task AccentPicker()
    {
        var box = Show(T("CustomAccent"), back: Appearance);
        var color = Input(T("HexColor"), "#" + Accent, 7);
        var sample = Box(Label(T("ChatPreview"), 15, "FFFFFF", true), Accent, 9, 14, 14);
        string Hex() => color.Text.Trim().TrimStart('#').ToUpperInvariant();
        var save = Primary(T("Save"), () => SaveAppearance(() => prefs["accent"] = Hex()));
        color.TextChanged += (_, _) =>
        {
            string hex = Hex();
            save.IsEnabled = hex.Length == 6 && hex.All(Uri.IsHexDigit);
            if (save.IsEnabled) sample.Background = Paint(hex);
        };
        box.Children.Add(sample);
        box.Children.Add(color);
        box.Children.Add(Label(T("HexColor"), 13, Soft, wrap: true));
        box.Children.Add(save);
        box.Children.Add(MenuItem("\uE72C", T("ResetZoom"), () => SaveAppearance(() => prefs.Remove("accent"))));
        return Task.CompletedTask;
    }

    private Task MoreThemes()
    {
        var list = SettingsPage(T("Theme"), Appearance);
        foreach (var theme in ChatTheme.All)
            list.Children.Add(MenuItem("\uE790", T(theme.LabelKey), () => SaveAppearance(() =>
            {
                prefs["theme"] = theme.Id;
                ClearOverrides();
            }), theme == Palette.Theme ? "✓" : ""));
        return Task.CompletedTask;
    }

    private Task ModeOptions()
    {
        var list = Show(T("ThemeMode"), back: Appearance, dense: true);
        foreach (var (id, label) in new[] { ("", "System"), ("light", "Light"), ("dark", "Dark") })
            list.Children.Add(MenuItem("\uE708", T(label), () => SaveAppearance(() => prefs["mode"] = id),
                prefs.Str("mode") == id ? "✓" : ""));
        return Task.CompletedTask;
    }

    private Task ResetStyle() => Ask(T("ResetAppearance") + "?", async () =>
    {
        await SetPhoto(null);
        await SaveAppearance(() =>
        {
            ClearOverrides();
            foreach (string key in new[] { "theme", "mode", "messageSize", "plain", "leftAlign" }) prefs.Remove(key);
        });
    });

    private Task WallpaperGallery()
    {
        var box = Show(T("ChatBackground"), back: Appearance, settingsLayout: true);
        foreach (var theme in ChatTheme.All)
        {
            string color = theme.Colors(Dark).Wall;
            var panel = Box(Stack(5, PreviewLine(T("PreviewIn"), Paper, false),
                PreviewLine(T("PreviewOut"), Palette.Colors.Outgoing, true)), color, 9, 12, 10);
            box.Children.Add(Tap(Stack(3, panel, Label(T(theme.LabelKey), 13, Link)), async () =>
            {
                await SetPhoto(null);
                await SaveAppearance(() =>
                {
                    prefs[Dark ? "nightWall" : "wall"] = color;
                    prefs.Remove("plain");
                });
            }, 0, 3));
        }
        box.Children.Insert(0, Option("\uE91B", T(prefs.Flag("plain") ? "ShowPattern" : "PlainBackground"), async () =>
        {
            await SetPhoto(null);
            await SaveAppearance(() => prefs["plain"] = !prefs.Flag("plain"));
        }));
        return Task.CompletedTask;
    }

    private async Task PickWallpaper()
    {
        if (await Pick() is not { } file) return;
        await SetPhoto(PrepareWall(file.Data));
        await SaveAppearance(() => prefs.Remove("plain"));
    }

    private static byte[] PrepareWall(byte[] bytes)
    {
        using var encoded = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(encoded);
        if (codec == null || (long)codec.Info.Width * codec.Info.Height > 32000000)
            throw new InvalidDataException(T("InvalidWallpaper"));
        float scale = Math.Min(1, 1920f / Math.Max(codec.Info.Width, codec.Info.Height));
        var dimensions = codec.GetScaledDimensions(scale);
        using var photo = SKBitmap.Decode(codec, new SKImageInfo(dimensions.Width, dimensions.Height));
        if (photo == null) throw new InvalidDataException(T("InvalidWallpaper"));
        using var jpeg = photo.Encode(SKEncodedImageFormat.Jpeg, 85);
        if (jpeg == null) throw new InvalidDataException(T("InvalidWallpaper"));
        return jpeg.ToArray();
    }

    private async Task SetPhoto(byte[]? bytes)
    {
        var photo = bytes == null ? null : await DecodeWallpaper(bytes);
        await Device.Save("wallpaper", bytes == null ? "" : Convert.ToBase64String(bytes));
        wallpaperPhoto = photo;
    }

    private async Task LoadWallpaper()
    {
        var data = await Device.Read("wallpaper");
        try { wallpaperPhoto = data.Length == 0 ? null : await DecodeWallpaper(Convert.FromBase64String(data)); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { wallpaperPhoto = null; }
    }

    private static async Task<BitmapImage> DecodeWallpaper(byte[] data)
    {
        using var stream = new MemoryStream(data);
        var photo = new BitmapImage();
        await photo.SetSourceAsync(stream.AsRandomAccessStream());
        return photo;
    }
}
