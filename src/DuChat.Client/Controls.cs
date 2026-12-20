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
            if (ex.Status == 401 && signedIn) { await Reset(); Toast(T("登录已失效，请重新登录", "Session expired")); return; }
            Toast(ex.Message.Length > 0 ? ex.Message : ex.Status switch
            {
                401 => T("账号或密码错误", "Invalid username or password"),
                403 => T("无权操作、邀请码错误或会话受限", "Access denied or invalid invite"),
                404 => T("内容不存在或已不可用", "Content unavailable"),
                409 => T("操作冲突，请刷新后重试", "Conflict, please refresh"),
                _ => T("请求失败 ", "Request failed ") + ex.Status
            });
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            if (source == api || !signedIn) Toast(ex is HttpRequestException or TaskCanceledException
                ? T("连接失败，请检查服务器和网络", "Check your connection and server")
                : ex is FormatException ? T("请填写有效的服务器地址", "Invalid server address")
                : ex is InvalidDataException ? ex.Message : T("操作失败，请重试", "Please try again") + " · " + ex.GetType().Name);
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
    private StackPanel Show(string title, bool left = false)
    {
        Sheet.Children.Clear();
        Sheet.Width = Math.Min(Math.Max(ActualWidth, 280), left ? 340 : 440);
        Sheet.HorizontalAlignment = left ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        Sheet.Background = Paint(Paper);
        var bar = Row(0, Label(title, 20, Ink, true), Icon("\uE711", T("关闭", "Close"), Close));
        bar.Margin = new(22, 12, 12, 8);
        var list = Stack(6);
        list.Margin = new(14, 4, 14, 26);
        Sheet.Children.Add(Column(1, bar, Scroll(list)));
        Overlay.Visibility = Visibility.Visible;
        return list;
    }
    private Task Close()
    {
        Overlay.Visibility = Visibility.Collapsed;
        Sheet.Children.Clear();
        return Task.CompletedTask;
    }
    private Task Ask(string title, Func<Task> action)
    {
        var box = Show(T("请确认", "Confirm"));
        box.Children.Add(Label(title, 16, wrap: true));
        box.Children.Add(Primary(T("确定", "Confirm"), async () => { await Close(); await action(); }, true));
        box.Children.Add(Option("\uE711", T("取消", "Cancel"), Close));
        return Task.CompletedTask;
    }
}
