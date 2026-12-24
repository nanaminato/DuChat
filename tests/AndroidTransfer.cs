// Included only in the dedicated dev.duchat.transfercheck package.
using System.Security.Cryptography;
using Android.Webkit;

namespace DuChat.Client;

internal sealed partial class MediaSurface
{
    private static void Report(string text) => Android.Util.Log.Info("DuTransfer", text);

    internal static async Task RunDeviceTest()
    {
        var activity = Droid.MainActivity.Foreground!;
        string Arg(string key) => activity.Intent!.GetStringExtra(key) ?? "";
        if (activity.PackageName != "dev.duchat.transfercheck" || Arg("stage") == "") return;
        try
        {
            activity.Window!.AddFlags(Android.Views.WindowManagerFlags.KeepScreenOn);
            await Task.Delay(900);
            await using var api = await ChatApi.Open(new Uri("http://127.0.0.1:" + int.Parse(Arg("port"))));
            await api.Call("login", Obj(("name", "mobileqa"), ("password", Arg("pw"))));
            string room = "rooms/" + Guid.Parse(Arg("room")) + "/messages";
            string stage = Arg("stage");
            Report("START " + stage);
            if (stage == "video")
            {
                var host = new Grid();
                App.Host.Content = host;
                var surface = new MediaSurface(host, Obj());
                await surface.PlayCheck(api, room + "/1");
            }
            else
            {
                var id = Guid.Parse(Arg("upload")).ToString();
                long size = long.Parse(Arg("size"));
                await Task.Run(() => Transfer(api, room, id, size, stage));
            }
            Report("PASS " + stage);
        }
        catch (Exception ex) { Report("FAIL " + ex); }
    }

    private static async Task Transfer(ChatApi api, string room, string id, long size, string stage)
    {
        const int part = TransferParts.Size;
        var upload = new TransferParts("test", id);
        var download = new TransferParts("test", "download-" + id);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        if (stage == "first")
        {
            for (long pos = 0; pos < size; pos += part)
            {
                var block = RandomNumberGenerator.GetBytes((int)Math.Min(size - pos, part));
                hash.AppendData(block);
                await upload.Write(pos, block);
                if (pos % (64 * 1024 * 1024) == 0) Report("cached " + pos);
            }
            Report("source " + Convert.ToHexString(hash.GetHashAndReset()));
        }
        if (stage is "first" or "second")
        {
            var item = Obj(("name", "mobile.bin"), ("id", id), ("size", size));
            long offset = (await api.Call("uploads/" + id, Obj(("name", "mobile.bin"), ("size", size)))).Num("received");
            Report("upload offset " + offset);
            if ((stage == "first") != (offset == 0)) throw new InvalidDataException("upload offset");
            int progress = 0;
            var complete = await api.SendParts(item, upload, () => stage == "second" || progress < 34,
                percent => { if (progress != percent && percent % 10 == 0) Report("upload " + percent); progress = percent; });
            if (complete != (stage == "second")) throw new InvalidDataException("upload state");
            if (!complete) return;
            await api.Call(room, Obj(("clientId", id), ("text", "test"), ("attachmentId", id)));
            await upload.Remove();
        }
        long begin = await download.Received();
        Report("download offset " + begin);
        if ((stage == "second") != (begin == 0)) throw new InvalidDataException("download offset");
        for (long pos = begin; pos < size; pos += part)
        {
            if (stage == "second" && pos >= size / 2) return;
            var block = await api.DownloadPart(room + "/1/attachment?download=false", pos, size);
            await download.Write(pos, block);
            if (pos % (64 * 1024 * 1024) == 0) Report("download " + pos);
        }
        for (long pos = 0; pos < size; pos += part)
            hash.AppendData(await download.Read(pos));
        Report("result " + Convert.ToHexString(hash.GetHashAndReset()));
        await download.Remove();
    }

    private sealed class Callback : Java.Lang.Object, IValueCallback
    {
        internal readonly TaskCompletionSource<string> Value = new();
        public void OnReceiveValue(Java.Lang.Object? value) => Value.TrySetResult(value?.ToString() ?? "");
    }

    private async Task PlayCheck(ChatApi api, string path)
    {
        await Open();
        var converted = await api.PrepareVideo(path, CancellationToken.None);
        Report("converted " + converted);
        await Send(Obj(("action", "show"), ("id", 1), ("name", "movie"), ("index", 0), ("count", 1)));
        await StreamVideo(1, "video/mp4", await VideoStream.Open(api, path, converted));
        bool seek = false;
        for (int i = 0; i < 80; i++)
        {
            await Task.Delay(500);
            var callback = new Callback();
            native!.EvaluateJavascript("""
                (()=>{const v=document.querySelector('video');
                if(!v)return 'missing';
                if(v.error)return 'error '+v.error.code;
                if(v.paused){v.muted=true;v.play().catch(()=>{});}
                return Math.round(v.currentTime*1000);})()
                """, callback);
            var time = await callback.Value.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Report("playback ms " + time);
            if (!int.TryParse(time, out int ms)) throw new InvalidDataException(time);
            if (seek && ms > 21400) { StopVideo(); return; }
            if (!seek && ms > 300 && ms < 10000)
            {
                native.EvaluateJavascript("document.querySelector('video').currentTime=21", null);
                seek = true;
            }
        }
        throw new TimeoutException("WebView playback");
    }
}
