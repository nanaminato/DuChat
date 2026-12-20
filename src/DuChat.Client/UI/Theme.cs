namespace DuChat.Client;

public sealed partial class MainPage
{
    private void ApplyTheme()
    {
        SelectLanguage(prefs);
        RequestedTheme = prefs.Str("mode") switch
        {
            "dark" => ElementTheme.Dark,
            "light" => ElementTheme.Light,
            _ => ElementTheme.Default
        };
        Configure(prefs, RequestedTheme == ElementTheme.Dark ||
            (RequestedTheme == ElementTheme.Default && ActualTheme == ElementTheme.Dark));
#if __ANDROID__
        Droid.MainActivity.Foreground?.ApplyBars();
#endif
        Safe.Background = Rail.Background = Paint(Paper);
        Rail.BorderBrush = Inspector.BorderBrush = Paint(Line);
        Inspector.Background = Paint(Paper);
        Conversation.Background = Paint(Wall);
        DrawWallpaper();
#if !__WASM__
        if (personal != null) { DrawPersonal(); return; }
#endif
        if (!signedIn) return;
        var draft = input?.Text;
        double? offset = Room != null && history != null && history.ScrollableHeight - history.VerticalOffset > 70
            ? history.VerticalOffset : null;
        BuildRail();
        DrawRoom();
        if (Inspector.Visibility == Visibility.Visible && Room != null) _ = Run(() => Details(Room));
        if (input != null && draft != null) input.Text = draft;
        if (offset.HasValue && history != null)
        {
            var view = history;
            DispatcherQueue.TryEnqueue(() => { if (view == history) view.ChangeView(null, offset.Value, null, true); });
        }
    }
}
