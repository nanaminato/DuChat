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
public class MainActivity : Uno.UI.Runtime.Android.ApplicationActivity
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

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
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
        Device.Target = Intent?.GetStringExtra("target") ?? "";
        base.OnCreate(savedInstanceState);
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            handler = new BackHandler(this);
            OnBackInvokedDispatcher.RegisterOnBackInvokedCallback(0, handler);
        }
    }

}
