using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Automation;

namespace DuChat.Client;

public sealed partial class MainPage
{
    private static void FadeSettings(Grid content)
    {
        var animation = new DoubleAnimation
        {
            From = .78, To = 1, Duration = TimeSpan.FromMilliseconds(130)
        };
        Storyboard.SetTarget(animation, content);
        Storyboard.SetTargetProperty(animation, "Opacity");
        var storyboard = new Storyboard();
        storyboard.Children.Add(animation);
        storyboard.Begin();
    }

    private static void GroupLabel(StackPanel box, string text)
    {
        var label = Label(text, 14, Link, true, true);
        label.Margin = new(22, 14, 20, 7);
        box.Children.Add(label);
    }

    private static void HelpText(StackPanel box, string text)
    {
        var hint = Label(text, 13, Soft, wrap: true);
        box.Children.Add(Box(hint, Field, 0, 22, 11));
    }

    private static void ValueRow(StackPanel box, string text, string value)
    {
        var row = Row(0, Label(text, 14, Ink, wrap: true), Label(value, 14, Link));
        row.ColumnSpacing = 12;
        row.Margin = new(22, 10, 22, 10);
        box.Children.Add(row);
    }

    private static void FormField(StackPanel box, FrameworkElement field)
    {
        field.Margin = new(21, 5, 21, 7);
        box.Children.Add(field);
    }

    // The label and the switch activate the same row. Keep native keyboard and accessibility state.
    private ToggleSwitch SwitchRow(StackPanel box, string text, bool initial, Func<bool, Task> commit, string icon = "")
    {
        var toggle = new ToggleSwitch { MinWidth = 0, Width = 44, OnContent = "", OffContent = "", IsOn = initial };
        AutomationProperties.SetName(toggle, text);
        var label = Label(text, 14, Ink, wrap: true);
        FrameworkElement title = label;
        if (icon.Length > 0)
        {
            var line = Row(1, Glyph(icon, Ink, 18), label);
            line.ColumnSpacing = 17;
            title = line;
        }
        var button = Tap(title, () => { toggle.IsOn = !toggle.IsOn; return Task.CompletedTask; }, 21, 7, radius: 0);
        button.MinHeight = Wide ? 40 : 48;
        button.IsTabStop = false;
        var thumb = new Viewbox { Width = 36, Child = toggle, Margin = new(4, 0, 20, 0) };
        var row = Row(0, button, thumb);
        bool saving = false;
        toggle.Toggled += async (_, _) =>
        {
            if (saving) return;
            saving = true;
            bool value = toggle.IsOn;
            toggle.IsEnabled = button.IsEnabled = false;
            try
            {
                await Run(async () =>
                {
                    try { await commit(value); }
                    catch { toggle.IsOn = !value; throw; }
                });
            }
            finally { saving = false; toggle.IsEnabled = button.IsEnabled = true; }
        };
        box.Children.Add(row);
        return toggle;
    }

    private Task StorePrefs() => Device.Save("preferences", prefs.ToJsonString());

    private void LocalSwitch(StackPanel box, string key, string text, bool inverted = false, Action? apply = null) =>
        SwitchRow(box, text, prefs.Flag(key) != inverted, async enabled =>
        {
            var previous = prefs.Flag(key);
            prefs[key] = enabled != inverted;
            try { await StorePrefs(); }
            catch { prefs[key] = previous; throw; }
            apply?.Invoke();
        });

    private readonly SemaphoreSlim settingsWrite = new(1, 1);
    private async Task SetAccountOption(string section, string key, bool value)
    {
        var source = api;
        await settingsWrite.WaitAsync();
        try
        {
            if (api != source || !signedIn) return;
            var data = settings[section]!.DeepClone().AsObject();
            data[key] = value;
            await source.Call("settings/" + section, data);
            if (api == source && signedIn) settings[section] = data;
        }
        finally { settingsWrite.Release(); }
    }

    private void UpdateUnreadCount()
    {
        if (!signedIn) return;
        var visible = Chats.Where(r => !r.Flag("archived") && (!prefs.Flag("omitMuted") || !r.Flag("muted")));
        var count = visible.Sum(r => prefs.Flag("countChats")
            ? r.Num("unread") > 0 || r.Flag("markedUnread") ? 1L : 0L
            : Math.Max(r.Num("unread"), r.Flag("markedUnread") ? 1L : 0L));
        App.Host.Title = count > 0 ? $"DuChat ({count})" : "DuChat";
    }
}
