using Uno.Resizetizer;

namespace DuChat.Client;

public partial class App : Application
{
    internal static MainPage? Page;
    internal static Window Host = null!;
    public App()
    {
        global::Uno.UI.FeatureConfiguration.Font.DefaultTextFontFamily = FontPath;
        InitializeComponent();
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        Host = new Window { Title = "DuChat" };
        if (OperatingSystem.IsWindows()) Host.AppWindow.Resize(new Windows.Graphics.SizeInt32(1180, 828));
        if (OperatingSystem.IsBrowser())
        {
            foreach (var weight in new[] { Microsoft.UI.Text.FontWeights.Normal, Microsoft.UI.Text.FontWeights.Bold })
                await global::Uno.UI.Xaml.Media.FontFamilyHelper.PreloadAsync(FontPath, weight,
                    Windows.UI.Text.FontStretch.Normal, Windows.UI.Text.FontStyle.Normal);
        }
        Host.Content = Page = new MainPage();
        Host.Activated += (_, e) => Page.Active = e.WindowActivationState != WindowActivationState.Deactivated;
        Host.VisibilityChanged += (_, e) =>
        {
            Page.Active = e.Visible;
            if (!e.Visible) Page.SuspendAudio();
        };
#if !__WASM__ && !__ANDROID__
        Host.Closed += async (_, _) =>
        {
            Page.CloseMediaOnExit();
            Page.SuspendAudio();
            try { await Page.StopPersonal(); }
            catch (Exception error) { System.Diagnostics.Debug.WriteLine(error); }
        };
#endif
        Host.Activate();
        Host.SetWindowIcon();
#if DUCHAT_DEVICE_TEST
        await MediaSurface.RunDeviceTest();
#endif
    }

    public static void InitializeLogging() { }
}
