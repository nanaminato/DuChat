using System.Diagnostics;

namespace DuChat.Client;

public sealed partial class MainPage
{
    private CancellationTokenSource? recording, playing;
    private Button? playButton;

    internal void SuspendAudio()
    {
        if (recording != null) _ = Close();
        else StopAudio();
    }

    private void StopAudio()
    {
        var mic = recording;
        recording = null;
        mic?.Cancel();
        playing?.Cancel();
        playButton = null;
    }

    private static string Duration(double seconds) => TimeSpan.FromSeconds(seconds).ToString(@"mm\:ss");

    private Task VoiceDialog()
    {
        if (!CanSend || input == null || editing != 0 || attachment != null || input.Text.Length > 0)
            return Task.CompletedTask;
        var panel = Show(T("VoiceNote"));
        var target = DraftKey;
        var sender = api;
        panel.Children.Add(Label(T("VoiceHint"), 14, Soft, wrap: true));
        panel.Children.Add(Primary(T("Record"), () => RecordNote(panel, target, sender)));
        panel.Children.Add(Option("\uE711", T("Cancel"), Close));
        return Task.CompletedTask;
    }

    private async Task RecordNote(StackPanel panel, string target, ChatApi sender)
    {
        if (recording != null || DraftKey != target || sender != api) return;
        StopAudio();
        using var session = recording = new CancellationTokenSource();
        panel.Children.Clear();
        var clock = Label(T("WaitingMic"), 16, Danger, true);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        var elapsed = new Stopwatch();
        var stop = Primary(T("StopRecording"), () =>
        {
            if (recording == session) session.Cancel();
            return Task.CompletedTask;
        });
        stop.IsEnabled = false;
        panel.Children.Add(Row(1, Glyph("\uE720", Danger), clock));
        panel.Children.Add(stop);
        panel.Children.Add(Option("\uE711", T("Cancel"), Close));
        timer.Tick += (_, _) =>
        {
            clock.Text = "   " + Duration(elapsed.Elapsed.TotalSeconds) + "  /  01:00";
            if (elapsed.Elapsed.TotalSeconds >= 60 && recording == session) session.Cancel();
        };
        try
        {
            var pcm = await VoiceCapture.Record(session.Token, () =>
            {
                if (recording != session) return;
                elapsed.Start();
                timer.Start();
                stop.IsEnabled = true;
            }, prefs.Str("micDevice"));
            if (recording != session || api != sender || target != DraftKey) return;
            if (pcm.Length < VoiceClip.Rate / 2) throw new InvalidDataException(T("VoiceTooShort"));
            var data = VoiceClip.Pack(pcm);
            panel.Children.Clear();
            panel.Children.Add(VoicePlayer(data.Length, () => Task.FromResult(data), data));
            panel.Children.Add(Primary(T("Send"), async () =>
            {
                if (sender != api || target != DraftKey || input == null || !CanSend) return;
                await Close();
                attachment = DraftFile.FromBytes($"Voice-{DateTime.UtcNow:yyyyMMdd-HHmmss}.wav", data);
                Composer();
                await Send();
            }));
            panel.Children.Add(Option("\uE74D", T("Cancel"), Close));
        }
        catch (Exception ex)
        {
            if (recording != session) return;
            await Close();
            Toast(ex is InvalidDataException ? T("VoiceTooShort") : T("MicError"));
        }
        finally
        {
            timer.Stop();
            if (recording == session) recording = null;
        }
    }

    private sealed class VoiceMeter
    {
        internal StackPanel View { get; } = Across(2);
        private readonly Border[] bars;
        private readonly SolidColorBrush played = Paint(Link), waiting = Paint("73" + Link);

        internal VoiceMeter(int count)
        {
            bars = new Border[count];
            View.Height = 16;
            for (int i = 0; i < count; i++)
            {
                var bar = new Border { CornerRadius = new(1), Width = 2, Height = 3,
                    VerticalAlignment = VerticalAlignment.Center, Background = waiting };
                bars[i] = bar;
                View.Children.Add(bar);
            }
        }

        internal void Waveform(byte[] bytes)
        {
            if (!VoiceClip.Valid(bytes)) return;
            int count = (bytes.Length - VoiceClip.Header) / 2;
            for (int i = 0; i < bars.Length; i++)
            {
                int peak = 0;
                for (int j = count * i / bars.Length; j < count * (i + 1) / bars.Length; j++)
                {
                    int sample = System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(
                        bytes.AsSpan(VoiceClip.Header + j * 2));
                    peak = Math.Max(peak, Math.Abs(sample));
                }
                bars[i].Height = 3 + 13 * Math.Sqrt(peak / 32768d);
            }
        }

        internal void Seek(double fraction)
        {
            for (int i = 0; i < bars.Length; i++)
                bars[i].Background = i < fraction * bars.Length ? played : waiting;
        }
    }

    private Grid VoicePlayer(long bytes, Func<Task<byte[]>> load, byte[]? preview = null)
    {
        double total = (bytes - VoiceClip.Header) / (2d * VoiceClip.Rate);
        var text = Label(Duration(Math.Ceiling(total)), 12, Soft);
        var progress = new VoiceMeter(Wide ? 29 : 21);
        if (preview != null) progress.Waveform(preview);
        var icon = Glyph("\uE768", "FFFFFF", 17);
        Button button = null!;
        button = Tap(icon, () => TogglePlayback(button, icon, progress, text, total, load), 0, 0, Accent, 19);
        button.Width = button.Height = 38;
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, T("VoiceNote"));
        var line = Row(1, button, Stack(2, progress.View, text));
        line.ColumnSpacing = 10;
        return line;
    }

    private Task TogglePlayback(Button button, FontIcon icon, VoiceMeter progress, TextBlock text,
        double total, Func<Task<byte[]>> load)
    {
        playing?.Cancel();
        if (button != playButton) _ = PlayNote(button, icon, progress, text, total, load);
        return Task.CompletedTask;
    }

    private async Task PlayNote(Button button, FontIcon icon, VoiceMeter progress, TextBlock text,
        double total, Func<Task<byte[]>> load)
    {
        using var token = playing = new CancellationTokenSource();
        playButton = button;
        icon.Glyph = "\uE71A";
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        try
        {
            var bytes = await load();
            if (token.IsCancellationRequested || !button.IsLoaded) return;
            if (!VoiceClip.Valid(bytes)) throw new InvalidDataException();
            progress.Waveform(bytes);
            var watch = Stopwatch.StartNew();
            timer.Tick += (_, _) =>
            {
                var elapsed = Math.Min(total, watch.Elapsed.TotalSeconds);
                progress.Seek(elapsed / total);
                text.Text = Duration(elapsed);
            };
            timer.Start();
            await VoiceCapture.Play(PlaybackSamples(bytes), token.Token, prefs.Str("speakerDevice"));
        }
        catch (Exception) { if (!token.IsCancellationRequested) Toast(T("PlaybackError")); }
        finally
        {
            timer.Stop();
            if (playing == token) { playing = null; playButton = null; }
            icon.Glyph = "\uE768";
            progress.Seek(0);
            text.Text = Duration(Math.Ceiling(total));
        }
    }
}
