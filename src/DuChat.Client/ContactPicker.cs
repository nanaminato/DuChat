namespace DuChat.Client;

public sealed partial class MainPage
{
    private IEnumerable<JsonObject> MatchingContacts(string term) => friends.Rows()
        .Where(f => Display(f).Contains(term, StringComparison.OrdinalIgnoreCase))
        .OrderBy(f => f.Str("displayName"), StringComparer.CurrentCultureIgnoreCase);

    private Button PersonRow(JsonObject person)
    {
        string name = person.Str("username");
        string title = person.Str("displayName") is { Length: > 0 } display ? display : name;
        var chat = rooms.Rows().FirstOrDefault(r => r.Str("type") == "direct" && r.Str("avatarName") == name);
        var row = Row(1, chat == null ? Initial(title, 42) : Avatar(chat, 42),
            Stack(2, Label(title, 14, Ink, true), Label("@" + name, 13, Soft)));
        row.ColumnSpacing = 12;
        return Tap(row, () => Direct(name), 14, 7, radius: 0);
    }

    private async Task LookupPerson(StackPanel target, string term, Func<bool> current, bool rail)
    {
        var name = term.TrimStart('@').ToLowerInvariant();
        if (name.Length is < 3 or > 32 || name == user || name.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_')) return;
        if (friends.Rows().Any(f => f.Str("username") == name && (!rail || f.Str("state") == "friend")) ||
            rail && Chats.Any(r => r.Str("type") == "direct" && r.Str("avatarName") == name)) return;
        var source = api;
        if (!peopleSearch)
        {
            if (current()) target.Children.Add(MenuItem("\uE8BD", "@" + name, () => Direct(name), T("SendMessage")));
            return;
        }
        JsonNode response;
        try { response = await source.Call("people?q=" + Escape(name)); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            if (!rail && current()) target.Children.Add(Head(T("SearchOffline")));
            return;
        }
        if (source != api || !current() || response.Rows().FirstOrDefault() is not { } person) return;
        target.Children.Add(Head(T("GlobalSearch")));
        target.Children.Add(PersonRow(person));
    }

    private Task Contacts() => ContactPicker(false);

    private async Task ContactPicker(bool compose)
    {
        var query = Input(T("SearchPeople"), "", 64);
        query.Margin = new(14, 0, 14, 12);
        var box = Show(compose ? T("NewMessage") : T("Contacts"), dense: true, searchField: query);
        // Keep the search box still when the result count changes.
        box.MinHeight = 330;
        var owner = sheetScroll!;
        var source = api;
        bool Active() => source == api && signedIn && sheetScroll == owner;
        Task Return() => ContactPicker(compose);
        Task AddContact()
        {
            var panel = Show(T("AddContact"), back: Return);
            var name = Input(T("ContactUsername"), query.Text.Trim().TrimStart('@'), 33);
            var page = sheetScroll;
            panel.Children.Add(name);
            panel.Children.Add(Primary(T("SendRequest"), async () =>
            {
                await source.Call("friends", Obj(("username", name.Text.Trim().TrimStart('@'))));
                if (source == api && page == sheetScroll) await Return();
            }));
            return Task.CompletedTask;
        }
        int revision = 0;
        async Task DrawPeople()
        {
            int version = ++revision;
            bool Current() => Active() && version == revision;
            string term = query.Text.Trim();
            box.Children.Clear();
            owner.ChangeView(null, 0, null, true);
            if (term == "")
            {
                if (compose) box.Children.Add(MenuItem("\uE716", T("NewGroup"), () => NewSpace("group", back: Return)));
                box.Children.Add(MenuItem("\uE8FA", T("AddContact"), AddContact));
                if (compose) box.Children.Add(MenuItem("\uE789", T("NewChannel"), () => NewSpace("channel", back: Return)));
                box.Children.Add(Divider(7));
            }
            var matches = MatchingContacts(term).ToArray();
            foreach (string state in new[] { "incoming", "outgoing", "friend" })
            {
                var items = matches.Where(p => p.Str("state") == state).ToList();
                if (items.Count == 0) continue;
                box.Children.Add(Head(state switch { "incoming" => T("Requests"), "outgoing" => T("AwaitingApproval"), _ => T("Contacts") }));
                foreach (var item in items)
                {
                    var entry = PersonRow(item);
                    if (state != "incoming") box.Children.Add(entry);
                    else
                    {
                        async Task Respond(bool accept)
                        {
                            await source.Call($"friends/{item.Id()}/respond", Obj(("accepted", accept)));
                            if (Active()) await Return();
                        }
                        box.Children.Add(Row(0, entry, Icon("\uE73E", T("Accept"), () => Respond(true), Link),
                            Icon("\uE711", T("Decline"), () => Respond(false), Danger)));
                    }
                }
            }
            if (term != "")
            {
                await Task.Delay(270);
                if (!Current()) return;
                await LookupPerson(box, term, Current, false);
                if (!Current()) return;
            }
            if (matches.Length == 0 && (term == "" || box.Children.Count == 0))
            {
                var hint = Label(term == "" ? T("ContactHint") : T("NoPeople"), 14, Soft, wrap: true);
                hint.Margin = new(22, 18, 22, 28);
                hint.TextAlignment = TextAlignment.Center;
                box.Children.Add(hint);
            }
        }
        query.TextChanged += async (_, _) => { if (Active()) await Run(DrawPeople); };
        await DrawPeople();
        var updated = await source.Call("friends");
        if (!Active() || JsonNode.DeepEquals(friends, updated)) return;
        friends = updated;
        await DrawPeople();
    }
}
