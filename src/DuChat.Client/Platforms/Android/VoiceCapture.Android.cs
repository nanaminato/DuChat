using Android.Media;
using Format = Android.Media.Encoding;

namespace DuChat.Client;

internal static class VoiceCapture
{
    public static async Task<byte[]> Record(CancellationToken stop, Action started, string device)
    {
        if (Droid.MainActivity.Foreground is not { } activity || !await activity.Microphone())
            throw new UnauthorizedAccessException();
        stop.ThrowIfCancellationRequested();
        int minimum = AudioRecord.GetMinBufferSize(VoiceClip.Rate, ChannelIn.Mono, Format.Pcm16bit);
        using var mic = new AudioRecord(AudioSource.Mic, VoiceClip.Rate, ChannelIn.Mono, Format.Pcm16bit,
            Math.Max(8192, minimum * 2));
        mic.StartRecording();
        if (mic.RecordingState != RecordState.Recording) throw new IOException();
        started();
        try
        {
            return await Task.Run(() =>
            {
                using var buffer = new MemoryStream();
                byte[] chunk = new byte[3200];
                while (!stop.IsCancellationRequested && buffer.Length < VoiceClip.MaxBytes)
                {
                    int read = mic.Read(chunk, 0, chunk.Length);
                    if (read <= 0) throw new IOException();
                    buffer.Write(chunk, 0, read);
                }
                return buffer.ToArray();
            });
        }
        finally { mic.Stop(); mic.Release(); }
    }

    public static async Task Play(byte[] data, CancellationToken stop, string device)
    {
        if (!VoiceClip.Valid(data)) throw new InvalidDataException();
        int size = data.Length - VoiceClip.Header;
        using var format = new AudioFormat.Builder()!.SetSampleRate(VoiceClip.Rate)!
            .SetEncoding(Format.Pcm16bit)!.SetChannelMask(ChannelOut.Mono)!.Build();
        using var track = new AudioTrack.Builder()!.SetAudioFormat(format!)!.SetBufferSizeInBytes(size)!
            .SetTransferMode(AudioTrackMode.Static)!.Build()!;
        if (track.Write(data, VoiceClip.Header, size) != size) throw new IOException();
        track.Play();
        try { await Task.Delay(TimeSpan.FromSeconds(size / (VoiceClip.Rate * 2d)), stop); }
        finally { track.Stop(); track.Release(); }
    }
}
