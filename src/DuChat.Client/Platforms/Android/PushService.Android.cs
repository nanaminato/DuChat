using Android.App;
using Android.Content;
using Firebase.Messaging;
using Android.Gms.Extensions;

namespace DuChat.Client.Droid;

[Service(Exported = false)]
[IntentFilter(["com.google.firebase.MESSAGING_EVENT"])]
public class PushService : FirebaseMessagingService
{
    internal static async Task Configure(ChatApi api, string scope, bool enable)
    {
        if (!enable)
        {
            await api.Call("settings/fcm/remove", Obj());
            await Device.Save("push", "");
            return;
        }
        var project = (await api.Call("settings/fcm")).Str("project");
        if (project == "" || Firebase.FirebaseApp.InitializeApp(Android.App.Application.Context)?.Options.ProjectId != project)
            throw new InvalidDataException(T("请先配置匹配的 Firebase 项目", "Firebase project is missing or mismatched"));
        if (OperatingSystem.IsAndroidVersionAtLeast(33) && MainActivity.Foreground is { } activity &&
            activity.CheckSelfPermission(Android.Manifest.Permission.PostNotifications) != Android.Content.PM.Permission.Granted)
        {
            activity.RequestPermissions([Android.Manifest.Permission.PostNotifications], 51);
            throw new InvalidDataException(T("允许通知后请再次点击开启", "Enable again after granting permission"));
        }
        await FirebaseMessaging.Instance.Register().AsAsync();
        var id = await Firebase.Installations.FirebaseInstallations.Instance.GetId().AsAsync<Java.Lang.String>();
        await api.Call("settings/fcm", Obj(("token", id.ToString()), ("project", project), ("installationId", true)));
        await Device.Save("push", scope);
    }

    public override void OnMessageReceived(RemoteMessage message)
    {
        if (message.Data?.TryGetValue("duchat", out var value) != true || !long.TryParse(value, out var id)) return;
        // Firebase calls this on a worker thread. Finish before Android tears down the service.
        try { Receive(id).Wait(TimeSpan.FromSeconds(9)); }
        catch (AggregateException) { Android.Util.Log.Warn("DuChat", "Notice unavailable"); }
    }
    private async Task Receive(long id)
    {
        var raw = await Device.Read("session");
        if (raw == "" || JsonNode.Parse(raw) is not JsonObject session || await Device.Read("push") != session.Str("scope")) return;
        await using var api = new ChatApi(ChatApi.ParseServer(session.Str("server")), session.Str("cookie"));
        var notice = await api.Call("settings/fcm/notices/" + id);
        if (await Device.Read("session") != raw) return;
        var manager = (NotificationManager)GetSystemService(NotificationService)!;
        string key = notice.Flag("sound") ? "alerts" : "silent";
        if (!OperatingSystem.IsAndroidVersionAtLeast(26)) return;
        using var channel = new NotificationChannel(key, "DuChat · " + key, NotificationImportance.Default);
        if (!notice.Flag("sound")) channel.SetSound(null, null);
        manager.CreateNotificationChannel(channel);
        var target = notice.Str("commentChannel") != "" ? $"?room={notice.Str("commentChannel")}&comments={notice.Num("commentPost")}"
            : $"?room={notice.Str("room")}&message={notice.Seq()}";
        var intent = new Intent(this, typeof(MainActivity)).PutExtra("target", target);
        intent.AddFlags(ActivityFlags.SingleTop | ActivityFlags.ClearTop);
        var pending = PendingIntent.GetActivity(this, (int)id, intent, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);
        var notification = new Notification.Builder(this, key)
            .SetSmallIcon(Android.Resource.Drawable.IcDialogEmail).SetAutoCancel(true).SetContentIntent(pending)
            .SetContentTitle(notice.Str("title")).SetContentText(notice.Str("body")).Build();
        manager.Notify(notice.Str("room"), 1, notification);
    }
}
