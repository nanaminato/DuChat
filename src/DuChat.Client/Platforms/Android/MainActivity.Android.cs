using Android.App;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using Android.Window;
using Android.Content;

namespace DuChat.Client.Droid;

[Activity(
    MainLauncher = true,
    LaunchMode = LaunchMode.SingleTop,
    ConfigurationChanges = global::Uno.UI.ActivityHelper.AllConfigChanges,
    WindowSoftInputMode = SoftInput.AdjustNothing | SoftInput.StateHidden,
    Exported = true
)]
[IntentFilter([Intent.ActionView], Categories = [Intent.CategoryDefault, Intent.CategoryBrowsable],
    DataScheme = "duchat", DataHost = "pair")]
public partial class MainActivity : Uno.UI.Runtime.Android.ApplicationActivity
{
    public static MainActivity? Foreground { get; private set; }

    private sealed class BackHandler(MainActivity activity) : Java.Lang.Object, IOnBackInvokedCallback
    {
        public void OnBackInvoked()
        {
            if (App.Page?.Back() != true) activity.MoveTaskToBack(true);
        }
    }

    private BackHandler? handler;

    // Android reapplies the activity theme when the window first receives focus.
    public override void OnWindowFocusChanged(bool hasFocus)
    {
        base.OnWindowFocusChanged(hasFocus);
        if (hasFocus) ApplyBars();
    }

    internal void ApplyBars()
    {
        Window?.DecorView.Post(() =>
        {
            if (Window is not { } window || IsDestroyed) return;
            using var bars = new AndroidX.Core.View.WindowInsetsControllerCompat(window, window.DecorView);
            bars.AppearanceLightStatusBars = !Palette.Dark;
            bars.AppearanceLightNavigationBars = !Palette.Dark;
        });
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        ReceiveInvitation(intent);
        if (Invitation != null) App.Page?.ReceiveInvitation();
        if (intent?.GetStringExtra("target") is string target)
        {
            Device.Target = target;
            App.Page?.HandleTarget();
        }
    }

    public override void OnBackPressed()
    {
        if (App.Page?.Back() != true) base.OnBackPressed();
    }

    protected override void OnStop()
    {
        DuChat.Client.App.Page?.PauseMedia();
        DuChat.Client.App.Page?.SuspendAudio();
        base.OnStop();
    }

    protected override void OnDestroy()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(33) && handler != null)
            OnBackInvokedDispatcher.UnregisterOnBackInvokedCallback(handler);
        if (Foreground == this) Foreground = null;
        base.OnDestroy();
    }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        global::AndroidX.Core.SplashScreen.SplashScreen.InstallSplashScreen(this);

        Foreground = this;
        ReceiveInvitation(Intent);
        Device.Target = Intent?.GetStringExtra("target") ?? "";
        base.OnCreate(savedInstanceState);
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            handler = new BackHandler(this);
            OnBackInvokedDispatcher.RegisterOnBackInvokedCallback(0, handler);
        }
    }

}
