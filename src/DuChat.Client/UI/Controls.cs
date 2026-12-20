namespace DuChat.Client;

public sealed partial class MainPage
{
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

    private static Grid Divider(double height = 1) => new()
    {
        Height = height, Background = Paint(height == 1 ? Line : Field), Margin = new(0, 6, 0, 6)
    };

    private Button MenuItem(string glyph, string text, Func<Task> action, string? hint = null, bool danger = false)
    {
        var color = danger ? Danger : Ink;
        var end = Label(hint ?? "", 13, Link);
        end.MaxWidth = 116;
        UIElement icon = glyph == "\uE734" ? new Microsoft.UI.Xaml.Shapes.Polygon
        {
            Points = new PointCollection { new(3, 1), new(15, 1), new(15, 17), new(9, 13), new(3, 17) },
            Stroke = Paint(color), StrokeThickness = 1.3, Width = 18, Height = 19,
            VerticalAlignment = VerticalAlignment.Center
        } : Glyph(glyph, color, 18);
        var row = Row(1, icon, Label(text, 14, color, wrap: true), end);
        row.ColumnSpacing = 17;
        var button = Tap(row, action, 21, 6, radius: 0);
        button.MinHeight = Wide ? 40 : 48;
        return button;
    }

    private static ScrollViewer HorizontalScroll(UIElement content) => new()
    {
        Content = content,
        HorizontalScrollMode = ScrollMode.Enabled,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
        VerticalScrollMode = ScrollMode.Disabled,
        VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
    };
}
