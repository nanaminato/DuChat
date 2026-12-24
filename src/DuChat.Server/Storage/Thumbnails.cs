using System.ComponentModel;

sealed class Thumbnails(ChatStore store, MediaEncoder encoder, ILogger<Thumbnails> log)
{
    private readonly SemaphoreSlim slots = new(2);
    private DateTime unavailableUntil;

    public async Task<byte[]?> Get(DiskFile file, CancellationToken ct)
    {
        string? format = file.Mime switch
        {
            "image/png" => "png_pipe", "image/jpeg" => "jpeg_pipe", "image/webp" => "webp_pipe",
            "image/gif" => "gif", _ => VideoTranscoder.Format(file.Mime)
        };
        if (format == null) return null;
        var hash = Path.GetFileName(file.Path);
        var path = store.ThumbnailPath(hash);
        using var lease = await store.LockObject(hash, ct);
        if (!File.Exists(file.Path)) return null;
        if (File.Exists(path)) return await File.ReadAllBytesAsync(path, ct);
        if (DateTime.UtcNow < unavailableUntil) return null;
        await slots.WaitAsync(ct);
        var tmp = path + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            bool ok = await encoder.Run(file.Path, format, [
                "-map", "0:v:0", "-an", "-sn", "-dn", "-frames:v", "1",
                "-vf", "scale=w='min(480,iw)':h='min(480,ih)':force_original_aspect_ratio=decrease",
                "-c:v", "mjpeg", "-q:v", "4", "-f", "image2", "-update", "1", tmp
            ], TimeSpan.FromSeconds(15), ct);
            if (!ok || !File.Exists(tmp) || new FileInfo(tmp).Length is <= 0 or > 1048576) return null;
            File.Move(tmp, path, overwrite: true);
            return await File.ReadAllBytesAsync(path, ct);
        }
        catch (Win32Exception ex)
        {
            unavailableUntil = DateTime.UtcNow.AddMinutes(1);
            log.LogWarning(ex, "Cannot start FFmpeg. Set Chat:FFmpeg to its executable path.");
            return null;
        }
        finally
        {
            slots.Release();
            File.Delete(tmp);
        }
    }
}
