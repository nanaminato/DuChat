using Windows.ApplicationModel.DataTransfer;

namespace DuChat.Client;

public sealed partial class MainPage
{
    private readonly HashSet<long> chosen = [];
    private readonly Dictionary<(string target, long seq), Guid> forwardIds = [];
    private bool forwarding, selecting;
    private bool Selecting => selecting || chosen.Count > 0;

    private async Task BeginSelection()
    {
        await Close();
        selecting = true;
        DrawHeader();
        DrawMessages();
    }

    private Task SelectMessage(JsonObject message)
    {
        if (forwarding || message.Flag("deleted") || message.Str("roomId") != Destination) return Task.CompletedTask;
        _ = Close();
        if (!chosen.Add(message.Seq())) chosen.Remove(message.Seq());
        DrawHeader();
        DrawMessages();
        return Task.CompletedTask;
    }

    private void EndSelection()
    {
        selecting = false;
        chosen.Clear();
        forwardIds.Clear();
        DrawHeader();
        DrawMessages();
    }

    private void CopySelection()
    {
        var data = new DataPackage();
        data.SetText(string.Join(Environment.NewLine, messages.Where(m => chosen.Contains(m.Seq())).Select(Summary)));
        Clipboard.SetContent(data);
        EndSelection();
    }

    private void SelectionBar()
    {
        async Task SaveSelection()
        {
            var origin = api;
            string room = Destination;
            string id = SavedRoom?.Id() ?? (await origin.Call("saved", Obj())).Id();
            if (origin == api && Destination == room && chosen.Count != 0) await ForwardSelection(id);
        }
        if (chosen.Count == 0)
        {
            var start = Row(1, Icon("\uE711", T("Cancel"), () => { EndSelection(); return Task.CompletedTask; }),
                Label(T("SelectMessage"), 14, Link, true));
            start.Margin = new(6, 7, 6, 7);
            header.Children.Add(start);
            return;
        }
        var bookmark = Icon("\uE734", T("QuickSave"), SaveSelection, Link);
        if (Room.Str("type") == "saved") bookmark.Visibility = Visibility.Collapsed;
        var bar = Row(1, Icon("\uE711", T("Cancel"), () => { EndSelection(); return Task.CompletedTask; }),
            Label(T("SelectMessage") + "  ·  " + chosen.Count, 14, Link, true),
            Icon("\uE8C8", T("Copy"), () =>
            {
                CopySelection();
                return Task.CompletedTask;
            }),
            bookmark,
            Icon("\uE72A", T("Forward"), () => ChooseDestination(ForwardSelection, SaveSelection), Link));
        bar.Margin = new(6, 7, 6, 7);
        header.Children.Add(bar);
    }

    private async Task ForwardSelection(string target)
    {
        if (forwarding) return;
        forwarding = true;
        var origin = api;
        var source = Destination;
        try
        {
            foreach (var seq in chosen.Order().ToArray())
            {
                if (origin != api || Destination != source || !chosen.Contains(seq)) return;
                // Preserve the request ID if an acknowledgement is lost during a batch.
                if (!forwardIds.TryGetValue((target, seq), out var key)) forwardIds[(target, seq)] = key = Guid.NewGuid();
                await origin.Call($"rooms/{target}/forward",
                    Obj(("roomId", source), ("sequence", seq), ("clientId", key.ToString())));
                if (origin != api || Destination != source) return;
                chosen.Remove(seq);
            }
            await Close();
            Toast(T("Forwarded"));
            await Refresh();
        }
        finally
        {
            forwarding = false;
            if (origin == api && source == Destination && Room != null)
            {
                if (chosen.Count == 0) { selecting = false; forwardIds.Clear(); }
                DrawHeader();
                DrawMessages();
            }
        }
    }
}
