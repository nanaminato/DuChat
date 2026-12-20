namespace DuChat.Client;

public sealed partial class MainPage
{
    private readonly DispatcherTimer typingTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly Dictionary<(string Room, string Name), long> typists = [];
    private readonly Dictionary<string, Action> railActivity = [];
    private Action? headerActivity;
    private string writing = "";
    private long lastKey, lastBroadcast;

    private void StartTyping()
    {
        if (!active || !dialogTools || thread != null || !CanSend ||
            Room.Str("type") is not ("direct" or "group" or "topic")) return;
        lastKey = Environment.TickCount64;
        if (writing != selected || lastKey - lastBroadcast >= 2300)
        {
            lastBroadcast = lastKey;
            writing = selected;
            _ = api.SendTyping(writing, true);
        }
        typingTimer.Start();
    }

    private void StopTyping()
    {
        if (writing == "") return;
        _ = api.SendTyping(writing, false);
        writing = "";
    }

    private void ReceiveTyping(string id, string name, string state)
    {
        if (name == user || !Chats.Any(r => r.Id() == id)) return;
        if (state == "start")
        {
            typists[(id, name)] = Environment.TickCount64 + 5100;
            typingTimer.Start();
        }
        else typists.Remove((id, name));
        UpdateActivity(id);
    }

    private void ExpireTyping()
    {
        long now = Environment.TickCount64;
        if (writing != "" && now - lastKey >= 3200) StopTyping();
        foreach (var key in typists.Where(p => p.Value <= now).Select(p => p.Key).ToArray())
        {
            typists.Remove(key);
            UpdateActivity(key.Room);
        }
        if (writing == "" && typists.Count == 0) typingTimer.Stop();
    }

    private void UpdateActivity(string id)
    {
        if (id == selected && thread == null) headerActivity?.Invoke();
        if (railActivity.TryGetValue(id, out var update)) update();
    }

    private TextBlock ActivityLine(JsonObject room, string normal, int size, string color, bool? selectedRow = null)
    {
        var line = Label(normal, size, color);
        string id = room.Id();
        void Update()
        {
            var names = typists.Keys.Where(k => k.Room == id).Select(k => k.Name).Take(2).ToArray();
            string who = room.Str("type") == "direct" ? "" : string.Join(", ", names) + " ";
            line.Text = names.Length > 0 ? who + T("TypingNow") : normal;
            line.Foreground = Paint(names.Length > 0 && selectedRow != true ? Link : color);
        }
        if (selectedRow.HasValue) railActivity[id] = Update;
        else headerActivity = Update;
        Update();
        return line;
    }
}
