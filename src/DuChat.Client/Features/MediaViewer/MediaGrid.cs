namespace DuChat.Client;

public sealed partial class MainPage
{
    private Grid VideoPoster(JsonObject msg, bool load)
    {
        var picture = Box(Glyph("\uE91B", "7691A3", 22), "384F68", 10);
        if (load) picture.Loaded += (_, _) => _ = Picture(picture, MessagePath(msg) + "/thumbnail");
        var play = Box(Glyph("\uE768", "FFFFFF", 18), "99091420", 24);
        play.Width = play.Height = 38;
        play.HorizontalAlignment = HorizontalAlignment.Center;
        play.VerticalAlignment = VerticalAlignment.Center;
        return new Grid { Children = { picture, play } };
    }

    private void AddPhotoGrid(StackPanel panel, List<JsonObject> items, bool rail)
    {
        var width = rail ? Sidebar.Width.Value : Inspector.Visibility == Visibility.Visible && Wide ? Inspector.Width : Sheet.Width;
        var edge = Math.Clamp((width - 12) / 3, 58, 146);
        foreach (var chunk in items.Chunk(3))
        {
            var row = new Grid { ColumnSpacing = 3, Margin = new(3, 0, 3, 3) };
            for (int i = 0; i < 3; i++) row.ColumnDefinitions.Add(new ColumnDefinition());
            foreach (var msg in chunk)
            {
                var tile = Box(Glyph("\uE91B"), Field, 2);
                tile.Height = edge;
                if (IsVisual(msg)) tile.Loaded += (_, _) => _ = Picture(tile, MessagePath(msg) + "/thumbnail");
                var button = Tap(tile, () => IsVisual(msg) ? ViewMedia(items, msg) : Download(msg), 0, 0, radius: 2);
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, msg["attachment"].Str("name"));
                ToolTipService.SetToolTip(button, msg.Stamp());
                Grid.SetColumn(button, row.Children.Count);
                row.Children.Add(button);
            }
            panel.Children.Add(row);
        }
    }
}
