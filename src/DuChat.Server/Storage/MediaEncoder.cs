using System.Diagnostics;
using System.Text;

// The input is always an object path and an explicitly selected demuxer.
// Never pass an upload name, URL or a playlist to FFmpeg.
sealed class MediaEncoder(IConfiguration config)
{
    private readonly string executable = config["Chat:FFmpeg"] ?? "ffmpeg";

    public async Task<bool> Run(string path, string format, string[] output, TimeSpan limit,
        CancellationToken ct, StringBuilder? probe = null)
    {
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true,
            ArgumentList =
            {
                "-nostdin", "-hide_banner", "-loglevel", probe == null ? "error" : "info",
                "-y", "-threads", "1", "-filter_threads", "1", "-protocol_whitelist", "file",
                "-max_pixels", "32000000", "-max_alloc", "134217728", "-f", format, "-i", path
            }
        };
        foreach (var arg in output) start.ArgumentList.Add(arg);
        foreach (var key in start.Environment.Keys.Where(k =>
            k.StartsWith("Chat", StringComparison.OrdinalIgnoreCase) ||
            k.StartsWith("ConnectionStrings", StringComparison.OrdinalIgnoreCase) ||
            k.Equals("GOOGLE_APPLICATION_CREDENTIALS", StringComparison.OrdinalIgnoreCase)).ToArray())
            start.Environment.Remove(key);

        using var process = Process.Start(start)!;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(limit);
        var drain = Drain(process.StandardError, probe);
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
            ct.ThrowIfCancellationRequested();
            return false;
        }
        finally { await drain; }
        return process.ExitCode == 0;
    }

    private static async Task Drain(StreamReader stderr, StringBuilder? probe)
    {
        var buffer = new char[4096];
        int count;
        while ((count = await stderr.ReadAsync(buffer)) != 0)
            if (probe is { Length: < 65536 }) probe.Append(buffer, 0, count);
    }
}
