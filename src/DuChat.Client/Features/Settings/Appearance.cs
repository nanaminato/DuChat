namespace DuChat.Client;

public sealed partial class MainPage
{
    private bool renderingAppearance;
    private bool choosingLanguage;

    private async Task SaveAppearance(Action change)
    {
        var offset = sheetScroll?.VerticalOffset ?? 0;
        change();
        prefs.Remove("english");
        ApplyTheme();
        if (!signedIn) refreshLogin?.Invoke();
        if (choosingLanguage) await ChooseLanguage();
        else await Appearance();
        if (sheetScroll is { } scroll && offset > 0)
            DispatcherQueue.TryEnqueue(() =>
            {
                if (sheetScroll != scroll) return;
                scroll.UpdateLayout();
                scroll.ChangeView(null, offset, null, true);
            });
        await Device.Save("preferences", prefs.ToJsonString());
    }

    private Task LanguageSettings()
    {
        var box = SettingsPage(T("Language"), Settings);
        choosingLanguage = true;
        var query = Input(T("LanguageSearch"));
        query.Margin = new(18, 9, 18, 9);
        query.CornerRadius = new(19);
        box.Children.Add(query);
        var list = Stack(0);
        box.Children.Add(list);
        void Filter()
        {
            list.Children.Clear();
            string term = query.Text.Trim();
            void LanguageRow(string code, string name, string subtitle)
            {
                if (!(code + " " + name + " " + subtitle).Contains(term, StringComparison.OrdinalIgnoreCase)) return;
                bool selected = prefs.Str("locale") == code;
                var mark = Glyph(selected ? "\uE73E" : "", Link, 17);
                var row = Row(0, Stack(1, Label(name, 15, selected ? Link : Ink, selected), Label(subtitle, 13, Soft)), mark);
                list.Children.Add(Tap(row, () => SaveAppearance(() => prefs["locale"] = code), 22, 8, radius: 0));
            }
            LanguageRow("system", T("FollowSystem"), Languages.First(x => x.Id == Resolve(Device.LanguageTag)).Name);
            foreach (var language in Languages)
            {
                var culture = System.Globalization.CultureInfo.GetCultureInfo(language.Id);
                LanguageRow(language.Id, language.Name, culture.EnglishName);
            }
            if (list.Children.Count == 0) list.Children.Add(Head(T("NoMatches")));
        }
        query.TextChanged += (_, _) => Filter();
        Filter();
        return Task.CompletedTask;
    }

    private Task ChooseLanguage()
    {
        if (signedIn) return LanguageSettings();
        var box = Show(T("Language"), back: Appearance);
        choosingLanguage = true;
        var preference = prefs.Str("locale");
        void AddLanguage(string id, string title, string? note = null)
        {
            var selectedLanguage = id == preference;
            var caption = Stack(2, Label(title, 16, selectedLanguage ? Link : Ink, selectedLanguage, true));
            if (note != null) caption.Children.Add(Label(note, 13, Soft));
            var item = Row(0, caption, Glyph(selectedLanguage ? "\uE73E" : "\uECCA", selectedLanguage ? Link : Soft, 17));
            item.ColumnSpacing = 12;
            box.Children.Add(Tap(item, () => SaveAppearance(() => prefs["locale"] = id),
                15, 13, selectedLanguage ? Field : Paper, 14));
        }
        AddLanguage("system", T("FollowSystem"), Languages.First(x => x.Id == Resolve(Device.LanguageTag)).Name);
        foreach (var language in Languages) AddLanguage(language.Id, language.Name);
        box.Children.Add(Primary(T("Confirm"), signedIn ? Settings : Appearance));
        return Task.CompletedTask;
    }

    private static Border PreviewLine(string text, string color, bool own)
    {
        var bubble = Box(Label(text, 14, Ink, wrap: true), color, 14, 12, 7);
        bubble.HorizontalAlignment = own ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        bubble.CornerRadius = own ? new(14,14,3,14) : new(14,14,14,3);
        return bubble;
    }

