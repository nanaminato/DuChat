using Microsoft.UI.Xaml.Input;

namespace DuChat.Client;

public sealed partial class MainPage
{
    private static readonly (string Id, string Label, string Icon)[] RailActions =
    [
        ("muted", "Mute", "\uE7ED"),
        ("pinned", "PinChat", "\uE718"),
        ("read", "MarkRead", "\uE73E"),
        ("archived", "Archive", "\uE7B8"),
        ("folder", "ChangeFolder", "\uE8B7")
    ];
    private static readonly string[] ReactionSymbols = ["👍", "❤️", "😂", "🔥", "👏", "🎉"];
    private string QuickReaction => ReactionSymbols.Contains(prefs.Str("quickReaction")) ? prefs.Str("quickReaction") : "❤️";
    private (string Id, string Label, string Icon) RailAction =>
        RailActions.FirstOrDefault(action => action.Id == prefs.Str("railAction"), RailActions[3]);

    private void BindQuickAction(Button entry, JsonObject room)
    {
        if (!Wide) Swipe(entry, () => QuickAction(room));
        entry.AddHandler(PointerPressedEvent, new PointerEventHandler((_, e) =>
        {
            if (!e.GetCurrentPoint(entry).Properties.IsMiddleButtonPressed) return;
            e.Handled = true;
            _ = Run(() => QuickAction(room));
        }), true);
    }

    private Task QuickAction(JsonObject room)
    {
        string key = RailAction.Id;
        return key switch
        {
            "folder" => ChangeFolder(room),
            "read" => ToggleRead(room),
            _ => Change("rooms/" + room.Id() + "/preference", Obj(("key", key), ("value", !room.Flag(key))))
        };
    }

    private async Task ToggleRead(JsonObject room)
    {
        if (room.Num("unread") > 0 || room.Flag("markedUnread") || !chatActions)
        {
            await Change($"rooms/{room.Id()}/read", Obj(("sequence", room.Num("latest"))));
            return;
        }
        if (room.Id() == selected) await Open("");
        await Change($"rooms/{room.Id()}/preference", Obj(("key", "markedUnread"), ("value", true)));
    }

    private Task ChangeFolder(JsonObject room)
    {
        var box = Show(T("ChangeFolder"));
        var folders = settings["folders"].Rows().ToArray();
        if (folders.Length == 0)
        {
            box.Children.Add(MenuItem("\uE710", T("NewFolder"), () => EditFolder(null, room.Id())));
            return Task.CompletedTask;
        }
        var choices = folders.Select(f => Check(f.Str("name"), Matches(room, f))).ToArray();
        foreach (var choice in choices) box.Children.Add(choice);
        box.Children.Add(Primary(T("Save"), () =>
        {
            var updated = new JsonArray();
            for (int i = 0; i < folders.Length; i++)
            {
                var item = (JsonObject)folders[i].DeepClone();
                bool include = choices[i].IsChecked == true;
                if (include != Matches(room, item))
                {
                    foreach (string field in new[] { "include", "exclude" })
                    {
                        var ids = (item[field] as JsonArray ?? []).Select(v => v!.ToString()).Where(id => id != room.Id()).ToList();
                        if (include == (field == "include")) ids.Add(room.Id());
                        item[field] = Strings(ids);
                    }
                }
                updated.Add((JsonNode)item);
            }
            return Change("settings/folders", updated);
        }));
        return Task.CompletedTask;
    }

    private Task QuickActionSettings()
    {
        var box = Show(T("QuickActions"), back: Appearance, dense: true);
        foreach (var option in RailActions)
            box.Children.Add(MenuItem(option.Icon, T(option.Label), () => SaveAppearance(() =>
                prefs["railAction"] = option.Id), option.Id == RailAction.Id ? "✓" : ""));
        return Task.CompletedTask;
    }

    private Task ArchiveSettings()
    {
        var box = Show(T("ArchiveSettings"), back: Appearance);
        var keep = Check(T("KeepArchived"), settings["archive"].Flag("keep"));
        box.Children.Add(keep);
        box.Children.Add(Label(T("KeepArchivedHint"), 13, Soft, wrap: true));
        box.Children.Add(Primary(T("Confirm"), async () =>
        {
            await Change("settings/archive", Obj(("keep", keep.IsChecked == true)));
            await Appearance();
        }));
        return Task.CompletedTask;
    }

    private Task ReactionSettings()
    {
        var box = Show(T("QuickReaction"), back: Appearance, dense: true);
        foreach (var symbol in ReactionSymbols)
        {
            var row = Row(0, EmojiMark(symbol, 24), Label(symbol == QuickReaction ? "✓" : "", 17, Link, true));
            box.Children.Add(Tap(row, () => SaveAppearance(() => prefs["quickReaction"] = symbol), 24, 8));
        }
        return Task.CompletedTask;
    }

    private FrameworkElement HoverTools(Button bubble, JsonObject message, bool own)
    {
        if (!Wide || chosen.Count > 0 || message.Flag("deleted")) return bubble;
        var tools = Across(2);
        if (CanSend && !prefs.Flag("hideReply"))
            tools.Children.Add(Icon("\uE97A", T("Reply"), () => Quote(message, false), Link, Paper, 31));
        if (messageLibrary && thread == null && !prefs.Flag("hideReact"))
        {
            var reaction = Tap(EmojiMark(QuickReaction, 17), () => React(message, QuickReaction), 0, 0, Paper, 16);
            reaction.HorizontalContentAlignment = HorizontalAlignment.Center;
            reaction.Width = reaction.Height = 31;
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(reaction, T("QuickReaction"));
            tools.Children.Add(reaction);
        }
        if (tools.Children.Count == 0) return bubble;
        tools.VerticalAlignment = VerticalAlignment.Center;
        tools.Opacity = 0;
        tools.IsHitTestVisible = false;
        foreach (Button button in tools.Children) button.IsTabStop = false;
        var line = own ? Row(1, tools, bubble) : Row(0, bubble, tools);
        line.HorizontalAlignment = own ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        line.ColumnSpacing = 4;
        line.Background = Paint("00000000");
        line.PointerEntered += (_, _) => { tools.Opacity = 1; tools.IsHitTestVisible = true; };
        line.PointerExited += (_, _) => { tools.Opacity = 0; tools.IsHitTestVisible = false; };
        return line;
    }
}
