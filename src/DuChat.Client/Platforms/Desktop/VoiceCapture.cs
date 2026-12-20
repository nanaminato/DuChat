using NAudio.Wave;

namespace DuChat.Client;

internal static class VoiceCapture
{
    public static async Task<byte[]> Record(CancellationToken stop, Action started)
    {
        using var microphone = new WaveInEvent { WaveFormat = new WaveFormat(VoiceClip.Rate, 16, 1), BufferMilliseconds = 80 };
        using var data = new MemoryStream();
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        microphone.DataAvailable += (_, e) =>
        {
            int remaining = VoiceClip.MaxBytes - (int)data.Length;
            data.Write(e.Buffer, 0, Math.Min(remaining, e.BytesRecorded));
            if (data.Length >= VoiceClip.MaxBytes) microphone.StopRecording();
        };
        microphone.RecordingStopped += (_, e) =>
        {
            if (e.Exception == null) done.TrySetResult();
            else done.TrySetException(e.Exception);
        };
        microphone.StartRecording();
        started();
        using var registration = stop.Register(microphone.StopRecording);
        await done.Task;
        return data.ToArray();
    }

    public static async Task Play(byte[] data, CancellationToken stop)
    {
        if (!VoiceClip.Valid(data)) throw new InvalidDataException();
        using var samples = new MemoryStream(data, VoiceClip.Header, data.Length - VoiceClip.Header);
        using var source = new RawSourceWaveStream(samples, new WaveFormat(VoiceClip.Rate, 16, 1));
        using var output = new WaveOutEvent();
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        output.PlaybackStopped += (_, e) =>
        {
            if (e.Exception == null) done.TrySetResult();
            else done.TrySetException(e.Exception);
        };
        output.Init(source);
        output.Play();
        using var registration = stop.Register(output.Stop);
        await done.Task;
    }
}