    private Task Appearance()
    {
        if (signedIn) return ChatSettings();
        var box = Show(T("AppearanceAndLanguage"));
        renderingAppearance = true;
        var language = Row(1, Glyph("\uE774", Link), Label(T("Language"), 15, Ink, true),
            Label(LanguageName, 14, Link), Glyph("\uE76C", Soft, 14));
        language.ColumnSpacing = 12;
        box.Children.Add(Tap(language, ChooseLanguage, 14, 12, Field, 12));

        var sample = Stack(6, PreviewLine(T("PreviewIn"), Paper, false),
            PreviewLine(T("PreviewOut"), Palette.Colors.Outgoing, true));
        var samplePanel = Box(sample, Wall, 18, 14, 12);
        box.Children.Add(samplePanel);
        var modes = new Grid { ColumnSpacing = 4 };
        foreach (var (key, caption) in new[] { ("", T("System")), ("light", T("Light")), ("dark", T("Dark")) })
        {
            var activeMode = prefs.Str("mode") == key;
            var text = Label(caption, 14, activeMode ? "FFFFFF" : Ink, activeMode);
            text.HorizontalAlignment = HorizontalAlignment.Center;
            var button = Tap(text, () => SaveAppearance(() => prefs["mode"] = key),
                3, 9, activeMode ? Accent : Field, 12);
            Grid.SetColumn(button, modes.ColumnDefinitions.Count);
            modes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            modes.Children.Add(button);
        }
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(modes, T("ThemeMode"));
        box.Children.Add(modes);
        box.Children.Add(Head(T("Theme")));
        var themes = new Grid { ColumnSpacing = 5 };
        foreach (var theme in ChatTheme.All)
        {
            var colors = theme.Colors(Dark);
            bool chosen = theme == Palette.Theme;
            var left = Box(new Grid { Width = 23, Height = 9 }, colors.Paper, 5);
            var right = Box(new Grid { Width = 28, Height = 9 }, theme.Accent, 5);
            left.HorizontalAlignment = HorizontalAlignment.Left;
            right.HorizontalAlignment = HorizontalAlignment.Right;
            var miniature = Box(Stack(6, left, right), colors.Wall, 12, 6, 10);
            miniature.BorderThickness = new(2);
            miniature.BorderBrush = Paint(chosen ? Accent : colors.Wall);
            var label = Label(T(theme.LabelKey), 12, chosen ? Link : Soft, chosen);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            var button = Tap(Stack(4, miniature, label), () => SaveAppearance(() =>
            {
                prefs["theme"] = theme.Id;
                ClearOverrides();
            }), 0, 1);
            Grid.SetColumn(button, themes.ColumnDefinitions.Count);
            themes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            themes.Children.Add(button);
        }
        box.Children.Add(themes);

        void Swatches(string key, string selectedColor, string caption, Func<ChatTheme,string> get)
        {
            var row = Across(10);
            row.HorizontalAlignment = HorizontalAlignment.Center;
            foreach (var theme in ChatTheme.All)
            {
                string color = get(theme);
                bool selectedColorIsThis = color == selectedColor;
                var button = Icon(selectedColorIsThis ? "\uE73E" : "\uE790", caption + " · " + T(theme.LabelKey),
                    () => SaveAppearance(() => prefs[key] = color), key == "wall" ? "303948" : "FFFFFF", color, 36);
                row.Children.Add(button);
            }
            box.Children.Add(Head(caption));
            box.Children.Add(row);
        }
        Swatches("accent", Accent, T("Accent"), t => t.Accent);
        Swatches(Dark ? "nightWall" : "wall", Wall, T("ChatBackground"), t => t.Colors(Dark).Wall);
        box.Children.Add(Option("\uE91B", prefs.Flag("plain") ? T("ShowPattern") : T("PlainBackground"),
            () => SaveAppearance(() => prefs["plain"] = !prefs.Flag("plain"))));
        box.Children.Add(Option("\uE72C", T("ResetAppearance"), () => SaveAppearance(() =>
        {
            ClearOverrides();
            prefs.Remove("mode");
            prefs.Remove("plain");
            prefs.Remove("theme");
        })));
        return Task.CompletedTask;
    }

    private void ClearOverrides()
    {
        prefs.Remove("wall");
        prefs.Remove("nightWall");
        prefs.Remove("accent");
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
}
