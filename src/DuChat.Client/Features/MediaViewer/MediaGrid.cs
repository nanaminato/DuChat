namespace DuChat.Client;

public sealed partial class MainPage
{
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
                tile.Loaded += (_, _) => _ = Picture(tile, MessagePath(msg) + "/attachment");
                var button = Tap(tile, () => ViewMedia(items, msg), 0, 0, radius: 2);
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, msg["attachment"].Str("name"));
                ToolTipService.SetToolTip(button, msg.Stamp());
                Grid.SetColumn(button, row.Children.Count);
                row.Children.Add(button);
            }
            panel.Children.Add(row);
        }
    }
}
