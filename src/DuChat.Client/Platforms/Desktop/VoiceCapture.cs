using NAudio.Wave;

namespace DuChat.Client;

internal static class VoiceCapture
{
    internal static List<(int Id, string Name)> Devices(bool input)
    {
        List<(int Id, string Name)> result = [];
        int count = input ? WaveInEvent.DeviceCount : WaveInterop.waveOutGetNumDevs();
        for (int i = 0; i < count; i++)
        {
            try
            {
                if (input) result.Add((i, WaveInEvent.GetCapabilities(i).ProductName));
                else if (WaveInterop.waveOutGetDevCaps((IntPtr)i, out var caps,
                    System.Runtime.InteropServices.Marshal.SizeOf<WaveOutCapabilities>()) == NAudio.MmResult.NoError)
                    result.Add((i, caps.ProductName));
            }
            catch (NAudio.MmException) { /* A device was removed during enumeration. */ }
        }
        return result;
    }

    private static int ResolveDevice(bool input, string name) => name.Length == 0 ? -1 :
        Devices(input).Where(d => d.Name == name).Select(d => d.Id).DefaultIfEmpty(-1).First();

    public static async Task<byte[]> Record(CancellationToken stop, Action started, string device)
    {
        using var microphone = new WaveInEvent { DeviceNumber = ResolveDevice(true, device), WaveFormat = new WaveFormat(VoiceClip.Rate, 16, 1), BufferMilliseconds = 80 };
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

    public static async Task Play(byte[] data, CancellationToken stop, string device)
    {
        if (!VoiceClip.Valid(data)) throw new InvalidDataException();
        using var samples = new MemoryStream(data, VoiceClip.Header, data.Length - VoiceClip.Header);
        using var source = new RawSourceWaveStream(samples, new WaveFormat(VoiceClip.Rate, 16, 1));
        using var output = new WaveOutEvent { DeviceNumber = ResolveDevice(false, device) };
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
