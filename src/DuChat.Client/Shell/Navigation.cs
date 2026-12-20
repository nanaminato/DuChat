using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using Windows.System;

namespace DuChat.Client;

public sealed partial class MainPage
{
    private Point? popupPoint;
    private double ChatWidth => UiWidth - Sidebar.Width.Value -
        (Inspector.Visibility == Visibility.Visible ? Inspector.Width : 0);

    private double RailWidth => prefs.Num("railWidth") is > 0 and var stored
        ? Math.Clamp(stored, 220, Math.Min(490, UiWidth * .36))
        : Math.Clamp(UiWidth * .225, 248, 380);

    private void EnableRailResize()
    {
        double start = 0;
        RailGrip.ManipulationMode = ManipulationModes.TranslateX;
        RailGrip.ManipulationStarted += (_, _) => start = Sidebar.Width.Value;
        RailGrip.ManipulationDelta += (_, e) =>
        {
            if (!Wide || !signedIn) return;
            prefs["railWidth"] = (int)Math.Clamp(start + e.Cumulative.Translation.X, 220, Math.Min(490, UiWidth * .36));
            Sidebar.Width = new(RailWidth);
        };
        void SaveWidth(bool reset)
        {
            if (!Wide || !signedIn) return;
            if (reset) prefs.Remove("railWidth");
            Sidebar.Width = new(RailWidth);
            if (Room != null) DrawMessages();
            _ = Run(() => Device.Save("preferences", prefs.ToJsonString()));
        }
        RailGrip.ManipulationCompleted += (_, _) => SaveWidth(false);
        RailGrip.DoubleTapped += (_, _) => SaveWidth(true);
        RailGrip.PointerEntered += (_, _) => RailGrip.Background = Paint("50" + Accent);
        RailGrip.PointerExited += (_, _) => RailGrip.Background = Paint("00000000");
    }

    private void ResetNavigation()
    {
        HidePhotos();
        App.Host.Title = "DuChat";
        RailGrip.Visibility = Visibility.Collapsed;
        StopTyping();
        typists.Clear();
        typingTimer.Stop();
        searchRevision++;
        searchRoom = category = "";
        globalSearch = false;
        recents.Clear();
        returnSearch = null;
        searchDay = null;
        inlineHits = null;
        emojiPanel = null;
        dismissedContacts.Clear();
        inspectorBack = null;
        Inspector.Children.Clear();
        Inspector.Visibility = Visibility.Collapsed;
        archive = false;
        filter = folder = "";
    }

    private void ResetPopup()
    {
        if (popupPoint == null) return;
        popupPoint = null;
        Sheet.SizeChanged -= PopupResized;
        Sheet.Margin = new(0);
        Sheet.BorderThickness = new(0);
    }

    private void PopupResized(object sender, SizeChangedEventArgs args) => PositionPopup();

    private void PositionPopup()
    {
        if (popupPoint is not { } at) return;
        Sheet.Width = Math.Min(292, Math.Max(0, UiWidth - 16));
        Sheet.MaxHeight = Math.Max(0, UiHeight - 16);
        double x = Math.Clamp(at.X, 8, Math.Max(8, UiWidth - Sheet.Width - 8));
        double y = Math.Clamp(at.Y, 8, Math.Max(8, UiHeight - Sheet.ActualHeight - 8));
        Sheet.Margin = new(x, y, 0, 0);
    }

    private StackPanel ContextActions(string title, Point? point)
    {
        if (!Wide || point == null) return Show(title, dense: true);
        ResetPopup();
        drawer = renderingAppearance = choosingLanguage = false;
        sheetBack = null;
        settingsHome = null;
        settingsSheet = false;
        Sheet.Height = double.NaN;
        popupPoint = point;
        Sheet.Children.Clear();
        Sheet.HorizontalAlignment = HorizontalAlignment.Left;
        Sheet.VerticalAlignment = VerticalAlignment.Top;
        Sheet.CornerRadius = new(9);
        Sheet.BorderBrush = Paint(Line);
        Sheet.BorderThickness = new(1);
        Sheet.Background = Paint(Paper);
        Scrim.Background = Paint("09000000");
        var content = Stack(0);
        content.Margin = new(0, 5, 0, 5);
        sheetScroll = Scroll(content);
        Sheet.Children.Add(sheetScroll);
        Sheet.SizeChanged += PopupResized;
        PositionPopup();
        Overlay.Visibility = Visibility.Visible;
        return content;
    }

    private void Swipe(Button target, Func<Task> action)
    {
        target.ManipulationMode = ManipulationModes.TranslateX;
        target.ManipulationCompleted += (_, e) =>
        {
            var motion = e.Cumulative.Translation;
            if (motion.X > -72 || Math.Abs(motion.Y) > 40 || Overlay.Visibility == Visibility.Visible) return;
            e.Handled = true;
            _ = Run(action);
        };
    }

