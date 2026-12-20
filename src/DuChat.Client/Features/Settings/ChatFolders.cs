namespace DuChat.Client;

public sealed partial class MainPage
{
    private Task Folders()
    {
        var box = SettingsPage(T("ChatFolders"), Settings);
        GroupLabel(box, T("ChatFolders"));
        box.Children.Add(Option("\uE710", T("NewFolder"), () => EditFolder(null)));
        foreach (var item in settings["folders"].Rows())
            box.Children.Add(MenuItem("\uE8B7", item.Str("name"), () => EditFolder(item),
                Chats.Count(room => !room.Flag("archived") && Matches(room, item)).ToString()));
        box.Children.Add(Divider(7));
        LocalSwitch(box, "showTabs", T("ShowTabs"), false, DrawList);
        box.Children.Add(MenuItem("\uE7B8", T("Archived"), () => FilterChats("", true)));
        return Task.CompletedTask;
    }

    private Task EditFolder(JsonObject? item, string? initialRoom = null)
    {
        var box = Show(T("EditFolder"), back: Folders, settingsLayout: true);
        var name = Input(T("Name"), item.Str("name"), 30);
        box.Children.Add(name);
        string[] kinds = ["all", "unread", "direct", "group", "channel"];
        var select = new ComboBox { FontFamily = Face, HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var label in T("FolderKinds").Split(',')) select.Items.Add(label);
        select.SelectedIndex = Math.Max(0, Array.IndexOf(kinds, item.Str("kind")));
        box.Children.Add(select);
        var entries = new Dictionary<string, (CheckBox include, CheckBox exclude)>();
        Task Save(bool remove)
        {
            var array = (JsonArray)settings["folders"]!.DeepClone();
            int index = settings["folders"].Rows().ToList().FindIndex(f => f.Str("name") == item.Str("name"));
            if (index >= 0) array.RemoveAt(index);
            if (!remove)
            {
                var updated = Obj(("name", name.Text.Trim()), ("kind", kinds[select.SelectedIndex]),
                    ("include", Strings(entries.Where(x => x.Value.include.IsChecked == true).Select(x => x.Key))),
                    ("exclude", Strings(entries.Where(x => x.Value.exclude.IsChecked == true).Select(x => x.Key))));
                array.Insert(index < 0 ? array.Count : index, updated);
            }
            folder = "";
            return Change("settings/folders", array);
        }
        box.Children.Add(Primary(T("Save"), () => Save(false)));
        if (item != null) box.Children.Add(Option("\uE74D", T("RemoveFolder"), () => Ask(T("ConfirmRemoveFolder"), () => Save(true)), danger: true));
        box.Children.Add(Head(T("Exceptions")));
        foreach (var r in Chats)
        {
            bool In(string key) => item?[key] is JsonArray ids && ids.Any(id => id?.ToString() == r.Id());
            var include = Check(T("Include"), In("include") || r.Id() == initialRoom);
            var exclude = Check(T("Exclude"), In("exclude"));
            exclude.Checked += (_, _) => include.IsChecked = false;
            include.Checked += (_, _) => exclude.IsChecked = false;
            entries[r.Id()] = (include, exclude);
            box.Children.Add(Row(0, Label(Title(r)), include, exclude));
        }
        return Task.CompletedTask;
    }
}
