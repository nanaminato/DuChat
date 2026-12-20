namespace DuChat.Client;

public sealed partial class MainPage
{
    private Func<Task>? sheetBack;
    private bool drawer, settingsSheet;
    private StackPanel? settingsHome;
    private ScrollViewer? sheetScroll;

    private void ResizeSheet()
    {
        if (popupPoint != null) { PositionPopup(); return; }
        bool dialog = signedIn && !drawer;
        bool floating = dialog && UiWidth >= (settingsSheet ? 600 : 520) && UiHeight >= 480;
        double width = drawer ? 272 : dialog ? 394 : Sheet.HorizontalAlignment == HorizontalAlignment.Left ? 340 : 440;
        Sheet.MaxWidth = dialog && !floating ? double.PositiveInfinity : 440;
        Sheet.Width = Math.Min(UiWidth, dialog && !floating ? UiWidth : width);
        Sheet.VerticalAlignment = floating ? VerticalAlignment.Center : VerticalAlignment.Stretch;
        Sheet.MaxHeight = floating ? Math.Min(754, UiHeight - (settingsSheet ? 48 : 62)) : double.PositiveInfinity;
        Sheet.Height = settingsSheet && floating ? Sheet.MaxHeight : double.NaN;
        Sheet.CornerRadius = new(floating ? 9 : 0);
    }

    private StackPanel SettingsPage(string title, Func<Task>? back, params Button[] tools) =>
        Show(title, back: back, dense: true, settingsLayout: true, tools: tools);

    private StackPanel Show(string title, bool left = false, Func<Task>? back = null, bool dense = false,
        bool settingsLayout = false, UIElement? searchField = null, UIElement? footer = null,
        params Button[] tools)
    {
#if !__WASM__
        discoveryList = null;
#endif
        StopAudio();
        ResetPopup();
        choosingLanguage = renderingAppearance = drawer = false;
        settingsHome = null;
        settingsSheet = settingsLayout;
        sheetBack = back;
        Sheet.Children.Clear();
        Sheet.HorizontalAlignment = signedIn ? HorizontalAlignment.Center : left ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        Sheet.Background = Paint(Paper);
        Scrim.Background = Paint(signedIn ? "80000000" : "500D2033");
        ResizeSheet();
        var label = Label(title, signedIn ? 16 : 20, Ink, true);
        var actions = Across(0);
        foreach (var tool in tools) actions.Children.Add(tool);
        if (footer == null) actions.Children.Add(Icon("\uE711", T("Close"), Close));
        var bar = back == null ? Row(0, label, actions) : Row(1, Icon("\uE72B", T("Back"), back), label, actions);
        bar.ColumnSpacing = 12;
        bar.Margin = new(back == null ? 22 : 8, 8, 8, 8);
        var list = Stack(dense ? 0 : 6);
        list.Margin = dense ? new(0, 0, 0, 10) : new(14, 4, 14, 26);
        sheetScroll = Scroll(list);
        var header = Stack(0, bar);
        if (searchField != null) header.Children.Add(searchField);
        header.Children.Add(new Grid { Height = 1, Background = Paint(Line) });
        var content = footer == null ? Column(1, header, sheetScroll) : Column(1, header, sheetScroll, footer);
        Sheet.Children.Add(content);
        Overlay.Visibility = Visibility.Visible;
        if (settingsSheet && !prefs.Flag("powerSave") && !prefs.Flag("reduceMotion"))
            FadeSettings(content);
        return list;
    }

    private Task Close()
    {
        StopAudio();
        ResetPopup();
        settingsHome = null;
        settingsSheet = drawer = false;
        Sheet.Height = double.NaN;
        sheetBack = null;
        sheetScroll = null;
        choosingLanguage = renderingAppearance = false;
#if !__WASM__
        discoveryList = null;
#endif
        Overlay.Visibility = Visibility.Collapsed;
        Sheet.Children.Clear();
        return Task.CompletedTask;
    }

    private Task Ask(string title, Func<Task> action)
    {
        var box = Show(T("ConfirmTitle"));
        box.Children.Add(Label(title, 16, wrap: true));
        box.Children.Add(Primary(T("Confirm"), async () => { await Close(); await action(); }, true));
        box.Children.Add(Option("\uE711", T("Cancel"), Close));
        return Task.CompletedTask;
    }
}
