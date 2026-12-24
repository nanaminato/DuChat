using System.Text;
using System.Threading.Channels;
using Microsoft.Extensions.Caching.Memory;

sealed class VideoTranscoder(ChatStore store, MediaEncoder encoder, IConfiguration config,
    ILogger<VideoTranscoder> log) : BackgroundService
{
    private readonly bool enabled = config.GetValue("Chat:Transcode", true);
    private readonly Channel<DiskFile> jobs = Channel.CreateBounded<DiskFile>(64);
    private readonly Channel<DiskFile> conversions = Channel.CreateBounded<DiskFile>(64);
    private readonly HashSet<string> queued = new();
    private readonly MemoryCache passthrough = new(new MemoryCacheOptions { SizeLimit = 4096 });

    internal static string? Format(string mime) => mime switch
    {
        "video/mp4" or "video/quicktime" => "mov",
        "video/webm" or "video/x-matroska" => "matroska",
        "video/x-msvideo" => "avi",
        _ => null
    };

    // Uploads never wait for a worker. Opening a video also schedules work,
    // recovering jobs lost on restart or when a burst filled the queue.
    internal (bool Pending, bool Converted) Prepare(DiskFile file)
    {
        if (!enabled || Format(file.Mime) == null) return (false, false);
        var key = Path.GetFileName(file.Path);
        lock (queued)
        {
            if (File.Exists(store.VideoPath(key))) return (false, true);
            if (passthrough.TryGetValue(key, out _)) return (false, false);
            if (queued.Contains(key)) return (true, false);
            if (queued.Count >= 64) return (false, false);
            queued.Add(key);
            if (jobs.Writer.TryWrite(file)) return (true, false);
            queued.Remove(key);
            return (false, false);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!enabled) return;
        store.VideoPublished += Enqueue;
        // Keep codec inspection independent so a long conversion does not
        // delay playback of an unrelated, already compatible MP4.
        try { await Task.WhenAll(Work(jobs.Reader, true, ct), Work(conversions.Reader, false, ct)); }
        finally { store.VideoPublished -= Enqueue; }
    }

    private async Task Work(ChannelReader<DiskFile> input, bool probe, CancellationToken ct)
    {
        await foreach (var file in input.ReadAllAsync(ct))
        {
            var key = Path.GetFileName(file.Path);
            bool forwarded = false;
            try
            {
                if (!File.Exists(file.Path) || File.Exists(store.VideoPath(key))) continue;
                if (probe && await Compatible(file, ct))
                    Remember(key, TimeSpan.FromHours(24));
                else if (probe)
                    forwarded = conversions.Writer.TryWrite(file);
                else if (!await ConvertVideo(file, key, ct))
                    Remember(key, TimeSpan.FromMinutes(5));
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                Remember(key, TimeSpan.FromMinutes(5));
                log.LogWarning(ex, "Video conversion failed, retaining original {Key}", key);
            }
            finally
            {
                if (!forwarded) lock (queued) queued.Remove(key);
            }
        }
    }

    private void Enqueue(DiskFile file) => Prepare(file);

    private void Remember(string key, TimeSpan duration) => passthrough.Set(key, true,
        new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = duration, Size = 1 });

    private async Task<bool> Compatible(DiskFile file, CancellationToken ct)
    {
        if (file.Mime != "video/mp4") return false;
        // Inspect only the selected output tracks. Unknown reports take the conversion path.
        var info = new StringBuilder();
        if (!await encoder.Run(file.Path, "mov", [
            "-map", "0:V:0", "-map", "0:a:0?", "-map_metadata", "-1", "-t", "0",
            "-c", "copy", "-f", "null", "-"
        ], TimeSpan.FromSeconds(15), ct, info)) return false;
        var output = info.ToString().Split("Output #0, null,");
        if (output.Length != 2) return false;
        var tracks = output[1].Split('\n').Where(l => l.TrimStart().StartsWith("Stream #")).ToArray();
        return tracks.Length is 1 or 2 && tracks[0].Contains("Video: h264") &&
            (tracks[0].Contains("yuv420p(") || tracks[0].Contains("yuv420p,")) &&
            (tracks.Length == 1 || tracks[1].Contains("Audio: aac"));
    }

    private async Task<bool> ConvertVideo(DiskFile file, string key, CancellationToken ct)
    {
        var path = store.VideoPath(key);
        var format = Format(file.Mime)!;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        try
        {
            bool ok = await encoder.Run(file.Path, format, [
                "-xerror", "-map", "0:V:0", "-map", "0:a:0?", "-map_metadata", "-1", "-map_chapters", "-1",
                "-vf", "scale=w='min(1920,iw)':h='min(1080,ih)':force_original_aspect_ratio=decrease:force_divisible_by=2",
                "-c:v", "libx264", "-pix_fmt", "yuv420p", "-threads", "2", "-preset", "veryfast",
                "-crf", "23", "-maxrate", "6M", "-bufsize", "12M", "-fpsmax", "30", "-g", "48",
                "-c:a", "aac", "-ac", "2", "-b:a", "128k", "-movflags", "+faststart",
                "-fs", "2147483648", "-f", "mp4", tmp
            ], TimeSpan.FromHours(2), ct);
            // Never serve a partial output, including one stopped by FFmpeg's -fs.
            if (!ok || !File.Exists(tmp) || new FileInfo(tmp).Length is <= 0 or >= 2147483648L)
            {
                log.LogWarning("No playable conversion for {Key}, retaining original", key);
                return false;
            }
            using var lease = await store.LockObject(key, ct);
            if (File.Exists(file.Path)) File.Move(tmp, path, overwrite: true);
            return true;
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }

    public override void Dispose()
    {
        base.Dispose();
        passthrough.Dispose();
    }
}

sealed partial class ChatStore
{
    internal event Action<DiskFile>? VideoPublished;
    internal string VideoPath(string key) => Path.Combine(storage, "videos", key[..2], key[2..4], key + ".mp4");

    internal DiskFile? Playback(DiskFile file)
    {
        if (VideoTranscoder.Format(file.Mime) == null) return null;
        var path = VideoPath(Path.GetFileName(file.Path));
        return File.Exists(path) ? new DiskFile(file.Name, "video/mp4", path) : null;
    }
}
