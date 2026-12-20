using System.Net.Http;
using System.Text;
using System.Text.Json;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI;
using BrushColor = Microsoft.UI.Xaml.Media.SolidColorBrush;

namespace DuChat.Probe;

// This demo uses a dedicated local server with an ephemeral account, never the user's normal chat database.
public sealed partial class MainPage : Page
{
    private sealed record Room(string Id, string Title, string Preview, int Latest, DateTime When);
    private sealed record Message(int Seq, string Author, string Text, DateTime When);
    private readonly HttpClient client = new() { BaseAddress = new Uri("http://127.0.0.1:5297/"), Timeout = TimeSpan.FromSeconds(8) };
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1.5) };
    private readonly List<Room> rooms = [];
    private readonly Dictionary<string, string> drafts = [];
    private readonly List<Message> messages = [];
    private Room? current;
    private bool compact, showList, polling, sending, loading;
    private int version;
    private const string Blue = "146FF1", Ink = "162E4A", Grey = "697F99";

    public MainPage()
    {
        InitializeComponent();
        client.DefaultRequestHeaders.Add("X-DuChat", "1");
        Loaded += Start;
        Unloaded += (_, _) => timer.Stop();
        timer.Tick += async (_, _) => await Sync();
    }

    private async void Start(object sender, RoutedEventArgs e)
    {
        Layout();
        if (current is null) await Connect();
        timer.Start();
    }

    private void Resize(object sender, SizeChangedEventArgs e) => Layout();

    private void Layout()
    {
        if (Chat is null || ActualWidth < 1) return;
        compact = ActualWidth < 740;
        Rail.Width = compact ? new GridLength(showList ? ActualWidth : 0) : new GridLength(ActualWidth > 1080 ? 328 : 287);
        DirectoryPane.Visibility = !compact || showList ? Visibility.Visible : Visibility.Collapsed;
        Chat.Visibility = compact && showList ? Visibility.Collapsed : Visibility.Visible;
        Back.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        Flow.Padding = compact ? new Thickness(14,12,14,14) : new Thickness(26,18,26,20);
        Composer.Padding = compact ? new Thickness(12,6,12,12) : new Thickness(22,8,22,18);
        foreach (var child in History.Children.OfType<Grid>())
            if (child.Tag is StackPanel panel) panel.MaxWidth = BubbleWidth();
    }

    private double BubbleWidth() => Math.Max(170, Math.Min(465, (ActualWidth - Rail.Width.Value) * (compact ? .75 : .72)));
    private void ShowDirectory(object sender, RoutedEventArgs e) { showList = true; Layout(); }
    private void Filter(object sender, TextChangedEventArgs e) { if (Rooms != null) ShowRooms(); }
    private async void Refresh(object sender, RoutedEventArgs e) => await Connect();

    private static BrushColor ColorOf(string hex)
    {
        var n = Convert.ToUInt32(hex, 16);
        return new BrushColor(Color.FromArgb(255, (byte)(n >> 16), (byte)(n >> 8), (byte)n));
    }

    private static readonly FontFamily ChatFont = new("ms-appx:///Assets/Fonts/NotoSansSC.ttf");
    private static TextBlock Label(string text, int size, string color, bool strong = false) => new()
    {
        FontFamily = ChatFont, Text = text, FontSize = size, Foreground = ColorOf(color),
        FontWeight = strong ? Microsoft.UI.Text.FontWeights.Bold : Microsoft.UI.Text.FontWeights.Normal,
        VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
    };

    private static Border Badge(string glyph, string tint, int size) => new()
    {
        Background = ColorOf(tint), Width = size, Height = size, CornerRadius = new CornerRadius(size * .37),
        VerticalAlignment = VerticalAlignment.Center,
        Child = new Grid { Children = { new TextBlock { FontFamily = ChatFont, Text = glyph, Foreground = ColorOf("FFFFFF"), FontSize = size > 38 ? 17 : 14, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center } } }
    };

    private static (string, string) Symbol(string title) => title switch
    {
        "周末放映室" => ("映", "2159AE"), "咖啡研究所" => ("咖", "B9764C"), "产品设计组" => ("设", "7765BF"),
        "沿途风景" => ("景", "278985"), "拾光读书会" => ("读", "4D76A0"), "周六骑行队" => ("骑", "CE6766"),
        _ => ("旧", "68748B")
    };

    private void ShowRooms()
    {
        Rooms.Children.Clear();
        foreach (var room in rooms.OrderByDescending(r => r.Title == "周末放映室").ThenByDescending(r => r.When))
        {
            if (!room.Title.Contains(Query.Text.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
            var active = room.Id == current?.Id;
            var (mark, color) = Symbol(room.Title);
            var row = new Grid { Padding = new Thickness(10,12,10,12), ColumnSpacing = 11 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(Badge(mark, color, 43));
            var details = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(details, 1);
            var title = new Grid();
            title.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            title.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            title.Children.Add(Label(room.Title, 15, active ? "105BC0" : Ink, true));
            var stamp = Label(room.Latest >= 10000 ? "10k" : room.When.ToString("HH:mm"), 11, active ? Blue : Grey);
            Grid.SetColumn(stamp, 1);
            title.Children.Add(stamp);
            details.Children.Add(title);
            details.Children.Add(Label(room.Preview, 12, active ? "4974A5" : Grey));
            row.Children.Add(details);
            var button = new Button { Style = (Style)Resources["Bare"], Padding = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Content = row, CornerRadius = new CornerRadius(15), Background = ColorOf(active ? "E6F0FF" : "FFFFFF") };
            button.Click += async (_, _) => await SelectRoom(room);
            Rooms.Children.Add(button);
        }
        Count.Text = $"会话   /   {Rooms.Children.Count}";
    }

    private static DateTime Time(JsonElement data, string key) =>
        data.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String &&
        DateTimeOffset.TryParse(value.GetString(), out var stamp) ? stamp.LocalDateTime : DateTime.Now;

    private async Task Connect()
    {
        if (loading || sending) return;
        State.Text = "连接中…";
        try
        {
            using var auth = await client.PostAsync("probe-login", new StringContent("{}", Encoding.UTF8, "application/json"));
            auth.EnsureSuccessStatusCode();
            using var result = JsonDocument.Parse(await client.GetStringAsync("api/chat/rooms"));
            rooms.Clear();
            foreach (var row in result.RootElement.EnumerateArray())
                rooms.Add(new Room(row.GetProperty("id").GetString()!, row.GetProperty("title").GetString()!,
                    row.GetProperty("preview").GetString()!, row.GetProperty("latest").GetInt32(), Time(row, "lastSent")));
            await SelectRoom(rooms.Find(r => r.Id == current?.Id) ?? rooms.First(r => r.Title == "周末放映室"));
        }
        catch (Exception ex) { Error(ex); }
    }

    private async Task SelectRoom(Room room)
    {
        if (sending) return;
        int token = ++version;
        if (current != null) drafts[current.Id] = Input.Text;
        current = room;
        Input.Text = drafts.GetValueOrDefault(room.Id, "");
        showList = false;
        Layout();
        Title.Text = room.Title;
        var (mark, tint) = Symbol(room.Title);
        Mark.Text = mark;
        Emblem.Background = ColorOf(tint);
        State.Text = "读取消息…";
        History.Children.Clear();
        Earlier.Visibility = Visibility.Collapsed;
        messages.Clear();
        loading = true;
        try
        {
            var batch = await Read(room, "");
            if (token != version) return;
            ShowRooms();
            messages.AddRange(batch);
            Day.Text = batch.Count > 0 && batch[0].When.Date != DateTime.Today ? batch[0].When.ToString("MM 月 dd 日") : "今天";
            foreach (var message in batch) History.Children.Add(Bubble(message));
            Earlier.Visibility = batch.Count > 0 && batch[0].Seq > 1 ? Visibility.Visible : Visibility.Collapsed;
            Online();
            ToEnd();
        }
        catch (Exception ex) { if (token == version) Error(ex); }
        finally { if (token == version) loading = false; }
    }

    private async Task<List<Message>> Read(Room room, string query)
    {
        using var result = JsonDocument.Parse(await client.GetStringAsync($"api/chat/rooms/{room.Id}/messages{query}"));
        return result.RootElement.EnumerateArray().Select(m => new Message(m.GetProperty("sequence").GetInt32(),
            m.GetProperty("sender").GetString()!, m.GetProperty("text").GetString()!, Time(m, "sentAt"))).ToList();
    }

    private async void Older(object sender, RoutedEventArgs e)
    {
        if (current == null || messages.Count == 0 || loading) return;
        var token = version;
        loading = true;
        try
        {
            var batch = await Read(current, "?before=" + messages[0].Seq);
            if (version != token) return;
            var offset = Feed.VerticalOffset;
            var height = Feed.ExtentHeight;
            messages.InsertRange(0, batch);
            for (int i = batch.Count - 1; i >= 0; i--) History.Children.Insert(0, Bubble(batch[i]));
            if (messages[0].Seq == 1) Earlier.Visibility = Visibility.Collapsed;
            Flow.UpdateLayout();
            Feed.ChangeView(null, offset + Feed.ExtentHeight - height, null, true);
            Online();
        }
        catch (Exception ex) { if (version == token) Error(ex); }
        finally { if (version == token) loading = false; }
    }

    private async Task Sync()
    {
        if (polling || loading || current == null || messages.Count == 0) return;
        polling = true;
        var token = version;
        try
        {
            var batch = await Read(current, "?after=" + messages[^1].Seq);
            if (token != version) return;
            var follow = Feed.ScrollableHeight - Feed.VerticalOffset < 72;
            foreach (var item in batch)
            {
                messages.Add(item);
                History.Children.Add(Bubble(item));
            }
            if (batch.Count > 0)
            {
                var latest = batch[^1];
                var index = rooms.FindIndex(r => r.Id == current.Id);
                if (index >= 0) rooms[index] = current = current with { Preview = latest.Text, Latest = latest.Seq, When = latest.When };
                ShowRooms();
                if (follow || latest.Author == "demo") ToEnd();
            }
            Online();
        }
        catch (Exception ex) { if (token == version) Error(ex); }
        finally { polling = false; }
    }

    private void Online()
    {
        State.Text = current?.Latest >= 10000 ? $"已加载 {messages.Count} / {current.Latest:N0}" : "3 位成员   ·   已同步";
        Light.Fill = ColorOf("18AD88");
    }

    private void Error(Exception ex)
    {
        State.Text = "连接异常，点右侧重试";
        Light.Fill = ColorOf("EB704D");
        Console.WriteLine(ex);
    }

    partial void SaveFrame();

    private void ToEnd()
    {
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => {
            Feed.UpdateLayout();
            Feed.ChangeView(null, Feed.ScrollableHeight, null, true);
            SaveFrame();
        });
    }

    private async void OnKey(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        e.Handled = true;
        await Post();
    }

    private async void Submit(object sender, RoutedEventArgs e) => await Post();

    private async Task Post()
    {
        if (current == null || sending || loading || string.IsNullOrWhiteSpace(Input.Text)) return;
        sending = true;
        var text = Input.Text;
        try
        {
            var body = new System.Text.Json.Nodes.JsonObject { ["clientId"] = Guid.NewGuid().ToString(), ["text"] = text }.ToJsonString();
            using var response = await client.PostAsync($"api/chat/rooms/{current.Id}/messages", new StringContent(body, Encoding.UTF8, "application/json"));
            response.EnsureSuccessStatusCode();
            if (Input.Text == text) Input.Text = "";
            await Sync();
        }
        catch (Exception ex) { Error(ex); }
        finally { sending = false; }
    }

    private Grid Bubble(Message message)
    {
        bool mine = message.Author == "demo";
        bool lin = message.Author == "lin";
        var line = new Grid();
        var group = new StackPanel { Spacing = 4, MaxWidth = BubbleWidth(),
            Margin = mine ? new Thickness(0) : new Thickness(45,0,0,0),
            HorizontalAlignment = mine ? HorizontalAlignment.Right : HorizontalAlignment.Left };
        line.Tag = group;
        if (!mine)
        {
            var avatar = Badge(lin ? "林" : "屿", lin ? "178D83" : "8C68BC", 35);
            avatar.HorizontalAlignment = HorizontalAlignment.Left;
            avatar.VerticalAlignment = VerticalAlignment.Top;
            line.Children.Add(avatar);
        }
        var meta = Label((mine ? "我    " : lin ? "林夏    " : "小屿    ") + message.When.ToString("HH:mm"), 11, Grey);
        meta.HorizontalAlignment = mine ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        group.Children.Add(meta);
        var text = Label(message.Text, 15, mine ? "FFFFFF" : Ink);
        text.TextWrapping = TextWrapping.Wrap;
        text.TextTrimming = TextTrimming.None;
        text.IsTextSelectionEnabled = true;
        var bubble = new Border {
            Background = ColorOf(mine ? Blue : "FFFFFF"), Padding = new Thickness(14,9,14,10),
            CornerRadius = mine ? new CornerRadius(16,4,16,16) : new CornerRadius(4,16,16,16),
            Child = null
        };
        if (message.Text == "海风放映计划 / 周六 19:30" && message.Author == "xyu")
        {
            bubble.Padding = new Thickness(5);
            var content = new StackPanel { Spacing = 4 };
            content.Children.Add(new Image { Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(
                new Uri("ms-appx:///Assets/poster.png")), Width = 236, Height = 103, Stretch = Stretch.UniformToFill });
            text.FontSize = 13;
            text.Margin = new Thickness(8,2,6,5);
            content.Children.Add(text);
            bubble.Child = content;
        }
        else bubble.Child = text;
        group.Children.Add(bubble);
        line.Children.Add(group);
        return line;
    }
}
