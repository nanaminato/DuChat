using Microsoft.UI.Text;
using Windows.UI;

namespace DuChat.Client;

internal static class Palette
{
    public const string FontPath = "ms-appx:///Assets/Fonts/NotoSansSC.ttf";
    public static readonly FontFamily Face = new(FontPath);
    public static bool Dark, English;
    public static string Accent = "2996D4";
    public static string T(string cn, string en) => English ? en : cn;
    public static string Paper => Dark ? "172533" : "FFFFFF";
    public static string Ink => Dark ? "F0F6FC" : "182B3B";
    public static string Soft => Dark ? "9CAFC0" : "73889A";
    public static string Field => Dark ? "233648" : "F0F4F7";
    public static string Line => Dark ? "283949" : "E3EBF0";
    public static string Link => Dark ? "70C7FF" : "147EBB";
    public static string Danger => Dark ? "FF918C" : "CF4343";
    public static SolidColorBrush Paint(string rgb)
    {
        uint value = Convert.ToUInt32(rgb, 16);
        return new(Color.FromArgb(rgb.Length == 8 ? (byte)(value >> 24) : (byte)255,
            (byte)(value >> 16), (byte)(value >> 8), (byte)value));
    }

    public static TextBlock Label(string text, double size = 15, string? color = null, bool bold = false, bool wrap = false) =>
        new()
        {
            Text = text,
            FontFamily = Face,
            FontSize = size,
            Foreground = Paint(color ?? Ink),
            FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
    public static FontIcon Glyph(string code, string? color = null, double size = 19) =>
        new() { Glyph = code, FontSize = size, Foreground = Paint(color ?? Soft) };
    public static StackPanel Stack(double gap, params UIElement[] items)
    {
        var stack = new StackPanel { Spacing = gap };
        foreach (var item in items) stack.Children.Add(item);
        return stack;
    }
    public static StackPanel Across(double gap, params UIElement[] items)
    {
        var stack = Stack(gap, items);
        stack.Orientation = Orientation.Horizontal;
        return stack;
    }
    public static Grid Split(bool vertical, int flex, params UIElement[] items)
    {
        var grid = new Grid();
        for (int i = 0; i < items.Length; i++)
        {
            var length = i == flex ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
            if (vertical)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = length });
                Grid.SetRow((FrameworkElement)items[i], i);
            }
            else
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = length });
                Grid.SetColumn((FrameworkElement)items[i], i);
            }
            grid.Children.Add(items[i]);
        }
        return grid;
    }
    public static Grid Row(int flex, params UIElement[] items) => Split(false, flex, items);
    public static Grid Column(int flex, params UIElement[] items) => Split(true, flex, items);
    public static Border Box(UIElement child, string bg, double radius = 0, double x = 0, double y = 0) =>
        new() { Background = Paint(bg), CornerRadius = new(radius), Padding = new(x, y, x, y), Child = child };
    public static ScrollViewer Scroll(UIElement element) => new()
    {
        Content = element,
        HorizontalScrollMode = ScrollMode.Disabled,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalContentAlignment = HorizontalAlignment.Stretch
    };
    public static TextBox Input(string hint, string value = "", int max = 100) => new()
    {
        PlaceholderText = hint,
        Text = value,
        MaxLength = max,
        MinHeight = 42,
        FontFamily = Face,
        FontSize = 15,
        Background = Paint(Field),
        Foreground = Paint(Ink),
        BorderThickness = new(0),
        CornerRadius = new(12),
        Padding = new(12, 9, 12, 9),
        VerticalContentAlignment = VerticalAlignment.Center
    };
    public static PasswordBox Secret(string hint) => new()
    {
        PlaceholderText = hint,
        MaxLength = 128,
        MinHeight = 44,
        FontFamily = Face,
        Background = Paint(Field),
        BorderThickness = new(0),
        CornerRadius = new(12),
        Padding = new(12, 9, 12, 9)
    };
    public static CheckBox Check(string title, bool value) => new()
    { Content = Label(title, 14, wrap: true), IsChecked = value, HorizontalAlignment = HorizontalAlignment.Stretch };

    public static Border Initial(string title, double size, string? icon = null)
    {
        string[] colors = ["529BD9", "E3865B", "9081DC", "41B39A", "DE759B", "56AEBE", "C59B47"];
        var text = title.Length == 0 ? "D" : System.Globalization.StringInfo.GetNextTextElement(title).ToUpperInvariant();
        FrameworkElement child = icon == null ? Label(text, size * .42, "FFFFFF", true) : Glyph(icon, "FFFFFF", size * .46);
        child.HorizontalAlignment = HorizontalAlignment.Center;
        var avatar = Box(child, icon == null ? colors[title.Aggregate(0, (n, c) => (n * 31 + c) % colors.Length)] : Accent, size / 2);
        avatar.Width = avatar.Height = size;
        avatar.VerticalAlignment = VerticalAlignment.Center;
        return avatar;
    }
}
