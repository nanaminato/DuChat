using Microsoft.UI.Xaml.Input;

namespace DuChat.Client;

public sealed partial class MainPage
{
    private bool globalSearch;
    private Button? searchCategories;
    private (string Room, string Term, string Filter, DateTime? Day)? returnSearch;
    private string category = "";
    private readonly List<string> recents = [];
    private static readonly (string Id, string Label)[] SearchTabs =
    [
        ("", "AllChats"), ("media", "Photos"), ("files", "File"), ("links", "Links"),
        ("voice", "VoiceNote"), ("group", "Group"), ("channel", "Channels")
    ];

    private void BindSearch(TextBox owner, Button cancel)
    {
        // The focused TextBox already has a clear button when it contains text.
        void UpdateCancel() => cancel.Visibility = globalSearch &&
            (owner.Text.Length == 0 || owner.FocusState == FocusState.Unfocused) ? Visibility.Visible : Visibility.Collapsed;
        void Activate()
        {
            if (search != owner || !signedIn || searchRoom != "") return;
            globalSearch = true;
            UpdateCancel();
            DrawList();
        }
        owner.AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) =>
        {
            if (!globalSearch) Activate();
        }), true);
        owner.GotFocus += (_, _) =>
        {
            if (owner.FocusState == FocusState.Keyboard && !globalSearch) Activate();
            UpdateCancel();
        };
        owner.LostFocus += (_, _) => UpdateCancel();
        owner.TextChanged += (_, _) =>
        {
            if (owner != search || !signedIn) return;
            filter = owner.Text.Trim();
            UpdateCancel();
            if (searchRoom == "" && filter != "" && !globalSearch) Activate();
            else DrawList();
        };
    }

    private void FindChats()
    {
        if (searchRoom != "") EndSearch();
        globalSearch = true;
        BuildRail();
        Layout();
        DispatcherQueue.TryEnqueue(() =>
        {
            search.Focus(FocusState.Keyboard);
            search.SelectAll();
        });
    }

    private Task OpenResult(string id, long seq = 0)
    {
        if (globalSearch && Chats.Any(r => r.Id() == id))
        {
            recents.Remove(id);
            recents.Insert(0, id);
            SaveRecents();
        }
        if (!Wide && seq > 0 && (globalSearch || searchRoom != ""))
            returnSearch = (searchRoom, filter, category, searchDay);
        if (globalSearch && (!Wide || seq == 0)) EndSearch();
        return Open(id, seq);
    }

    private bool ResumeResults()
    {
        if (returnSearch is not { } last || jump == 0) return false;
        returnSearch = null;
        searchRoom = last.Room;
        globalSearch = searchRoom == "";
        filter = last.Term;
        category = last.Filter;
        searchDay = last.Day;
        BuildRail();
        Layout();
        return true;
    }

    private Task SearchCategories()
    {
        var content = Show(T("Search"), dense: true);
        foreach (var (id, label) in SearchTabs)
        {
            if (searchRoom != "" && id is "group" or "channel") continue;
            string icon = id switch
            {
                "media" => "\uE91B", "links" => "\uE71B", "voice" => "\uE720", "files" => "\uE8A5",
                "channel" => "\uE789", "group" => "\uE716", _ => "\uE721"
            };
            content.Children.Add(MenuItem(icon, T(label), async () =>
            {
                await Close();
                category = id;
                DrawList();
            }, id == category ? "✓" : ""));
        }
        return Task.CompletedTask;
    }

    private void SaveRecents()
    {
        if (recents.Count > 12) recents.RemoveRange(12, recents.Count - 12);
        var key = "recents" + scope;
        var value = string.Join(",", recents);
        _ = Run(() => Device.Save(key, value));
    }

    private void DrawSearch()
    {
        searchRevision++;
        inlineHits = null;
        if (searchCategories != null) searchCategories.Visibility = dialogTools ? Visibility.Visible : Visibility.Collapsed;
        tabs.Visibility = dialogTools ? Visibility.Visible : Visibility.Collapsed;
        tabs.Margin = new(4, 3, 0, 0);
        if (dialogTools)
        {
            foreach (var (key, label) in SearchTabs)
            {
                if (searchRoom != "" && key is "group" or "channel") continue;
                bool activeTab = key == category;
                var text = Label(T(label), 13, activeTab ? Link : Soft, activeTab);
                var bar = Box(new Grid { Height = 3 }, activeTab ? Accent : "00000000", 2);
                var tab = Tap(Stack(7, text, bar), () =>
                {
                    category = key;
                    DrawList();
                    return Task.CompletedTask;
                }, 10, 4);
                tabs.Children.Add(tab);
                if (activeTab) tab.Loaded += (_, _) => tab.StartBringIntoView();
            }
        }
        if (category == "" && searchDay == null && filter == "")
        {
            if (globalSearch) ShowRecents();
            else list.Children.Add(Head(T("SearchInChat")));
            return;
        }
        if (globalSearch && category is "" or "group" or "channel")
        {
            foreach (var room in Chats.Where(r => (category == "" || r.Str("type") == category) &&
                (Title(r) + " @" + r.Str("avatarName")).Contains(filter, StringComparison.OrdinalIgnoreCase)))
                SearchEntry(room, false);
            if (category == "")
            {
                var known = Chats.Where(r => r.Str("type") == "direct").Select(r => r.Str("avatarName")).ToHashSet();
                foreach (var person in MatchingContacts(filter).Where(p => p.Str("state") == "friend" && !known.Contains(p.Str("username"))))
                    list.Children.Add(PersonRow(person));
            }
            if (category != "")
            {
                if (list.Children.Count == 0) list.Children.Add(Head(T("NoMatches")));
                return;
            }
        }
        _ = Run(() => InlineResults(list, filter, 0, filter != ""));
    }

    private void ShowRecents()
    {
        var recent = recents.Select(id => Chats.FirstOrDefault(r => r.Id() == id)).OfType<JsonObject>().ToList();
        if (recent.Count == 0)
        {
            var empty = Label(T("SearchEmpty"), 14, Soft, wrap: true);
            empty.TextAlignment = TextAlignment.Center;
            var content = Stack(12, Glyph("\uE721", Soft, 36), empty);
            content.Margin = new(16, 66, 16, 12);
            list.Children.Add(content);
            return;
        }
        var clear = Tap(Label(T("ClearRecent"), 13, Link), () =>
        {
            recents.Clear();
            SaveRecents();
            DrawList();
            return Task.CompletedTask;
        }, 12, 7);
        list.Children.Add(Row(0, Head(T("RecentSearch")), clear));
        foreach (var room in recent) SearchEntry(room, true);
    }

    private void SearchEntry(JsonObject room, bool recent)
    {
        var info = Stack(2, Label(Title(room), 14, Ink, true), Label(Kind(room), 13, Soft));
        var row = Row(1, Avatar(room, 40), info);
        row.ColumnSpacing = 10;
        var button = Tap(row, () => OpenResult(room.Id()), 12, 8, radius: 0);
        if (!recent) list.Children.Add(button);
        else list.Children.Add(Row(0, button, Icon("\uE711", T("Remove"), () =>
        {
            recents.Remove(room.Id());
            SaveRecents();
            DrawList();
            return Task.CompletedTask;
        })));
    }
}
