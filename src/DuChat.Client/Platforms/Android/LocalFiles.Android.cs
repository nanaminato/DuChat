using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using DuChat.Personal;
using Microsoft.Win32.SafeHandles;
using AndroidUri = Android.Net.Uri;

namespace DuChat.Client.Droid;

public partial class MainActivity
{
    internal static string? Invitation;
    private const string LocalPermission = "android.permission.ACCESS_LOCAL_NETWORK";
    private TaskCompletionSource<bool>? microphone;
    private TaskCompletionSource<bool>? permission;

    internal async Task<bool> Microphone()
    {
        const string audio = Android.Manifest.Permission.RecordAudio;
        if (CheckSelfPermission(audio) == Permission.Granted) return true;
        if (microphone != null) return await microphone.Task;
        microphone = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = microphone.Task;
        RequestPermissions([audio], 713);
        return await pending;
    }
    private TaskCompletionSource<AndroidUri?>? choosing;

    private static void ReceiveInvitation(Intent? intent)
    {
        if (intent?.Data?.Scheme == "duchat" && intent.Data.Host == "pair")
            Invitation = intent.Data.ToString();
    }

    internal async Task<bool> LocalAccess()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(37) || CheckSelfPermission(LocalPermission) == Permission.Granted)
            return true;
        if (permission != null) return await permission.Task;
        permission = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var task = permission.Task;
        RequestPermissions([LocalPermission], 712);
        return await task;
    }

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        if (requestCode == 713)
        {
            microphone?.TrySetResult(grantResults.Length > 0 && grantResults[0] == Permission.Granted);
            microphone = null;
        }
        if (requestCode != 712) return;
        permission?.TrySetResult(grantResults.Length > 0 && grantResults[0] == Permission.Granted);
        permission = null;
    }

    private Task<AndroidUri?> Choose(string? saveAs)
    {
        if (choosing != null) throw new InvalidOperationException();
        var intent = new Intent(saveAs == null ? Intent.ActionOpenDocument : Intent.ActionCreateDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType(saveAs == null ? "*/*" : "application/octet-stream");
        intent.PutExtra(Intent.ExtraLocalOnly, true);
        if (saveAs != null) intent.PutExtra(Intent.ExtraTitle, saveAs);
        choosing = new(TaskCreationOptions.RunContinuationsAsynchronously);
        try { StartActivityForResult(intent, 713); return choosing.Task; }
        catch { choosing = null; throw; }
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        if (requestCode != 713) { base.OnActivityResult(requestCode, resultCode, data); return; }
        choosing?.TrySetResult(resultCode == Result.Ok ? data?.Data : null);
        choosing = null;
    }

    internal async Task<(string Name, Stream Data)?> LocalSource()
    {
        var uri = await Choose(null);
        if (uri == null) return null;
        using var cursor = ContentResolver!.Query(uri, ["_display_name"], null, null, null);
        var name = cursor?.MoveToFirst() == true ? cursor.GetString(0) : null;
        using var fd = ContentResolver.OpenFileDescriptor(uri, "r") ?? throw new IOException();
        var handle = new SafeFileHandle((IntPtr)fd.DetachFd(), true);
        try { return (name ?? "file.bin", new FileStream(handle, FileAccess.Read)); }
        catch { handle.Dispose(); throw; }
    }

    internal async Task<Destination?> LocalDestination(string name)
    {
        var uri = await Choose(PersonalNode.SafeName(name));
        if (uri == null) return null;
        var resolver = ContentResolver!;
        var output = resolver.OpenOutputStream(uri, "w") ?? throw new IOException();
        return new Destination(output, () => Task.CompletedTask, () =>
        {
            // ACTION_CREATE_DOCUMENT creates a new document even on name collisions.
            try { Android.Provider.DocumentsContract.DeleteDocument(resolver, uri); }
            catch (Exception) { Android.Util.Log.Warn("DuChat", "Provider retained a partial file."); }
            return Task.CompletedTask;
        });
    }
}
