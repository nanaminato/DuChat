namespace DuChat.Client;

public sealed partial class MainPage
{
    private readonly List<string> recentEmoji = [];
    private static readonly (string Label, string Mark, string Items)[] EmojiGroups =
    [
        ("RecentEmoji", "🕘", "😀 😄 😂 😊 😍 🥰 👍 👏 🙏 💪 👌 👋 ❤️ 🎉 🔥 ☕ 🌟 🎁 🤔 😎 😭 🌹 💯 ✅"),
        ("Faces", "😀", "😀 😃 😄 😁 😆 😅 😂 🤣 😊 😇 🙂 🙃 😉 😌 😍 🥰 😘 😋 😛 😜 🤪 🤗 🤔 🤭 😎 🥳 😴 😮 😱 😭 😢 😤 😡 😳 🥺 🤩"),
        ("Gestures", "👍", "👍 👎 👏 🙌 💪 🤝 👋 ✋ 👌 🤞 🤟 🤙 👈 👉 👆 👇 ✌ 🙏 ❤️ 🧡 💛 💚 💙 💜 💔 💕 💖 💯 🔥 🎉 🎁 🌟 💡 👀 ✅ ❌"),
        ("NatureEmoji", "🐱", "🐶 🐱 🐭 🐹 🐰 🦊 🐻 🐼 🐨 🐯 🦁 🐮 🐷 🐸 🐵 🐣 🐧 🦆 🦋 🐝 🐢 🐬 🐳 🐟 🌹 🌻 🌸 🌲 🌴 🌵 🍀 🍂 🌈 🌙 🌞 ❄"),
        ("FoodEmoji", "🍎", "🍏 🍎 🍐 🍊 🍋 🍌 🍉 🍇 🍓 🍈 🍒 🍑 🍍 🥝 🍅 🥑 🍆 🥕 🍞 🍔 🍟 🍕 🍣 🍜 🍙 🍳 🍦 🍰 🎂 🍪 🍫 🍿 ☕ 🍵 🥛 🍹"),
        ("TravelEmoji", "🚗", "🚗 🚕 🚌 🚎 🚓 🚑 🚲 🛵 🚀 🚁 🚂 🚄 ✈ 🚢 ⛵ 🏠 🏫 🏢 🏰 🗼 🗽 🎡 🎢 ⛺ ⚽ 🏀 🏈 ⚾ 🎾 🏆 🏅 🎲 🎨 🎮 📷 💻")
    ];

    private static readonly HashSet<string> SingleEmoji = EmojiGroups.SelectMany(group => group.Items.Split(' ')).ToHashSet();

    private static FrameworkElement EmojiMark(string symbol, double size, string? tint = null)
    {
        FrameworkElement mark = symbol == "❤️" ? Glyph("\uEB52", "EF414B", size) : Label(symbol, size, tint);
        mark.HorizontalAlignment = HorizontalAlignment.Center;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(mark, symbol);
        return mark;
    }

    private void OpenEmoji(Grid panel, TextBox field, int group = 0)
    {
        panel.Children.Clear();
        panel.Visibility = Visibility.Visible;
        var category = EmojiGroups[group];
        var caption = Label(T(category.Label), 13, Soft, true);
        caption.Margin = new(12, 6, 0, 2);
        var rows = Stack(0);
        var categories = new Grid();
        var choices = Column(1, caption, Scroll(rows), new Grid { Height = 1, Background = Paint(Line) }, categories);
        choices.Height = Math.Clamp(UiHeight * .35, 145, 242);
        choices.MaxWidth = 342;
        choices.HorizontalAlignment = Wide ? HorizontalAlignment.Right : HorizontalAlignment.Center;
        choices.Width = Math.Min(342, Math.Max(180, ChatWidth - (Wide ? 38 : 14)));
        panel.Children.Add(choices);
        void Add(Grid line, FrameworkElement item)
        {
            Grid.SetColumn(item, line.ColumnDefinitions.Count);
            line.ColumnDefinitions.Add(new ColumnDefinition());
            line.Children.Add(item);
        }
        for (int i = 0; i < EmojiGroups.Length; i++)
        {
            int index = i;
            var tab = Tap(EmojiMark(EmojiGroups[i].Mark, 19), () =>
            {
                OpenEmoji(panel, field, index);
                return Task.CompletedTask;
            }, 0, 5, index == group ? "26" + Accent : "00000000");
            ToolTipService.SetToolTip(tab, T(EmojiGroups[i].Label));
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(tab, T(EmojiGroups[i].Label));
            Add(categories, tab);
        }
        var symbols = category.Items.Split(' ');
        if (group == 0) symbols = recentEmoji.Concat(symbols).Distinct().Take(24).ToArray();
        foreach (var chunk in symbols.Chunk(6))
        {
            var strip = new Grid();
            rows.Children.Add(strip);
            foreach (string symbol in chunk)
            {
                Add(strip, Tap(EmojiMark(symbol, 22), () =>
                {
                    int at = field.SelectionStart;
                    var next = field.Text.Remove(at, field.SelectionLength).Insert(at, symbol);
                    if (next.Length <= field.MaxLength)
                    {
                        field.Text = next;
                        field.Focus(FocusState.Programmatic);
                        field.Select(at + symbol.Length, 0);
                        recentEmoji.Remove(symbol);
                        recentEmoji.Insert(0, symbol);
                        if (recentEmoji.Count > 24) recentEmoji.RemoveAt(24);
                    }
                    panel.Visibility = Visibility.Collapsed;
                    return Task.CompletedTask;
                }, 0, 5));
            }
        }
    }
}