    private bool CancelNavigation()
    {
        if (searchRoom != "" || globalSearch) { EndSearch(); return true; }
        if (Selecting) { EndSelection(); return true; }
        if (emojiPanel?.Visibility == Visibility.Visible) { emojiPanel.Visibility = Visibility.Collapsed; return true; }
        if (reply > 0 || editing > 0 || attachment != null)
        {
            editing = reply = 0;
            attachment = null;
            Composer();
            return true;
        }
        if (Inspector.Visibility == Visibility.Visible)
        {
            if (inspectorBack != null) _ = Run(inspectorBack);
            else HideInspector();
            return true;
        }
        if (ResumeResults()) return true;
        if (filter.Length > 0 && (Wide || selected.Length == 0)) { search.Text = ""; return true; }
        return false;
    }

    private void NavigationKey(object sender, KeyRoutedEventArgs e)
    {
        if (Viewer.Visibility == Visibility.Visible)
        {
            PhotoKey(e);
            return;
        }
        if (!signedIn || Overlay.Visibility == Visibility.Visible || OperatingSystem.IsAndroid()) return;
        static bool Down(VirtualKey key) => Microsoft.UI.Input.InputKeyboardSource
            .GetKeyStateForCurrentThread(key).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        var ctrl = Down(VirtualKey.Control);
        if (ctrl && e.Key == VirtualKey.C && chosen.Count > 0)
        {
            CopySelection();
        }
        else if (ctrl && (e.Key == VirtualKey.K || e.Key == VirtualKey.F && Room == null))
        {
            FindChats();
        }
        else if (ctrl && e.Key == VirtualKey.F) _ = Run(() => Search(selected));
        else if (ctrl && e.Key == VirtualKey.Number0) _ = Run(OpenSaved);
        else if (ctrl && e.Key == VirtualKey.Tab)
        {
            var ids = Chats.Where(r => r.Flag("archived") == archive && Matches(r, ActiveFolder())).Select(r => r.Id()).ToList();
            if (ids.Count == 0) return;
            int i = ids.IndexOf(selected);
            int next = Down(VirtualKey.Shift) ? (i < 0 ? ids.Count - 1 : (i + ids.Count - 1) % ids.Count) : (i + 1) % ids.Count;
            _ = Run(() => Open(ids[next]));
        }
        else return;
        e.Handled = true;
    }

    private JsonObject? ActiveFolder() => folder == "*" ? Obj(("kind", "unread"))
        : settings["folders"].Rows().FirstOrDefault(f => f.Str("name") == folder);

    private Func<Task>? inspectorBack;

    private void HideInspector()
    {
        inspectorBack = null;
        Inspector.Children.Clear();
        Inspector.Visibility = Visibility.Collapsed;
        if (Room != null) DrawMessages();
    }

    // Side panels leave the active timeline and unsent draft mounted.
    private StackPanel Panel(string title, Func<Task>? back = null)
    {
        if (UiWidth < 1020 || Room == null) return Show(title, back: back ?? (Wide ? null : Close), dense: true);
        _ = Close();
        bool redraw = Inspector.Visibility != Visibility.Visible;
        Inspector.Visibility = Visibility.Visible;
        inspectorBack = back;
        Inspector.Children.Clear();
        var caption = Label(title, 16, Ink, true);
        var close = Icon("\uE711", T("Close"), () => { HideInspector(); return Task.CompletedTask; });
        var header = back == null ? Row(0, caption, close) : Row(1, Icon("\uE72B", T("Back"), back), caption, close);
        header.Margin = new(back == null ? 20 : 5, 7, 6, 7);
        var body = Stack(0);
        body.Margin = new(0, 0, 0, 12);
        Inspector.Children.Add(Column(2, header, new Grid { Height = 1, Background = Paint(Line) }, Scroll(body)));
        if (redraw) DrawMessages();
        return body;
    }

    internal void HandleTarget()
    {
        if (signedIn) _ = Run(FollowTarget);
    }

    private async Task FollowTarget()
    {
        if (Device.Target.Length > 0)
        {
            var query = Device.Target.TrimStart('?').Split('&');
            string Get(string key) => query.FirstOrDefault(x => x.StartsWith(key + "="))?.Split('=').Last() ?? "";
            Device.Target = "";
            if (Guid.TryParse(Get("room"), out var target) && rooms.Rows().Any(r => r.Id() == target.ToString()))
            {
                long.TryParse(Get("message"), out var seq);
                await Open(target.ToString(), seq);
                if (long.TryParse(Get("comments"), out var post)) await Comments(Room!, post);
            }
        }
    }

    internal bool Back()
    {
        if (Viewer.Visibility == Visibility.Visible) { HidePhotos(); return true; }
        if (Overlay.Visibility == Visibility.Visible) { _ = Run(sheetBack ?? Close); return true; }
#if !__WASM__
        if (personal != null)
        {
            if (localPeer == "") return false;
            SelectDevice("");
            return true;
        }
#endif
        if (signedIn && CancelNavigation()) return true;
        if (selected != "") { _ = Run(() => Open(threadPath != "" || jump > 0 ? selected : "", latest: jump > 0)); return true; }
        if (signedIn && (archive || filter != "" || folder != "")) { archive = false; folder = filter = ""; BuildRail(); return true; }
        return false;
    }
}
