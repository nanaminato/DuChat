namespace DuChat.Client;

public sealed partial class MainPage
{
    private int alert;
    private async void Toast(string message)
    {
        var serial = ++alert;
        Notice.Text = message;
        Banner.Visibility = Visibility.Visible;
        await Task.Delay(3200);
        if (serial == alert) Banner.Visibility = Visibility.Collapsed;
    }

    private async Task Run(Func<Task> action)
    {
        var source = api;
        try { await action(); }
        catch (RequestError ex) when (source == api || !signedIn)
        {
            if (ex.Status == 401 && signedIn) { await Reset(); Toast(T("SessionExpired")); return; }
            Toast(ErrorMessage(ex));
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            if (source == api || !signedIn) Toast(ex is HttpRequestException or TaskCanceledException
                ? T("CheckYourConnectionAndServer")
                : ex is FormatException ? T("InvalidServerAddress")
                : ex is InvalidDataException ? ex.Message : T("PleaseTryAgain") + " · " + ex.GetType().Name);
        }
    }
    private Button Tap(UIElement child, Func<Task> action, double x = 10, double y = 8, string bg = "00000000", double radius = 10)
    {
        var b = new Button
        {
            Content = child,
            Background = Paint(bg),
            Padding = new(x, y, x, y),
            BorderThickness = new(0),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            CornerRadius = new(radius),
            MinWidth = 0,
            MinHeight = 0,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        if (bg != "00000000")
        {
            b.Resources["ButtonBackgroundPointerOver"] = Paint(bg);
            b.Resources["ButtonBackgroundPressed"] = Paint(bg);
            b.PointerEntered += (_, _) => b.Opacity = .88;
            b.PointerExited += (_, _) => b.Opacity = 1;
        }
        bool busy = false;
        b.Click += async (_, _) =>
        {
            if (busy) return;
            busy = true;
            try { await Run(action); }
            finally { busy = false; }
        };
        return b;
    }
    private Button Icon(string glyph, string hint, Func<Task> action, string? color = null, string? bg = null, double size = 40)
    {
        var b = Tap(Glyph(glyph, color), action, 0, 0, bg ?? "00000000", size / 2);
        b.Width = b.Height = size;
        if (OperatingSystem.IsWindows())
        {
            // Uno can position the system focus ring before the header has been arranged.
            // Draw it on the button so it follows layout without moving the glyph.
            b.UseSystemFocusVisuals = false;
            b.BorderThickness = new(2);
            b.BorderBrush = Paint("00000000");
            b.GotFocus += (_, _) => b.BorderBrush = Paint(b.FocusState == FocusState.Keyboard
                ? bg == null ? Link : "FFFFFF"
                : "00000000");
            b.LostFocus += (_, _) => b.BorderBrush = Paint("00000000");
        }
        b.HorizontalContentAlignment = HorizontalAlignment.Center;
        b.VerticalAlignment = VerticalAlignment.Center;
        ToolTipService.SetToolTip(b, hint);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, hint);
        return b;
    }
    private Button Primary(string title, Func<Task> action, bool danger = false)
    {
        var b = Tap(Label(title, 15, "FFFFFF", true), action, 16, 11, danger ? Danger : Accent, 14);
        b.HorizontalContentAlignment = HorizontalAlignment.Center;
        return b;
    }
    private Button Option(string icon, string title, Func<Task> action, string? caption = null, bool danger = false)
    {
        var g = Glyph(icon, danger ? Danger : Link);
        g.Width = 36;
        g.Margin = new(0, 0, 12, 0);
        var body = Stack(3, Label(title, 15, danger ? Danger : Ink, wrap: true));
        if (!string.IsNullOrWhiteSpace(caption)) body.Children.Add(Label(caption, 13, Soft, wrap: true));
        return Tap(Row(1, g, body), action, 6, 10);
    }
    private TextBlock Head(string text)
    {
        var title = Label(text, 13, Link, true, true);
        title.Margin = new(10, 14, 0, 2);
        return title;
    }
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
