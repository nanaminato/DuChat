using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Automation;
using Windows.System;

namespace DuChat.Client;

public sealed partial class MainPage
{
    private static TextBox ChannelDescription(string value = "")
    {
        var box = Input(T("ChannelDescription"), value, 255);
        box.AcceptsReturn = true;
        box.TextWrapping = TextWrapping.Wrap;
        box.MaxHeight = 118;
        return box;
    }

    private Grid SpaceFooter(string label, Func<Task> commit, Func<Task>? cancel = null)
    {
        Button Action(string title, Func<Task> action)
        {
            var button = Tap(Label(title, 14, Link, true, true), action, 14, 8, radius: 6);
            button.MinHeight = Wide ? 38 : 46;
            return button;
        }
        var buttons = Row(0, new Grid(), Action(T("Cancel"), cancel ?? Close), Action(label, commit));
        buttons.Margin = new(8, 6, 10, 8);
        return Column(1, new Grid { Height = 1, Background = Paint(Line) }, buttons);
    }

    private Task NewSpace(string type, string parent = "", Func<Task>? back = null)
    {
        bool group = type == "group", channel = type == "channel";
        if (!group && !channel)
        {
            var topic = Show(T("NewTopic"), back: back);
            var subject = Input(T("Title"));
            topic.Children.Add(subject);
            topic.Children.Add(Primary(T("Create"), () => Create($"rooms/{parent}/topics", Obj(("title", subject.Text.Trim())))));
            return Task.CompletedTask;
        }

        // Drafts belong to this invocation only. Going back never submits a partial group.
        string title = "", description = "";
        byte[]? picture = null;
        var members = new List<string>();
        var source = api;

        Task Submit()
        {
            if (source != api || !signedIn) return Task.CompletedTask;
            var data = Obj(("title", title));
            if (group)
            {
                data["type"] = "group";
                data["members"] = Strings(members);
            }
            else if (spaceProfiles) data["description"] = description;
            if (picture != null) data["picture"] = Convert.ToBase64String(picture);
            return Create(group ? "rooms" : "channels", data);
        }

        async Task Identity()
        {
            var name = Input(group ? T("GroupName") : T("ChannelName"), title, 100);
            var about = ChannelDescription(description);
            Task Next()
            {
                title = name.Text.Trim();
                if (title == "")
                {
                    name.Focus(FocusState.Programmatic);
                    Toast(group ? T("GroupName") : T("ChannelName"));
                    return Task.CompletedTask;
                }
                description = about.Text.Trim();
                return group ? ChooseMembers() : Submit();
            }
            var footer = SpaceFooter(group ? T("NextStep") : T("Create"), Next, back);
            var box = Show(group ? T("NewGroup") : T("NewChannel"), back: back ?? (Wide ? null : Close),
                dense: true, footer: footer);
            var page = sheetScroll;
            name.VerticalAlignment = VerticalAlignment.Center;
            var placeholder = Box(Glyph("\uE722", "FFFFFF", 25), Accent, 34);
            placeholder.Width = placeholder.Height = 66;
            async Task DisplayPhoto(byte[] bytes)
            {
                using var stream = new MemoryStream(bytes);
                var bitmap = new BitmapImage { DecodePixelWidth = 156 };
                await bitmap.SetSourceAsync(stream.AsRandomAccessStream());
                placeholder.Background = new ImageBrush { ImageSource = bitmap, Stretch = Stretch.UniformToFill };
                placeholder.Child = null;
            }
            var clear = Icon("\uE711", T("ClearAvatar"), () =>
            {
                picture = null;
                title = name.Text;
                description = about.Text;
                return Identity();
            }, size: 32);
            clear.Visibility = picture == null ? Visibility.Collapsed : Visibility.Visible;
            var pick = Tap(placeholder, async () =>
            {
                if (await Pick(true) is not { } file || sheetScroll != page || source != api) return;
                using var encoded = SkiaSharp.SKData.CreateCopy(file.Data);
                using var codec = SkiaSharp.SKCodec.Create(encoded);
                if (codec == null || (long)codec.Info.Width * codec.Info.Height > 32000000 ||
                    codec.EncodedFormat is not (SkiaSharp.SKEncodedImageFormat.Png or SkiaSharp.SKEncodedImageFormat.Jpeg or SkiaSharp.SKEncodedImageFormat.Webp))
                    throw new InvalidDataException(T("InvalidAvatar"));
                await DisplayPhoto(file.Data);
                picture = file.Data;
                clear.Visibility = Visibility.Visible;
            }, 0, 0, radius: 34);
            ToolTipService.SetToolTip(pick, T("UploadAvatar"));
            AutomationProperties.SetName(pick, T("UploadAvatar"));
            var identity = spaceProfiles ? Row(1, pick, name, clear) : Row(0, name);
            identity.ColumnSpacing = 12;
            identity.Margin = new(20, 18, 20, 12);
            box.Children.Add(identity);
            if (channel && spaceProfiles) FormField(box, about);
            if (picture != null) await DisplayPhoto(picture);
            if (Wide && page == sheetScroll) name.Focus(FocusState.Programmatic);
        }

        Task ChooseMembers()
        {
            const int limit = 30;
            var chips = Across(5);
            var selectedStrip = HorizontalScroll(chips);
            var count = Label("", 13, Soft);
            var query = Input(T("FindOrAdd"), "", 1200);
            var tools = Across(0);
            var searchLine = Row(0, query, tools);
            var caption = Row(0, Label(title, 14, Ink, true), count);
            caption.ColumnSpacing = 10;
            var fields = Stack(7, caption, selectedStrip, searchLine);
            fields.Margin = new(18, 6, 12, 10);
            var footer = SpaceFooter(T("Create"), () =>
            {
                if (query.Text.Trim() != "")
                {
                    Toast(T("ConfirmMember"));
                    return Task.CompletedTask;
                }
                return Submit();
            }, back);
            var rows = Show(T("AddMembers"), back: Identity, dense: true, searchField: fields, footer: footer);
            rows.MinHeight = 215;
            var page = sheetScroll;

            void Toggle(string handle)
            {
                if (!members.Remove(handle))
                {
                    if (members.Count >= limit) { Toast(T("MemberLimit")); return; }
                    members.Add(handle);
                }
                query.Text = "";
                Draw();
            }

            bool AddTyped()
            {
                var names = query.Text.Split([',', '，', ' ', '\t', '\r', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                    .Select(n => n.TrimStart('@').ToLowerInvariant()).Distinct().Where(n => n != user).ToList();
                if (names.Count == 0 || names.Any(n => n.Length is < 3 or > 32 || n.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_')))
                {
                    Toast(T("AddUsernames"));
                    return false;
                }
                var extra = names.Except(members).ToList();
                if (extra.Count + members.Count > limit) { Toast(T("MemberLimit")); return false; }
                members.AddRange(extra);
                query.Text = "";
                Draw();
                return true;
            }

            void Draw()
            {
                if (page != sheetScroll) return;
                count.Text = members.Count + " / " + limit;
                selectedStrip.Visibility = members.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                chips.Children.Clear();
                foreach (var handle in members)
                {
                    var chip = Tap(Across(6, Label("@" + handle, 13, Link), Glyph("\uE711", Link, 12)),
                        () => { Toggle(handle); return Task.CompletedTask; }, 10, 7, Field, 17);
                    chips.Children.Add(chip);
                }
                rows.Children.Clear();
                var term = query.Text.Trim();
                foreach (var person in MatchingContacts(term).Where(f => f.Str("state") == "friend"))
                {
                    var handle = person.Str("username");
                    var display = person.Str("displayName") is { Length: > 0 } d ? d : handle;
                    var active = members.Contains(handle);
                    var row = Row(1, Initial(display, 40), Stack(2, Label(display, 14, Ink, true), Label("@" + handle, 13, Soft)),
                        Glyph(active ? "\uE73E" : "\uECCA", active ? Link : Soft, 19));
                    row.ColumnSpacing = 12;
                    rows.Children.Add(Tap(row, () => { Toggle(handle); return Task.CompletedTask; }, 18, 8, radius: 0));
                }
                if (rows.Children.Count == 0)
                {
                    var hint = Label(T("AddUsernames"), 14, Soft, wrap: true);
                    hint.Margin = new(20, 15, 20, 10);
                    rows.Children.Add(hint);
                }
            }
            tools.Children.Add(Icon("\uE710", T("AddUsernames"), () =>
            {
                AddTyped();
                return Task.CompletedTask;
            }, Link));
            query.TextChanged += (_, _) => Draw();
            query.KeyDown += (_, e) =>
            {
                if (e.Key == VirtualKey.Enter) { e.Handled = true; AddTyped(); }
            };
            Draw();
            return Task.CompletedTask;
        }
        return Identity();
    }
}
