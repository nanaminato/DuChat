namespace DuChat.Client;

public sealed partial class MainPage
{
    private bool Wide => UiWidth >= 760;
    private double UiWidth => double.IsNaN(Safe.Width) ? ActualWidth : Safe.Width;
    private double UiHeight => double.IsNaN(Safe.Height) ? ActualHeight : Safe.Height;
    private int Zoom => prefs.Num("zoom") is >= 80 and <= 150 and var scale ? (int)scale : 100;

    private void ApplyScale()
    {
        var scale = signedIn && FrameArea.ActualWidth >= 760 && !OperatingSystem.IsAndroid() ? Zoom / 100d : 1;
        Safe.Width = FrameArea.ActualWidth / scale;
        Safe.Height = FrameArea.ActualHeight / scale;
        Safe.RenderTransform = scale == 1 ? null : new ScaleTransform { ScaleX = scale, ScaleY = scale };
    }

    private void Layout()
    {
        ApplyScale();
#if !__WASM__
        if (personal != null) { DrawPersonal(); return; }
#endif
        if (UiWidth < 1020 && Inspector.Visibility == Visibility.Visible)
        {
            Inspector.Children.Clear();
            Inspector.Visibility = Visibility.Collapsed;
            inspectorBack = null;
        }
        RailGrip.Visibility = Wide && signedIn ? Visibility.Visible : Visibility.Collapsed;
        bool showRail = selected == "" || searchRoom != "" || globalSearch;
        Sidebar.Width = new(Wide ? RailWidth : showRail ? UiWidth : 0);
        Rail.Visibility = Wide || showRail ? Visibility.Visible : Visibility.Collapsed;
        Conversation.Visibility = Wide || !showRail ? Visibility.Visible : Visibility.Collapsed;
        ResizeSheet();
        if (settingsHome != null && homeHadScale != CanScale) _ = Settings();
        if (Viewer.Visibility == Visibility.Visible) FitPhoto();
        if (signedIn && (wasWide != Wide || Math.Abs(oldWidth - UiWidth) > 35))
        {
            if (wasWide != Wide) BuildRail();
            wasWide = Wide;
            oldWidth = UiWidth;
            DrawRoom();
        }
    }

    private bool wasWide;
    private double oldWidth;
}
