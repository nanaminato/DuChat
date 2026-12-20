using System.Runtime.InteropServices.JavaScript;

namespace DuChat.Client;

internal static partial class VoiceCapture
{
    [JSImport("voiceStart", "duchat")] private static partial Task Start();
    [JSImport("voiceFinish", "duchat")] private static partial Task<string> Finish();
    [JSImport("voiceCancel", "duchat")] private static partial void Cancel();
    [JSImport("voicePlay", "duchat")] private static partial Task PlayWave(string data);
    [JSImport("voiceStop", "duchat")] private static partial void Stop();

    public static async Task<byte[]> Record(CancellationToken stop, Action started, string device)
    {
        using (stop.Register(Cancel)) await Start();
        stop.ThrowIfCancellationRequested();
        started();
        try { await Task.Delay(60000, stop); }
        catch (OperationCanceledException) { }
        // Finish releases the current stream synchronously before decoding. A newer
        // recording may already be active by the time decoding completes.
        return Convert.FromBase64String(await Finish());
    }

    public static async Task Play(byte[] data, CancellationToken stop, string device)
    {
        if (!VoiceClip.Valid(data)) throw new InvalidDataException();
        using var registration = stop.Register(Stop);
        await PlayWave(Convert.ToBase64String(data));
    }
}
