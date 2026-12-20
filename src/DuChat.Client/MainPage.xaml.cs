using Windows.System;

namespace DuChat.Client;

public sealed partial class MainPage : Page
{
    private bool signedIn, active = true;
    private JsonObject prefs = Obj();

    internal bool Active
    {
        get => active;
        set
        {
            active = value;
            if (!active) StopTyping();
            if (value && signedIn) Signal("resume");
        }
    }

    public MainPage()
    {
        InitializeComponent();
        Notice.FontFamily = Face;
        Scrim.Tapped += (_, e) => { e.Handled = true; _ = Close(); };
        FrameArea.SizeChanged += (_, _) => Layout();
        Wallpaper.SizeChanged += (_, _) => DrawWallpaper();
        ActualThemeChanged += (_, _) =>
        {
            if (prefs.Str("mode") != "" || Dark == (ActualTheme == ElementTheme.Dark)) return;
            ApplyTheme();
            if (!signedIn) refreshLogin?.Invoke();
            if (choosingLanguage) _ = ChooseLanguage();
            else if (renderingAppearance) _ = Appearance();
        };
        typingTimer.Tick += (_, _) => ExpireTyping();
        EnableRailResize();
        PreviewKeyDown += NavigationKey;
        KeyDown += (_, e) => { if (e.Key == VirtualKey.Escape) e.Handled = Back(); };
        pulse.Tick += OnPulse;
        Loaded += Boot;
    }

    private async void Boot(object sender, RoutedEventArgs args)
    {
        Loaded -= Boot;
        Access.Visibility = Visibility.Visible;
        Access.Children.Add(new ProgressRing { IsActive = true, Width = 34, Height = 34 });
        await Run(async () =>
        {
            await Device.Initialize();
#if __WASM__
            BrowserFiles.Listen(ReceiveBrowserFile);
#endif
            prefs = Parse(await Device.Read("preferences"));
            accounts = Parse(await Device.Read("accounts"));
            ApplyTheme();
#if !__WASM__
            if (await Device.Read("personal-mode") == "1")
            {
                await StartPersonal();
                if (personal != null) return;
            }
#endif
            await ResumeStandard();
        });
#if !__WASM__
        if (personal != null) return;
#endif
        if (!signedIn) Login();
#if __ANDROID__
        ReceiveInvitation();
#endif
    }

    private async Task Run(Func<Task> action)
    {
        var source = api;
        try { await action(); }
        catch (RequestError ex) when (source == api || !signedIn)
        {
            if (ex.Status == 401 && signedIn) { await Reset(); Toast(T("SessionExpired")); return; }
            Toast(ErrorMessage(ex));
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            if (source == api || !signedIn) Toast(ex is HttpRequestException or TaskCanceledException
                ? T("CheckYourConnectionAndServer")
                : ex is FormatException ? T("InvalidServerAddress")
                : ex is InvalidDataException ? ex.Message : T("PleaseTryAgain") + " · " + ex.GetType().Name);
        }
    }
}
